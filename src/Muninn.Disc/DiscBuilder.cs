using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

namespace Muninn.Disc;

public sealed record DiscOptions
{
    public required string OutputIso { get; init; }

    /// <summary>
    /// Selectable (soft) subtitles of the films are painted on the picture of the disc (a disc made by Muninn cannot carry a subtitle track):
    /// see <see cref="DiscBuilder.WithBurntSubtitles"/>. Off: those films go on the disc without subtitles, with a warning.
    /// </summary>
    public bool BurnSubtitles { get; init; }

    /// <summary>Also write the BDMV folder here.</summary>
    public string? BdmvDirectory { get; init; }
    public string? Title { get; init; }
    public string CacheDir { get; init; } = "cache";

    /// <summary>Work folder of the build (menus, authoring, ISO before it is moved to its place).</summary>
    public string? WorkDirectory { get; init; }

    /// <summary>
    /// Encoded streams of every film, reused while the film, its media and the encode settings do not change (a menu edit, another template or a
    /// retry after a failed authoring does not render and encode again). Null: <c>streams</c> inside <see cref="WorkDirectory"/>.
    /// </summary>
    public string? StreamsDirectory { get; init; }
    public string? Hardware { get; init; }
    public int Crf { get; init; } = 16;
    public string X264Preset { get; init; } = "medium";

    /// <summary>Re-encode even when a matching encode exists in the work folder.</summary>
    public bool Rebuild { get; init; }
    public bool CleanWork { get; init; }
    public bool Verify { get; init; } = true;

    /// <summary>Blu-ray (default) or Ultra HD Blu-ray.</summary>
    public DiscFormat Format { get; init; } = DiscFormat.Bd;

    /// <summary>Target medium key (<c>bd25</c>, <c>bd50</c>, <c>bd66</c>, <c>bd100</c>); null = the smallest that holds the streams.</summary>
    public string? DiscSize { get; init; }

    /// <summary>UHD only: x265 preset, constant rate factor and video peak in kbit/s.</summary>
    public string X265Preset { get; init; } = "medium";
    public int UhdCrf { get; init; } = UhdEncoding.DefaultCrf;
    public int UhdMaxRateKbps { get; init; } = UhdEncoding.DefaultMaxRateKbps;

    /// <summary>Video rate cap in kbit/s that makes the films fit the disc (see <see cref="DiscBudget"/>); null = the encoder's normal limits. Set by the builders from the chosen medium.</summary>
    public int? VideoCapKbps { get; init; }
    public OpenBdAuthTools? Tools { get; init; }
    public string? Font { get; init; }

    /// <summary>DVD only: pal | ntsc | auto (default: PAL for 25/50 fps projects, NTSC otherwise).</summary>
    public string? DvdSystem { get; init; }

    /// <summary>Menu template and what the user changed on it (texts, background, music); null = the default template.</summary>
    public MenuCustomization? Menu { get; init; }
}

/// <summary>The muxer held a stream to the rate a player has to read it at, and some pictures no longer arrive in time.</summary>
/// <param name="Pictures">How many of them, in the stream where they are the latest.</param>
/// <param name="Total">The pictures of that stream.</param>
/// <param name="Seconds">How late the latest one is.</param>
/// <param name="LimitMbps">The rate the stream was held to.</param>
public sealed record LatePictures(int Pictures, int Total, double Seconds, double LimitMbps)
{
    private static readonly Regex Notice = new(@"with --maxbitrate=(\d+), (\d+) of (\d+) video pictures arrive after they are due, up to ([\d.]+) (ms|s) late", RegexOptions.Compiled);

    /// <summary>The figures of tsMuxeR's warning, or null when the line is another one.</summary>
    public static LatePictures? Parse(string line)
    {
        var m = Notice.Match(line);
        return m.Success
            ? new LatePictures((int)Number(m.Groups[2].Value), (int)Number(m.Groups[3].Value), Number(m.Groups[4].Value) / (m.Groups[5].Value == "ms" ? 1000 : 1), Number(m.Groups[1].Value) / 1000)
            : null;
    }

    /// <summary>The one of the two whose pictures are later.</summary>
    public static LatePictures? Worse(LatePictures? one, LatePictures? other)
    {
        return one is null || other?.Seconds > one.Seconds ? other : one;
    }

    /// <summary>What the person is told.</summary>
    public string Warning()
    {
        return Loc.T("disc.readRate.late", ("limit", LimitMbps), ("seconds", Math.Max(0.1, Math.Round(Seconds, 1))));
    }

    private static double Number(string text)
    {
        return double.Parse(text, CultureInfo.InvariantCulture);
    }
}

