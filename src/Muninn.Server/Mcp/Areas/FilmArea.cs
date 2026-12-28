using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Muninn.Analysis.Integration;
using Muninn.Core.Audio;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Making films, looking at them, undoing and saving.</summary>
internal static class FilmArea
{
    private const int MostSkippedListed = 20;

    public sealed record CreateArgs : NewFilmArgs
    {
        [Description("Full paths of the folders with the photos and videos. All of them go into one film, in the order they were taken.")]
        [AgentPath(PathRole.InputFolder)]
        public required IReadOnlyList<CheckedPath> Folders { get; init; }
    }

    /// <summary>How a new film is made, wherever its photos come from.</summary>
    public record NewFilmArgs : LongJobArgs
    {
        [Description("Title of the film, shown on its opening slide. It cannot be empty.")]
        [AgentText]
        public required string Title { get; init; }

        [Description("Full paths of the songs, in the order they are to sound. Without songs the film keeps the sound of its videos.")]
        [AgentPath(PathRole.Song)]
        public IReadOnlyList<CheckedPath> Music { get; init; } = Array.Empty<CheckedPath>();

        [Description("Ids of songs of Muninn's own music (music.list), after those of 'music'. Their credits are added.")]
        [AgentText]
        public IReadOnlyList<string> MuninnMusic { get; init; } = Array.Empty<string>();

        [Description("Play every song to its end and make the film as long as them. Without it the film ends when its pictures do, and the music left over is cut.")]
        public bool WholeSongs { get; init; }

        [Description("Name of the .muninn file to make in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ProjectPackage.Extension)]
        public required CheckedPath Out { get; init; }

        [Description("A film theme of muninn_check (settings.options says what each feels like). Without it, none.")]
        [AgentText]
        public string? Theme { get; init; }

        [Description("About how long the film is to be. Without it, as long as its music.")]
        [Range(5, 4 * 3600)]
        public double? DurationSeconds { get; init; }

        [Description("Pace and transitions when there is no theme (a theme has its own): soft, travel or energetic.")]
        public Pace Pace { get; init; }

        [Description("The same seconds for every photo. Without it, as the pace and the music ask.")]
        [Range(1, 30)]
        public double? PhotoSeconds { get; init; }

        [Description("Seconds of every transition; 0 is a cut. Without it, as the pace and the music ask.")]
        [Range(0, 3)]
        public double? TransitionSeconds { get; init; }

        [Description("An opening slide with the title.")]
        public bool Intro { get; init; } = true;

        [Description("Shape of the picture: 16:9, 9:16 (vertical), 1:1, 4:5, 4:3 or 21:9.")]
        [AgentText]
        public string Shape { get; init; } = CanvasAspects.Default;

        [Description("Photos of phones that carry a short clip: still shows the photo, motion the clip, motion-still the clip and then the photo.")]
        [AgentText]
        public string MotionPhotos { get; init; } = MotionModes.Still;

        [Description("Put upright photos two by two. Without it, in films wider than tall.")]
        public bool? Pairs { get; init; }

        [Description("Give depth to the photos with a clear foreground. It needs the extra 'depth'.")]
        public bool Depth { get; init; }

        [Description("Cut where the parts of each song change. It needs the extra 'beats'.")]
        public bool SongStructure { get; init; }

        [Description("End credits, with those of the music.")]
        public bool Credits { get; init; } = true;

        [Description("720p, 1080p or 2160p.")]
        [AgentText]
        public string Resolution { get; init; } = "1080p";

        [Description("auto uses the AI models if they are installed; off does without them.")]
        public UseAi UseAi { get; init; }

        [Description("Another number gives another version of the film: the same photos and songs, with other transitions, camera moves and lengths.")]
        public long Seed { get; init; } = 1;
    }

    public enum Pace
    {
        Soft,
        Travel,
        Energetic,
    }

    public enum UseAi
    {
        Auto,
        Off,
    }

    public sealed record ViewArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }
    }

