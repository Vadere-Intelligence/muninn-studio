using Muninn.Core.Localization;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Server;

public sealed record NewProjectParams
{
    public required string MediaFolder { get; init; }
    public required List<string> Songs { get; init; }
    public string Style { get; init; } = "soft";
    public string? Theme { get; init; }
    public long Seed { get; init; } = 1;
    public Timing? Timing { get; init; }
    public string Intro { get; init; } = "auto";
    public string? Name { get; init; }
    public string Resolution { get; init; } = "1080p";
    public string? Aspect { get; init; }
    public bool UseAi { get; init; } = true;

    /// <summary>What the film does with motion photos: <c>still</c> (default), <c>motion</c> or <c>motion-still</c>.</summary>
    public string? MotionPhotos { get; init; }

    /// <summary>«Juntar fotos verticales»: null = on when the canvas is landscape, false = every portrait photo on its own.</summary>
    public bool? PairPortraits { get; init; }

    /// <summary>«Fotos en 3D automáticas»: off by default.</summary>
    public bool Depth3dAuto { get; init; }
    /// <summary>«Seguir la estructura de la canción»: the cuts follow the sections of each song (default off).</summary>
    public bool FollowSongStructure { get; init; }
}

public sealed record PathParams(string Path);

public sealed record ListParams(string Folder);

/// <param name="History">The undo history (any JSON the app keeps), saved in a <c>.muninn</c> package; null keeps the package's own.</param>
/// <param name="IncludeMedia">A <c>.muninn</c> package with the photos, videos and songs inside (to take to another computer).</param>
/// <param name="Copy">A copy saved somewhere else: the window keeps working on (and holding) its own project file.</param>
/// <param name="Source">The project file a copy is made from: its cover design goes into the copy.</param>
/// <param name="Autosave">An automatic save: the slow results (objects removed from videos) are left in the cache and packed when the film closes.</param>
public sealed record SaveParams(string Path, Project Project, System.Text.Json.JsonElement? History = null, bool IncludeMedia = false, bool Copy = false, string? Source = null, bool Autosave = false);

/// <summary>Parameters of <c>project.mediaSize</c>.</summary>
/// <param name="Project">The film whose photos, videos and songs are counted.</param>
/// <param name="Folder">Where a copy would go, to say how much room it has (optional).</param>
public sealed record MediaSizeParams(Project Project, string? Folder = null);

public sealed record SectionsParams(Project Project);

public sealed record RetimeParams(Project Project, Timing? Timing = null, double? TargetDuration = null, bool UseAi = true, bool IncludePlan = true, bool FitNow = false);

public sealed record PreviewParams(Project Project, int Width = 960, bool DeferAudio = false);

/// <summary>Parameters of <c>preview.detail</c>.</summary>
/// <param name="ClipId">The photo the big photo editor shows.</param>
/// <param name="Width">Width of the frame to draw it at (the screen, or the photo's own pixels for «100 %»).</param>
public sealed record PreviewDetailParams(Project Project, string ClipId, int Width);

public sealed record AudioWaitParams(string Path);

public sealed record PhotosWaitParams(string Token);

public sealed record ThumbnailParams(string Path, int Size = 240, double At = 0);

/// <param name="Codec">"h264" (default) or "hevc".</param>
/// <param name="Fps">Frame rate of the file; null keeps the project's.</param>
/// <param name="Loudness">"file" (-16 LUFS, default) or "online" (-14 LUFS).</param>
/// <param name="Hw">"auto" picks NVENC or VAAPI when they really work and falls back to the CPU; "nvenc" / "vaapi" force one (with the same fallback); null = CPU.</param>
/// <summary>Size of a file export before rendering (same settings as <c>render.start</c>; <c>Fps</c> null = the project's).</summary>
public sealed record RenderEstimateParams(Project Project, string Resolution = "1080p", int Crf = 18, string Codec = "h264", double? Fps = null, string Format = "mp4");

public sealed record RenderParams(Project Project, string Out, string Resolution = "1080p", string? Hw = null, int Crf = 18, string Codec = "h264", double? Fps = null, string Loudness = "file", string Format = "mp4", bool Hdr = false, string? Reframe = null, bool SmoothFps = false, string? Preset = null);

public sealed record ProjectReply(Project Project, RenderPlan Plan);

/// <param name="Warnings">Sentences for the person about what the film could not get on this machine (for example stabilising without vid.stab).</param>
public sealed record RenderReply(string VideoPath, string? ChaptersPath, double Seconds, double Fps, IReadOnlyList<string>? Warnings = null);

/// <summary>The methods of the app server. The contract is documented in docs/APP_API.md.</summary>
public sealed partial class AppMethods
{
    public const string Version = "1.0.0";

    private readonly string _cacheDir;
    private readonly string _aiCache;
    private readonly object _renderLock = new();
    private CancellationTokenSource? _render;

    /// <summary>Set while the render slot is held by a picture that only dresses a panel: it gives the slot up to anything else, and this ends when it has.</summary>
    private TaskCompletionSource? _pictureDone;

