using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>
/// Films -> an AVCHD disc image: the 1080 Blu-ray streams (H.264 capped at 17 Mbit/s so a DVD or an SD card reads them, AC-3) muxed by tsMuxeR in its AVCHD mode
/// (<c>BDMV</c> and <c>CERTIFICATE</c> folders) into one playlist, with a chapter at the start of every film and at every chapter of it.
/// AVCHD has no menus (the player shows its own title list), so there are no menu pages. Not tested in a real AVCHD player (only checked with ffprobe).
/// </summary>
public static class AvchdBuilder
{
    public const int MaxRateKbps = 17000;

    /// <summary>What the format allows the whole stream. Without it tsMuxeR writes each picture in one go, several times faster (see <c>bluray/openbdauth/read_rate.py</c>).</summary>
    private const int TsRateKbps = 24000;

    private static string TsMuxerPath(OpenBdAuthTools tools)
    {
        return Path.Combine(tools.TsMuxerDir, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix);
    }

    /// <summary>The tsMuxeR meta of the whole disc: every film's video and its "with music" sound appended in order, and the chapter marks.</summary>
    public static string Meta(IReadOnlyList<DiscFilm> films, double fps, IReadOnlyList<double> chapterTimes)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"MUXOPT --no-pcr-on-video-pid --new-audio-pes --avchd --vbr --maxbitrate={TsRateKbps}");
        if (chapterTimes.Count > 1)
        {
            sb.Append(" --custom-chapters=").Append(string.Join(';', chapterTimes.Select(ObdaProject.Timecode)));
        }

        sb.AppendLine();
        var video = string.Join('+', films.Select(f => $"\"{f.VideoStream}\""));
        sb.AppendLine(CultureInfo.InvariantCulture, $"V_MPEG4/ISO/AVC, {video}, fps={fps.ToString("0.###", CultureInfo.InvariantCulture)}, insertSEI, contSPS");
        var audio = string.Join('+', films.Select(f => $"\"{f.Audio[0].Path}\""));
        sb.AppendLine($"A_AC3, {audio}, lang={DiscAudioTrack.DefaultLanguage}");
        return sb.ToString();
    }

    /// <summary>Chapter marks over the whole disc: where each film starts, plus its own chapters shifted by that start.</summary>
    public static List<double> ChapterTimes(IReadOnlyList<DiscFilm> films)
    {
        var times = new List<double>();
        double offset = 0;
        foreach (var film in films)
        {
            times.AddRange(film.Chapters.Select(c => offset + c.Time));
            offset += film.Duration;
        }

        return times.Distinct().OrderBy(t => t).ToList();
    }

    public static async Task<DiscResult> BuildAsync(IReadOnlyList<DiscBuilder.FilmSource> sources, DiscOptions options, Action<string> log, CancellationToken ct)
    {
        // AVCHD only needs tsMuxeR (and an ISO tool), not OpenBDAuth or its Python
        var tools = options.Tools ?? OpenBdAuthTools.Locate(format: DiscFormat.Avchd);
        var total = Stopwatch.StartNew();
        var isoPath = Path.GetFullPath(options.OutputIso);
        var work = Path.GetFullPath(options.WorkDirectory ?? Path.Combine(Path.GetDirectoryName(isoPath)!, "disc-work"));
        Directory.CreateDirectory(work);
        var title = options.Title ?? sources[0].Project.Name;

        // the films are joined into one stream at the first film's rate: refuse, before encoding, films made at different rates
        if (sources.Select(s => BluRayEncoding.ChooseFormat(s.Project.Output.Fps).FpsValue).Distinct().Count() > 1)
        {
            throw new InvalidOperationException(Loc.T("disc.avchd.mixedRates"));
        }

        var plan = DiscBuilder.PlanFor(sources, options with { Format = DiscFormat.Avchd });
        log($"[disc] {plan.Media.Name}: video budget {plan.BudgetKbps / 1000.0:F1} Mbit/s, cap {plan.CapKbps / 1000.0:F1} Mbit/s");
        if (!plan.Fits)
        {
            throw new DiscDoesNotFitException(plan.Bytes, plan.Media);
        }

        options = options with { VideoCapKbps = plan.CapKbps };
        DiscBuilder.EnsureSpace(sources, options with { Format = DiscFormat.Avchd }, plan, work, isoPath);
        double renderSeconds = 0;
        double encodeSeconds = 0;
        var films = new List<DiscFilm>();
        for (var i = 0; i < sources.Count; i++)
        {
            var (film, render, encode) = await DiscBuilder.PrepareFilmAsync(sources[i], $"film{i + 1}", work, options, log, ct).ConfigureAwait(false);
            films.Add(film);
            renderSeconds += render;
            encodeSeconds += encode;
        }

        DiscBudget.EnsureFits(DiscFormat.Avchd, films.Select(f => new FileInfo(f.VideoStream).Length + f.Audio.Take(1).Sum(a => new FileInfo(a.Path).Length)).ToList(), plan.Media);
        var watch = Stopwatch.StartNew();
        var problems = new List<string>();
        var warnings = new List<string>
        {
            Loc.T("disc.avchd.noMenus"),
            Loc.T("disc.avchd.musicTrackOnly"),
        };
        warnings.AddRange(DiscBuilder.FilmWarnings(sources));
        if (plan.Warning is not null)
        {
            warnings.Add(plan.Warning);
        }

        var folder = Path.Combine(work, "avchd");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        var meta = Path.Combine(work, "avchd.meta");
        File.WriteAllText(meta, Meta(films, films[0].Format.FpsValue, ChapterTimes(films)), new UTF8Encoding(false));
        LatePictures? late = null;
        void MuxLog(string line)
        {
            log("  [tsmuxer] " + line.Trim());
            late = LatePictures.Worse(late, LatePictures.Parse(line));
        }

        var mux = await ProcessRunner.RunAsync(TsMuxerPath(tools), new[] { meta, folder }, MuxLog, null, cancellationToken: ct).ConfigureAwait(false);
        if (mux.ExitCode != 0 || !Directory.Exists(Path.Combine(folder, "BDMV")))
        {
            throw new InvalidOperationException($"tsMuxeR failed with code {mux.ExitCode}:\n{mux.StdOut}\n{mux.StdErr}");
        }

        if (late is not null)
        {
            warnings.Add(late.Warning());
        }

        Directory.CreateDirectory(Path.GetDirectoryName(isoPath)!);
        var volume = ObdaProject.SafeName(title).ToUpperInvariant();
        volume = volume.Length > 32 ? volume[..32] : volume;

        // Written beside the target and renamed at the end, as for the DVD: never a truncated x.iso, never the earlier one deleted first.
        var partIso = OutputFiles.PartPath(isoPath);
        try
        {
            if (OperatingSystem.IsWindows() && FindIsoTool() is null)
            {
                // Windows has no genisoimage: IMAPI2FS writes the UDF 2.50 image.
                Muninn.Disc.Burning.WindowsIsoImage.Create(folder, volume, partIso, ct);
            }
            else
            {
                var iso = FindIsoTool() ?? throw new FileNotFoundException(Loc.T("disc.avchd.isoToolMissing"));
                var isXorriso = iso.EndsWith("xorriso", StringComparison.Ordinal) || iso.EndsWith("xorriso.exe", StringComparison.Ordinal);
                var isHdiutil = iso.EndsWith("hdiutil", StringComparison.Ordinal);
                var limited = !isXorriso && !isHdiutil && await SupportsAllowLimitedSizeAsync(iso, ct).ConfigureAwait(false);
                if (isXorriso)
                {
                    warnings.Add(Loc.T("disc.avchd.xorrisoNoUdf"));
                }

                var args = IsoArgs(iso, limited, volume, partIso, folder);
                await ProcessRunner.RunCheckedAsync(iso, args, cancellationToken: ct).ConfigureAwait(false);
                Burning.MacIso.Finish(partIso);
            }

            var folderBytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            if (new FileInfo(partIso).Length < folderBytes)
            {
                throw new InvalidOperationException(Loc.T("disc.image.tooSmall"));
            }

            OutputFiles.Publish(partIso, isoPath);
        }
        catch (Exception ex) when (ex is not OutputKeptException)
        {
            OutputFiles.TryDelete(partIso);
            OutputFiles.TryDelete(partIso + ".iso");
            throw;
        }

        var authoringSeconds = watch.Elapsed.TotalSeconds;
        log($"[disc] {isoPath} ({new FileInfo(isoPath).Length / 1_000_000.0:F0} MB) in {authoringSeconds:F1} s");

        watch.Restart();
        if (options.Verify)
        {
            problems.AddRange(await VerifyAsync(Path.Combine(folder, "BDMV", "STREAM"), films.Sum(f => f.Duration), log, ct).ConfigureAwait(false));
        }

        var verifySeconds = watch.Elapsed.TotalSeconds;
        var estimate = new FileInfo(isoPath).Length;
        var media = DiscSizing.Choose(DiscFormat.Avchd, estimate) ?? DiscSizing.MediaFor(DiscFormat.Avchd)[^1];
        DiscBuilder.CleanUp(options.CleanWork ? new[] { work } : new[] { folder }, log);

        return new DiscResult(isoPath, new FileInfo(isoPath).Length, films, null, null, new List<ClickResult>(), problems, new DiscTimings(renderSeconds, encodeSeconds, 0, authoringSeconds, verifySeconds, total.Elapsed.TotalSeconds), DiscFormat.Avchd, media, warnings, Late: late) { StreamChecked = options.Verify };
    }

    /// <summary>ISO arguments for an AVCHD folder. UDF and ISO level 3 let one .m2ts go past 4 GiB; genisoimage also needs <c>-allow-limited-size</c> for that (cdrtools mkisofs does not know the flag and xorriso has no UDF).</summary>
    public static List<string> IsoArgs(string isoTool, bool allowLimitedSize, string volume, string isoPath, string folder)
    {
        if (isoTool.EndsWith("hdiutil", StringComparison.Ordinal))
        {
            return Burning.MacIso.Args(folder, isoPath, volume, "2.50");
        }

        if (isoTool.EndsWith("xorriso", StringComparison.Ordinal) || isoTool.EndsWith("xorriso.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new List<string> { "-as", "mkisofs", "-iso-level", "3", "-V", volume, "-o", isoPath, folder };
        }

        var args = new List<string> { "-udf", "-iso-level", "3" };
        if (allowLimitedSize)
        {
            args.Add("-allow-limited-size");
        }

        args.AddRange(new[] { "-V", volume, "-o", isoPath, folder });
        return args;
    }

    private static async Task<bool> SupportsAllowLimitedSizeAsync(string isoTool, CancellationToken ct)
    {
        try
        {
            var help = await ProcessRunner.RunAsync(isoTool, new[] { "-help" }, cancellationToken: ct).ConfigureAwait(false);
            return (help.StdOut + help.StdErr).Contains("allow-limited-size", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }

    private static string? FindIsoTool()
    {
        // found like ffmpeg: MUNINN_<NAME>, the bundled folder, the tools folder, then PATH (.exe on Windows)
        return new[] { "genisoimage", "mkisofs", "xorriso", "hdiutil" }.Select(Muninn.Core.Platforms.ToolLocator.Find).FirstOrDefault(f => f is not null);
    }

    /// <summary>ffprobe of the muxed stream: H.264 1080, AC-3, the length of the films, and an overall rate AVCHD allows (24 Mbit/s).</summary>
    public static async Task<List<string>> VerifyAsync(string streamDir, double expectedSeconds, Action<string> log, CancellationToken ct)
    {
        var problems = new List<string>();
        var clip = Directory.GetFiles(streamDir, "*.m2ts").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
        if (clip is null)
        {
            return new List<string> { "tsMuxeR wrote no stream" };
        }

        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", clip }, cancellationToken: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(probe.StdOut);
        var streams = doc.RootElement.GetProperty("streams").EnumerateArray().ToList();
        var video = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "video");
        var audio = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "audio");
        if (video.ValueKind == JsonValueKind.Undefined || video.GetProperty("codec_name").GetString() != "h264" || video.GetProperty("width").GetInt32() != 1920)
        {
            problems.Add("the AVCHD stream is not 1920x1080 H.264");
        }

        if (audio.ValueKind == JsonValueKind.Undefined || audio.GetProperty("codec_name").GetString() != "ac3")
        {
            problems.Add("the AVCHD stream has no AC-3 sound");
        }

        var format = doc.RootElement.GetProperty("format");
        var seconds = double.Parse(format.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
        var rate = double.Parse(format.GetProperty("bit_rate").GetString()!, CultureInfo.InvariantCulture) / 1000;
        log($"[verify] AVCHD stream: {seconds:F1} s, {rate:F0} kbit/s on average");
        if (Math.Abs(seconds - expectedSeconds) > 1.5 + (expectedSeconds * 0.01))
        {
            problems.Add($"the AVCHD stream lasts {seconds:F1} s, expected {expectedSeconds:F1} s");
        }

        if (rate > TsRateKbps)
        {
            problems.Add($"the AVCHD stream averages {rate:F0} kbit/s, over the {TsRateKbps / 1000} Mbit/s AVCHD allows");
        }

        return problems;
    }
}