    public sealed record PreviewArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Moments of the film on the sheet.")]
        [Range(1, 24)]
        public int Frames { get; init; } = 9;
    }

    public sealed record StepArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("The revision of the film this was thought for (from film_view or the last edit).")]
        public required long Revision { get; init; }
    }

    public sealed record SaveAsArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Name of the .muninn file to make in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ProjectPackage.Extension)]
        public required CheckedPath Out { get; init; }
    }

    public sealed record CopyArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Name of the .muninn file to make in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ProjectPackage.Extension)]
        public required CheckedPath Out { get; init; }
    }

    public sealed record FindArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("The revision of the film this edit was thought for (from film_view or the last edit). If the film changes while the job runs, the job fails and nothing changes.")]
        public required long Revision { get; init; }

        [Description("Where to look, with its subfolders.")]
        [AgentPath(PathRole.InputFolder)]
        public required CheckedPath Folder { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Planned<CreateArgs>("film_create", "Makes a film from folders of photos and videos and some songs, and saves it as a .muninn file that Muninn opens. The songs sound in the order given. library.create_film makes one from the library, and film.blank one to put together by hand.", AgentEffect.MakesFiles, longJob: true, PlanCreate, tool: true);
        yield return AgentAction.Create<ViewArgs>("film_view", "Opens a film and says what it has: handle, revision, duration, sections and songs. scene.list has its scenes.", AgentEffect.Reads, ViewAsync, tool: true);
        yield return AgentAction.Planned<PreviewArgs>("film_preview", "Paints moments of the whole film, with its texts, maps and layers, in one picture. look.picture paints the scenes you choose, and disc.menu_preview the menu of a disc. You get the picture only if the person allowed it in the configuration; otherwise give the person the path to look at.", AgentEffect.Reads, longJob: true, PlanPreviewAsync, tool: true);
        yield return AgentAction.Create<StepArgs>("film.undo", "Undoes the last edit of the film.", AgentEffect.Edits, async (c, a, ct) => new AgentReply(new { film = FilmViews.Summary(await c.Films.UndoAsync(a.Film, a.Revision, ct).ConfigureAwait(false)) }));
        yield return AgentAction.Create<StepArgs>("film.redo", "Does again the edit that was undone.", AgentEffect.Edits, async (c, a, ct) => new AgentReply(new { film = FilmViews.Summary(await c.Films.RedoAsync(a.Film, a.Revision, ct).ConfigureAwait(false)) }));
        yield return AgentAction.Create<SaveAsArgs>("film.save_as", "Saves the film, with its edits, in a new .muninn file. The first file stays as it was.", AgentEffect.MakesFiles, async (c, a, ct) => new AgentReply(new { film = FilmViews.Summary(await c.Films.SaveAsAsync(a.Film, a.Out, ct).ConfigureAwait(false)) }));
        yield return AgentAction.Planned<StepArgs>("film.save", "Saves the edits over the film's own file. The person has to allow it each time.", AgentEffect.Overwrites, longJob: false, PlanSaveAsync);
        yield return AgentAction.Planned<CopyArgs>("film.copy_with_media", "Saves a copy of the film with its photos, videos and songs inside, to take it to another computer or to keep it. It can be very big: film.missing_files says how much before. The film you are editing is still the same one.", AgentEffect.MakesFiles, longJob: true, PlanCopyAsync);
        yield return AgentAction.Create<ViewArgs>("film.missing_files", "The photos, videos and songs of the film that are no longer where they were (film.find_files looks for them), and how big a copy with all of them inside would be (film.copy_with_media).", AgentEffect.Reads, MissingAsync);
        yield return AgentAction.Planned<FindArgs>("film.find_files", "Looks in a folder for the files that the film misses, also if they have another name, and links the film to the ones it finds.", AgentEffect.Edits, longJob: true, PlanFindAsync);
    }

    // ---- making a film ----

    private static Task<AgentPlan> PlanCreate(AgentContext context, CreateArgs args, CancellationToken ct)
    {
        CheckNewFilm(args);
        var contents = context.Paths.Contents(args.Folders.Select(f => f.Value).Distinct());
        if (!contents.Files.Any(IsMedia))
        {
            throw AgentException.Say("no-media");
        }

        // the clocks the person put right are kept beside the photos of one folder
        return Task.FromResult(new AgentPlan(token => CreateAsync(context, args, contents, args.Folders.Count == 1 ? DeviceClockSet.Load(args.Folders[0]) : null, token)));
    }

    /// <summary>What can be wrong in the options of a new film, before it is made.</summary>
    internal static void CheckNewFilm(NewFilmArgs args)
    {
        Preflight.Require(Preflight.Media());
        if (Untrusted.Text(args.Title).Length == 0)
        {
            // Muninn would find one, and it is the name of the place
            throw AgentException.Say("empty-value", ("name", "title"));
        }

        CheckTheme(args.Theme);
        CheckPicture(args.Shape, args.Resolution);
        if (MotionModes.Normalize(args.MotionPhotos) != args.MotionPhotos)
        {
            throw AgentException.Say("unknown-option", ("name", "motion_photos"), ("value", Untrusted.Text(args.MotionPhotos)), ("known", string.Join(", ", MotionModes.Still, MotionModes.Motion, MotionModes.MotionStill)));
        }

        _ = OwnMusic(args.MuninnMusic);
        AppMethods.CheckWritable(args.Out);
    }

    internal static void CheckTheme(string? theme)
    {
        if (theme is not null && FilmThemes.Find(theme) is null)
        {
            throw AgentException.Say("unknown-theme", ("theme", Untrusted.Text(theme)), ("known", string.Join(", ", FilmThemes.All.Select(t => t.Id))));
        }
    }

    internal static void CheckPicture(string shape, string resolution)
    {
        try
        {
            _ = new OutputSettings().WithResolution(resolution);
        }
        catch (ArgumentException ex)
        {
            throw new AgentException("invalid-arguments", ex.Message);
        }

        if (!CanvasAspects.TryParse(shape, out _, out _))
        {
            throw AgentException.Say("unknown-option", ("name", "shape"), ("value", Untrusted.Text(shape)), ("known", string.Join(", ", CanvasAspects.All.Select(a => a.Name))));
        }
    }

    /// <summary>The files of songs of Muninn's own music.</summary>
    internal static IReadOnlyDictionary<string, string> OwnMusic(IReadOnlyList<string> ids)
    {
        var library = new AudioLibrary();
        return ids.Distinct().Select(id => library.Find(id) is { Kind: "music" } song ? song : throw AgentException.Say("unknown-song", ("song", Untrusted.Text(id)))).ToDictionary(library.FilePath, song => song.Id);
    }

    internal static bool IsMedia(FoundFile file)
    {
        return MediaProbe.IsPhoto(file.Path) || MediaProbe.IsVideo(file.Path);
    }

    /// <param name="clocks">The clocks of the phones the photos come from.</param>
    internal static async Task<AgentReply> CreateAsync(AgentContext context, NewFilmArgs args, FolderContents contents, DeviceClockSet? clocks, CancellationToken ct)
    {
        var real = Stage(context.Files, contents, Path.Combine(context.Job!.Work, "media"), out var folder);
        var theme = args.Theme is null ? null : FilmThemes.Find(args.Theme);
        var own = OwnMusic(args.MuninnMusic);
        var songs = args.Music.Select(m => m.Value).Concat(own.Keys).ToList();
        var log = new List<string>();
        var request = new AutoRequest
        {
            MediaFolder = folder,
            Songs = songs,
            Style = theme?.Style ?? args.Pace.ToString().ToLowerInvariant(),
            Theme = args.Theme,
            Seed = args.Seed,
            Timing = new Timing { PhotoSeconds = Fixed(args.PhotoSeconds), TransitionSeconds = Fixed(args.TransitionSeconds) },
            Intro = args.Intro ? "auto" : "off",
            Name = Untrusted.Text(args.Title),
            IntroTitle = Untrusted.Text(args.Title),
            Resolution = args.Resolution,
            Aspect = args.Shape,
            TargetDuration = args.DurationSeconds,
            UseAi = args.UseAi == UseAi.Auto,
            MotionPhotos = args.MotionPhotos,
            PairPortraits = args.Pairs,
            Depth3dAuto = args.Depth,
            FollowSongStructure = args.SongStructure,
            Credits = args.Credits,
            DeviceClocks = clocks is null ? null : Moved(clocks, contents, real),
            AiCache = Path.Combine(context.Settings.CacheDir, "analysis"),
            CacheDir = context.Settings.CacheDir,
        };
        var result = await AutoMontage.BuildWithReportAsync(request, p => context.Progress(new JobProgress(p.Stage, p.Done, p.Total)), line =>
        {
            lock (log)
            {
                log.Add(line);
            }

            // the agent is told that a file could not be used, and only the log of the job says why
            Console.Error.WriteLine(line);
        }, ct).ConfigureAwait(false);
        var made = args.WholeSongs ? await WholeSongsAsync(context, result.Project, songs, own, ct).ConfigureAwait(false) : result.Project;
        string Original(string path)
        {
            return real.GetValueOrDefault(path, path);
        }

        var film = await context.Films.CreateAsync(ProjectStore.MapPaths(made, Original), args.Out, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = FilmViews.Summary(film),
            left_out = film.Project.Films[0].Excluded
                .GroupBy(e => ExcludedReasons.Describe(e.Reasons.FirstOrDefault() ?? string.Empty) is var d ? d.Code : string.Empty)
                .Select(g => new { reason = g.Key, text = Out.Say(ExcludedReasons.Describe(g.First().Reasons.FirstOrDefault() ?? string.Empty).Text), files = g.Count() }),
            not_usable = result.Skipped.Count == 0 ? null : result.Skipped.Take(MostSkippedListed).Select(s => new { file = Path.GetFileName(s.File), why = Out.Say(AppMethods.SkippedMessage(s.Reason)) }),
            links_out_of_the_allowed_folders = contents.Outside > 0 ? contents.Outside : (int?)null,
            unusable_names = contents.Unusable > 0 ? contents.Unusable : (int?)null,
            ai = Ai(args, songs.Count > 0, log),
            notes = Notes(context, args, film),
        });
    }

    /// <summary>What was asked for and is not in the film, with how to get it. Null when all is there.</summary>
    private static IReadOnlyList<SentenceText>? Notes(AgentContext context, NewFilmArgs args, OpenFilm film)
    {
        var made = film.Project.Films[0];
        var seconds = FilmViews.Seconds(film.Project, made);
        var notes = new[]
        {
            args.Intro && made.Intro is not { Active: true } ? Out.Say(Loc.T("mcp.create.noOpening")) : null,
            args.DurationSeconds is { } asked && Math.Abs(seconds - asked) > Math.Max(3, asked * 0.03) ? Out.Say(Loc.T("mcp.create.otherLength", ("seconds", Math.Round(seconds)), ("asked", Math.Round(asked)))) : null,
            UnreadPlaces.Note(context.Files, made),
        }.OfType<SentenceText>().ToList();
        return notes.Count == 0 ? null : notes;
    }

    private static TimeSetting Fixed(double? seconds)
    {
        return seconds is { } s ? TimeSetting.Fixed(s) : TimeSetting.Auto;
    }

    /// <summary>The clocks, for the files where the director finds them.</summary>
    private static DeviceClockSet Moved(DeviceClockSet clocks, FolderContents contents, IReadOnlyDictionary<string, string> real)
    {
        var linkOf = real.GroupBy(r => r.Value).ToDictionary(g => g.Key, g => g.First().Key);
        var found = contents.Files.GroupBy(f => f.Path).ToDictionary(g => g.Key, g => g.First().Real);
        return new DeviceClockSet(clocks.All, clocks.Files.Where(f => found.TryGetValue(f.Path, out var r) && linkOf.ContainsKey(r)).Select(f => f with { Path = linkOf[found[f.Path]] }));
    }

    /// <summary>«Alargar la película hasta que acabe la música»: every song back to its end and the film fitted to them, as the app does.</summary>
    private static async Task<Project> WholeSongsAsync(AgentContext context, Project project, IReadOnlyList<string> songs, IReadOnlyDictionary<string, string> own, CancellationToken ct)
    {
        if (songs.Count == 0)
        {
            return project;
        }

        var infos = (await context.Engine.CallAsync("media.songs", new { files = songs }, null, ct).ConfigureAwait(false)).GetProperty("songs");
        var left = await context.Rules.QueryAsync("playlist.leftOut", new { project = Json(project), files = songs, infos }, ct).ConfigureAwait(false);
        var credited = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal);
        foreach (var file in left.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).Where(own.ContainsKey))
        {
            credited[file] = (await context.Engine.CallAsync("library.use", new { id = own[file] }, null, ct).ConfigureAwait(false)).GetProperty("song");
        }

        var whole = await context.Rules.QueryAsync("playlist.whole", new { project = Json(project), files = songs, infos, credited }, ct).ConfigureAwait(false);
        if (!whole.TryGetProperty("project", out var filled))
        {
            return project;
        }

        var fitted = await context.Engine.CallAsync("project.update", new { project = filled, includePlan = false, fitNow = true, newMusic = true }, null, ct).ConfigureAwait(false);
        return System.Text.Json.JsonSerializer.Deserialize<Project>(fitted.GetProperty("project"), RpcJson.Options)!;
    }

    private static System.Text.Json.JsonElement Json(Project project)
    {
        return System.Text.Json.JsonSerializer.SerializeToElement(project, RpcJson.Options);
    }

    /// <summary>Whether the AI took part. Without its models the film is made all the same, and the person should know.</summary>
    private static object Ai(NewFilmArgs args, bool music, IReadOnlyList<string> log)
    {
        if (args.UseAi == UseAi.Off)
        {
            return new { photos = false, beats = false, note = Out.Say(Loc.T("mcp.ai.off")) };
        }

        var photos = !log.Any(l => l.StartsWith("analysis models not available", StringComparison.Ordinal));
        var beats = music && !log.Any(l => l.StartsWith("beat model not available", StringComparison.Ordinal));
        return new { photos, beats, note = photos ? null : Out.Say(Loc.T("mcp.ai.notInstalled")) };
    }

    /// <summary>
    /// Puts the files of every folder under one, as links: the director reads a single folder. Only files the gate let through are there. Returns the real file
    /// of each link, for the film to name those.
    /// </summary>
    internal static Dictionary<string, string> Stage(AgentFiles files, FolderContents contents, string root, out string folder)
    {
        folder = root;
        var roots = contents.Files.Select(f => f.Root).Distinct().ToList();
        var real = new Dictionary<string, string>(StringComparer.Ordinal);
        // Google Takeout keeps the date and place of a photo in a .json beside it
        foreach (var file in contents.Files.Where(f => IsMedia(f) || f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            var link = Path.Combine(root, (roots.IndexOf(file.Root) + 1).ToString(CultureInfo.InvariantCulture), Path.GetRelativePath(file.Root, file.Path));
            files.Link(file.Real, link);
            real[link] = file.Real;
        }

        return real;
    }

    // ---- looking at it ----

    private static async Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = FilmViews.Summary(film),
            missing_files = MediaGuard.Missing(film.Project).Count is > 0 and var missing ? missing : (int?)null,
        });
    }

    // ---- its files ----

    /// <summary>More are only counted.</summary>
    private const int MostMissing = 100;

    private static async Task<AgentReply> MissingAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var bytes = (await context.Engine.CallAsync("project.mediaSize", new { project = film.Json }, null, ct).ConfigureAwait(false)).GetProperty("bytes").GetInt64();
        return new AgentReply(new { missing = Missing(film, null), missing_files = MediaGuard.Missing(film.Project).Count, all_files = MediaGuard.Count(film.Project), copy_with_media = ExportSizeEstimator.Format(bytes) });
    }

    /// <summary>A film names what it likes, and these files are not there to be used: a very long name is only text.</summary>
    private const int LongestMissing = 300;

    /// <param name="doubts">Why a file with the same name was not taken, by the path of the one that is missing.</param>
    private static List<object> Missing(OpenFilm film, IReadOnlyDictionary<string, string>? doubts)
    {
        return MediaGuard.Missing(film.Project).Take(MostMissing).Select(f => (object)new { file = Out.Path(f.Length <= LongestMissing ? f : Untrusted.Text(f, LongestMissing)), not_taken = doubts?.GetValueOrDefault(f) }).ToList();
    }

    private static async Task<AgentPlan> PlanFindAsync(AgentContext context, FindArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        return PictureSupport.Plan(film, async token =>
        {
            var reply = default(JsonElement);
            var edit = await context.Films.EditAsync(args.Film, args.Revision, async draft =>
                reply = await draft.EngineAsync("project.relink", project => new { project, folder = args.Folder, path = film.Path, includePlan = false, within = context.Paths.RealRoots() }, AreaTools.Follow(context), token).ConfigureAwait(false), token).ConfigureAwait(false);
            var doubts = reply.GetProperty("doubts").EnumerateObject().ToDictionary(d => d.Name, d => d.Value.GetString()!, StringComparer.Ordinal);
            return new AgentReply(new { edit.Changed, found = reply.GetProperty("relinked").GetInt32(), links_out_of_the_allowed_folders = reply.GetProperty("leftOut").GetInt32() is > 0 and var links ? links : (int?)null, missing = Missing(edit.Film, doubts), missing_files = MediaGuard.Missing(edit.Film.Project).Count, film = FilmViews.Summary(edit.Film) });
        });
    }

    private static async Task<AgentPlan> PlanCopyAsync(AgentContext context, CopyArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var size = await context.Engine.CallAsync("project.mediaSize", new { project = film.Json }, null, ct).ConfigureAwait(false);
        DiskSpace.Ensure(new[] { (args.Out.Value, size.GetProperty("bytes").GetInt64()) });
        return new AgentPlan(async token =>
        {
            var path = await AreaTools.MakeAsync(context, args.Out, part => context.Films.CopyWithMediaAsync(args.Film, part, AreaTools.Follow(context), token)).ConfigureAwait(false);
            return new AgentReply(new { path = Out.Path(path), bytes = context.Files.Length(path), size = ExportSizeEstimator.Format(context.Files.Length(path)), missing_files = MediaGuard.Missing(film.Project).Count is > 0 and var missing ? missing : (int?)null });
        }, Binding: $"{film.Handle} {film.Revision} {args.Out}");
    }

    private static async Task<AgentPlan> PlanPreviewAsync(AgentContext context, PreviewArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Rendering());
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        var view = film.View(args.Section);
        return new AgentPlan(token => PreviewAsync(context, args, view, film.Typed, token), Binding: $"{film.Handle} {film.Revision}");
    }

    private static async Task<AgentReply> PreviewAsync(AgentContext context, PreviewArgs args, Project film, TypedTexts typed, CancellationToken ct)
    {
        var pictures = await FramePainter.PaintAsync(context, film, "pages", new RenderOptions { OutputPath = "film", PreviewFrames = args.Frames }, ct).ConfigureAwait(false);
        var plan = PreviewBuilder.SourcePlan(film.Films[0], film.Output);
        var seconds = PreviewPicker.Pick(plan, args.Frames).Select(p => Math.Round(p.Frame / plan.Fps.Value, 1)).ToList();
        return await FramePainter.ReplyAsync(context, film, pictures, "film", !PaintedPlaces.InFilm(film, typed: typed), ct, seconds).ConfigureAwait(false);
    }

    // ---- saving over its file ----

    private static async Task<AgentPlan> PlanSaveAsync(AgentContext context, StepArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        FilmSessions.RequireSavable(film, args.Revision);
        return new AgentPlan(
            async token => new AgentReply(new { film = FilmViews.Summary(await context.Films.SaveAsync(args.Film, args.Revision, token).ConfigureAwait(false)) }),
            new[] { Question.Say("mcp.ask.save", ("title", Question.Name(film.Project.Name)), ("path", Question.Path(film.Path))), Question.Say("mcp.ask.overwrites") },
            $"{film.Handle} {film.Revision}",
            film.Path);
    }
}
