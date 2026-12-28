using Muninn.Analysis.Contract;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using CoreBeats = Muninn.Core.Beats;
using Muninn.Core.Localization;

namespace Muninn.Analysis.Integration;

/// <summary>What a UI asks for when it creates a project (the same knobs as <c>muninn auto</c>).</summary>
public sealed record AutoRequest
{
    public required string MediaFolder { get; init; }
    public required IReadOnlyList<string> Songs { get; init; }
    public string Style { get; init; } = "soft";

    /// <summary>Id of a film theme (viaje, familia, boda...): its pace, transitions, texts, filter and map style go on top of <see cref="Style"/>. Null = none.</summary>
    public string? Theme { get; init; }
    public long Seed { get; init; } = 1;
    public Timing? Timing { get; init; }

    /// <summary>"auto" (default) or "off".</summary>
    public string Intro { get; init; } = "auto";

    /// <summary>The big line of the opening slide, written by the person: it stays when the film is made again. Null = the place of the photos.</summary>
    public string? IntroTitle { get; init; }
    public string? Name { get; init; }
    public string Resolution { get; init; } = "1080p";

    /// <summary>Canvas shape (<c>16:9</c>, <c>9:16</c>, <c>1:1</c>, <c>4:5</c>, <c>4:3</c>, <c>21:9</c>); null = 16:9.</summary>
    public string? Aspect { get; init; }
    public string Fps { get; init; } = "25";
    public double? TargetDuration { get; init; }
    public bool UseAi { get; init; } = true;

    /// <summary>Chapter captions ("place · date" lower third at the start of every chapter).</summary>
    public bool ChapterCaptions { get; init; }

    /// <summary>End credits ("Fin" and the music credits).</summary>
    public bool Credits { get; init; }

    /// <summary>What the film does with motion photos (Samsung, Google, Live Photos): <c>still</c> (default), <c>motion</c> or <c>motion-still</c>. The director gives the mode to the photos whose clip really moves.</summary>
    public string MotionPhotos { get; init; } = "still";

    /// <summary>«Juntar fotos verticales»: null = on when the canvas is landscape, false = every portrait photo on its own.</summary>
    public bool? PairPortraits { get; init; }

    /// <summary>«Fotos en 3D automáticas»: the director shows the photos with a clear foreground as 3D photos (see <see cref="Depth3dDirector"/>). Off by default; needs the depth model.</summary>
    public bool Depth3dAuto { get; init; }
    /// <summary>«Seguir la estructura de la canción»: the cuts follow the sections of each song (off by default). Needs the beat analysis.</summary>
    public bool FollowSongStructure { get; init; }

    /// <summary>"off" (default) or "auto": an animated travel map at the start when the photos come from places far apart.</summary>
    public string Map { get; init; } = "off";

    public string? AiCache { get; init; }
    public string CacheDir { get; init; } = "cache";

    /// <summary>
    /// The clocks of the devices that took the media, when it comes from several phones. Null reads them from the folder (<see cref="Muninn.Core.Media.DeviceClockSet.SidecarName"/>,
    /// written when the library stages a selection); an empty set means one device.
    /// </summary>
    public Muninn.Core.Media.DeviceClockSet? DeviceClocks { get; init; }
}

/// <summary>A progress step of <see cref="AutoMontage.BuildAsync"/>: stage id, items done / total, and the file being handled.</summary>
public sealed record MontageProgress(string Stage, int Done, int Total, string? Current);

/// <summary>Library + songs -> project: probing, local AI analysis, beat analysis and the director. Shared by the CLI-like callers (the app server).</summary>
public static class AutoMontage
{
    private static OutputSettings WithCanvas(OutputSettings output, string? aspect)
    {
        return string.IsNullOrWhiteSpace(aspect) ? output : output.WithCanvas(aspect);
    }

    public static async Task<Project> BuildAsync(AutoRequest request, Action<MontageProgress>? progress, Action<string>? log, CancellationToken ct)
    {
        return (await BuildWithReportAsync(request, progress, log, ct).ConfigureAwait(false)).Project;
    }

