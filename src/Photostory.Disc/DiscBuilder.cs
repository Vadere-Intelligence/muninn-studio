using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Photostory.Core.Model;
using Photostory.Core.Pipeline;
using Photostory.Core.Processing;
using Photostory.Core.Timeline;

namespace Photostory.Disc;

public sealed record DiscOptions
{
    public required string OutputIso { get; init; }

    /// <summary>Also write the BDMV folder here.</summary>
    public string? BdmvDirectory { get; init; }
    public string? Title { get; init; }
    public string CacheDir { get; init; } = "cache";

    /// <summary>Encoded streams of every film are kept here and reused while the project and its media do not change.</summary>
    public string? WorkDirectory { get; init; }
    public string? Hardware { get; init; }
    public int Crf { get; init; } = 16;
    public string X264Preset { get; init; } = "medium";

    /// <summary>Re-encode even when a matching encode exists in the work folder.</summary>
    public bool Rebuild { get; init; }
    public bool CleanWork { get; init; }
    public bool Verify { get; init; } = true;
    public OpenBdAuthTools? Tools { get; init; }
    public string? Font { get; init; }
}

public sealed record DiscTimings(double RenderSeconds, double EncodeSeconds, double MenuSeconds, double AuthoringSeconds, double VerifySeconds, double TotalSeconds);

public sealed record DiscResult(
    string IsoPath,
    long IsoBytes,
    IReadOnlyList<DiscFilm> Films,
    MenuSet Menus,
    SimulationReport? Simulation,
    IReadOnlyList<ClickResult> Clicks,
    IReadOnlyList<string> Problems,
    DiscTimings Timings)
{
    public bool Ok => Problems.Count == 0;
}

/// <summary>
/// Films -> one Blu-ray: render, Blu-ray compliant encode (H.264 + AC-3 tracks), menu artwork, OpenBDAuth project, headless export, simulator.
/// </summary>
public sealed class DiscBuilder
{
    private const string EncodeVersion = "bd3";
    private const long Bd25Bytes = 23_000_000_000;
    private const long Bd50Bytes = 46_000_000_000;

    public sealed record FilmSource(Project Project, Film Film);