    /// <param name="libraryPath">The library database file (<c>--library</c>); null falls back to <c>MUNINN_LIBRARY</c> and then to <c>~/.local/share/muninn/library.db</c>.</param>
    public AppMethods(string cacheDir, string? libraryPath = null)
    {
        _cacheDir = cacheDir;
        _libraryOption = libraryPath;
        Muninn.Core.Media.RawDeveloper.CacheDirectory = Path.Combine(cacheDir, "raw");
        Muninn.Core.Media.SoundStems.CacheRoot = cacheDir;
        if (Environment.GetEnvironmentVariable("MUNINN_HEIF_CACHE") is null)
        {
            // the one decode of every HEIC/AVIF lives with the rest of the app cache (cleaned with it)
            Muninn.Core.Media.HeifDecoder.CacheDirectory = Path.Combine(cacheDir, "heif");
        }

        _aiCache = Path.Combine(cacheDir, "analysis");
        Directory.CreateDirectory(cacheDir);
        SweepStaleWork(cacheDir);
        Task.Run(() => Muninn.Core.Media.SoundStems.SweepStaleParts(cacheDir, TimeSpan.FromHours(1)));
    }

    /// <summary>
    /// Before an export or an analysis: frees the interactive models (erase, select, upscale, slow motion...) that are not in use right now, so the
    /// graphics memory is there for the big job. They load again on their next use.
    /// </summary>
    internal static void FreeIdleModels()
    {
        Muninn.Analysis.Runtime.IdleModels.ReleaseIdle(TimeSpan.Zero);
    }

    /// <summary>How old a render or disc work folder must be before start-up removes it (another window may be using a younger one).</summary>
    internal static readonly TimeSpan StaleWorkAge = TimeSpan.FromHours(12);