public sealed record DiscTimings(double RenderSeconds, double EncodeSeconds, double MenuSeconds, double AuthoringSeconds, double VerifySeconds, double TotalSeconds);

public sealed record DiscResult(
    string IsoPath,
    long IsoBytes,
    IReadOnlyList<DiscFilm> Films,
    MenuSet? Menus,
    SimulationReport? Simulation,
    IReadOnlyList<ClickResult> Clicks,
    IReadOnlyList<string> Problems,
    DiscTimings Timings,
    DiscFormat Format = DiscFormat.Bd,
    DiscMedia? Media = null,
    IReadOnlyList<string>? Warnings = null,
    bool MenusWalked = false,
    LatePictures? Late = null)
{
    public bool Ok => Problems.Count == 0;

    /// <summary>An AVCHD disc: it has no menus to walk, and its stream was checked before the image was made.</summary>
    public bool StreamChecked { get; init; }

    /// <summary>
    /// How far the finished image was checked: <c>yes</c> (its menus were walked and nothing was found), <c>partial</c> (the same, but a player may not
    /// read it in time, <see cref="Late"/>; or <see cref="StreamChecked"/>), <c>not-checked</c> (the check could not run: <see cref="Warnings"/> say why) or <c>no</c> (it found faults: <see cref="Problems"/>).
    /// </summary>
    public string Verified => !Ok ? "no" : !(MenusWalked || StreamChecked) ? "not-checked" : Late is not null || !MenusWalked ? "partial" : "yes";
}

/// <summary>
/// Films -> one Blu-ray or Ultra HD Blu-ray: render, compliant encode (H.264 or HEVC + AC-3 tracks), menu artwork, OpenBDAuth project, headless export, simulator.
/// </summary>
public sealed class DiscBuilder
{
    private const string EncodeVersion = "bd3";
    private const string UhdEncodeVersion = "uhd1";

    public sealed record FilmSource(Project Project, Film Film);

    /// <summary>
    /// The films with their projects passed once each through <paramref name="refresh"/> (the face search of the scenes that hide faces, so a disc
    /// never shows a face the MP4 of the same project hides), each film taken from its refreshed project. The app and <c>muninn disc</c> both use it.
    /// </summary>
    public static async Task<List<FilmSource>> RefreshProjectsAsync(IReadOnlyList<FilmSource> sources, Func<Project, CancellationToken, Task<Project>> refresh, CancellationToken ct)
    {
        var refreshed = new Dictionary<Project, Project>(ReferenceEqualityComparer.Instance);
        var result = new List<FilmSource>();
        foreach (var (project, film) in sources)
        {
            if (!refreshed.TryGetValue(project, out var done))
            {
                done = await refresh(project, ct).ConfigureAwait(false);
                refreshed[project] = done;
            }

            var index = project.Films.IndexOf(film);
            result.Add(new FilmSource(done, index >= 0 && index < done.Films.Count ? done.Films[index] : film));
        }

        return result;
    }

    /// <summary>The size plan of the films on the chosen medium (or the smallest that keeps the normal quality).</summary>
    public static DiscPlan PlanFor(IReadOnlyList<FilmSource> sources, DiscOptions options)
    {
        var films = sources.Select(s => new BudgetFilm(Muninn.Core.Pipeline.PreviewBuilder.SourcePlan(s.Film, s.Project.Output).Duration, 1 + (AudioMixer.HasOriginalSound(s.Film) ? 1 : 0))).ToList();
        return DiscBudget.Plan(options.Format, films, options.DiscSize);
    }

