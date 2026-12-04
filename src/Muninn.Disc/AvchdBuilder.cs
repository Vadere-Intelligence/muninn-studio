using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Muninn.Core.Processing;

namespace Muninn.Disc;

/// <summary>
/// Films -> an AVCHD disc image: the 1080 Blu-ray streams (H.264 capped at 17 Mbit/s so a DVD or an SD card reads them, AC-3) muxed by tsMuxeR in its AVCHD mode
/// (<c>BDMV</c> and <c>CERTIFICATE</c> folders) into one playlist, with a chapter at the start of every film and at every chapter of it.
/// AVCHD has no menus (the player shows its own title list), so there are no menu pages. Not tested in a real AVCHD player (only checked with ffprobe).
/// </summary>
public static class AvchdBuilder
{
    public const int MaxRateKbps = 17000;

    private static string TsMuxerPath(OpenBdAuthTools tools)
    {
        return Path.Combine(tools.TsMuxerDir, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix);
    }

    /// <summary>The tsMuxeR meta of the whole disc: every film's video and its "with music" sound appended in order, and the chapter marks.</summary>
    public static string Meta(IReadOnlyList<DiscFilm> films, double fps, IReadOnlyList<double> chapterTimes)
    {
        var sb = new StringBuilder();
        sb.Append("MUXOPT --no-pcr-on-video-pid --new-audio-pes --avchd --vbr");
        if (chapterTimes.Count > 1)
        {
            sb.Append(" --custom-chapters=").Append(string.Join(';', chapterTimes.Select(ObdaProject.Timecode)));
        }

        sb.AppendLine();
        var video = string.Join('+', films.Select(f => $"\"{f.VideoStream}\""));
        sb.AppendLine(CultureInfo.InvariantCulture, $"V_MPEG4/ISO/AVC, {video}, fps={fps.ToString("0.###", CultureInfo.InvariantCulture)}, insertSEI, contSPS");
        var audio = string.Join('+', films.Select(f => $"\"{f.Audio[0].Path}\""));
        sb.AppendLine($"A_AC3, {audio}, lang=spa");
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
        var tools = options.Tools ?? OpenBdAuthTools.Locate();
        var total = Stopwatch.StartNew();
        var isoPath = Path.GetFullPath(options.OutputIso);
        var work = Path.GetFullPath(options.WorkDirectory ?? Path.Combine(Path.GetDirectoryName(isoPath)!, "disc-work"));
        Directory.CreateDirectory(work);
        var title = options.Title ?? sources[0].Project.Name;
        var plan = DiscBuilder.PlanFor(sources, options with { Format = DiscFormat.Avchd });
        log($"[disc] {plan.Media.Name}: video budget {plan.BudgetKbps / 1000.0:F1} Mbit/s, cap {plan.CapKbps / 1000.0:F1} Mbit/s");
        if (!plan.Fits)
        {
            throw new DiscDoesNotFitException(plan.Bytes, plan.Media);
        }

        options = options with { VideoCapKbps = plan.CapKbps };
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
            "AVCHD no tiene menús: el reproductor enseña su propia lista de películas y los capítulos se saltan con el mando.",
            "Solo lleva la pista «Con música». No se ha probado en un reproductor AVCHD real.",
        };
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
        var mux = await ProcessRunner.RunAsync(TsMuxerPath(tools), new[] { meta, folder }, l => log("  [tsmuxer] " + l.Trim()), null, cancellationToken: ct).ConfigureAwait(false);
        if (mux.ExitCode != 0 || !Directory.Exists(Path.Combine(folder, "BDMV")))
        {
            throw new InvalidOperationException($"tsMuxeR failed with code {mux.ExitCode}:\n{mux.StdOut}\n{mux.StdErr}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(isoPath)!);
        if (File.Exists(isoPath))
        {
            File.Delete(isoPath);
        }

        var volume = ObdaProject.SafeName(title).ToUpperInvariant();
        volume = volume.Length > 32 ? volume[..32] : volume;
        if (OperatingSystem.IsWindows() && FindIsoTool() is null)
        {
            // Windows has no genisoimage: IMAPI2FS writes the UDF 2.50 image.
            Muninn.Disc.Burning.WindowsIsoImage.Create(folder, volume, isoPath, ct);
        }
        else
        {
            var iso = FindIsoTool() ?? throw new FileNotFoundException("Hace falta genisoimage o xorriso para crear la imagen (en Arch: sudo pacman -S cdrtools).");
            var isXorriso = iso.EndsWith("xorriso", StringComparison.Ordinal) || iso.EndsWith("xorriso.exe", StringComparison.Ordinal);
            var isHdiutil = iso.EndsWith("hdiutil", StringComparison.Ordinal);
            var limited = !isXorriso && !isHdiutil && await SupportsAllowLimitedSizeAsync(iso, ct).ConfigureAwait(false);
            if (isXorriso)
            {
                warnings.Add("La imagen se ha creado con xorriso, que no sabe escribir UDF. Para un AVCHD más fiel instala cdrtools o cdrkit.");
            }

            var args = IsoArgs(iso, limited, volume, isoPath, folder);
            await ProcessRunner.RunCheckedAsync(iso, args, cancellationToken: ct).ConfigureAwait(false);
            Burning.MacIso.Finish(isoPath);
        }

        var folderBytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        if (new FileInfo(isoPath).Length < folderBytes)
        {
            File.Delete(isoPath);
            throw new InvalidOperationException("La imagen del disco ha salido más pequeña que sus archivos: la herramienta ha dejado fuera alguno (por ejemplo, un vídeo de más de 4 GB). No se ha guardado.");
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
        if (options.CleanWork)
        {
            Directory.Delete(work, true);
        }
        else
        {
            Directory.Delete(folder, true);
        }

        return new DiscResult(isoPath, new FileInfo(isoPath).Length, films, null, null, new List<ClickResult>(), problems, new DiscTimings(renderSeconds, encodeSeconds, 0, authoringSeconds, verifySeconds, total.Elapsed.TotalSeconds), DiscFormat.Avchd, media, warnings);
    }

    /// <summary>ISO arguments for an AVCHD folder. UDF and ISO level 3 let one .m2ts go past 4 GiB; genisoimage also needs <c>-allow-limited-size</c> for that (cdrtools mkisofs does not know the flag and xorriso has no UDF).</summary>
    public static List<string> IsoArgs(string isoTool, bool allowLimitedSize, string volume, string isoPath, string folder)
    {
        if (isoTool.EndsWith("hdiutil", StringComparison.Ordinal))
        {
            return Burning.MacIso.Args(folder, isoPath, volume, "2.50");
        }

        if (isoTool.EndsWith("xorriso", StringComparison.Ordinal))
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
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return new[] { "genisoimage", "mkisofs", "xorriso", "hdiutil" }.SelectMany(n => dirs.Select(d => Path.Combine(d, n + Muninn.Core.Platforms.Platform.ExeSuffix))).FirstOrDefault(File.Exists);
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

        if (rate > 24000)
        {
            problems.Add($"the AVCHD stream averages {rate:F0} kbit/s, over the 24 Mbit/s AVCHD allows");
        }

        return problems;
    }
}