    /// <summary>
    /// Like <see cref="BuildAsync"/>, plus the files that could not be used (damaged, empty, only sound, too short, unreadable songs).
    /// Unusable photos and videos are also listed in the film's <see cref="Film.Excluded"/> with their reason.
    /// </summary>
    public static async Task<MontageResult> BuildWithReportAsync(AutoRequest request, Action<MontageProgress>? progress, Action<string>? log, CancellationToken ct)
    {
        var mediaDir = Path.GetFullPath(request.MediaFolder);
        if (!Directory.Exists(mediaDir))
        {
            throw new DirectoryNotFoundException($"The media folder does not exist: {mediaDir}");
        }

        progress?.Invoke(new MontageProgress("probing", 0, 1, null));
        var files = MediaProbe.FindMedia(mediaDir).ToList();
        if (files.Count == 0)
        {
            throw new InvalidOperationException("No photos or videos found in the folder.");
        }

        var probed = new ProbedMedia?[files.Count];
        var skipped = new SkippedMedia?[files.Count];
        var probedCount = 0;
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 6, 16), CancellationToken = ct }, async (i, token) =>
        {
            // One bad file (damaged, empty, only sound, a single frame) never stops the film: it is left out and listed with its reason.
            try
            {
                probed[i] = await MediaProbe.ProbeAsync(files[i], request.CacheDir, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                skipped[i] = SkippedMedia.From(files[i], ex);
                log?.Invoke($"skipped {files[i]}: {ex.Message}");
            }

            var n = Interlocked.Increment(ref probedCount);
            progress?.Invoke(new MontageProgress("probing", n, files.Count, files[i]));
        }).ConfigureAwait(false);
        var items = CaptureClock.Harmonise(probed.OfType<ProbedMedia>().ToList()).Select(MediaProbe.ToMediaItem).ToList();
        // several phones: every capture time goes through the clock of the device that took it (the files keep theirs)
        var deviceClocks = request.DeviceClocks ?? DeviceClockSet.Load(mediaDir);
        if (deviceClocks.All.Count > 0)
        {
            // the key the library recorded for each staged file comes first: a copied or hard-linked file has lost the folder it came from
            items = items.Select(i => i with { CapturedAt = deviceClocks.Correct(deviceClocks.KeyOf(i.Path, f => MediaMetadata.ReadDevice(f).Key), i.CapturedAt) }).ToList();
        }

        var unusable = skipped.OfType<SkippedMedia>().ToList();

        // a Live Photo is one memory: keep the photo, leave its short video out (it is listed, not lost)
        var liveVideos = LivePhotos.CompanionVideos(items);
        items = items.Where(i => !liveVideos.Contains(i.Path)).ToList();
        if (items.Count == 0)
        {
            throw new NoUsableMediaException(unusable);
        }

        // motion photos: measure their clips (moving, shaky or static; the second of the still) when the film is to play them
        if (MotionModes.Normalize(request.MotionPhotos) != MotionModes.Still && items.Any(i => i.Motion is not null))
        {
            items = await MotionAnalysis.AnalyseItemsAsync(items, request.CacheDir, ct).ConfigureAwait(false);
        }

        DirectorInsights? insights = null;
        var factory = new OnnxRuntimeFactory(ComputeMode.Auto);
        if (request.UseAi)
        {
            AnalysisDocument Analyze(ComputeMode mode)
            {
                using var analyzer = new LibraryAnalyzer(new AnalysisOptions { Mode = mode, CacheDirectory = request.AiCache, DeviceClocks = deviceClocks })
                {
                    Log = log,
                    CancellationToken = ct,
                    Progress = p => progress?.Invoke(new MontageProgress(p.Stage, p.Done, p.Total, p.Current)),
                };
                return analyzer.Analyze(mediaDir);
            }

            AnalysisDocument? doc;
            try
            {
                doc = await Task.Run(() => Analyze(factory.Mode), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex) && factory.Mode != ComputeMode.Cpu)
            {
                // the GPU is full (another program, a bigger model): the same analysis on the CPU is slower but works; what is cached stays
                log?.Invoke($"analysis ran out of GPU memory ({ex.Message.Split('\n')[0]}); trying again on the CPU");
                factory = new OnnxRuntimeFactory(ComputeMode.Cpu);
                doc = await Task.Run(() => Analyze(ComputeMode.Cpu), ct).ConfigureAwait(false);
            }
            catch (FileNotFoundException ex)
            {
                // the AI models are not installed: the film is made the way --no-ai makes it (date order, fixed choices) instead of failing
                log?.Invoke($"analysis models not available ({ex.Message}); making the film without the AI");
                doc = null;
            }

            insights = doc is null ? null : DirectorBridge.ToInsights(doc);
        }

        var songs = new List<SongInput>();
        for (var i = 0; i < request.Songs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = Path.GetFullPath(request.Songs[i]);
            progress?.Invoke(new MontageProgress("music", i, request.Songs.Count, file));
            try
            {
                songs.Add(await LoadSongAsync(file, request.UseAi, request.FollowSongStructure, factory, request.AiCache, log, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // a damaged or vanished song is left out like a damaged photo; the others still make the film
                unusable.Add(new SkippedMedia(file, File.Exists(file) ? SkippedMedia.UnreadableSong : SkippedMedia.MissingSong, ex.Message));
                log?.Invoke($"skipped song {file}: {ex.Message}");
            }
        }

        // No songs chosen is a film without music (the director lets the pictures decide its length); songs chosen and none readable is an error.
        if (songs.Count == 0 && request.Songs.Count > 0)
        {
            throw new NoUsableSongsException(unusable.Where(s => s.Reason is SkippedMedia.UnreadableSong or SkippedMedia.MissingSong).ToList());
        }

        progress?.Invoke(new MontageProgress("directing", 0, 1, null));
        var name = string.IsNullOrWhiteSpace(request.Name) ? Loc.T("analysis.project.defaultName") : request.Name!;
        var options = new DirectorOptions
        {
            Timing = request.Timing ?? new Timing(),
            Seed = request.Seed,
            Style = request.Style,
            Theme = request.Theme,
            Output = WithCanvas(new OutputSettings { Fps = Fps.Parse(request.Fps) }.WithResolution(request.Resolution), request.Aspect),
            TargetDuration = request.TargetDuration,
            ProjectName = name,
            FilmName = name,
            Insights = insights,
            Intro = request.Intro != "off",
            IntroPlace = request.IntroTitle,
            MotionPhotos = MotionModes.Normalize(request.MotionPhotos) == MotionModes.Still ? null : MotionModes.Normalize(request.MotionPhotos),
            PairPortraits = request.PairPortraits,
            FollowSongStructure = request.FollowSongStructure,
        };
        var project = await Task.Run(() => Director.Generate(items, songs, options, null), ct).ConfigureAwait(false);
        progress?.Invoke(new MontageProgress("directing", 1, 1, null));
        if (!string.IsNullOrWhiteSpace(request.IntroTitle))
        {
            project = project with { Films = project.Films.Select(f => f.Intro is { Active: true } intro ? f with { Intro = intro with { Locked = true } } : f).ToList() };
        }

        project = AttachLibraryCredits(project, new Muninn.Core.Audio.AudioLibrary());
        if (request.Depth3dAuto)
        {
            progress?.Invoke(new MontageProgress("depth3d", 0, 1, null));
            project = await Depth3dDirector.ApplyAsync(project, true, request.CacheDir, (done, total) => progress?.Invoke(new MontageProgress("depth3d", done, Math.Max(1, total), null)), ct).ConfigureAwait(false);
        }

        if (deviceClocks.All.Count > 0)
        {
            project = project with { Devices = deviceClocks.All.ToList(), DeviceFiles = deviceClocks.Files.ToList() };
        }

        if (FilmThemes.Find(request.Theme) is { } theme)
        {
            project = FilmThemes.Apply(project, theme);
        }

        project = project with
        {
            Films = project.Films.Select(f => f with
            {
                AutoText = f.AutoText with { ChapterCaptions = request.ChapterCaptions || f.AutoText.ChapterCaptions, Credits = f.AutoText.Credits with { Enabled = request.Credits || f.AutoText.Credits.Enabled } },
                Map = f.Map with { Mode = request.Map == "auto" ? "auto" : f.Map.Mode },
            }).ToList(),
        };
        project = await ApplyAutoTextAsync(project, request.UseAi, request.AiCache, log, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            // The film is named after where and when it happened ("Verano en Asturias · 2019"), never after the folder; the opening slide text is the fallback.
            var title = Muninn.Core.Directing.Suggest.AutoTitle.ForFilm(project.Films[0]) ?? IntroText.Title(project.Films[0].Intro);
            if (title is not null)
            {
                project = project with { Name = title, Films = project.Films.Select((f, i) => i == 0 ? f with { Name = title } : f).ToList() };
            }
        }

        var leftOut = unusable.Where(u => u.Kind is not null).Select(u => new ExcludedMedia(u.File, u.Kind!.Value, new List<string> { u.Reason }))
            .Concat(liveVideos.Order(StringComparer.Ordinal).Select(v => new ExcludedMedia(v, ClipKind.Video, new List<string> { ExcludedReasons.LivePhoto })))
            .ToList();
        if (leftOut.Count > 0)
        {
            project = project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Excluded = f.Excluded.Concat(leftOut).ToList() } : f).ToList() };
        }

        return new MontageResult(project, unusable);
    }

    /// <summary>
    /// Songs that come from Muninn's own music library (the app hands them over as plain file paths) keep their library id, their title and the
    /// attribution line of their licence, so the film credits name the author exactly as when the song is added from the editor.
    /// </summary>
    public static Project AttachLibraryCredits(Project project, Muninn.Core.Audio.AudioLibrary library)
    {
        if (!library.Installed)
        {
            return project;
        }

        var byFile = new Dictionary<string, Muninn.Core.Audio.LibraryItem>(StringComparer.Ordinal);
        foreach (var item in library.Items().Where(i => i.Kind == "music"))
        {
            var path = library.FilePath(item);
            if (path.Length > 0)
            {
                byFile[path] = item;
            }
        }

        if (byFile.Count == 0)
        {
            return project;
        }

        Song Attach(Song s)
        {
            if (!byFile.TryGetValue(Path.GetFullPath(s.File), out var item))
            {
                return s;
            }

            var known = Muninn.Core.Audio.AudioLibrary.ToSong(item, s.File);
            return s with { LibraryId = known.LibraryId, Credit = known.Credit, Title = known.Title, Artist = known.Artist };
        }

        return project with
        {
            Films = project.Films.Select(f => f with
            {
                Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(a => a with { Songs = a.Songs.Select(Attach).ToList() }).ToList() },
            }).ToList(),
        };
    }

    /// <summary>
    /// Brings the automatic extras up to date: the travel map (a new scene, so the film is fitted to the music again), then the chapter captions and the credits.
    /// Cheap when nothing is switched on.
    /// </summary>
    public static async Task<Project> ApplyAutoTextAsync(Project project, bool useAi, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        var withMap = MapPlanner.Refresh(project);
        static string Shape(Project p) => string.Join('|', p.Films.SelectMany(f => f.Tracks.Visual).Select(c => c.Id + ":" + c.Duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
        if (Shape(withMap) != Shape(project))
        {
            withMap = ProjectEditor.Normalize(withMap, null, null, null);
            withMap = await RetimeAsync(withMap, null, null, useAi, aiCache, log, ct).ConfigureAwait(false);
        }

        return AutoText.Refresh(withMap);
    }

    /// <summary>Re-fits photo and transition times (the project's <c>films[].timing</c>, or <paramref name="timing"/>) to the music without running the director again.</summary>
    public static async Task<Project> RetimeAsync(Project project, Timing? timing, double? targetDuration, bool useAi, string? aiCache, Action<string>? log, CancellationToken ct, bool fitNow = false, bool newMusic = false)
    {
        var files = project.Films
            .SelectMany(f => f.Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music).SelectMany(a => a.Songs.Select(s => s.File)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var factory = new OnnxRuntimeFactory(ComputeMode.Auto);
        var songs = new Dictionary<string, SongInput>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            songs[file] = await LoadSongAsync(file, useAi, project.Films.Any(f => f.FollowSongStructure), factory, aiCache, log, ct).ConfigureAwait(false);
        }

        // The length of every video file, so a stretched transition never runs a video past the end of its footage.
        var lengths = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var source in project.Films.SelectMany(f => f.Tracks.Visual).Where(c => c.Kind == ClipKind.Video).Select(c => c.Source).Distinct(StringComparer.Ordinal))
        {
            lengths[source] = await VideoLengthAsync(source, ct).ConfigureAwait(false);
        }

        return Retimer.Retime(project, file => songs[file], timing, targetDuration, fitNow, source => lengths.GetValueOrDefault(source), newMusic);
    }

    /// <summary>
    /// The project as it goes into the editor or out of it: a film that was written halfway through an edit (<see cref="Retimer.Settled"/>: Muninn closed at once, a crash) is
    /// fitted, and when that cannot be done (a song that is not there) at least what is placed on its time goes to its scenes. The others come back as they are.
    /// </summary>
    public static async Task<Project> PutRightAsync(Project project, bool useAi, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        if (project.Films.All(Retimer.Settled))
        {
            return project;
        }

        return await ProjectSections.ChangeEachAsync(project, async section =>
        {
            if (section.Films.All(Retimer.Settled))
            {
                return section;
            }

            try
            {
                return AutoText.Refresh(await RetimeAsync(ProjectEditor.Normalize(section, null, null, null), null, null, useAi, aiCache, log, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log?.Invoke($"a film left halfway could not be fitted: {ex.Message}");
                return Retimer.Settle(section);
            }
        }).ConfigureAwait(false);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> VideoLengths = new(StringComparer.Ordinal);

    /// <summary>Length of a video file in seconds (0 when it cannot be read), remembered by file, size and date: every edit re-times the film.</summary>
    private static async Task<double> VideoLengthAsync(string file, CancellationToken ct)
    {
        var info = new FileInfo(file);
        if (!info.Exists)
        {
            return 0;
        }

        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (VideoLengths.TryGetValue(key, out var known))
        {
            return known;
        }

        try
        {
            var length = await MediaProbe.ProbeAudioDurationAsync(file, ct).ConfigureAwait(false);
            VideoLengths[key] = length;
            return length;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// Songs already loaded (tags, length and beat analysis), by file, size, date and whether the AI was used. An edit re-fits the film to the music
    /// every time, and without this each edit hashed and parsed every song again and started an ffprobe for each one (a quarter of a second).
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SongInput> LoadedSongs = new(StringComparer.Ordinal);

    private static async Task<SongInput> LoadSongAsync(string file, bool useAi, bool structure, OnnxRuntimeFactory factory, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        var info = new FileInfo(file);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{(useAi ? "ai" : "plain")}|{(structure ? "structure" : "beat")}|{aiCache}";
        if (info.Exists && LoadedSongs.TryGetValue(key, out var known))
        {
            return known;
        }

        var song = await LoadSongUncachedAsync(file, useAi, structure, factory, aiCache, log, ct).ConfigureAwait(false);
        if (info.Exists)
        {
            LoadedSongs[key] = song;
        }

        return song;
    }

    private static async Task<SongInput> LoadSongUncachedAsync(string file, bool useAi, bool structure, OnnxRuntimeFactory factory, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        var tags = await MediaProbe.ProbeAudioTagsAsync(file, ct).ConfigureAwait(false);
        var duration = tags.Duration;
        CoreBeats.BeatAnalysis? beats = null;
        if (!double.IsFinite(duration) || duration <= 0)
        {
            throw new InvalidDataException($"Cannot read the duration of {file}.");
        }

        if (useAi)
        {
            beats = await AnalyzeBeatsAsync(file, factory, aiCache, log, ct).ConfigureAwait(false);
        }

        // The sections are cut on the real downbeats: without the beat analysis the film follows only the beat grid.
        CoreBeats.SongStructure? sections = null;
        if (structure && beats is not null)
        {
            sections = await Task.Run(() => Muninn.Analysis.Music.CachedSongStructure.Get(file, beats, aiCache, log, ct), ct).ConfigureAwait(false);
        }

        return new SongInput(file, duration, beats, tags.Title, tags.Artist, sections);
    }

    /// <summary>
    /// Beats of a song, or null when it has none the director can use: silence, a continuous tone, speech, free piano, a one-second clip, no model.
    /// Null makes the director use its fixed grid, the same one as without AI; a song is never a reason for the film to fail.
    /// A GPU out of memory (another program holds it) is retried on the CPU.
    /// </summary>
    public static async Task<CoreBeats.BeatAnalysis?> AnalyzeBeatsAsync(string file, OnnxRuntimeFactory factory, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        try
        {
            return await AnalyzeBeatsOnceAsync(file, factory, aiCache, log, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Muninn.Core.Processing.Failures.IsOutOfMemory(ex) && factory.Mode != ComputeMode.Cpu)
        {
            log?.Invoke($"beat analysis ran out of GPU memory ({ex.Message.Split('\n')[0]}); trying again on the CPU");
            try
            {
                return await AnalyzeBeatsOnceAsync(file, new OnnxRuntimeFactory(ComputeMode.Cpu), aiCache, log, ct).ConfigureAwait(false);
            }
            catch (Exception again) when (again is not OperationCanceledException)
            {
                log?.Invoke($"beat analysis failed on the CPU too ({again.Message.Split('\n')[0]}); using the fixed grid");
                return null;
            }
        }
        catch (FileNotFoundException ex)
        {
            log?.Invoke($"beat model not available ({ex.Message}); using the fixed grid");
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.Invoke($"no usable beat in {Path.GetFileName(file)} ({ex.Message.Split('\n')[0]}); using the fixed grid");
            return null;
        }
    }

    private static async Task<CoreBeats.BeatAnalysis> AnalyzeBeatsOnceAsync(string file, OnnxRuntimeFactory factory, string? aiCache, Action<string>? log, CancellationToken ct)
    {
        using var music = new CachedMusicAnalysis(factory, aiCache) { Log = log };
        var beats = DirectorBridge.ToCore(await Task.Run(() => music.Analyze(file), ct).ConfigureAwait(false));
        beats.Validate();
        return beats;
    }
}