    public static async Task<DiscResult> BuildAsync(IReadOnlyList<FilmSource> sources, DiscOptions options, Action<string> log, CancellationToken ct = default)
    {
        if (sources.Count == 0)
        {
            throw new ArgumentException("A disc needs at least one film.", nameof(sources));
        }

        if (options.BurnSubtitles)
        {
            sources = WithBurntSubtitles(sources);
        }

        if (options.Format == DiscFormat.Dvd)
        {
            return await DvdBuilder.BuildAsync(sources, options, log, ct).ConfigureAwait(false);
        }

        if (options.Format == DiscFormat.Avchd)
        {
            return await AvchdBuilder.BuildAsync(sources, options, log, ct).ConfigureAwait(false);
        }

        var uhd = options.Format == DiscFormat.Uhd;
        if (uhd)
        {
            // A UHD disc is rendered at 3840x2160 (the renderer works at any size; photos are normalised at up to 3840 px).
            sources = sources.Select(s => s with { Project = s.Project with { Output = s.Project.Output with { Width = UhdEncoding.Width, Height = UhdEncoding.Height } } }).ToList();
        }

        if (options.BdmvDirectory is { } bdmvTarget)
        {
            CheckBdmvTarget(bdmvTarget);
        }

        var total = Stopwatch.StartNew();
        var tools = (options.Tools ?? OpenBdAuthTools.Locate()).WithDemuxPatch(options.CacheDir, log);
        var version = tools.Version();
        if (version != ObdaProject.SupportedVersion)
        {
            log($"warning: OpenBDAuth {version} found, the project writer targets {ObdaProject.SupportedVersion}; check the result carefully");
        }

        var isoPath = Path.GetFullPath(options.OutputIso);
        var work = Path.GetFullPath(options.WorkDirectory ?? Path.Combine(Path.GetDirectoryName(isoPath)!, "disc-work"));
        Directory.CreateDirectory(work);
        var title = options.Title ?? sources[0].Project.Name;

        // Fit to disc: the video rate is capped by what the chosen medium holds, and a disc that cannot hold the films at a fair quality is refused before encoding.
        var plan = PlanFor(sources, options);
        log($"[disc] {plan.Media.Name}: video budget {plan.BudgetKbps / 1000.0:F1} Mbit/s, cap {plan.CapKbps / 1000.0:F1} Mbit/s");
        if (!plan.Fits)
        {
            throw new DiscDoesNotFitException(plan.Bytes, plan.Media);
        }

        options = options with { VideoCapKbps = plan.CapKbps };
        EnsureSpace(sources, options, plan, work, isoPath);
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
        var theme = MenuThemes.FindOrDefault(options.Menu?.Template);
        var custom = await ResolveCustomizationAsync(options.Menu ?? new MenuCustomization(), theme, options.CacheDir, ct).ConfigureAwait(false);
        var menus = MenuLayout.Build(spec, playTargets, ObdaProject.PlayAllTarget(spec), theme, custom);
        var menuDir = Path.Combine(work, "menus");
        Directory.CreateDirectory(menuDir);
        MenuSet painted;
        MenuPageDef? motionMain = null;
        using (var painter = new MenuPainter(options.Font, tools.OpenBdAuthDir))
        {
            MenuPageDef Paint(MenuPageDef page)
            {
                return page with { BackgroundPng = painter.Paint(page, Path.Combine(menuDir, page.Id + ".png")) };
            }

            painted = new MenuSet(Paint(menus.Main), menus.ChapterPages.Select(Paint).ToList(), menus.Audio is null ? null : Paint(menus.Audio));
            if (custom.Animated)
            {
                if (uhd)
                {
                    log("warning: the moving menu background is only available on Blu-ray 1080; this Ultra HD disc keeps a still menu");
                }
                else
                {
                    painter.PaintOverlay(menus.Main, Path.Combine(menuDir, "menu_main_overlay.png"));
                    motionMain = menus.Main;
                }
            }
        }

        if (motionMain is not null)
        {
            var motion = await MenuMotionBuilder.BuildAsync(motionMain, Path.Combine(menuDir, "menu_main_overlay.png"), films[0], custom, options.CacheDir, menuDir, log, ct).ConfigureAwait(false);
            painted = painted with { Main = painted.Main with { Motion = motion } };
        }

        var menuSeconds = watch.Elapsed.TotalSeconds;
        log($"[menus] {painted.All().Count()} pages rendered in {menuSeconds:F1} s");

        // ---- authoring ----
        watch.Restart();
        var estimate = DiscSizing.EstimateDiscBytes(films.Select(f => new FileInfo(f.VideoStream).Length + f.Audio.Sum(a => new FileInfo(a.Path).Length)).ToList(), options.Format);
        var problems = new List<string>();
        var warnings = new List<string>();
        var explicitMedia = options.DiscSize is not null;
        var media = plan.Media;
        DiscBudget.EnsureFits(options.Format, films.Select(f => new FileInfo(f.VideoStream).Length + f.Audio.Sum(a => new FileInfo(a.Path).Length)).ToList(), media);
        if (plan.Warning is not null)
        {
            warnings.Add(plan.Warning);
        }

        warnings.AddRange(DiscSizing.Warnings(options.Format, estimate, media, explicitMedia));
        warnings.AddRange(FilmWarnings(sources));
        // OpenBDAuth only knows BD-25 and BD-50 (it uses the figure for its own fill check); the bigger UHD media are plain BD-50 to it.
        var diskSize = media.Key is "bd25" or "bd50" ? media.Key : "bd50";
        log($"[disc] streams about {estimate / 1_000_000.0:F0} MB on the disc -> {media.Name}");
        foreach (var warning in warnings)
        {
            log("  [warning] " + warning);
        }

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
        var uhdReport = uhd ? Path.Combine(obdaDir, "uhd-report.json") : null;
        var uhdRate = uhd ? UhdTsRateKbps(media) : 0;
        LatePictures? late = null;
        void ExportLog(string line)
        {
            log("  [obda] " + line.Trim());
            late = LatePictures.Worse(late, LatePictures.Parse(line));
        }

        await tools.ExportAsync(projectJson, isoDir, "iso", tempDir, ExportLog, ct, uhd ? new UhdExport(uhdRate, uhdReport!) : null).ConfigureAwait(false);
        var produced = Directory.GetFiles(isoDir, "*.iso").FirstOrDefault() ?? throw new InvalidOperationException("OpenBDAuth reported success but wrote no ISO.");
        Directory.CreateDirectory(Path.GetDirectoryName(isoPath)!);
        OutputFiles.PublishFrom(produced, isoPath);
        if (options.BdmvDirectory is { } bdmv)
        {
            var folderDir = Path.Combine(obdaDir, "folder");
            await tools.ExportAsync(projectJson, folderDir, "folder", tempDir, m => log("  [obda] " + m.Trim()), ct, uhd ? new UhdExport(uhdRate, uhdReport!) : null).ConfigureAwait(false);
            var root = Directory.GetDirectories(folderDir, "BDMV", SearchOption.AllDirectories).First();
            PublishBdmvFolder(Path.GetDirectoryName(root)!, bdmv);
        }

        var authoringSeconds = watch.Elapsed.TotalSeconds;
        log($"[disc] {isoPath} ({new FileInfo(isoPath).Length / 1_000_000.0:F0} MB) in {authoringSeconds:F1} s");

        if (uhdReport is not null)
        {
            problems.AddRange(UhdVerification.Read(uhdReport, log));
        }

        if (late is not null)
        {
            warnings.Add(late.Warning());
        }

        // ---- verification ----
        watch.Restart();
        SimulationReport? simulation = null;
        var clicks = new List<ClickResult>();
        if (options.Verify)
        {
            simulation = await tools.SimulateAsync(isoPath, tempDir, log, ct).ConfigureAwait(false);
            if (simulation is null)
            {
                // the disc is made; only looking at it again was not possible
                warnings.Add(Loc.T("disc.verify.cannotOpen"));
            }
        }

        if (simulation is not null)
        {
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

        if (simulation is not null)
        {
            var chains = await tools.ChainsAsync(isoPath, tempDir, ct).ConfigureAwait(false);
            foreach (var chain in chains)
            {
                log($"  [chain] {chain}");
            }

            problems.AddRange(ChainProblems(chains, films.Count));
        }

        var verifySeconds = watch.Elapsed.TotalSeconds;

        // The disc is finished: a work file that cannot be removed now (held by a scanner on Windows) is a warning in the log, not a failure.
        CleanUp(options.CleanWork ? new[] { work } : new[] { tempDir, obdaDir }, log);

        return new DiscResult(isoPath, new FileInfo(isoPath).Length, films, painted, simulation, clicks, problems, new DiscTimings(renderSeconds, encodeSeconds, menuSeconds, authoringSeconds, verifySeconds, total.Elapsed.TotalSeconds), options.Format, media, warnings, simulation is not null, late);
    }

    /// <summary>
    /// What is wrong with the chains of <see cref="OpenBdAuthTools.ChainsAsync"/> of a disc with this many films: every film has its button and comes back
    /// to the menu, and with several films one more ("Reproducir todo", which some templates put after the films) plays the clips of all the others, in their order.
    /// </summary>
    internal static List<string> ChainProblems(IReadOnlyList<string> chains, int films)
    {
        var problems = new List<string>();
        var expectedButtons = films + (films > 1 ? 1 : 0);
        if (chains.Count != expectedButtons)
        {
            problems.Add($"expected {expectedButtons} film-starting buttons in the main menu, found {chains.Count}");
        }

        problems.AddRange(chains.Where(c => !c.EndsWith("> menu", StringComparison.Ordinal)).Select(c => $"a film does not return to the menu: {c}"));
        static IEnumerable<string> Clips(string chain) => Regex.Matches(chain, @"\b\d{5}\b").Select(m => m.Value);
        if (films > 1 && !chains.Any(c => Clips(c).SequenceEqual(chains.Where(other => other != c).SelectMany(Clips))))
        {
            problems.Add("no chain plays all films in a row (\"Reproducir todo\")");
        }

        return problems;
    }

    /// <summary>True when a film has selectable subtitles that only reach the disc burnt into the picture (<see cref="DiscOptions.BurnSubtitles"/>).</summary>
    public static bool HasSoftSubtitles(Film film)
    {
        return film.Subtitles is { Enabled: true, Burn: false } subs && subs.Cues.Count > 0;
    }

    /// <summary>
    /// The films with their selectable subtitles burnt into the picture, as «En la imagen» does: the renderer paints the cues through the text layer,
    /// and the changed film gives another stream key, so an encode made without them is never reused. Films without soft subtitles are unchanged.
    /// The film changes inside its project too (the render takes the film from the project by its id), once per project.
    /// </summary>
    public static List<FilmSource> WithBurntSubtitles(IReadOnlyList<FilmSource> sources)
    {
        static Film Burnt(Film film) => HasSoftSubtitles(film) ? film with { Subtitles = film.Subtitles! with { Burn = true } } : film;
        var projects = new Dictionary<Project, Project>(ReferenceEqualityComparer.Instance);
        var result = new List<FilmSource>();
        foreach (var (project, film) in sources)
        {
            if (!projects.TryGetValue(project, out var changed))
            {
                changed = project.Films.Any(HasSoftSubtitles) ? project with { Films = project.Films.Select(Burnt).ToList() } : project;
                projects[project] = changed;
            }

            var index = project.Films.IndexOf(film);
            result.Add(new FilmSource(changed, index >= 0 && index < changed.Films.Count ? changed.Films[index] : Burnt(film)));
        }

        return result;
    }

    /// <summary>
    /// What the films ask for and the disc will not have, as sentences for the person: scenes this machine cannot stabilise, and selectable
    /// subtitles (the disc streams carry only the picture and the sound; burnt-in subtitles are part of the picture and do reach the disc, and the
    /// sentence says how: <see cref="DiscOptions.BurnSubtitles"/>).
    /// </summary>
    public static List<string> FilmWarnings(IReadOnlyList<FilmSource> sources)
    {
        var warnings = new List<string>();
        foreach (var (_, film) in sources)
        {
            warnings.AddRange(RenderPipeline.Warnings(film));
            if (HasSoftSubtitles(film))
            {
                warnings.Add(Loc.T("disc.subtitles.notOnDisc", ("film", film.Name)));
            }
        }

        return warnings.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The folder that holds the encoded streams of the films (see <see cref="DiscOptions.StreamsDirectory"/>).</summary>
    internal static string StreamsRoot(DiscOptions options, string work)
    {
        return Path.GetFullPath(options.StreamsDirectory ?? Path.Combine(work, "streams"));
    }

    /// <summary>The stream folder of a film (<c>film1-&lt;key&gt;</c>), and whether it holds a finished encode.</summary>
    internal static (string Dir, bool Done) StreamDir(DiscOptions options, string work, string id, string key)
    {
        var dir = Path.Combine(StreamsRoot(options, work), $"{id}-{key}");
        return (dir, File.Exists(Path.Combine(dir, "meta.json")) || File.Exists(Path.Combine(dir, "meta.txt")));
    }

    /// <summary>
    /// Refuses a build that would not fit on its disks, before anything is rendered. In the work disk: the render of the largest film not yet
    /// encoded, the streams still to encode and the image (twice with the Blu-ray folder); in the target disk, when it is another one, the image
    /// (and the folder). Every figure is bounded by the size plan of the disc.
    /// </summary>
    internal static void EnsureSpace(IReadOnlyList<FilmSource> sources, DiscOptions options, DiscPlan plan, string work, string isoPath)
    {
        var missing = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            var key = StreamKey(sources[i].Project, sources[i].Film, options);
            if (!StreamDir(options, work, $"film{i + 1}", key).Done || options.Rebuild)
            {
                missing++;
            }
        }

        var share = sources.Count == 0 ? 0 : plan.Bytes / sources.Count;
        var toEncode = missing == sources.Count ? plan.Bytes : share * missing;
        var render = missing == 0 ? 0 : share * 2;
        var images = plan.Bytes * (options.BdmvDirectory is null ? 1 : 2);
        var needs = new List<(string, long)> { (StreamsRoot(options, work), toEncode + render), (work, images) };
        var workVolume = DiskSpace.Probe(work)?.Volume;
        if (DiskSpace.Probe(isoPath)?.Volume is { } target && target != workVolume)
        {
            needs.Add((isoPath, plan.Bytes));
        }

        if (options.BdmvDirectory is { } bdmv && DiskSpace.Probe(bdmv)?.Volume is { } folderVolume && folderVolume != workVolume)
        {
            needs.Add((bdmv, plan.Bytes));
        }

        DiskSpace.Ensure(needs);
    }

    /// <summary>
    /// Stream folders that no build used for <paramref name="maxAge"/> are removed (the ones in <paramref name="keep"/> never). Folders are marked as used by
    /// their modification time, which <see cref="Touch"/> sets.
    /// </summary>
    public static void PruneStreams(string root, IReadOnlyCollection<string> keep, TimeSpan maxAge)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var limit = DateTime.UtcNow - maxAge;
        var kept = new HashSet<string>(keep.Select(Path.GetFullPath), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (!kept.Contains(Path.GetFullPath(dir)) && Directory.GetLastWriteTimeUtc(dir) < limit)
            {
                OutputFiles.TryDeleteDirectory(dir);
            }
        }
    }

