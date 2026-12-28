using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The scenes of a film: which there are, in what order, for how long, how the camera crosses them and how one gives way to the next.</summary>
internal static class SceneArea
{
    private const string PlaceHelp = "0 = left or top edge, 1 = right or bottom edge of the film's picture.";

    /// <summary>A photo that is looked at for the first time takes a moment, so what looks at many is a job.</summary>
    private const int MostScenes = 500;

    // ---- looking ----

    public sealed record ListArgs : FilmReadArgs
    {
        [Description("Only the scenes from this position, from 1. next_position of the last answer goes on where it ended.")]
        [Range(1, 1_000_000)]
        public int? FromPosition { get; init; }

        [Description("Only the scenes on screen after this second of the section.")]
        [Range(0.0, 1_000_000.0)]
        public double? FromSeconds { get; init; }

        [Description("Only the scenes on screen before this second of the section.")]
        [Range(0.0, 1_000_000.0)]
        public double? ToSeconds { get; init; }

        [Description("Only these scenes, by their id.")]
        [AgentText]
        [MinLength(1)]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("How many scenes at most, 1 to 200. 50 if it is not given.")]
        [Range(1, 200)]
        public int Most { get; init; } = 50;
    }

    public sealed record ViewArgs : FilmReadArgs
    {
        [Description("The scene, by its id in scene.list. <id>#pair is the right photo of a scene of two.")]
        [AgentText]
        public required string Scene { get; init; }
    }

    public sealed record PageArgs : FilmReadArgs
    {
        [Description("From which position, from 1.")]
        [Range(1, 1_000_000)]
        public int FromPosition { get; init; } = 1;

        [Description("How many at most, 1 to 200.")]
        [Range(1, 200)]
        public int Most { get; init; } = 50;
    }

    public enum SearchIn
    {
        All,
        Film,
        LeftOut,
    }

    public sealed record SearchArgs : FilmReadArgs
    {
        [Description("What is looked for, in English or Spanish: what is seen («beach», «a dog at sunset»), a date («august 2024», «10 june 2026»), a place («Lisbon») or a person of scene.people («person 2»).")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(200)]
        public required string Query { get; init; }

        [Description("Where: the photos of the film, the ones left out of it, or all.")]
        public SearchIn In { get; init; } = SearchIn.All;

        [Description("How many at most, 1 to 100, the best first.")]
        [Range(1, 100)]
        public int Most { get; init; } = 20;
    }

    public sealed record JobReadArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }
    }

    // ---- order and length ----

    public record ScenesArgs : FilmEditArgs
    {
        [Description(MontageSupport.ScenesHelp)]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Scenes { get; init; }
    }

    public record SceneArgs : FilmEditArgs
    {
        [Description("The scene, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }
    }

    public sealed record MoveArgs : ScenesArgs
    {
        [Description("The scene they go in front of. Without it they go to the end of the section. They keep the order they have in the film.")]
        [AgentText]
        public string? Before { get; init; }
    }

    public sealed record RemoveArgs : ScenesArgs
    {
        [Description("Voice, sounds and texts placed on a time of the film move up with what follows, unless this is true.")]
        public bool KeepTheRestInPlace { get; init; }
    }

    public sealed record CopyArgs : ScenesArgs
    {
        [Description("The scene the copies go after. Without it they go after the last one copied, or at the end of another section.")]
        [AgentText]
        public string? After { get; init; }

        [Description("The section the copies go to, from 1. The same one if it is not given.")]
        public int? ToSection { get; init; }
    }

    public sealed record SplitArgs : SceneArgs
    {
        [Description("Where to cut: seconds from the beginning of the scene (its start in scene.list).")]
        [Range(0.0, 36000.0)]
        public required double At { get; init; }
    }

    public sealed record LengthArgs : FilmEditArgs
    {
        [Description(MontageSupport.ScenesHelp + " Without it, all the photos of the section (videos keep theirs).")]
        [AgentText]
        [MinLength(1)]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("Seconds each one is seen, fixed: 1 to 60. Without it, the length is Muninn's choice again, which follows the music.")]
        [Range(1.0, 60.0)]
        public double? Seconds { get; init; }
    }

    public sealed record TrimArgs : SceneArgs
    {
        [Description("First second of the video that is shown.")]
        [Range(0.0, 360000.0)]
        public required double From { get; init; }

        [Description("Second of the video where the scene ends.")]
        [Range(0.0, 360000.0)]
        public required double To { get; init; }

        [Description("Voice, sounds and texts placed on a time of the film move with what follows, unless this is true.")]
        public bool KeepTheRestInPlace { get; init; }
    }

    // ---- adding ----

    public sealed record AddArgs : FilmJobArgs
    {
        [Description("Full paths of photos and videos, in an allowed folder.")]
        [AgentPath(PathRole.Picture)]
        public IReadOnlyList<CheckedPath>? Files { get; init; }

        [Description("Full paths of folders: everything in them goes in, except what cannot be read.")]
        [AgentPath(PathRole.InputFolder)]
        public IReadOnlyList<CheckedPath>? Folders { get; init; }
    }

    public sealed record BringBackArgs : FilmJobArgs
    {
        [Description("Which of the photos and videos left out, by their position in scene.left_out.")]
        [MinLength(1)]
        public required IReadOnlyList<int> Items { get; init; }
    }

    // ---- camera ----

    public enum CameraMove
    {
        Still,
        In,
        Out,
        PanRight,
        PanLeft,
        Rise,
        Fall,
        Pulse,
        Tour,
    }

    public enum Pace
    {
        Slow,
        Normal,
        Fast,
    }

    public sealed record CameraPointArg
    {
        [Description("Centre of what is seen, across. " + PlaceHelp)]
        [Range(0.0, 1.0)]
        public required double X { get; init; }

        [Description("Centre of what is seen, down. " + PlaceHelp)]
        [Range(0.0, 1.0)]
        public required double Y { get; init; }

        [Description("How much is seen: 1 = the whole picture, 0.5 = half of it (twice as big), 0.15 at least. It is moved in when it would go out of the picture.")]
        [Range(0.15, 1.0)]
        public required double Size { get; init; }

        [Description("Seconds the camera rests here, 0 to 3.")]
        [Range(0.0, 3.0)]
        public double? Hold { get; init; }

        [Description("How fast it comes here.")]
        public Pace? Speed { get; init; }
    }

    public sealed record CameraArgs : ScenesArgs
    {
        [Description("A ready-made move, or still. scene.options says what each one does.")]
        public CameraMove? Move { get; init; }

        [Description("Instead of a move: the places the camera goes through, in order.")]
        [MinLength(2)]
        [MaxLength(12)]
        public IReadOnlyList<CameraPointArg>? Points { get; init; }

        [Description("Gives each photo the length its move needs at a natural pace. It can go alone, for the move it has.")]
        public bool FitLength { get; init; }
    }

    public enum AimAt
    {
        Automatic,
        Faces,
    }

    public sealed record AutoCameraArgs : FilmJobArgs
    {
        [Description("The photos, by their id in scene.list; <id>#pair is the right photo of a scene of two.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(MostScenes)]
        public required IReadOnlyList<string> Scenes { get; init; }

        [Description("automatic is the move Muninn gives by itself. faces goes from one face to the next and ends on the whole picture; a photo without faces gets the automatic one.")]
        public required AimAt To { get; init; }

        [Description("Gives each photo the length its move needs at a natural pace.")]
        public bool FitLength { get; init; }
    }

    public enum WideShow
    {
        Pan,
        Sweep,
        Planet,
        Unfold,
        Off,
    }

    public sealed record PanoramaArgs : SceneArgs
    {
        [Description("pan crosses the picture from one end to the other; off shows it whole. For a photo of 360 degrees (its file says that it is one, and it is twice as wide as tall): sweep crosses it closer, planet makes it a little planet that turns, unfold opens the planet.")]
        public required WideShow Show { get; init; }

        [Description("pan and sweep: from right to left.")]
        public bool RightToLeft { get; init; }
    }

    public sealed record StitchArgs : FilmJobArgs
    {
        [Description("Two or more neighbouring photos that overlap, by their id: a group of scene.find_panoramas.")]
        [AgentText]
        [MinLength(2)]
        [MaxLength(30)]
        public required IReadOnlyList<string> Scenes { get; init; }
    }

    public enum PairChange
    {
        Join,
        Split,
        Swap,
    }

    public sealed record PairArgs : FilmJobArgs
    {
        [Description("The scene, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("join puts it side by side with the next one (two upright photos, in a film wider than tall); split makes two scenes of a scene of two; swap changes their sides.")]
        public required PairChange Change { get; init; }
    }

    public enum MotionShow
    {
        Still,
        Motion,
        MotionStill,
        AsTheFilm,
    }

    public sealed record MotionArgs : ScenesArgs
    {
        [Description("still shows the photo; motion plays its clip; motion-still plays it and stops on the photo; as-the-film does what settings.set says.")]
        public MotionShow? Show { get; init; }

        [Description("Whether the sound of the clip is heard.")]
        public bool? Sound { get; init; }

        [Description("How loud, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Volume { get; init; }

        [Description("Takes the shake out of the clip.")]
        public bool? Stabilize { get; init; }
    }

    public enum DepthMove
    {
        Orbit,
        Slide,
        Dolly,
    }

    public sealed record DepthArgs : ScenesArgs
    {
        [Description("false takes the 3D away.")]
        public bool On { get; init; } = true;

        [Description("How far the camera travels, 0 to 1. 0.5 if it was never set.")]
        [Range(0.0, 1.0)]
        public double? Amount { get; init; }

        [Description("orbit goes round, slide goes across, dolly goes in.")]
        public DepthMove? Motion { get; init; }
    }

    // ---- transitions, sound and opening ----

    public sealed record TransitionArgs : FilmEditArgs
    {
        [Description("The scenes whose transition to the next one changes, by their id. Without it, all of the section.")]
        [AgentText]
        [MinLength(1)]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("The transition, by its id in effect.list.")]
        [AgentText]
        [MaxLength(120)]
        public string? Transition { get; init; }

        [Description("Seconds it lasts, 0 to 3. 0 is a plain cut.")]
        [Range(0.0, 3.0)]
        public double? Seconds { get; init; }

        [Description("A different one at random for each, never the same as its neighbours.")]
        public bool Random { get; init; }

        [Description("With random: ids or families of effect.list that come out more often.")]
        [AgentText]
        [MaxLength(100)]
        public IReadOnlyList<string>? Prefer { get; init; }

        [Description("With random: ids or families of effect.list that never come out.")]
        [AgentText]
        [MaxLength(100)]
        public IReadOnlyList<string>? Never { get; init; }

        [Description("Instead of the others: every transition of the section becomes like the one after this scene.")]
        [AgentText]
        public string? LikeScene { get; init; }

        [Description("Muninn may change them again by itself (when the style or the music change).")]
        public bool Automatic { get; init; }
    }

    public sealed record VaryArgs : FilmEditArgs
    {
        [Description("The same number gives the same transitions. Any if it is not given.")]
        [Range(1, 1_000_000_000)]
        public int? Seed { get; init; }
    }

    public sealed record SoundArgs : ScenesArgs
    {
        [Description("How loud the sound of the video is, 0 (muted) to 1 (as filmed).")]
        [Range(0.0, 1.0)]
        public double? Volume { get; init; }

        [Description("How loud the music is while the video is on screen, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Music { get; init; }

        [Description("The music goes as settings.set says for all the videos.")]
        public bool MusicAsTheFilm { get; init; }
    }

    public sealed record OpeningArgs : FilmEditArgs
    {
        [Description("Whether the film opens with a slide with its title.")]
        public bool? Show { get; init; }

        [Description("The big line: a place or a title. Empty, it says the name of the film.")]
        [AgentText]
        [MaxLength(200)]
        public string? Title { get; init; }

        [Description("The small line, usually the date.")]
        [AgentText]
        [MaxLength(200)]
        public string? Subtitle { get; init; }

        [Description("The transition to the first scene, by its id in effect.list.")]
        [AgentText]
        [MaxLength(120)]
        public string? Transition { get; init; }

        [Description("Seconds the transition lasts, 0 to 3.")]
        [Range(0.0, 3.0)]
        public double? TransitionSeconds { get; init; }
    }

    // ---- best moments ----

    public sealed record FindMomentsArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("The video, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Seconds of video to keep in all, 3 to 20. As settings.view says if it is not given.")]
        [Range(3.0, 20.0)]
        public double? Seconds { get; init; }

        [Description("In how many pieces, 1 to 3.")]
        [Range(1, 3)]
        public int? Pieces { get; init; }
    }

    public sealed record PartArg
    {
        [Description("First second of the video.")]
        [Range(0.0, 360000.0)]
        public required double Start { get; init; }

        [Description("Last second of the video.")]
        [Range(0.0, 360000.0)]
        public required double End { get; init; }
    }

    public sealed record KeepMomentsArgs : SceneArgs
    {
        [Description("The parts of the video to keep, in order, usually those of scene.find_moments. Each one is a scene.")]
        [MinLength(1)]
        [MaxLength(12)]
        public required IReadOnlyList<PartArg> Parts { get; init; }
    }

    // ---- what the rules of the app answer ----

    private sealed record Row(int Position, string Id, double Start, double Seconds, bool? Fixed, string? Transition, double? TransitionSeconds);

    private sealed record Rows(int Count, int? Next, IReadOnlyList<Row> Scenes);

    private sealed record CameraPointView(double X, double Y, double Size, double? Hold, string? Speed);

    private sealed record CameraView(string Move, IReadOnlyList<CameraPointView>? Points);

    private sealed record MotionView(string Show, bool AsTheFilm, string? KeptStillBy, double ClipSeconds, bool HasSound, bool Sound, double Volume, bool Stabilize);

    private sealed record DepthView(bool On, double? Amount, string? Motion, bool? Automatic);

    private sealed record TransitionView(string Name, double Seconds, bool Fixed);

    private sealed record VideoPartView(double From, double? To, double Speed, bool HasSound, double? Volume, double Music, bool MusicAsTheFilm);

    private sealed record SceneDetail(CameraView? Camera, bool FixedLength, double? Shortest, string? Panorama, MotionView? Motion, DepthView? Depth, TransitionView? Transition, VideoPartView? Video, IReadOnlyList<string> Texts, IReadOnlyList<string> Layers, ToldView Why);

    private sealed record MoveView(string Id, string Name, string Does);

    private sealed record ToTrim(bool Auto, double Seconds, int Pieces, double LongerThan, IReadOnlyList<string> Videos);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<ListArgs>("scene.list", "The scenes of a section, one line each: position, id, file, second it begins, seconds it is seen and transition to the next one. By position, by seconds or by id; long films come in parts.", AgentEffect.Reads, ListAsync);
        yield return AgentAction.Create<ViewArgs>("scene.view", "Everything about one scene that is not its look: camera, length, transition, sound, part of the video shown, what hangs on it and why Muninn chose it.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<NoArgs>("scene.options", "The ready-made camera moves, with their names and what they do.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<PageArgs>("scene.left_out", "The photos and videos left out of the section, with the reason. scene.bring_back puts them in.", AgentEffect.Reads, LeftOutAsync);
        yield return AgentAction.Create<SearchArgs>("scene.search", "Finds photos of the section, and of those left out, by what they show, their date, who is in them or, if the person allowed the names of places, their place.", AgentEffect.Reads, SearchAsync);
        yield return AgentAction.Create<FilmReadArgs>("scene.people", "The people who appear in two or more photos of the section, by number. scene.search finds their photos.", AgentEffect.Reads, PeopleAsync);
        yield return AgentAction.Planned<JobReadArgs>("scene.prepare_search", "Looks at what there is in the photos added by hand, so that scene.search finds them by what they show.", AgentEffect.Reads, longJob: true, PlanPrepareAsync);

        yield return AgentAction.Create<MoveArgs>("scene.move", "Moves scenes, together, in front of another one or to the end.", AgentEffect.Edits, (c, a, ct) => MontageSupport.RuleAsync(c, a, "scene.move", ct));
        yield return AgentAction.Create<RemoveArgs>("scene.remove", "Takes scenes out of the film. They go to the ones left out (scene.left_out), so they can come back.", AgentEffect.Edits, (c, a, ct) => WithTimesAsync(c, a, a.KeepTheRestInPlace, "scene.remove", (_, ends) => new { a.Scenes, a.KeepTheRestInPlace, ends }, ct));
        yield return AgentAction.Create<CopyArgs>("scene.copy", "Copies scenes with their texts and layers, in the same section or in another one.", AgentEffect.Edits, (c, a, ct) => MontageSupport.ArrangeAsync(c, a, "scene.copy", ct));
        yield return AgentAction.Create<SplitArgs>("scene.split", "Cuts a photo or a video in two scenes. What hangs on it stays with the half it is on.", AgentEffect.Edits, (c, a, ct) => MontageSupport.RuleAsync(c, a, "scene.split", ct));
        yield return AgentAction.Create<LengthArgs>("scene.length", "Sets how long photos (and maps and collages) are seen, or gives the choice back to Muninn. In a film fitted to its music (music.fit) a fixed length can still change when scenes or songs are taken out later; without the fit it stays. For a video, scene.trim.", AgentEffect.Edits, (c, a, ct) => MontageSupport.RuleAsync(c, a, "scene.length", ct, film => a.Seconds is null ? null : MontageSupport.KeptFitted(film, a.Section)));
        yield return AgentAction.Create<TrimArgs>("scene.trim", "Chooses the part of a video that is shown.", AgentEffect.Edits, TrimAsync);

        yield return AgentAction.Planned<AddArgs>("scene.add_media", "Puts photos and videos in the section, each one in its place by date. Long videos are cut to their best moments if settings.view says so.", AgentEffect.Edits, longJob: true, PlanAddAsync);
        yield return AgentAction.Planned<BringBackArgs>("scene.bring_back", "Puts back photos and videos that were left out.", AgentEffect.Edits, longJob: true, PlanBringBackAsync);

        yield return AgentAction.Create<CameraArgs>("scene.camera", "Sets the camera move of photos and videos: still, a ready-made move or the places it goes through. For the faces or the automatic move, scene.auto_camera.", AgentEffect.Edits, CameraAsync);
        yield return AgentAction.Planned<AutoCameraArgs>("scene.auto_camera", "Gives photos the move that Muninn works out: the automatic one, or one that goes to the faces.", AgentEffect.Edits, longJob: true, PlanAutoCameraAsync);
        yield return AgentAction.Edit<PanoramaArgs>("scene.panorama", "Chooses how a very wide photo is shown: crossing it or whole.");
        yield return AgentAction.Planned<JobReadArgs>("scene.find_panoramas", "Finds neighbouring photos that overlap, taken to be joined in a panorama.", AgentEffect.Reads, longJob: true, PlanFindPanoramasAsync);
        yield return AgentAction.Planned<StitchArgs>("scene.join_panorama", "Joins photos that overlap in one wide picture, which takes the place of the first. The photos are left out of the film.", AgentEffect.Edits, longJob: true, PlanStitchAsync);
        yield return AgentAction.Planned<PairArgs>("scene.pair", "Two upright photos side by side in one scene: joins them, splits them or swaps them.", AgentEffect.Edits, longJob: true, PlanPairAsync);
        yield return AgentAction.Create<MotionArgs>("scene.motion", "For photos that a phone took with a short clip: plays the clip or not, with its sound or without it.", AgentEffect.Edits, (c, a, ct) => MontageSupport.RuleAsync(c, a, "scene.motion", ct));
        yield return AgentAction.Create<DepthArgs>("scene.depth", "Shows photos in 3D: what is in front moves against what is behind.", AgentEffect.Edits, DepthAsync);

        yield return AgentAction.Create<TransitionArgs>("scene.transition", "Changes how scenes give way to the next one: which transition, how long, a plain cut or some at random.", AgentEffect.Edits, TransitionAsync);
        yield return AgentAction.Create<VaryArgs>("scene.vary_transitions", "Has Muninn choose the transitions of the section again. Those chosen by hand stay.", AgentEffect.Edits, VaryAsync);
        yield return AgentAction.Edit<SoundArgs>("scene.sound", "Sets how loud videos are, and how loud the music is under them.");
        yield return AgentAction.Create<OpeningArgs>("scene.opening", "The slide the film opens with: its title, its small line and how it gives way to the first scene.", AgentEffect.Edits, OpeningAsync);

        yield return AgentAction.Planned<FindMomentsArgs>("scene.find_moments", "Finds the best seconds of a video, with a score and what is good about them. scene.keep_moments cuts the scene to them.", AgentEffect.Reads, longJob: true, PlanFindMomentsAsync);
        yield return AgentAction.Create<KeepMomentsArgs>("scene.keep_moments", "Cuts a video to the parts given. Several parts make several scenes, one after the other.", AgentEffect.Edits, KeepMomentsAsync);
    }

    // ---- looking ----

    private static async Task<AgentReply> ListAsync(AgentContext context, ListArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var section = film.Section(args.Section);
        var (starts, ends) = MontageSupport.Times(film.Project, section);
        var rows = await PictureSupport.ReadAsync<Rows>(context, "scene.list", film, args.Section, new { args.FromPosition, args.FromSeconds, args.ToSeconds, args.Scenes, args.Most, starts, ends }, ct).ConfigureAwait(false);
        var clips = section.Tracks.Visual;
        var taken = await TakenAsync(context, film, rows.Scenes.Select(r => clips[r.Position - 1]).ToList(), ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            section = film.Project.Films.IndexOf(section) + 1,
            duration_seconds = Math.Round(FilmViews.Seconds(film.Project, section), 1),
            scenes_in_section = clips.Count,
            scenes_found = rows.Count,
            next_position = rows.Next,
            scenes = rows.Scenes.Select((r, i) => new
            {
                r.Position,
                r.Id,
                clips[r.Position - 1].Kind,
                file = Path.GetFileName(clips[r.Position - 1].Source),
                taken_at = taken[i],
                // a diptych is one scene with two photos, and the right one has an id of its own for its look
                right_photo = clips[r.Position - 1].Pair is { } pair ? new { id = PairLayout.CompanionAsClip(clips[r.Position - 1]).Id, file = Path.GetFileName(pair.Source) } : null,
                start_seconds = r.Start,
                r.Seconds,
                fixed_length = r.Fixed,
                r.Transition,
                r.TransitionSeconds,
            }),
        });
    }

    /// <summary>When the photos and videos of some scenes were taken, in their order. The film knows it when it was made with the analysis; if not, their files.</summary>
    private static async Task<IReadOnlyList<DateTimeOffset?>> TakenAsync(AgentContext context, OpenFilm film, IReadOnlyList<Clip> clips, CancellationToken ct)
    {
        var taken = clips.Select(c => c.TakenAt).ToArray();
        var asked = Enumerable.Range(0, clips.Count).Where(i => taken[i] is null && clips[i].Kind is ClipKind.Photo or ClipKind.Video && context.Files.Exists(clips[i].Source)).ToList();
        if (asked.Count > 0)
        {
            foreach (var (at, date) in asked.Zip(await DatesAsync(context, film, asked.Select(i => clips[i].Source), ct).ConfigureAwait(false)))
            {
                taken[at] = date;
            }
        }

        return taken;
    }

    /// <summary>When some files were taken, as they say it: the time of a file is not that.</summary>
    private static async Task<IReadOnlyList<DateTimeOffset?>> DatesAsync(AgentContext context, OpenFilm film, IEnumerable<string> files, CancellationToken ct)
    {
        var reply = await context.Engine.CallAsync("media.dates", new { project = film.Json, files }, null, ct).ConfigureAwait(false);
        return reply.GetProperty("dates").EnumerateArray().Select(d => d.ValueKind == JsonValueKind.String ? d.GetDateTimeOffset() : (DateTimeOffset?)null).ToList();
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var clip = PictureSupport.Scene(film, args.Section, args.Scene);
        var said = await PictureSupport.ReadAsync<SceneDetail>(context, "scene.view", film, args.Section, new { args.Scene }, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            scene = clip.Id,
            clip.Kind,
            file = Out.Path(string.IsNullOrEmpty(clip.Source) ? null : clip.Source),
            width = clip.SourceWidth,
            height = clip.SourceHeight,
            taken_at = (await TakenAsync(context, film, new[] { clip }, ct).ConfigureAwait(false))[0],
            place = Out.Place(clip.Place?.Name),
            right_photo = clip.Pair is { } pair ? new { id = PairLayout.CompanionAsClip(clip).Id, file = Out.Path(pair.Source) } : null,
            said.FixedLength,
            shortest_seconds = said.Shortest,
            said.Camera,
            said.Panorama,
            in_motion = said.Motion,
            in_3d = said.Depth,
            said.Transition,
            said.Video,
            said.Texts,
            said.Layers,
            said.Why,
        });
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        return new AgentReply(new { camera_moves = await PictureSupport.ReadAsync<IReadOnlyList<MoveView>>(context, "scene.moves", null, null, args, ct).ConfigureAwait(false) });
    }

    private static async Task<AgentReply> LeftOutAsync(AgentContext context, PageArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var all = film.Section(args.Section).Excluded;
        var page = all.Skip(args.FromPosition - 1).Take(args.Most).ToList();
        var view = film.View(args.Section);
        var asked = view with { Films = new List<Film> { view.Films[0] with { Excluded = page } } };
        var items = (await context.Engine.CallAsync("project.excluded", new { project = asked }, null, ct).ConfigureAwait(false)).GetProperty("items");
        var taken = await DatesAsync(context, film, page.Select(e => e.Source), ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            left_out = all.Count,
            next_position = args.FromPosition - 1 + page.Count < all.Count ? args.FromPosition + page.Count : (int?)null,
            items = items.EnumerateArray().Select((item, i) => new
            {
                position = args.FromPosition + i,
                file = Out.Path(page[i].Source),
                page[i].Kind,
                reasons = item.GetProperty("reasons").EnumerateArray().Select(r => Out.Say(r.GetString())).ToList(),
                same_as = Path.GetFileName(item.Str("duplicateOf")),
                taken_at = taken[i],
            }),
        });
    }

    private static async Task<AgentReply> SearchAsync(AgentContext context, SearchArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var scope = args.In switch { SearchIn.Film => "film", SearchIn.LeftOut => "excluded", _ => "all" };
        var reply = await context.Engine.CallAsync("media.search", new { project = film.View(args.Section), query = args.Query, scope, places = context.Settings.Allows(AgentSetting.PlaceNames) }, null, ct).ConfigureAwait(false);
        var left = film.Section(args.Section).Excluded.Select((e, i) => (e.Source, Position: i + 1)).GroupBy(e => e.Source).ToDictionary(g => g.Key, g => g.First().Position, StringComparer.Ordinal);
        var seen = reply.GetProperty("contentSearch").GetBoolean();
        var matched = reply.GetProperty("filters").GetArrayLength() > 0;
        var words = reply.Str("english") is not null;
        // with nothing to look for, the engine gives every photo: that is no answer to what was asked
        var hits = seen || matched ? reply.GetProperty("hits").EnumerateArray().ToList() : new List<JsonElement>();
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            searched = reply.GetProperty("searched").GetInt32(),
            by_what_they_show = seen,
            note = seen || (matched && !words) ? null : MontageSupport.Say(matched ? "search-not-all" : words ? "search-nothing" : "search-no-words"),
            needs_extras = PictureSupport.Has(ModelFeatures.Search) && PictureSupport.Has(ModelFeatures.Photos) ? null : PictureSupport.Extras(ModelFeatures.Search, ModelFeatures.Photos),
            photos_found = hits.Count,
            photos = hits.Take(args.Most).Select(h => new
            {
                scene = h.Str("clipId"),
                left_out_position = h.Str("clipId") is null && left.TryGetValue(h.Str("source")!, out var at) ? at : (int?)null,
                file = Path.GetFileName(h.Str("source")),
                score = Number(h, "score"),
                taken_at = Date(h, "takenAt"),
                place = Out.Place(h.Str("place")),
                people = h.TryGetProperty("people", out var people) && people.ValueKind == JsonValueKind.Array ? people.EnumerateArray().Select(p => p.GetInt32()).ToList() : null,
            }),
        });
    }

    private static async Task<AgentReply> PeopleAsync(AgentContext context, FilmReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        PictureSupport.RequireModels(ModelFeatures.Faces);
        var reply = await context.Engine.CallAsync("media.people", new { project = film.View(args.Section) }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            people = reply.GetProperty("people").EnumerateArray().Select(p => new { person = p.GetProperty("number").GetInt32(), photos = p.GetProperty("photos").GetInt32(), seen_in = Path.GetFileName(p.Str("sample")) }),
        });
    }

    private static async Task<AgentPlan> PlanPrepareAsync(AgentContext context, JobReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        film.Section(args.Section);
        PictureSupport.RequireModels(ModelFeatures.Photos, ModelFeatures.Search);
        return PictureSupport.Plan(film, async work =>
        {
            var reply = await context.Engine.CallAsync("media.prepareSearch", new { project = film.View(args.Section) }, AreaTools.Follow(context, stage: "photos"), work).ConfigureAwait(false);
            return new AgentReply(new { prepared = reply.GetProperty("prepared").GetInt32(), cannot_be_read = reply.GetProperty("pending").GetInt32() });
        });
    }

    // ---- order and length ----

    private static Task<AgentReply> WithTimesAsync(AgentContext context, FilmEditArgs args, bool stay, string rule, Func<IReadOnlyList<object>, IReadOnlyList<object>, object> with, CancellationToken ct)
    {
        Film? was = null;
        return MontageSupport.EditAsync(context, args.Film, args.Revision, draft =>
        {
            if (stay && draft.Section(args.Section).TimedTo is { Arranged: true })
            {
                throw AgentException.Say("placed-follow-scenes");
            }

            was = draft.Film.Section(args.Section);
            var (starts, ends) = MontageSupport.Times(draft.Project, draft.Section(args.Section));
            return draft.RuleAsync(args.Section, rule, with(starts, ends), ct);
        }, ct, edited => SubtitlesStay(was!, edited.Section(args.Section)) ? new { note = MontageSupport.Say("subtitles-stay") } : null);
    }

    /// <summary>Whether voices or sounds went with the scenes and left behind subtitles that are heard with them or after: the editor never moves those.</summary>
    private static bool SubtitlesStay(Film was, Film now)
    {
        var starts = now.Tracks.Audio.SelectMany(t => t.Clips).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Start, StringComparer.Ordinal);
        var moved = was.Tracks.Audio.SelectMany(t => t.Clips).Where(c => starts.TryGetValue(c.Id, out var start) && Math.Abs(start - c.Start) >= 0.05).Select(c => c.Start).ToList();
        var cues = now.Subtitles?.Cues.ToDictionary(c => c.Id, c => c.Start, StringComparer.Ordinal);
        return moved.Count > 0 && cues is not null && was.Subtitles!.Cues.Any(c => c.End > moved.Min() && cues.TryGetValue(c.Id, out var start) && Math.Abs(start - c.Start) < 0.05);
    }

    private static Task<AgentReply> VaryAsync(AgentContext context, VaryArgs args, CancellationToken ct)
    {
        static List<string?> Chosen(Film section) => section.Tracks.Visual.Select(c => c.Transition?.Name).ToList();
        return MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            var before = Chosen(draft.Section(args.Section));
            await draft.RuleAsync(args.Section, "scene.vary_transitions", args, ct).ConfigureAwait(false);
            if (before.SequenceEqual(Chosen(draft.Section(args.Section))))
            {
                draft.Discard();
            }
        }, ct);
    }

    private static async Task<AgentReply> TrimAsync(AgentContext context, TrimArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var sourceSeconds = await SecondsOfAsync(context, PictureSupport.Video(context, film, args.Section, args.Scene).Source, ct).ConfigureAwait(false);
        return await WithTimesAsync(context, args, args.KeepTheRestInPlace, "scene.trim", (_, ends) => new { args.Scene, args.From, args.To, args.KeepTheRestInPlace, sourceSeconds, ends }, ct).ConfigureAwait(false);
    }

    private static async Task<double> SecondsOfAsync(AgentContext context, string video, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("media.info", new { path = video }, null, ct).ConfigureAwait(false)).GetProperty("duration").GetDouble();
    }

    // ---- adding ----

    private static async Task<AgentPlan> PlanAddAsync(AgentContext context, AddArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        film.Section(args.Section);
        Preflight.Require(Preflight.Media());
        var files = (args.Files ?? Array.Empty<CheckedPath>()).Select(f => f.Value).ToList();
        var folders = (args.Folders ?? Array.Empty<CheckedPath>()).Select(f => f.Value).Distinct().ToList();
        var contents = context.Paths.Contents(folders);
        var found = contents.Files.Select(f => f.Real).Where(f => MediaProbe.IsPhoto(f) || MediaProbe.IsVideo(f)).ToList();
        // a photo of an iPhone takes with it the clip beside it, which may be a link to somewhere else
        bool HasClipOutside(string file) => MediaProbe.IsPhoto(file) && LivePhotos.FindSibling(file) is { } clip && !context.Paths.MayLook(clip);
        if (files.FirstOrDefault(HasClipOutside) is { } photo)
        {
            throw AgentException.Say("clip-outside", ("path", Untrusted.Text(photo, 300)), ("argument", McpSettings.AllowArg));
        }

        var outside = found.Where(HasClipOutside).ToList();
        var inside = found.Except(outside).ToList();
        if (files.Count + found.Count == 0)
        {
            throw AgentException.Say(folders.Count == 0 ? "nothing-to-add" : "no-media");
        }

        // a file picked one by one that cannot be read stops everything; one of a folder is told and left out
        return PictureSupport.Plan(film, work => AddAsync(context, args, files, inside, work, outside: outside.Select(f => Path.GetFileName(f)!).ToList(), links: contents.Outside));
    }

    private static async Task<AgentPlan> PlanBringBackAsync(AgentContext context, BringBackArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var left = film.Section(args.Section).Excluded;
        var wrong = args.Items.FirstOrDefault(i => i < 1 || i > left.Count, -1);
        if (args.Items.Any(i => i < 1 || i > left.Count))
        {
            throw AgentException.Say("no-left-out", ("position", wrong), ("count", left.Count));
        }

        var files = args.Items.Select(i => left[i - 1].Source).Distinct(StringComparer.Ordinal).ToList();
        if (files.FirstOrDefault(f => !context.Files.Exists(f)) is { } missing)
        {
            throw AgentException.Say("file-missing", ("path", Untrusted.Text(missing, 300)));
        }

        Preflight.RequireSize(files);
        return PictureSupport.Plan(film, work => AddAsync(context, args, files, Array.Empty<string>(), work, cut: false));
    }

    private static Task<AgentReply> AddAsync(AgentContext context, FilmJobArgs args, IReadOnlyList<string> files, IReadOnlyList<string> fromFolders, CancellationToken ct, bool cut = true, IReadOnlyList<string>? outside = null, int links = 0)
    {
        var added = 0;
        var trimmed = new List<string>();
        var unreadable = new List<(string File, string Reason)>();
        return MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            var before = draft.Section(args.Section).Tracks.Visual.Select(c => c.Id).ToList();
            foreach (var (sources, skipUnusable) in new[] { (files, false), (fromFolders, true) }.Where(g => g.Item1.Count > 0))
            {
                var reply = await draft.EngineAsync(args.Section, "project.addMedia", project => new { project, sources, skipUnusable }, AreaTools.Follow(context, stage: "photos"), ct).ConfigureAwait(false);
                added += reply.GetProperty("added").GetInt32();
                unreadable.AddRange(reply.GetProperty("skipped").EnumerateArray().Select(s => (Path.GetFileName(s.Str("file")) ?? string.Empty, s.Str("message") ?? string.Empty)));
            }

            if (added == 0)
            {
                // what could not be read stays told below; the film is as it was
                draft.Discard();
                return;
            }

            if (cut)
            {
                trimmed.AddRange(await CutLongVideosAsync(context, draft, args.Section, before, ct).ConfigureAwait(false));
            }
        }, ct, _ => new
        {
            scenes_added = added,
            already_in_the_film = Math.Max(0, files.Concat(fromFolders).Distinct(StringComparer.Ordinal).Count() - added - unreadable.Count),
            cut_to_their_best_moments = trimmed.Count > 0 ? trimmed : null,
            left_out = unreadable.Take(100).Select(u => new { u.File, reason = Out.Say(u.Reason) }).Concat((outside ?? Array.Empty<string>()).Take(100).Select(f => new { File = f, reason = (SentenceText?)MontageSupport.Say("clip-outside") })),
            links_out_of_the_allowed_folders = links > 0 ? links : (int?)null,
        });
    }

    /// <summary>What the editor does after adding: the long videos stay with their best moments, if the section says so. One that cannot be measured stays whole.</summary>
    private static async Task<IReadOnlyList<string>> CutLongVideosAsync(AgentContext context, FilmDraft draft, int? section, IReadOnlyList<string> before, CancellationToken ct)
    {
        var wanted = ReadViews.To<ToTrim>(await draft.ReadAsync(section, "scene.to_trim", new { before }, ct).ConfigureAwait(false));
        if (!wanted.Auto || wanted.Videos.Count == 0)
        {
            return Array.Empty<string>();
        }

        var found = new List<object>();
        var ids = new List<string>();
        var clips = draft.Section(section).Tracks.Visual.ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var (id, done) in wanted.Videos.Select((id, i) => (id, i)))
        {
            context.Progress(new JobProgress("best-moments", done, wanted.Videos.Count));
            try
            {
                if (await SecondsOfAsync(context, clips[id].Source, ct).ConfigureAwait(false) <= wanted.LongerThan)
                {
                    continue;
                }

                var ranges = Ranges(await context.Engine.CallAsync("video.highlights", new { path = clips[id].Source, seconds = wanted.Seconds, pieces = wanted.Pieces }, null, ct).ConfigureAwait(false));
                if (ranges.Count > 0)
                {
                    found.Add(new { id, ranges = ranges.Select(r => new { start = r.Start, end = r.End }) });
                    ids.Add(id);
                }
            }
            catch (RpcException ex)
            {
                ServerLog.Write("agent: the best moments of a video could not be found", ex.Message);
            }
        }

        if (found.Count > 0)
        {
            await draft.RuleAsync(section, "scene.trim_added", new { found }, ct).ConfigureAwait(false);
        }

        return ids;
    }

    // ---- camera ----

    private static Task<AgentReply> CameraAsync(AgentContext context, CameraArgs args, CancellationToken ct)
    {
        if (args.Move is not null && args.Points is not null || args.Move is null && args.Points is null && !args.FitLength)
        {
            throw AgentException.Say("one-of", ("fields", "move, points"));
        }

        return PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "scene.camera", args, ct);
    }

    private static async Task<AgentPlan> PlanAutoCameraAsync(AgentContext context, AutoCameraArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photos = args.Scenes.Distinct(StringComparer.Ordinal).Select(id => PictureSupport.Photo(context, film, args.Section, id)).ToList();
        if (args.To == AimAt.Faces)
        {
            PictureSupport.RequireModels(ModelFeatures.Faces);
            if (photos.FirstOrDefault(c => c.Id.EndsWith("#pair", StringComparison.Ordinal) || c.Pair is not null) is { } half)
            {
                throw AgentException.Say("no-camera-in-pair", ("scene", Untrusted.Text(half.Id)));
            }
        }

        return PictureSupport.Plan(film, work => AutoCameraAsync(context, args, photos, work));
    }

    private static Task<AgentReply> AutoCameraAsync(AgentContext context, AutoCameraArgs args, IReadOnlyList<Clip> photos, CancellationToken ct)
    {
        var without = new List<string>();
        return MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            var output = draft.Project.Output;
            var faces = new List<object>();
            foreach (var (photo, done) in photos.Select((p, i) => (p, i)))
            {
                if (args.To == AimAt.Faces)
                {
                    context.Progress(new JobProgress("faces", done, photos.Count));
                    var fit = photo.Fit == FitMode.ContainBlur ? "contain-blur" : "cover";
                    var found = (await context.Engine.CallAsync("photo.faces", new { path = photo.Source, photo.SourceWidth, photo.SourceHeight, outputWidth = output.Width, outputHeight = output.Height, fit }, null, ct).ConfigureAwait(false)).GetProperty("faces");
                    if (found.GetArrayLength() > 0)
                    {
                        faces.Add(new { scene = photo.Id, faces = found });
                        continue;
                    }
                }

                without.Add(photo.Id);
            }

            if (without.Count > 0)
            {
                await draft.EngineAsync(args.Section, "photo.autoCamera", project => new { project, clipIds = without }, AreaTools.Follow(context, stage: "photos"), ct).ConfigureAwait(false);
            }

            await draft.RuleAsync(args.Section, "scene.camera", new { scenes = photos.Select(p => p.Id), move = "faces", faces, args.FitLength }, ct).ConfigureAwait(false);
        }, ct, _ => args.To == AimAt.Faces ? new { without_faces = without } : null);
    }

    private static async Task<AgentPlan> PlanFindPanoramasAsync(AgentContext context, JobReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        film.Section(args.Section);
        RequireStitcher();
        return PictureSupport.Plan(film, async work =>
        {
            var reply = await context.Engine.CallAsync("pano.detect", new { project = film.View(args.Section) }, null, work).ConfigureAwait(false);
            return new AgentReply(new { film = film.Handle, film.Revision, panoramas = reply.GetProperty("groups").EnumerateArray().Select(g => new { scenes = g.GetProperty("clipIds").EnumerateArray().Select(id => id.GetString()).ToList() }) });
        });
    }

    private static async Task<AgentPlan> PlanStitchAsync(AgentContext context, StitchArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clipIds = args.Scenes.Distinct(StringComparer.Ordinal).Select(id => PictureSupport.Photo(context, film, args.Section, id).Id).ToList();
        RequireStitcher();
        return PictureSupport.Plan(film, work => MontageSupport.EditAsync(context, args.Film, args.Revision, draft => draft.EngineAsync(args.Section, "pano.stitch", project => new { project, clipIds }, null, work), work));
    }

    private static void RequireStitcher()
    {
        if (!PanoramaStitcher.Available)
        {
            throw AgentException.Say("no-stitcher", ("dir", Path.Combine(Muninn.Core.Audio.AudioTools.Root(), "stitch-env")));
        }
    }

    private static async Task<AgentPlan> PlanPairAsync(AgentContext context, PairArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Photo(context, film, args.Section, args.Scene);
        if (args.Change == PairChange.Join ? !await PictureSupport.ReadAsync<bool>(context, "scene.can_join", film, args.Section, new { args.Scene }, ct).ConfigureAwait(false) : clip.Pair is null)
        {
            throw AgentException.Say(args.Change == PairChange.Join ? "cannot-pair" : "no-pair", ("scene", Untrusted.Text(clip.Id)));
        }

        var method = args.Change switch { PairChange.Join => "pair.join", PairChange.Split => "pair.split", _ => "pair.swap" };
        return PictureSupport.Plan(film, work => MontageSupport.EditAsync(context, args.Film, args.Revision, draft => draft.EngineAsync(args.Section, method, project => new { project, clipId = clip.Id }, AreaTools.Follow(context, stage: "photos"), work), work));
    }

    private static async Task<AgentReply> DepthAsync(AgentContext context, DepthArgs args, CancellationToken ct)
    {
        if (args.On)
        {
            PictureSupport.RequireModels(ModelFeatures.Depth3d);
        }

        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "scene.depth", args, ct).ConfigureAwait(false);
    }

    // ---- transitions and opening ----

    private static async Task<AgentReply> TransitionAsync(AgentContext context, TransitionArgs args, CancellationToken ct)
    {
        var said = new[] { args.Transition is not null, args.Random, args.LikeScene is not null }.Count(x => x);
        if (said > 1 || (args.LikeScene is not null && (args.Scenes is not null || args.Seconds is not null || args.Automatic)) || (said == 0 && args.Seconds is null && !args.Automatic))
        {
            throw AgentException.Say("one-of", ("fields", "name, random, like_scene, seconds, automatic"));
        }

        var list = (await context.Engine.CallAsync("transition.list", new { }, null, ct).ConfigureAwait(false)).GetProperty("transitions");
        foreach (var name in new[] { args.Transition }.Concat(args.Prefer ?? Array.Empty<string>()).Concat(args.Never ?? Array.Empty<string>()).OfType<string>())
        {
            RequireTransition(list, name, families: name != args.Transition);
        }

        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "scene.transition", new { args.Scenes, args.Transition, args.Seconds, args.Random, args.Prefer, args.Never, args.LikeScene, args.Automatic, list }, ct).ConfigureAwait(false);
    }

    /// <summary>The engine draws a plain dissolve for a name it does not know: said here, before.</summary>
    private static void RequireTransition(JsonElement list, string name, bool families = false)
    {
        if (!list.EnumerateArray().Any(t => t.Str("name") == name || (families && t.Str("family") == name)))
        {
            throw AgentException.Say("no-transition-called", ("name", Untrusted.Text(name)));
        }
    }

    private static async Task<AgentReply> OpeningAsync(AgentContext context, OpeningArgs args, CancellationToken ct)
    {
        if (args.Transition is not null)
        {
            RequireTransition((await context.Engine.CallAsync("transition.list", new { }, null, ct).ConfigureAwait(false)).GetProperty("transitions"), args.Transition);
        }

        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "scene.opening", args, ct).ConfigureAwait(false);
    }

    // ---- best moments ----

    private static async Task<AgentPlan> PlanFindMomentsAsync(AgentContext context, FindMomentsArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        var usual = await PictureSupport.ReadAsync<ToTrim>(context, "scene.to_trim", film, args.Section, new { before = Array.Empty<string>() }, ct).ConfigureAwait(false);
        return PictureSupport.Plan(film, async work =>
        {
            var reply = await context.Engine.CallAsync("video.highlights", new { path = clip.Source, seconds = args.Seconds ?? usual.Seconds, pieces = args.Pieces ?? usual.Pieces }, null, work).ConfigureAwait(false);
            return new AgentReply(new
            {
                scene = clip.Id,
                video_seconds = Number(reply, "duration"),
                parts = Ranges(reply).Select(r => new { start = Math.Round(r.Start, 2), end = Math.Round(r.End, 2), score = Math.Round(r.Score, 2), r.Reasons }),
            });
        });
    }

    private static async Task<AgentReply> KeepMomentsAsync(AgentContext context, KeepMomentsArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var seconds = await SecondsOfAsync(context, PictureSupport.Video(context, film, args.Section, args.Scene).Source, ct).ConfigureAwait(false);
        if (args.Parts.Any(p => p.End - p.Start < 0.5 || p.End > seconds + 0.05))
        {
            throw AgentException.Say("wrong-part", ("min", 0.5), ("max", Math.Round(seconds, 2)));
        }

        return await MontageSupport.EditAsync(context, args.Film, args.Revision, draft => draft.RuleAsync(args.Section, "scene.keep_moments", args, ct), ct).ConfigureAwait(false);
    }

    private static IReadOnlyList<(double Start, double End, double Score, IReadOnlyList<string> Reasons)> Ranges(JsonElement reply)
    {
        return reply.GetProperty("segments").EnumerateArray().Select(s => (s.GetProperty("start").GetDouble(), s.GetProperty("end").GetDouble(), s.GetProperty("score").GetDouble(), (IReadOnlyList<string>)s.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!).ToList())).ToList();
    }

    private static DateTimeOffset? Date(JsonElement value, string name)
    {
        return value.TryGetProperty(name, out var date) && date.ValueKind == JsonValueKind.String && date.TryGetDateTimeOffset(out var when) ? when : null;
    }

    private static double? Number(JsonElement value, string name)
    {
        return value.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number ? Math.Round(number.GetDouble(), 3) : null;
    }
}