    public static async Task<DiscResult> BuildAsync(IReadOnlyList<FilmSource> sources, DiscOptions options, Action<string> log, CancellationToken ct = default)
    {
        if (sources.Count == 0)
        {
            throw new ArgumentException("A disc needs at least one film.", nameof(sources));
        }

        var total = Stopwatch.StartNew();
        var tools = options.Tools ?? OpenBdAuthTools.Locate();
        var version = tools.Version();
        if (version != ObdaProject.SupportedVersion)
        {
            log($"warning: OpenBDAuth {version} found, the project writer targets {ObdaProject.SupportedVersion}; check the result carefully");
        }

        if (tools.ApplyDemuxPatch())
        {
            log("patched OpenBDAuth (removed '--demux' from its tsMuxeR meta, see bluray/EVALUATION.md)");
        }

        var isoPath = Path.GetFullPath(options.OutputIso);
        var work = Path.GetFullPath(options.WorkDirectory ?? Path.Combine(Path.GetDirectoryName(isoPath)!, "disc-work"));
        Directory.CreateDirectory(work);
        var title = options.Title ?? sources[0].Project.Name;

        double renderSeconds = 0;
        double encodeSeconds = 0;
        var films = new List<DiscFilm>();
        for (var i = 0; i < sources.Count; i++)
        {
            var (film, render, encode) = await PrepareFilmAsync(sources[i], $"film{i + 1}", work, options, log, ct).ConfigureAwait(false);
            films.Add(film);
            renderSeconds += render;
            encodeSeconds += encode;
        }

        // ---- menus ----
        var watch = Stopwatch.StartNew();
        var spec = new DiscSpec(title, films);
        var playTargets = films.ToDictionary(f => f.Id, f => f.Id);
        var menus = MenuLayout.Build(spec, playTargets, ObdaProject.PlayAllTarget(spec));
        var menuDir = Path.Combine(work, "menus");
        Directory.CreateDirectory(menuDir);
        MenuSet painted;
        using (var painter = new MenuPainter(options.Font, tools.OpenBdAuthDir))
        {
            MenuPageDef Paint(MenuPageDef page)
            {
                return page with { BackgroundPng = painter.Paint(page, Path.Combine(menuDir, page.Id + ".png")) };
            }

            painted = new MenuSet(Paint(menus.Main), menus.ChapterPages.Select(Paint).ToList(), menus.Audio is null ? null : Paint(menus.Audio));
        }

        var menuSeconds = watch.Elapsed.TotalSeconds;
        log($"[menus] {painted.All().Count()} pages rendered in {menuSeconds:F1} s");

        // ---- authoring ----
        watch.Restart();
        var chainCopies = films.Take(films.Count - 1).Sum(f => new FileInfo(f.VideoStream).Length + f.Audio.Sum(a => new FileInfo(a.Path).Length));
        var estimate = films.Sum(f => new FileInfo(f.VideoStream).Length + f.Audio.Sum(a => new FileInfo(a.Path).Length)) + chainCopies;
        var problems = new List<string>();
        if (estimate > Bd50Bytes)
        {
            throw new InvalidOperationException($"The films need about {estimate / 1_000_000_000.0:F1} GB, more than a BD-50. Remove a film or lower the bitrate.");
        }

        var diskSize = estimate > Bd25Bytes ? "bd50" : "bd25";
        log($"[disc] streams about {estimate / 1_000_000.0:F0} MB (play-all copies included) -> {diskSize.ToUpperInvariant()}");

        var obdaDir = Path.Combine(work, "obda");
        if (Directory.Exists(obdaDir))
        {
            Directory.Delete(obdaDir, true);
        }

        Directory.CreateDirectory(obdaDir);
        var tempDir = Path.Combine(obdaDir, "tmp");
        var projectJson = Path.Combine(obdaDir, "disc.obdproj.json");
        File.WriteAllText(projectJson, ObdaProject.Serialize(ObdaProject.Build(spec, painted, diskSize, Path.Combine(obdaDir, "iso"), "iso")), new UTF8Encoding(false));
        var isoDir = Path.Combine(obdaDir, "iso");
        await tools.ExportAsync(projectJson, isoDir, "iso", tempDir, m => log("  [obda] " + m.Trim()), ct).ConfigureAwait(false);
        var produced = Directory.GetFiles(isoDir, "*.iso").FirstOrDefault() ?? throw new InvalidOperationException("OpenBDAuth reported success but wrote no ISO.");
        Directory.CreateDirectory(Path.GetDirectoryName(isoPath)!);
        File.Move(produced, isoPath, true);
        if (options.BdmvDirectory is { } bdmv)
        {
            var folderDir = Path.Combine(obdaDir, "folder");
            await tools.ExportAsync(projectJson, folderDir, "folder", tempDir, m => log("  [obda] " + m.Trim()), ct).ConfigureAwait(false);
            var root = Directory.GetDirectories(folderDir, "BDMV", SearchOption.AllDirectories).First();
            var target = Path.GetFullPath(bdmv);
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }

            CopyDirectory(Path.GetDirectoryName(root)!, target);
        }

        var authoringSeconds = watch.Elapsed.TotalSeconds;
        log($"[disc] {isoPath} ({new FileInfo(isoPath).Length / 1_000_000.0:F0} MB) in {authoringSeconds:F1} s");

        // ---- verification ----
        watch.Restart();
        SimulationReport? simulation = null;
        var clicks = new List<ClickResult>();
        if (options.Verify)
        {
            simulation = await tools.SimulateAsync(isoPath, tempDir, ct).ConfigureAwait(false);
            log($"[verify] simulator: {simulation.States} states, {simulation.Errors.Count} errors, {simulation.Warnings.Count} warnings, {simulation.Hints.Count} hints; titles reached {simulation.TitlesReached.Count}/{simulation.Titles}");
            problems.AddRange(simulation.Errors.Select(e => "simulator error: " + e));
            foreach (var w in simulation.Warnings)
            {
                log("  [simulator warning] " + w);
            }

            clicks = await tools.ClickThroughAsync(isoPath, tempDir, ct).ConfigureAwait(false);
            foreach (var click in clicks)
            {
                log($"  [click] {click.Path} -> {click.Outcome}");
            }

            problems.AddRange(clicks.Where(c => c.IsDead).Select(c => $"button without effect: {c.Path} -> {c.Outcome}"));
        }