    /// <summary>Marks a stream folder as just used.</summary>
    internal static void Touch(string dir)
    {
        try
        {
            Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only the pruning order depends on it
        }
    }

    /// <summary>The record of a finished encode, or null when there is none or it is unreadable (cut short): then the film is encoded again.</summary>
    private static FilmMeta? ReadMeta(string metaPath)
    {
        try
        {
            return File.Exists(metaPath) ? JsonSerializer.Deserialize<FilmMeta>(File.ReadAllText(metaPath)) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Best-effort removal of work folders: what is left is logged and swept later, never turned into a failed build.</summary>
    internal static void CleanUp(IEnumerable<string> folders, Action<string> log)
    {
        foreach (var folder in folders)
        {
            if (!OutputFiles.TryDeleteDirectory(folder))
            {
                log($"[disc] warning: could not remove {folder}; it will be removed later");
            }
        }
    }

    /// <summary>Photos the user picked (HEIC, rotated JPEGs...) become upright JPEGs Skia can read; a missing file is dropped with no fuss.</summary>
    public static async Task<MenuCustomization> ResolveCustomizationAsync(MenuCustomization custom, MenuTheme theme, string cacheDir, CancellationToken ct)
    {
        async Task<string?> Image(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return await Muninn.Core.Media.Thumbnails.GetAsync(path, 1920, cacheDir, 0, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or FileNotFoundException)
            {
                return null;
            }
        }

        Dictionary<string, string>? chapters = null;
        if (custom.ChapterImages is { Count: > 0 })
        {
            chapters = new Dictionary<string, string>();
            foreach (var (id, path) in custom.ChapterImages)
            {
                if (await Image(path).ConfigureAwait(false) is { } resolved)
                {
                    chapters[id] = resolved;
                }
            }
        }

        return custom with { Template = theme.Id, BackgroundImage = await Image(custom.BackgroundImage).ConfigureAwait(false), ChapterImages = chapters };
    }

    /// <summary>Refuses a folder that holds the user's own files: only a new or empty folder, or one that already holds a Blu-ray structure (BDMV), can receive the disc folder.</summary>
    public static void CheckBdmvTarget(string folder)
    {
        var target = Path.GetFullPath(folder);
        if (File.Exists(target))
        {
            throw new InvalidOperationException(Loc.T("disc.target.isFile", ("target", target)));
        }

        if (target == Path.GetPathRoot(target))
        {
            throw new InvalidOperationException(Loc.T("disc.target.isRoot"));
        }

        if (Directory.Exists(target)
            && !Directory.Exists(Path.Combine(target, "BDMV"))
            && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new InvalidOperationException(Loc.T("disc.target.notEmpty", ("target", target)));
        }
    }

    /// <summary>Copies BDMV and CERTIFICATE from the authored folder into the target. Only a previous BDMV and CERTIFICATE inside the target are replaced; nothing else in it is ever deleted.</summary>
    public static void PublishBdmvFolder(string authoredRoot, string folder)
    {
        CheckBdmvTarget(folder);
        var target = Path.GetFullPath(folder);
        Directory.CreateDirectory(target);
        foreach (var name in new[] { "BDMV", "CERTIFICATE" })
        {
            var source = Path.Combine(authoredRoot, name);
            var old = Path.Combine(target, name);
            if (Directory.Exists(old))
            {
                Directory.Delete(old, true);
            }

            if (Directory.Exists(source))
            {
                CopyDirectory(source, old);
            }
        }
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

    /// <summary>Read rate the muxer holds a UHD disc to (kbit/s of the transport stream): 81.7 Mbit/s for a 50 GB disc, 109 Mbit/s for 66/100 GB (see bluray/UHD.md).</summary>
    public static int UhdTsRateKbps(DiscMedia media)
    {
        return media.UsableBytes > 46_000_000_000 ? 109000 : 81700;
    }

    /// <summary>
    /// Hash of everything an encode depends on: the film, the output settings, the encoder and its settings (quality, preset, hardware, DVD
    /// system, rate cap) and every file the film reads, LUTs included (size and time).
    /// </summary>
    public static string StreamKey(Project project, Film film, DiscOptions? options = null)
    {
        var sb = new StringBuilder();
        var encoder = options switch
        {
            { Format: DiscFormat.Uhd } => $"{UhdEncodeVersion}:{options.X265Preset}:{options.UhdCrf}:{options.UhdMaxRateKbps}",
            { Format: DiscFormat.Dvd } => $"dvd2:{DvdSystem.Parse(options.DvdSystem, project.Output.Fps).Name}",
            { Format: DiscFormat.Avchd } => $"avchd1:{AvchdBuilder.MaxRateKbps}:{options.X264Preset}",
            null => EncodeVersion,
            _ => $"{EncodeVersion}:{options.X264Preset}",
        };
        sb.Append(encoder).Append('|').Append(ProjectJson.Serialize(WithoutMarkNames(film))).Append('|').Append(ProjectJson.Serialize(project.Output));
        if (options is not null)
        {
            // The render feeds every encode: its quality and encoder change the picture the disc gets.
            sb.Append("|crf").Append(options.Crf).Append("|hw").Append(options.Hardware ?? "none");
        }

        if (options?.VideoCapKbps is { } cap)
        {
            sb.Append("|cap").Append(cap);
        }

        var luts = new[] { film.Look?.Lut }
            .Concat(film.Tracks.Visual.Select(c => c.Look?.Lut))
            .Concat(film.Tracks.Visual.Select(c => c.Pair?.Look?.Lut))
            .Where(l => !string.IsNullOrEmpty(l) && Path.IsPathRooted(l))
            .Select(l => l!);
        var files = MediaGuard.Files(film).Concat(luts)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(f => f, StringComparer.Ordinal);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            sb.Append('|').Append(file).Append(':').Append(info.Exists ? info.Length : -1).Append(':').Append(info.Exists ? info.LastWriteTimeUtc.Ticks : 0);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }

    /// <summary>The name of a chapter inside a video is only written on the menu: changing it must not encode the film again (its place does count, for the menu's picture).</summary>
    private static Film WithoutMarkNames(Film film)
    {
        return film.Tracks.Visual.Any(c => c.ChapterMarks is { Count: > 0 })
            ? film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.ChapterMarks is { Count: > 0 } marks ? c with { ChapterMarks = marks.Select(m => m with { Title = string.Empty }).ToList() } : c).ToList() } }
            : film;
    }