    /// <summary>
    /// Removes what an earlier run could not delete (a crash, or a file held by a scanner on Windows): work folders, temporary films and
    /// <c>.part</c> files in which nothing changed for <see cref="StaleWorkAge"/>, then bounds the derived media of the cache
    /// (<see cref="Muninn.Core.Processing.CacheJanitor"/>). Best effort, in the background.
    /// </summary>
    internal static Task SweepStaleWork(string cacheDir)
    {
        return Task.Run(() =>
        {
            try
            {
                Muninn.Core.Processing.CacheJanitor.SweepStale(cacheDir, StaleWorkAge);
                Muninn.Core.Processing.CacheJanitor.PruneDerived(cacheDir, null, Muninn.Core.Processing.CacheJanitor.Recent);
                Muninn.Disc.DiscBuilder.PruneStreams(Path.Combine(cacheDir, DiscStreamsFolder), Array.Empty<string>(), DiscStreamsAge);

                // Video removal: the work folders (frames, raw copies of tens of GB) and half-written files of a backend that was killed. A younger folder may belong to another window.
                Muninn.Analysis.Erase.Video.VideoEraser.SweepOrphans(cacheDir, null, TimeSpan.FromHours(1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the next start tries again
            }
        });
    }

    public void Register(RpcDispatcher rpc)
    {
        rpc.Register("server.info", _ => Task.FromResult<object?>(new { version = Version, cacheDir = _cacheDir, methods = rpc.Methods.OrderBy(m => m).ToArray(), capabilities = Muninn.Core.Processing.FfmpegCapabilities.Report() }));
        rpc.Register("app.setLocale", ctx =>
        {
            // The app tells the engine which language the person reads; every message built from now on uses it.
            Muninn.Core.Localization.Loc.Current = ctx.Params.ValueKind == System.Text.Json.JsonValueKind.Object && ctx.Params.TryGetProperty("locale", out var locale) && locale.ValueKind == System.Text.Json.JsonValueKind.String ? locale.GetString() ?? "es" : "es";
            return Task.FromResult<object?>(new { locale = Muninn.Core.Localization.Loc.Current });
        });
        rpc.Register("project.new", NewProject);
        rpc.Register("project.open", OpenProject);
        rpc.Register("project.save", SaveProject);
        rpc.Register("project.mediaSize", MediaSize);
        rpc.Register("project.sections", SectionLengths);
        rpc.Register("project.retime", Retime);
        rpc.Register("preview.prepare", PreparePreview);
        rpc.Register("preview.detail", PrepareDetail);
        RegisterPhotoTiles(rpc);
        rpc.Register("preview.audio", WaitPreviewAudio);
        rpc.Register("preview.photos", WaitPreviewPhotos);
        rpc.Register("media.list", ListMedia);
        rpc.Register("media.thumbnail", Thumbnail);
        rpc.Register("render.start", StartRender);
        rpc.Register("render.cancel", CancelRender);
        rpc.Register("render.estimate", RenderEstimate);
        rpc.Register("export.formats", ExportFormats);
        RegisterEditing(rpc);
        RegisterBlank(rpc);
        RegisterLooks(rpc);
        RegisterErase(rpc);
        RegisterDepth3d(rpc);
        RegisterRetouch(rpc);
        RegisterMasks(rpc);
        RegisterPerspective(rpc);
        RegisterVideoErase(rpc);
        RegisterSoundSeparation(rpc);
        RegisterStyle(rpc);
        RegisterLot6f(rpc);
        RegisterGpx(rpc);
        RegisterThemes(rpc);
        RegisterDisc(rpc);
        RegisterOutput(rpc);
        RegisterShare(rpc);
        RegisterCovers(rpc);
        RegisterBurn(rpc);
        RegisterAudio(rpc);
        RegisterMusicMatch(rpc);
        RegisterTracking(rpc);
        RegisterFaceBlur(rpc);
        RegisterLibrary(rpc);
        RegisterDevices(rpc);
        RegisterFiles(rpc);
        RegisterPhotobook(rpc);
        RegisterModels(rpc);
        rpc.Register("system.check", _ => Task.FromResult<object?>(RunSystemCheck()));
    }

    private static object RunSystemCheck()
    {
        var items = SystemCheck.Run(new RealSystemProbe());
        return new { ok = SystemCheck.AllRequiredOk(items), modelsDir = ModelLocator.ModelsDirectory(), items = items.Concat(OptionalAudioChecks()).Concat(OptionalPhotoChecks()).Concat(OptionalEraseChecks()).Concat(OptionalMaskChecks()).Concat(OptionalSuggestChecks()).Concat(OptionalMotionChecks()).Concat(OptionalVideoEraseChecks()).Concat(OptionalEnhanceChecks()).Concat(OptionalSoundSeparationChecks()).ToList() };
    }

    /// <summary><c>render.estimate</c>: <c>{ bytes, low, high, seconds }</c> for the chosen settings. A heuristic (see <see cref="ExportSizeEstimator"/>), not a render.</summary>
    private static Task<object?> RenderEstimate(RpcContext ctx)
    {
        var p = ctx.Get<RenderEstimateParams>();
        OutputSettings target;
        OutputFormat format;
        try
        {
            target = p.Project.Output.WithResolution(p.Resolution);
            format = OutputFormats.Find(p.Format);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var fps = p.Fps is { } wanted and >= 10 and <= 120 ? wanted : target.Fps.Value;
        var seconds = Seconds(p.Project, target);
        var size = ExportSizeEstimator.Estimate(seconds, target.Width, target.Height, fps, format.Id, p.Codec, p.Crf);
        return Task.FromResult<object?>(new { bytes = size.Bytes, low = size.Low, high = size.High, seconds });
    }

    /// <summary>How long the export of a project is: that of its film, or of all its sections one after the other.</summary>
    private static double Seconds(Project project, OutputSettings output)
    {
        return project.Films.Count <= 1
            ? PreviewBuilder.SourcePlan(FirstFilm(project), output).Duration
            : ProjectSections.WithScenes(project).Sum(p => PreviewBuilder.SourcePlan(p.Films[0], output).Duration);
    }

    /// <summary><c>project.sections</c>: how long each section of the project is, in its order (0 for one that has no scenes yet).</summary>
    private Task<object?> SectionLengths(RpcContext ctx)
    {
        var project = ctx.Get<SectionsParams>().Project;
        var sections = project.Films
            .Select(f => new { id = f.Id, seconds = f.Tracks.Visual.Count == 0 ? 0 : PreviewBuilder.SourcePlan(f, project.Output).Duration })
            .ToList();
        return Task.FromResult<object?>(new { sections });
    }

    private static Film FirstFilm(Project project)
    {
        return project.Films.FirstOrDefault() ?? throw RpcException.Say(-32602, "server.project.noFilm");
    }

    /// <summary>Reply of an edit: the project, with the render plan unless the client says it does not need it (the editor takes its plan from preview.prepare, so for it the plan is wasted bytes).</summary>
    private static object Reply(Project project, bool includePlan)
    {
        return includePlan ? Reply(project) : new { project };
    }

    private static ProjectReply Reply(Project project)
    {
        return new ProjectReply(project, PreviewBuilder.SourcePlan(FirstFilm(project), project.Output));
    }

    private async Task<object?> NewProject(RpcContext ctx)
    {
        var p = ctx.Get<NewProjectParams>();
        if (!Directory.Exists(p.MediaFolder))
        {
            throw ErrorCatalog.Error(ErrorCatalog.MissingFolder, p.MediaFolder, rpcCode: -32602);
        }

        if (!MediaProbe.FindMedia(p.MediaFolder).Any())
        {
            throw ErrorCatalog.Error(ErrorCatalog.NoMedia, p.MediaFolder);
        }

        // No songs is allowed (a film with the videos' own sound, at the style's fixed pace); songs that cannot be read are skipped and listed.
        var request = new AutoRequest
        {
            MediaFolder = p.MediaFolder,
            Songs = p.Songs,
            Style = p.Style,
            Theme = p.Theme,
            Seed = p.Seed,
            Timing = p.Timing,
            Intro = p.Intro,
            Name = p.Name,
            Resolution = p.Resolution,
            Aspect = p.Aspect,
            UseAi = p.UseAi,
            MotionPhotos = MotionModes.Normalize(p.MotionPhotos),
            PairPortraits = p.PairPortraits,
            Depth3dAuto = p.Depth3dAuto,
            FollowSongStructure = p.FollowSongStructure,
            AiCache = _aiCache,
            CacheDir = _cacheDir,
        };
        FreeIdleModels();
        var result = await AutoMontage.BuildWithReportAsync(
            request,
            progress => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = progress.Stage, done = progress.Done, total = progress.Total, current = progress.Current }),
            line => ctx.Notify("log", new { requestId = ctx.Id, line }),
            ctx.Cancellation).ConfigureAwait(false);
        var project = Retimer.Adopt(result.Project);
        foreach (var s in result.Skipped)
        {
            ServerLog.Write($"project.new skipped [{s.Reason}] {s.File}", s.Detail);
        }

        return new { project, plan = PreviewBuilder.SourcePlan(FirstFilm(project), project.Output), skipped = SkippedReply(result.Skipped) };
    }

    /// <summary>The files a new film had to leave out, with the reason id and a sentence for people («No se pudieron usar N archivos»).</summary>
    internal static List<object> SkippedReply(IEnumerable<SkippedMedia> skipped)
    {
        return skipped.Select(s => (object)new { file = s.File, name = Path.GetFileName(s.File), reason = s.Reason, message = SkippedMessage(s.Reason) }).ToList();
    }

    internal static string SkippedMessage(string reason)
    {
        return reason switch
        {
            UnusableMediaException.Empty => Loc.T("server.skipped.empty"),
            UnusableMediaException.AudioOnly => Loc.T("server.skipped.audioOnly"),
            UnusableMediaException.TooShort => Loc.T("server.skipped.tooShort"),
            SkippedMedia.Missing => Loc.T("server.skipped.missing"),
            SkippedMedia.UnreadableSong => Loc.T("server.skipped.songUnreadable"),
            SkippedMedia.MissingSong => Loc.T("server.skipped.songMissing"),
            _ => Loc.T("server.skipped.unreadable"),
        };
    }

    private async Task<object?> OpenProject(RpcContext ctx)
    {
        var p = ctx.Get<PathParams>();
        if (!File.Exists(p.Path))
        {
            throw ErrorCatalog.Error(ErrorCatalog.ProjectMissing, p.Path, rpcCode: -32602);
        }

        var isPackage = ProjectPackage.OpensAsPackage(p.Path);
        LoadedProject loaded;
        LoadedPackage? package = null;
        try
        {
            // a project cut short by a power failure or a full disk opens from its newest backup
            if (isPackage)
            {
                package = ProjectPackage.Open(p.Path, _cacheDir, FilmsFolder());
                loaded = new LoadedProject(package.Project, package.RecoveredFrom);
            }
            else
            {
                loaded = ProjectStore.LoadWithRecovery(p.Path);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
        {
            throw ErrorCatalog.Error(ErrorCatalog.ProjectCode(ex), p.Path, ex.Message);
        }

        // A film left halfway through a change of songs has one without a length: it gets it, and as the film was not timed to it yet, the next edit puts it together.
        var project = Retimer.Adopt(loaded.Project);
        try
        {
            project = await FillSongLengths(project, ctx.Cancellation, skipMissing: true).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ServerLog.Write($"project.open could not read a song of {p.Path}", ex.Message);
        }

        if (loaded.RecoveredFrom is not null)
        {
            ServerLog.Write($"project.open recovered {p.Path} from {loaded.RecoveredFrom}");
        }

        var missing = MediaGuard.Missing(project);

        // The reply is built first and the lock taken last: a project that cannot be opened neither stays locked nor frees the one the window still shows.
        var reply = new
        {
            project,
            plan = PreviewBuilder.SourcePlan(FirstFilm(project), project.Output),
            missing,
            lastPlaces = LastPlaces(p.Path, missing),
            mediaTotal = MediaGuard.Count(project),
            recoveredFrom = loaded.RecoveredFrom,
            notice = PackageNotice(loaded.RecoveredFrom, package),
            history = package?.HistoryJson is { } h ? ParseHistory(h) : null,
            relocated = package?.Relocated.Count ?? 0,
            mediaFolder = package?.MediaFolder,
            // what the person must know about this file for as long as the film is open: shown in a dialog and in «Fichero del proyecto» (R3-5)
            package = package is null ? null : new { keptInside = package.KeptInside, includedMedia = package.IncludedMedia, mediaFolders = package.MediaFolders },
        };
        AcquireProjectLock(p.Path);
        return reply;
    }

    /// <summary>
    /// Muninn's folder of films (the app's default place for a new film): where the photos of a copy are unpacked when the folder next to it cannot be
    /// written or has no room.
    /// </summary>
    internal static string FilmsFolder()
    {
        return Environment.GetEnvironmentVariable("MUNINN_PROJECTS") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Muninn");
    }

    /// <summary>What to tell the person after opening: a backup was used, files that moved were found, or the photos of a copy were unpacked.</summary>
    private static string? PackageNotice(string? recoveredFrom, LoadedPackage? package)
    {
        var lines = new List<string>();
        if (recoveredFrom is not null)
        {
            lines.Add(Loc.T("server.project.recovered"));
        }

        if (package is { MediaFolders: [var first, var second, ..] })
        {
            lines.Add(Loc.T("server.package.unpackedTwo", ("folder", first), ("other", second)));
        }
        else if (package?.MediaFolder is { } folder)
        {
            lines.Add(Loc.T("server.package.unpacked", ("folder", folder)));
        }

        if (package is { KeptInside: > 0 })
        {
            lines.Add(Loc.T("server.package.keptInside", ("count", package.KeptInside)));
        }

        if (package is { IncludedMedia: true })
        {
            // ⚠️ A confirmar por Pedro: saving the photos and videos with every automatic save would write GB each time
            lines.Add(Loc.T("server.package.mediaNotKept"));
        }

        if (package is { Relocated.Count: > 0 })
        {
            lines.Add(Loc.T("server.package.relocated", ("count", package.Relocated.Count)));
        }

        return lines.Count == 0 ? null : string.Join(" ", lines);
    }

    private static JsonElement? ParseHistory(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // a damaged history opens the film without its undo steps
            return null;
        }
    }

    private Task<object?> SaveProject(RpcContext ctx)
    {
        var p = ctx.Get<SaveParams>();
        if (!p.Copy)
        {
            AcquireProjectLock(p.Path);
        }

        if (ProjectPackage.IsPackage(p.Path))
        {
            var history = p.History is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } h ? h.GetRawText() : null;
            if (p.IncludeMedia)
            {
                // a copy with the photos and videos can be many GB: refused at once when it cannot fit, not after writing most of it
                var needed = ProjectPackage.MediaBytes(p.Project, _cacheDir);
                var folder = Path.GetDirectoryName(Path.GetFullPath(p.Path))!;
                if (FreeBytes(folder) is { } free && free < needed + (64L << 20))
                {
                    throw ErrorCatalog.Error(ErrorCatalog.DiskFull, p.Path, $"{needed} bytes needed, {free} free");
                }
            }

            long lastSent = -1;
            var saved = ProjectPackage.Save(p.Project, p.Path, new PackageSaveOptions
            {
                HistoryJson = history,
                IncludeMedia = p.IncludeMedia,
                IncludeResults = !p.Autosave || p.Copy,
                CopyOf = p.Copy ? p.Source : null,
                // «Guardar en otro sitio»: what is only inside the file it was saved to until now (photos that did not fit) goes into the new one (R3-4)
                From = p.Copy ? null : p.Source,
                CacheDir = _cacheDir,
                Cancellation = ctx.Cancellation,
                Progress = (done, total) =>
                {
                    // at most a notification per percent
                    if (total > 0 && (done == total || done - lastSent >= total / 100))
                    {
                        lastSent = done;
                        ctx.Notify("progress", new { requestId = ctx.Id, task = "save", stage = "copy", done, total });
                    }
                },
            });

            // `resultsLeftOut`: an automatic save left objects removed from videos in the cache; the app packs them with its next full save
            return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path), resultsLeftOut = saved.ResultsLeftOut });
        }

        p.Project.Save(p.Path);
        return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path) });
    }

    /// <summary>How many bytes the photos, videos and songs of a film take, and how much room the folder of a copy has: shown next to «Incluir las fotos y vídeos».</summary>
    private Task<object?> MediaSize(RpcContext ctx)
    {
        var p = ctx.Get<MediaSizeParams>();
        var free = p.Folder is { Length: > 0 } folder && Directory.Exists(folder) ? FreeBytes(folder) : null;
        return Task.FromResult<object?>(new { bytes = ProjectPackage.MediaBytes(p.Project, _cacheDir), free });
    }

    private static long? FreeBytes(string folder)
    {
        try
        {
            return new DriveInfo(folder).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<object?> Retime(RpcContext ctx)
    {
        var p = ctx.Get<RetimeParams>();
        var start = await FillSongLengths(Retimer.Adopt(p.Project), ctx.Cancellation).ConfigureAwait(false);
        var project = await AutoMontage.RetimeAsync(start, p.Timing, p.TargetDuration, p.UseAi, _aiCache, null, ctx.Cancellation, p.FitNow).ConfigureAwait(false);
        return Reply(AutoText.Refresh(project), p.IncludePlan);
    }

    private readonly Dictionary<string, (Task Task, CancellationTokenSource Cts)> _audioJobs = new(StringComparer.Ordinal);

    private async Task<object?> PreparePreview(RpcContext ctx)
    {
        var p = ctx.Get<PreviewParams>();
        var checkedProject = await FaceBlurWorkflow.EnsureAsync(p.Project, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var film = FirstFilm(checkedProject);
        var result = await PreviewBuilder.BuildAsync(
            film,
            p.Project.Output,
            p.Width,
            _cacheDir,
            progress => ctx.Notify("progress", new { requestId = ctx.Id, task = "preview", stage = progress.Stage, done = progress.Done, total = progress.Total, current = progress.Current }),
            ctx.Cancellation,
            p.DeferAudio).ConfigureAwait(false);
        var photos = StartPhotoJob(result.PendingPhotos ?? Array.Empty<Clip>(), p.Project.Output);
        if (result.AudioReady)
        {
            return new { plan = result.Plan, audio = result.AudioPath, audioPending = (string?)null, thumbnails = result.Thumbnails, photosPending = photos.Token, photosCount = photos.Count, missing = result.Missing, unreadable = result.Unreadable };
        }

        StartAudioJob(await MediaGuard.PlayableAsync(film, result.Missing, _cacheDir, ctx.Cancellation).ConfigureAwait(false), result.Plan, result.AudioPath!);
        return new { plan = result.Plan, audio = (string?)null, audioPending = result.AudioPath, thumbnails = result.Thumbnails, photosPending = photos.Token, photosCount = photos.Count, missing = result.Missing, unreadable = result.Unreadable };
    }

    /// <summary>Largest frame <c>preview.detail</c> draws: 5K, about 15 million pixels per buffer on the graphics card.</summary>
    internal const int MaxDetailWidth = 5120;

    /// <summary>
    /// The big photo editor: one photo alone, at the size it is looked at (the preview of the whole film is 960 pixels wide, with photos reduced to
    /// 1280). A film of just that scene (no titles, texts, stickers, intro or sound) with only its picture made at that size; the other scenes and the
    /// videos keep their proxies. <c>{ plan, photos }</c>: <c>photos</c> has the full-size file behind each picture, for <c>photo.tiles</c>.
    /// </summary>
    private async Task<object?> PrepareDetail(RpcContext ctx)
    {
        var p = ctx.Get<PreviewDetailParams>();
        var checkedProject = await FaceBlurWorkflow.EnsureAsync(p.Project, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var film = FirstFilm(checkedProject);
        var clip = film.Tracks.Visual.FirstOrDefault(c => c.Id == p.ClipId) ?? throw new RpcException(-32602, "No such scene: " + p.ClipId);
        var alone = DetailFilm(film, clip);
        var width = Math.Clamp(p.Width, 320, MaxDetailWidth);
        var result = await PreviewBuilder.BuildAsync(alone, p.Project.Output, width, _cacheDir, null, ctx.Cancellation, deferAudio: true).ConfigureAwait(false);
        return new { plan = result.Plan, photos = DetailPhotos(alone.Tracks.Visual[0], p.Project.Output) };
    }

    /// <summary>A film of one scene as the big photo editor shows it: the photo with its look, crop, camera and companion, and nothing around it.</summary>
    internal static Film DetailFilm(Film film, Clip clip)
    {
        return film with
        {
            Tracks = new FilmTracks { Visual = [clip with { Transition = null }] },
            Chapters = [],
            Titles = [],
            TextItems = [],
            Overlays = [],
            Subtitles = null,
            Intro = null,
            AutoText = new AutoTextSettings(),
            Map = new MapSettings(),
            // the film fades in and out, the photo alone must not: a short scene was always dark in the editor, and its light was judged on that
            FadeIn = 0,
            FadeOut = 0,
        };
    }

    private readonly Dictionary<string, (Task<int> Task, CancellationTokenSource Cts)> _photoJobs = new(StringComparer.Ordinal);

    /// <summary>Jobs that ran to the end (token to failed count), so a client that asks after the job is gone still gets its answer; the oldest are forgotten. Guarded by <c>_photoJobs</c>.</summary>
    private readonly Dictionary<string, int> _photoJobsDone = new(StringComparer.Ordinal);
    private readonly Queue<string> _photoJobsDoneOrder = new();
    private const int PhotoJobsDoneKept = 32;

    /// <summary>
    /// Processes in the background (restoration, colour: the same chain as the export, so its caches are shared) the photos whose picture the preview could not show yet.
    /// One job at a time: a different list replaces the running one, an empty list stops it. Returns the token the client waits on with <c>preview.photos</c>.
    /// </summary>
    private (string? Token, int Count) StartPhotoJob(IReadOnlyList<Clip> pending, OutputSettings output)
    {
        lock (_photoJobs)
        {
            var token = pending.Count == 0 ? null : PhotoPipeline.JobKey(pending, output, _cacheDir);
            foreach (var (key, job) in _photoJobs.ToList())
            {
                if (key != token)
                {
                    job.Cts.Cancel();
                    _photoJobs.Remove(key);
                }
            }

            if (token is null || _photoJobs.ContainsKey(token))
            {
                return (token, pending.Count);
            }

            var cts = new CancellationTokenSource();
            var clips = pending.ToList();
            var task = Task.Run(async () =>
            {
                var failed = 0;
                var completed = false;
                try
                {
                    foreach (var clip in clips)
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        try
                        {
                            await PhotoPipeline.BuildPreviewAsync(clip, output, _cacheDir, _ => { }, cts.Token).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            failed++;
                            Console.Error.WriteLine($"preview photo {Path.GetFileName(clip.Source)}: {ex.Message}");
                        }
                    }

                    completed = true;
                    return failed;
                }
                finally
                {
                    lock (_photoJobs)
                    {
                        if (_photoJobs.TryGetValue(token, out var mine) && mine.Cts == cts)
                        {
                            _photoJobs.Remove(token);
                            if (completed)
                            {
                                RememberPhotoJobDone(token, failed);
                            }
                        }
                    }

                    // out of the dictionary, so nobody can cancel it any more
                    cts.Dispose();
                }
            });
            _photoJobs[token] = (task, cts);
            return (token, pending.Count);
        }
    }

    private void RememberPhotoJobDone(string token, int failed)
    {
        if (_photoJobsDone.TryAdd(token, failed))
        {
            _photoJobsDoneOrder.Enqueue(token);
            while (_photoJobsDoneOrder.Count > PhotoJobsDoneKept)
            {
                _photoJobsDone.Remove(_photoJobsDoneOrder.Dequeue());
            }
        }
        else
        {
            _photoJobsDone[token] = failed;
        }
    }

    /// <summary><c>preview.photos</c>: waits for the background job started by <c>preview.prepare</c> (<c>photosPending</c>). Then the client prepares the preview again and gets the processed pictures.</summary>
    private async Task<object?> WaitPreviewPhotos(RpcContext ctx)
    {
        var p = ctx.Get<PhotosWaitParams>();
        Task<int>? task;
        int finished = 0;
        var known = false;
        lock (_photoJobs)
        {
            task = _photoJobs.TryGetValue(p.Token, out var job) ? job.Task : null;
            if (task is null)
            {
                known = _photoJobsDone.TryGetValue(p.Token, out finished);
            }
        }

        if (task is null)
        {
            // a token that never existed or was replaced before it ended: the client must not take that for "done"
            if (!known)
            {
                throw RpcException.Say(-32000, "server.preview.jobReplaced");
            }

            return new { done = true, failed = finished };
        }

        var failed = 0;
        try
        {
            failed = await task.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ctx.Cancellation.IsCancellationRequested)
        {
            throw RpcException.Say(-32000, "server.preview.jobReplaced");
        }

        return new { done = true, failed };
    }

    /// <summary>Mixes the audio of a preview in the background (one mix at a time: a newer one replaces any other still running).</summary>
    private void StartAudioJob(Film film, RenderPlan plan, string audioPath)
    {
        lock (_audioJobs)
        {
            if (_audioJobs.ContainsKey(audioPath))
            {
                return;
            }

            foreach (var (key, job) in _audioJobs.ToList())
            {
                job.Cts.Cancel();
                _audioJobs.Remove(key);
            }

            var cts = new CancellationTokenSource();
            var task = Task.Run(async () =>
            {
                try
                {
                    await PreviewBuilder.EnsureAudioAsync(film, plan, audioPath, cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    lock (_audioJobs)
                    {
                        if (_audioJobs.TryGetValue(audioPath, out var mine) && mine.Cts == cts)
                        {
                            _audioJobs.Remove(audioPath);
                        }
                    }

                    cts.Dispose();
                }
            });
            _audioJobs[audioPath] = (task, cts);
        }
    }

    /// <summary><c>preview.audio</c>: waits for the background mix started by a deferred <c>preview.prepare</c> and returns its path.</summary>
    private async Task<object?> WaitPreviewAudio(RpcContext ctx)
    {
        var p = ctx.Get<AudioWaitParams>();
        Task? task;
        lock (_audioJobs)
        {
            task = _audioJobs.TryGetValue(p.Path, out var job) ? job.Task : null;
        }

        if (task is not null)
        {
            try
            {
                await task.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ctx.Cancellation.IsCancellationRequested)
            {
                throw RpcException.Say(-32000, "server.preview.mixReplaced");
            }
        }

        if (!File.Exists(p.Path))
        {
            throw RpcException.Say(-32000, "server.preview.mixMissing");
        }

        return new { audio = p.Path };
    }

    private static Task<object?> ListMedia(RpcContext ctx)
    {
        var p = ctx.Get<ListParams>();
        if (!Directory.Exists(p.Folder))
        {
            throw new RpcException(-32602, $"The folder does not exist: {p.Folder}");
        }

        var files = MediaProbe.FindMedia(p.Folder).ToList();
        return Task.FromResult<object?>(new { photos = files.Where(MediaProbe.IsPhoto).ToList(), videos = files.Where(MediaProbe.IsVideo).ToList() });
    }

    private async Task<object?> Thumbnail(RpcContext ctx)
    {
        var p = ctx.Get<ThumbnailParams>();
        try
        {
            return new { path = await Thumbnails.GetAsync(p.Path, p.Size, _cacheDir, p.At, ctx.Cancellation).ConfigureAwait(false) };
        }
        catch (Exception ex) when (ex is FileNotFoundException or ArgumentOutOfRangeException)
        {
            throw new RpcException(-32602, ex.Message);
        }
    }

    private static readonly Regex NormalisedLine = new(@"normalised (\d+)/(\d+) inputs", RegexOptions.Compiled);
    private static readonly Regex FrameLine = new(@"frame (\d+)/(\d+)\s+([\d.]+) fps", RegexOptions.Compiled);

    private async Task<object?> StartRender(RpcContext ctx)
    {
        var p = ctx.Get<RenderParams>();
        SharePlan? share = null;
        if (p.Preset is not null)
        {
            // One-click export: the plan decides size, frame rate and codec; the renderer hands over a high-quality picture that the last step encodes.
            share = PlanShare(p.Project, p.Preset);
            if (share.Blocked)
            {
                throw RpcException.Say(-32000, "server.share.blocked");
            }

            p = p with { Resolution = share.Resolution, Fps = share.Fps, Crf = SharePlan.RendererCrf, Codec = "h264", Format = OutputFormats.Mp4, Hdr = false };
        }

        if (!OutputSettings.TryParseResolution(p.Resolution, out _, out _))
        {
            throw new RpcException(-32602, $"Unknown resolution '{p.Resolution}'.");
        }

        await PictureGivesWayAsync(ctx.Cancellation).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation);
        lock (_renderLock)
        {
            if (_render is not null)
            {
                throw ErrorCatalog.Error(ErrorCatalog.RenderBusy);
            }

            _render = cts;
        }

        string? workDir = null;
        try
        {
            if (p.Codec is not ("h264" or "hevc"))
            {
                throw new RpcException(-32602, $"Unknown codec '{p.Codec}': use h264 or hevc.");
            }

            OutputFormat format;
            try
            {
                format = OutputFormats.Find(p.Format);
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(-32602, ex.Message);
            }

            if (!OutputFormats.IsAvailable(format))
            {
                throw RpcException.Say(-32000, "server.export.noEncoder", ("format", format.Label));
            }

            var target = p.Project.Output.WithResolution(p.Resolution);
            if (p.Fps is { } wantedFps)
            {
                if (wantedFps is < 10 or > 120)
                {
                    throw new RpcException(-32602, $"Unknown frame rate '{wantedFps}'.");
                }

                target = target with { Fps = Fps.Parse(wantedFps.ToString("0.###", CultureInfo.InvariantCulture)) };
            }

            target = target with { SmoothFrames = p.SmoothFps };

            if (OutputReframer.NeedsReframe(p.Project.Output, target))
            {
                ctx.Notify("log", new { requestId = ctx.Id, line = $"reframing for {target.Width}x{target.Height}" });
            }

            async Task<Project> Prepare(Project section)
            {
                // Another picture shape (vertical for the phone): photos get a new fit and a Ken Burns that aims at their faces in the new frame.
                var shaped = OutputReframer.NeedsReframe(section.Output, target)
                    ? await FaceBlurWorkflow.ReframeAsync(section, target, p.Reframe, _aiCache, _cacheDir, cts.Token, line => ctx.Notify("log", new { requestId = ctx.Id, line })).ConfigureAwait(false)
                    : section with { Output = target };

                // Scenes that hide faces and were trimmed longer than what was searched are searched again (cached stretches cost nothing).
                return await FaceBlurWorkflow.EnsureAsync(shaped, _cacheDir, cts.Token).ConfigureAwait(false);
            }

            var project = await ProjectSections.ChangeEachAsync(p.Project, Prepare).ConfigureAwait(false);

            // 8K and HDR10: HEVC only, and the machine must have the memory and the encoder for them (checked now, not half an hour in)
            var hardware = p.Hw is null ? null : HardwareEncoders.Resolve(p.Hw, p.Codec);
            var check = RenderLimits.Check(target.Width, target.Height, p.Codec, hardware, p.Hdr, format.Id, encoderAccepts: HardwareEncoders.AcceptsSize);
            if (!check.Ok)
            {
                throw new RpcException(-32000, string.Join(' ', check.Problems)) { Localized = true };
            }

            foreach (var warning in check.Warnings)
            {
                ctx.Notify("log", new { requestId = ctx.Id, line = warning });
            }

            // checked after the settings, so a wrong format or size is still reported as such
            RequireScenes(p.Project);
            CheckWritable(p.Out);
            FreeIdleModels();
            var loudness = p.Loudness == "online" ? LoudnessSpec.Online : LoudnessSpec.File;

            // Intermediate files go to the app cache and are removed afterwards: the person's folder only ever gets the film.
            workDir = Path.Combine(_cacheDir, "render-work", Guid.NewGuid().ToString("N"));
            var options = new RenderOptions { OutputPath = p.Out, WorkDir = workDir, ChaptersBesideVideo = false, CacheDir = _cacheDir, Hardware = check.Hardware is null && hardware is not null ? "none" : p.Hw, Crf = p.Crf, Codec = p.Codec, Share = share, Hdr = p.Hdr, Format = format.Id, Loudness = loudness };

            // a project with several sections is one video with all of them; the frames are counted for the whole
            var sections = ProjectSections.WithScenes(project);
            var frames = sections.Select(s => PreviewBuilder.SourcePlan(s.Films[0], s.Output).TotalFrames).ToList();
            void Log(string line, int section = 0)
            {
                var n = NormalisedLine.Match(line);
                if (n.Success)
                {
                    ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "preparing", done = int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture), total = int.Parse(n.Groups[2].Value, CultureInfo.InvariantCulture) });
                    return;
                }

                var f = FrameLine.Match(line);
                if (f.Success)
                {
                    ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "rendering", done = frames.Take(section).Sum() + int.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture), total = sections.Count > 1 ? frames.Sum() : int.Parse(f.Groups[2].Value, CultureInfo.InvariantCulture), fps = double.Parse(f.Groups[3].Value, CultureInfo.InvariantCulture) });
                    return;
                }

                ctx.Notify("log", new { requestId = ctx.Id, line });
            }

            ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "preparing", done = 0, total = sections[0].Films[0].Tracks.Visual.Count });
            var r = sections.Count > 1
                ? await RenderPipeline.RenderJoinedAsync(sections, project.Name, options, i => line => Log(line, i), cts.Token).ConfigureAwait(false)
                : (await RenderPipeline.RenderAsync(sections[0], options, line => Log(line), cts.Token).ConfigureAwait(false))[0];
            ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "done", done = 1, total = 1 });
            var video = r.VideoPath ?? throw new InvalidOperationException("The render produced no file.");
            return new RenderReply(video, null, r.RenderSeconds, r.RenderFps, r.Warnings);
        }
        finally
        {
            lock (_renderLock)
            {
                _render = null;
            }

            DeleteQuietly(workDir);
        }
    }

    private static Task<object?> ExportFormats(RpcContext ctx)
    {
        return Task.FromResult<object?>(new { formats = OutputFormats.All.Select(f => new { id = f.Id, label = f.Label, extension = f.Extension, hint = f.Hint, available = OutputFormats.IsAvailable(f) }) });
    }

    private Task<object?> CancelRender(RpcContext ctx)
    {
        lock (_renderLock)
        {
            _render?.Cancel();
            return Task.FromResult<object?>(new { cancelled = _render is not null });
        }
    }

    /// <summary>
    /// The one render slot of <c>render.start</c>, for the other calls that render the film (<c>export.extra</c>, <c>export.frame</c>): two renders at
    /// once fight for the graphics memory and one fails halfway, so a second one is answered <c>render-busy</c>, also while a disc is being made.
    /// <c>render.cancel</c> stops whoever holds it. Dispose to give it back.
    /// </summary>
    internal RenderSlot TakeRenderSlot(CancellationToken outer, bool picture = false)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        lock (_renderLock)
        {
            bool discRunning;
            lock (_discLock)
            {
                discRunning = _disc is not null;
            }

            if (_render is not null || discRunning)
            {
                cts.Dispose();
                throw ErrorCatalog.Error(ErrorCatalog.RenderBusy);
            }

            _render = cts;
            _pictureDone = picture ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        }

        return new RenderSlot(this, cts);
    }

    /// <summary>
    /// Stops the picture of a panel that holds the render slot, if there is one, and waits until it has let go. Whatever the person asks for goes first:
    /// a GIF chosen while its two pictures were still being drawn, or a film exported right after another, was answered <c>render-busy</c>.
    /// </summary>
    internal async Task PictureGivesWayAsync(CancellationToken ct)
    {
        while (true)
        {
            Task done;
            lock (_renderLock)
            {
                if (_pictureDone is null)
                {
                    return;
                }

                // Read before cancelling: a picture that was waiting for a file lets go inside Cancel() itself, on this thread, and clears it.
                done = _pictureDone.Task;
                _render?.Cancel();
            }

            // Looked at again afterwards: the next picture of the panel may have taken the slot meanwhile.
            await done.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    internal sealed class RenderSlot : IDisposable
    {
        private readonly AppMethods _owner;
        private readonly CancellationTokenSource _cts;

        public RenderSlot(AppMethods owner, CancellationTokenSource cts)
        {
            _owner = owner;
            _cts = cts;
        }

        public CancellationToken Token => _cts.Token;

        public void Dispose()
        {
            lock (_owner._renderLock)
            {
                if (ReferenceEquals(_owner._render, _cts))
                {
                    _owner._render = null;
                    _owner._pictureDone?.TrySetResult();
                    _owner._pictureDone = null;
                }
            }

            _cts.Dispose();
        }
    }
}