        if (options.Verify)
        {
            var chains = await tools.ChainsAsync(isoPath, tempDir, ct).ConfigureAwait(false);
            foreach (var chain in chains)
            {
                log($"  [chain] {chain}");
            }

            var expectedButtons = films.Count + (films.Count > 1 ? 1 : 0);
            if (chains.Count != expectedButtons)
            {
                problems.Add($"expected {expectedButtons} film-starting buttons in the main menu, found {chains.Count}");
            }

            problems.AddRange(chains.Where(c => !c.EndsWith("menu", StringComparison.Ordinal)).Select(c => $"a film does not return to the menu: {c}"));
            if (films.Count > 1 && !chains.Any(c => c.Count(ch => ch == '>') == films.Count))
            {
                problems.Add("no chain plays all films in a row (\"Reproducir todo\")");
            }
        }

        var verifySeconds = watch.Elapsed.TotalSeconds;

        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, true);
        }

        if (options.CleanWork)
        {
            Directory.Delete(work, true);
        }
        else
        {
            Directory.Delete(obdaDir, true);
        }

        return new DiscResult(isoPath, new FileInfo(isoPath).Length, films, painted, simulation, clicks, problems, new DiscTimings(renderSeconds, encodeSeconds, menuSeconds, authoringSeconds, verifySeconds, total.Elapsed.TotalSeconds));
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        }

        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), true);
        }
    }

    private sealed record FilmMeta(double Duration, string Format, bool FakeInterlaced, int Gop, string Label, bool HasOriginal);

    /// <summary>Hash of everything an encode depends on: the film, the output settings, the encoder version and the media files (size and time).</summary>
    public static string StreamKey(Project project, Film film)
    {
        var sb = new StringBuilder();
        sb.Append(EncodeVersion).Append('|').Append(ProjectJson.Serialize(film)).Append('|').Append(ProjectJson.Serialize(project.Output));
        var files = film.Tracks.Visual.Select(c => c.Source)
            .Concat(film.Tracks.Audio.SelectMany(t => t.Songs.Select(s => s.File)))
            .Concat(film.Tracks.Audio.SelectMany(t => t.Clips.Select(c => c.File)))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(f => f, StringComparer.Ordinal);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            sb.Append('|').Append(file).Append(':').Append(info.Exists ? info.Length : -1).Append(':').Append(info.Exists ? info.LastWriteTimeUtc.Ticks : 0);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }

    public static List<DiscChapter> DiscChapters(Film film)
    {
        var chapters = film.Chapters.OrderBy(c => c.Time).Select(c => new DiscChapter(c.Title, c.Time)).ToList();
        if (chapters.Count == 0 || chapters[0].Time > 0.001)
        {
            chapters.Insert(0, new DiscChapter(chapters.Count == 0 ? film.Name : "Inicio", 0));
        }

        return chapters;
    }

    private static async Task<(DiscFilm Film, double RenderSeconds, double EncodeSeconds)> PrepareFilmAsync(FilmSource source, string id, string work, DiscOptions options, Action<string> log, CancellationToken ct)
    {
        var (project, film) = source;
        var format = BluRayEncoding.ChooseFormat(project.Output.Fps);
        var key = StreamKey(project, film);
        var dir = Path.Combine(work, "streams", $"{id}-{key}");
        var metaPath = Path.Combine(dir, "meta.json");
        var chapters = DiscChapters(film);

        double renderSeconds = 0;
        double encodeSeconds = 0;
        FilmMeta meta;
        if (!options.Rebuild && File.Exists(metaPath))
        {
            log($"[{id}] reusing the encode of '{film.Name}' ({Path.GetFileName(dir)})");
            meta = JsonSerializer.Deserialize<FilmMeta>(File.ReadAllText(metaPath))!;
        }
        else
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }

            Directory.CreateDirectory(dir);
            var renderDir = Path.Combine(dir, "render");
            var watch = Stopwatch.StartNew();
            log($"[{id}] rendering '{film.Name}' ({project.Output.Width}x{project.Output.Height} @ {project.Output.Fps}) -> {format.Label}");
            var results = await RenderPipeline.RenderAsync(
                project,
                new RenderOptions
                {
                    OutputPath = Path.Combine(dir, "film.mp4"),
                    CacheDir = options.CacheDir,
                    WorkDir = renderDir,
                    Hardware = options.Hardware,
                    Crf = options.Crf,
                    FilmId = film.Id,
                    KeepWork = true,
                },
                m => log("  " + m),
                ct).ConfigureAwait(false);
            var render = results[0];
            var plan = render.Plan ?? throw new InvalidOperationException("The renderer returned no plan.");
            renderSeconds = watch.Elapsed.TotalSeconds;

            watch.Restart();
            var hasOriginal = AudioMixer.HasOriginalSound(film);
            var audioOriginal = Path.Combine(renderDir, "original.wav");
            if (hasOriginal)
            {
                await AudioMixer.MixAsync(film, plan, audioOriginal, ct, AudioMix.OriginalOnly).ConfigureAwait(false);
            }

            var videoTask = BluRayEncoding.EncodeVideoAsync(render.WorkVideoPath!, Path.Combine(dir, id + ".264"), format, options.X264Preset, ct);
            var audioTask = BluRayEncoding.EncodeAudioAsync(render.WorkAudioPath!, Path.Combine(dir, id + "_a1.ac3"), ct);
            var originalTask = hasOriginal ? BluRayEncoding.EncodeAudioAsync(audioOriginal, Path.Combine(dir, id + "_a2.ac3"), ct) : Task.CompletedTask;
            await Task.WhenAll(videoTask, audioTask, originalTask).ConfigureAwait(false);

            // Stills for the menus come from the finished film (the render's own MP4).
            await Still(Path.Combine(dir, "film.mp4"), StillTime(plan, plan.Duration * 0.35), 1920, 1080, Path.Combine(dir, "background.jpg"), ct).ConfigureAwait(false);
            for (var c = 0; c < chapters.Count; c++)
            {
                await Still(Path.Combine(dir, "film.mp4"), StillTime(plan, chapters[c].Time), 480, 270, Path.Combine(dir, $"chapter{c + 1}.jpg"), ct).ConfigureAwait(false);
            }

            encodeSeconds = watch.Elapsed.TotalSeconds;
            meta = new FilmMeta(plan.Duration, format.FrameRate, format.FakeInterlaced, format.Gop, format.Label, hasOriginal);
            File.WriteAllText(metaPath, JsonSerializer.Serialize(meta));
            Directory.Delete(renderDir, true);
            File.Delete(Path.Combine(dir, "film.mp4"));
            log($"[{id}] encoded in {encodeSeconds:F1} s (render {renderSeconds:F1} s)");
        }

        var audio = new List<DiscAudioTrack> { new($"{id}_a1", Path.Combine(dir, id + "_a1.ac3"), "spa", meta.HasOriginal ? "Con música" : "Música") };
        if (meta.HasOriginal)
        {
            audio.Add(new DiscAudioTrack($"{id}_a2", Path.Combine(dir, id + "_a2.ac3"), "spa", "Solo sonido original"));
        }

        var discFilm = new DiscFilm
        {
            Id = id,
            Title = film.Name,
            Duration = meta.Duration,
            Format = new BdVideoFormat(meta.Format, meta.FakeInterlaced, meta.Gop, meta.Label),
            VideoStream = Path.Combine(dir, id + ".264"),
            Audio = audio,
            Chapters = chapters,
            BackgroundFrame = Path.Combine(dir, "background.jpg"),
            ChapterThumbnails = chapters.Select((_, c) => Path.Combine(dir, $"chapter{c + 1}.jpg")).ToList(),
        };
        return (discFilm, renderSeconds, encodeSeconds);
    }

    /// <summary>
    /// Time of a clean still near <paramref name="time"/>: the middle of the first clip that starts at or after it (minus the overlap of a transition),
    /// so the picture is never caught half-way through a transition. Falls back to the last clip.
    /// </summary>
    public static double StillTime(RenderPlan plan, double time)
    {
        var fps = plan.Fps.Value;
        var clip = plan.Clips.Where(c => c.Intro is null).FirstOrDefault(c => (c.StartFrame / fps) >= time - 0.75) ?? plan.Clips[^1];
        return (clip.StartFrame + (clip.Frames / 2.0)) / fps;
    }

    private static async Task Still(string video, double at, int width, int height, string output, CancellationToken ct)
    {
        await ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[]
            {
                "-v", "error", "-y", "-ss", at.ToString("F3", CultureInfo.InvariantCulture), "-i", video, "-frames:v", "1",
                "-vf", $"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}", "-q:v", "2", output,
            },
            cancellationToken: ct).ConfigureAwait(false);
    }
}