    /// <summary>The chapter marks of a title: the film's chapters that start before its end, with a first one at 0.</summary>
    public static List<DiscChapter> DiscChapters(Film film, double? duration = null)
    {
        var chapters = (duration is { } d ? RenderPipeline.ChaptersWithin(film, d) : FilmChapters.Of(film)).Select(c => new DiscChapter(c.Title, c.Time, c.FromMark)).ToList();
        if (chapters.Count == 0 || chapters[0].Time > 0.001)
        {
            chapters.Insert(0, new DiscChapter(chapters.Count == 0 ? film.Name : Loc.T("disc.chapter.start"), 0));
        }

        return chapters;
    }

    internal static async Task<(DiscFilm Film, double RenderSeconds, double EncodeSeconds)> PrepareFilmAsync(FilmSource source, string id, string work, DiscOptions options, Action<string> log, CancellationToken ct)
    {
        var (project, film) = source;
        var uhd = options.Format == DiscFormat.Uhd;
        var format = uhd ? UhdEncoding.ChooseFormat(project.Output.Fps) : BluRayEncoding.ChooseFormat(project.Output.Fps);
        var key = StreamKey(project, film, options);
        var videoExt = uhd ? ".hevc" : ".264";
        var (dir, _) = StreamDir(options, work, id, key);
        var metaPath = Path.Combine(dir, "meta.json");
        var chapters = DiscChapters(film, PreviewBuilder.SourcePlan(film, project.Output).Duration);

        double renderSeconds = 0;
        double encodeSeconds = 0;
        FilmMeta meta;
        if (!options.Rebuild && ReadMeta(metaPath) is { } cached)
        {
            log($"[{id}] reusing the encode of '{film.Name}' ({Path.GetFileName(dir)})");
            meta = cached;
            Touch(dir);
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
            log($"[{id}] rendering '{film.Name}' ({project.Output.Width}x{project.Output.Height} @ {project.Output.Fps}) -> {format.Label}{(uhd ? " (HEVC Main 10)" : string.Empty)}");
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
                    Loudness = LoudnessSpec.Disc,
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
                await AudioMixer.MixTwoPassAsync(film, plan, audioOriginal, LoudnessSpec.Disc, ct, AudioMix.OriginalOnly, m => log("  " + m)).ConfigureAwait(false);
            }

            // The cap that makes the films fit the disc (null: the encoder's own limits).
            var bdMax = Math.Min(options.Format == DiscFormat.Avchd ? AvchdBuilder.MaxRateKbps : 25000, options.VideoCapKbps ?? int.MaxValue);
            var uhdMax = Math.Min(options.UhdMaxRateKbps, options.VideoCapKbps ?? int.MaxValue);
            // Linked: when one encode fails, the others (an x265 encode can run for hours) stop instead of running to the end first.
            var encodes = new List<Func<CancellationToken, Task>>
            {
                token => uhd
                    ? UhdEncoding.EncodeVideoAsync(render.WorkVideoPath!, Path.Combine(dir, id + videoExt), format, options.X265Preset, options.UhdCrf, uhdMax, token)
                    : BluRayEncoding.EncodeVideoAsync(render.WorkVideoPath!, Path.Combine(dir, id + videoExt), format, options.X264Preset, token, bdMax, options.Format == DiscFormat.Avchd ? AvchdBuilder.MaxRateKbps : 30000, Math.Min(DiscBudget.NormalKbps(options.Format), bdMax)),
                token => BluRayEncoding.EncodeAudioAsync(render.WorkAudioPath!, Path.Combine(dir, id + "_a1.ac3"), token),
            };
            if (hasOriginal)
            {
                encodes.Add(token => BluRayEncoding.EncodeAudioAsync(audioOriginal, Path.Combine(dir, id + "_a2.ac3"), token));
            }

            await LinkedTasks.RunAllAsync(encodes, ct).ConfigureAwait(false);

            // Stills for the menus come from the finished film (the render's own MP4).
            await Still(Path.Combine(dir, "film.mp4"), StillTime(plan, plan.Duration * 0.35), 1920, 1080, Path.Combine(dir, "background.jpg"), ct).ConfigureAwait(false);
            for (var c = 0; c < chapters.Count; c++)
            {
                await Still(Path.Combine(dir, "film.mp4"), StillTime(plan, chapters[c]), 480, 270, Path.Combine(dir, $"chapter{c + 1}.jpg"), ct).ConfigureAwait(false);
            }

            encodeSeconds = watch.Elapsed.TotalSeconds;
            meta = new FilmMeta(plan.Duration, format.FrameRate, format.FakeInterlaced, format.Gop, format.Label, hasOriginal);
            // written last and atomically: it says the encode is complete
            var metaPart = CacheFile.TempPath(metaPath);
            File.WriteAllText(metaPart, JsonSerializer.Serialize(meta));
            File.Move(metaPart, metaPath, overwrite: true);
            CleanUp(new[] { renderDir }, log);
            OutputFiles.TryDelete(Path.Combine(dir, "film.mp4"));
            log($"[{id}] encoded in {encodeSeconds:F1} s (render {renderSeconds:F1} s)");
        }

        var audio = new List<DiscAudioTrack> { new($"{id}_a1", Path.Combine(dir, id + "_a1.ac3"), DiscAudioTrack.DefaultLanguage, meta.HasOriginal ? Loc.T("disc.audio.withMusic") : Loc.T("disc.audio.music")) };
        if (meta.HasOriginal)
        {
            audio.Add(new DiscAudioTrack($"{id}_a2", Path.Combine(dir, id + "_a2.ac3"), DiscAudioTrack.DefaultLanguage, Loc.T("disc.audio.original")));
        }

        var discFilm = new DiscFilm
        {
            Id = id,
            Title = film.Name,
            Duration = meta.Duration,
            Format = new BdVideoFormat(meta.Format, meta.FakeInterlaced, meta.Gop, meta.Label),
            VideoStream = Path.Combine(dir, id + videoExt),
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

    /// <summary>
    /// Time of the picture of a chapter. One inside a scene shows what is on screen just after it begins, moved out of a transition when it starts in one.
    /// </summary>
    public static double StillTime(RenderPlan plan, DiscChapter chapter)
    {
        if (!chapter.InsideScene)
        {
            return StillTime(plan, chapter.Time);
        }

        var fps = plan.Fps.Value;
        var time = chapter.Time + 0.2;
        foreach (var t in plan.Transitions)
        {
            if (time >= t.StartFrame / fps && time < (t.StartFrame + t.Frames) / fps)
            {
                time = ((t.StartFrame + t.Frames) / fps) + 0.05;
            }
        }

        return Math.Clamp(time, 0, Math.Max(0, plan.Duration - 0.1));
    }

    internal static async Task Still(string video, double at, int width, int height, string output, CancellationToken ct)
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
