using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Muninn.Analysis.Erase.Video;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Server.Mcp.Areas;

/// <summary>
/// The tools of a video: speed, turning, cleaning, freezing, its own sound, hidden faces (also those of a photo), removals, chapters inside it and what follows
/// something that moves. The rules are in <c>app/src/agent/videoRules.ts</c>.
/// </summary>
internal static class VideoArea
{
    private const string SceneHelp = "The video, by its id in scene.list.";
    private const string AtHelp = "Moment, in seconds from the beginning of the scene as it is seen in the film.";
    private const string BoxHelp = "in the video as it is in its file, before Muninn turns or flips it.";

    public enum Ramp
    {
        None,
        End,
        Centre,
        Smooth,
    }

    public sealed record RampKeyArg
    {
        [Description("Where in the scene, 0 its beginning and 1 its end.")]
        [Range(0.0, 1.0)]
        public required double At { get; init; }

        [Description("Speed there: 0.25 is four times slower, 4 is four times faster.")]
        [Range(0.25, 16.0)]
        public required double Speed { get; init; }
    }

    public enum SlowQuality
    {
        Auto,
        Blend,
        Flow,
        Rife,
    }

    public enum Stabilize
    {
        Off,
        Soft,
        Normal,
        Strong,
    }

    public enum Denoise
    {
        Off,
        Light,
        Strong,
    }

    public sealed record SetArgs : FilmEditArgs
    {
        [Description("The videos to change, by their id in scene.list.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Scenes { get; init; }

        [Description("Speed, 0.25 to 16; 1 is normal. The same part of the video stays, so the scene gets longer or shorter. Faster than 4 it loses its own sound. Not with a ramp.")]
        [Range(0.25, 16.0)]
        public double? Speed { get; init; }

        [Description("A speed that changes along the scene: end speeds up at the end, centre slows down in the middle, smooth goes from slow to fast. none takes it away. A ramp loses the sound of the scene.")]
        public Ramp? Ramp { get; init; }

        [Description("A ramp of your own, instead of ramp: 2 to 4 points.")]
        [MinLength(2)]
        [MaxLength(4)]
        public IReadOnlyList<RampKeyArg>? RampKeys { get; init; }

        [Description("Plays it backwards.")]
        public bool? Reverse { get; init; }

        [Description("Shows only its first frame, still, for the whole scene. To stop at one moment and go on, video.freeze_frame.")]
        public bool? Freeze { get; init; }

        [Description("How slow motion makes the pictures in between: auto, blend (mixes them), flow (follows the movement) or rife (AI, needs the extra slow-motion).")]
        public SlowQuality? SlowQuality { get; init; }

        [Description("Takes the shake of the hand away. video.check says whether it shakes.")]
        public Stabilize? Stabilize { get; init; }

        [Description("Cleans the grain of a dark video.")]
        public Denoise? Denoise { get; init; }

        [Description("A quarter turn to the right or to the left, or half a turn, on top of how it is now.")]
        public LookArea.Turn? Turn { get; init; }

        [Description("Left and right change places.")]
        public bool? FlipHorizontal { get; init; }

        [Description("Top and bottom change places.")]
        public bool? FlipVertical { get; init; }
    }

    public record MomentArgs : FilmEditArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description(AtHelp)]
        [Range(0.0, 36000.0)]
        public required double At { get; init; }
    }

    public sealed record FreezeArgs : MomentArgs
    {
        [Description("How long it stays still, in seconds.")]
        [Range(0.5, 20.0)]
        public double Seconds { get; init; } = 2.5;
    }

    public sealed record SaveFrameArgs : FilmReadArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description(AtHelp)]
        [Range(0.0, 36000.0)]
        public required double At { get; init; }

        [Description("Name of the new .jpg in the output folder.")]
        [AgentPath(PathRole.NewFile, ".jpg")]
        public required CheckedPath Out { get; init; }
    }

    public enum SoundPreset
    {
        [JsonStringEnumMemberName("voices-only")]
        VoicesOnly,
        [JsonStringEnumMemberName("no-music")]
        NoMusic,
        [JsonStringEnumMemberName("no-noise")]
        NoNoise,
        Original,
    }

    public sealed record SoundArgs : FilmJobArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("The levels to start from. original leaves the sound as it was recorded.")]
        public SoundPreset? Preset { get; init; }

        [Description("Level of the voices, 0 to 1.5 (1 = as recorded).")]
        [Range(0.0, 1.5)]
        public double? Voices { get; init; }

        [Description("Level of the music that sounded there, 0 to 1.5.")]
        [Range(0.0, 1.5)]
        public double? Music { get; init; }

        [Description("Level of everything else, 0 to 1.5.")]
        [Range(0.0, 1.5)]
        public double? Noise { get; init; }
    }

    // ---- faces ----

    public enum FaceStyle
    {
        Blur,
        Pixelate,
        Block,
    }

    public enum FaceScope
    {
        All,
        Only,
        Except,
    }

    public sealed record FacesArgs : FilmJobArgs
    {
        [Description("The photo or video, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("false shows the faces again, and keeps what was chosen.")]
        public bool? Enabled { get; init; }

        [Description("blur, pixelate (squares) or block (a plain patch).")]
        public FaceStyle? Style { get; init; }

        [Description("0.1 (light) to 1 (nobody can be recognised). 0.8 if it is not given.")]
        [Range(0.1, 1.0)]
        public double? Strength { get; init; }

        [Description("Room around each face, 0 to 1 (1 = twice as big). 0.3 if it is not given.")]
        [Range(0.0, 1.0)]
        public double? Margin { get; init; }

        [Description("all hides everybody; only, just people; except, everybody but people.")]
        public FaceScope? Scope { get; init; }

        [Description("The people of the scope, from 1, as this action and video.view count them.")]
        public IReadOnlyList<int>? People { get; init; }

        [Description("Looks for the faces again, for instance after making the scene longer.")]
        public bool SearchAgain { get; init; }
    }

    public sealed record RegionArgs : FilmJobArgs
    {
        [Description("The photo or video, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("The place to hide, " + BoxHelp)]
        public required BoxArg Box { get; init; }

        [Description("Video: the moment it is there, in seconds from the beginning of the scene. It is followed forwards and backwards from it.")]
        [Range(0.0, 36000.0)]
        public double At { get; init; }
    }

    public enum FaceChange
    {
        Show,
        Hide,
        Remove,
    }

    public sealed record FaceChangeArgs : FilmEditArgs
    {
        [Description("The photo or video, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Which faces, from 1, as video.view counts them.")]
        [MinLength(1)]
        public required IReadOnlyList<int> Items { get; init; }

        [Description("show leaves it as it is (for something that is not a face); hide hides it again; remove takes away one added with video.hide_region.")]
        public required FaceChange Change { get; init; }
    }

    // ---- removals ----

    public sealed record MarkArg
    {
        [Description(AtHelp)]
        [Range(0.0, 36000.0)]
        public required double At { get; init; }

        [Description("Places inside the object (or outside it, with add false), " + BoxHelp + " The AI finds its outline.")]
        public IReadOnlyList<LookArea.ClickArg>? Points { get; init; }

        [Description("A box around the object, " + BoxHelp)]
        public BoxArg? Box { get; init; }
    }

    public sealed record EraseArgs : FilmJobArgs
    {
        [Description(SceneHelp + " 15 seconds at most.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("The object in one frame, which is followed through the scene. Mark it again in another where it changes much.")]
        [MinLength(1)]
        [MaxLength(12)]
        public required IReadOnlyList<MarkArg> Marks { get; init; }

        [Description("Margin around the object, in pixels of a video 832 wide.")]
        [Range(0, 60)]
        public int Grow { get; init; } = (int)VideoEraseSettings.DefaultGrow;
    }

    public enum EraseChange
    {
        On,
        Off,
        Remove,
        FillAgain,
    }

    public sealed record EraseChangeArgs : FilmJobArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Which removals, from 1, as video.view counts them. fill-again takes them all.")]
        public IReadOnlyList<int>? Items { get; init; }

        [Description("off leaves them out without losing them. fill-again does them for what the scene shows now, after changing its length or its beginning.")]
        public required EraseChange Change { get; init; }
    }

    // ---- chapters ----

    public sealed record ChapterAddArgs : MomentArgs
    {
        [Description("Its name (it gets a number if it is not given).")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(80)]
        public string? Title { get; init; }
    }

    public sealed record ChapterChangeArgs : FilmEditArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Which chapter of the video, from 1, as video.view counts them.")]
        [Range(1, 999)]
        public required int Chapter { get; init; }

        [Description("Its new name.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(80)]
        public string? Title { get; init; }

        [Description("Takes it away.")]
        public bool Remove { get; init; }
    }

    // ---- following ----

    public sealed record FollowArgs : FilmJobArgs
    {
        [Description("The text that follows it, by its id in text.view. Give this or layer.")]
        [AgentText]
        public string? Text { get; init; }

        [Description("The layer that follows it, by its id in layer.view.")]
        [AgentText]
        public string? Layer { get; init; }

        [Description(SceneHelp + " If the text or the layer is somewhere else, it moves to this scene.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description(AtHelp + " The object is followed from it, forwards and backwards.")]
        [Range(0.0, 36000.0)]
        public required double At { get; init; }

        [Description("The object at that moment, " + BoxHelp)]
        public required BoxArg Box { get; init; }
    }

    public sealed record FollowChangeArgs : FilmEditArgs
    {
        [Description("The text, by its id in text.view. Give this or layer.")]
        [AgentText]
        public string? Text { get; init; }

        [Description("The layer, by its id in layer.view.")]
        [AgentText]
        public string? Layer { get; init; }

        [Description("Stops following: it stays where it is.")]
        public bool Detach { get; init; }

        [Description("How much the movement is smoothed, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Smoothing { get; init; }

        [Description("Puts the path right at this moment, in seconds from the beginning of the scene, together with point.")]
        [Range(0.0, 36000.0)]
        public double? At { get; init; }

        [Description("Where the object really is then, " + BoxHelp)]
        public PointArg? Point { get; init; }
    }

    public sealed record SceneArgs : FilmReadArgs
    {
        [Description("The video, by its id in scene.list (a photo, for its hidden faces).")]
        [AgentText]
        public required string Scene { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("video.options", "Lists the ready speed ramps and sound levels, and what this computer can do with videos.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<SceneArgs>("video.view", "Says how a video is: speed, turns, sound, hidden faces, removals, chapters inside it and what follows something of it, numbered for the other actions.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<SceneArgs>("video.check", "Measures whether a video shakes, and says how long its file is.", AgentEffect.Reads, CheckAsync);
        yield return AgentAction.Create<SetArgs>("video.set", "Changes the speed of videos, their direction, stabilisation, noise and turns. Only what is given changes.", AgentEffect.Edits, SetAsync);
        yield return AgentAction.Create<FreezeArgs>("video.freeze_frame", "Stops the picture at a moment for some seconds: cuts the video there and puts a photo of that frame in between.", AgentEffect.Edits, FreezeAsync);
        yield return AgentAction.Create<SaveFrameArgs>("video.save_frame", "Saves a frame of a video as a photo in the output folder, without the texts and layers of the film. export.picture saves a moment of the film.", AgentEffect.MakesFiles, SaveFrameAsync);
        yield return AgentAction.Planned<SoundArgs>("video.separate_sound", "Sets apart the voices, the music and the noise of the own sound of a video, and gives each a level.", AgentEffect.Edits, longJob: true, PlanSoundAsync);
        yield return AgentAction.Planned<FacesArgs>("video.hide_faces", "Finds the faces of a video or a photo and hides them, following each one: all, only some people, or everybody but them.", AgentEffect.Edits, longJob: true, PlanFacesAsync);
        yield return AgentAction.Planned<RegionArgs>("video.hide_region", "Hides a place of a video or a photo that is not found as a face (a number plate, a face from behind) and follows it. The faces of the scene are hidden too, unless video.hide_faces chose some; it needs the extra faces to check them when the film is made. To hide only the place, or without the extra: layer.add with blur, and video.follow.", AgentEffect.Edits, longJob: true, PlanRegionAsync);
        yield return AgentAction.Edit<FaceChangeArgs>("video.face_change", "Shows or hides one of the faces found, or takes away a place added by hand.");
        yield return AgentAction.Planned<EraseArgs>("video.erase", "Takes an object out of a video and fills what was behind. Slow, and its optional extra is not for commercial use, so the person allows it in the configuration.", AgentEffect.Edits, longJob: true, PlanEraseAsync, setting: AgentSetting.VideoErase);
        yield return AgentAction.Planned<EraseChangeArgs>("video.erase_change", "Switches removals of video.erase on or off, takes them away or does them again.", AgentEffect.Edits, longJob: true, PlanEraseChangeAsync, setting: AgentSetting.VideoErase);
        yield return AgentAction.Edit<ChapterAddArgs>("video.chapter_add", "Puts a chapter inside a video. It is a chapter of the film and of the menu of its disc.");
        yield return AgentAction.Edit<ChapterChangeArgs>("video.chapter_change", "Renames a chapter inside a video, or takes it away. Give title or remove.");
        yield return AgentAction.Planned<FollowArgs>("video.follow", "Makes a text or a layer follow something that moves in a video.", AgentEffect.Edits, longJob: true, PlanFollowAsync);
        yield return AgentAction.Edit<FollowChangeArgs>("video.follow_change", "Puts right the path that a text or a layer follows, smooths it, or stops following.");
    }

    // ---- looking ----

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        return new AgentReply(new
        {
            options = await PictureSupport.ReadAsync<VideoOptions>(context, "video.options", null, null, args, ct).ConfigureAwait(false),
            can_stabilize = FfmpegCapabilities.CanStabilize,
            extras = PictureSupport.Extras(ModelFeatures.SlowMotion, ModelFeatures.SoundSeparation, ModelFeatures.Faces),
            removals = new
            {
                switched_on = context.Settings.Allows(AgentSetting.VideoErase),
                needs_extra = ModelFeatures.EraseSelect,
                installed = PictureSupport.Has(ModelFeatures.EraseSelect),
                // without it the background comes only from other frames of the video
                fills_what_no_frame_shows = VideoErasePack.Installed,
                licence = Out.Say(VideoErasePack.LicenceNote),
                most_seconds = VideoEraseSettings.MaxSeconds,
            },
        });
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, SceneArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        return new AgentReply(new { film = film.Handle, film.Revision, view = await PictureSupport.ReadAsync<VideoView>(context, "video.view", film, args.Section, new { args.Scene }, ct).ConfigureAwait(false), names_hidden = PictureSupport.NamesHidden(context, PictureSupport.Scene(film, args.Section, args.Scene).ChapterMarks is { Count: > 0 }) });
    }

    private static async Task<AgentReply> CheckAsync(AgentContext context, SceneArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var clip = PictureSupport.Video(context, await context.OpenAsync(args.Film, ct).ConfigureAwait(false), args.Section, args.Scene);
        var shake = await context.Engine.CallAsync("video.shake", new { path = clip.Source, @in = clip.In, seconds = 12 }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            scene = clip.Id,
            file_seconds = Math.Round(await LengthAsync(context, clip, ct).ConfigureAwait(false), 2),
            shaky = shake.GetProperty("shaky").GetBoolean(),
            shake = shake.GetProperty("shake").GetDouble(),
        });
    }

    private static async Task<double> LengthAsync(AgentContext context, Clip clip, CancellationToken ct)
    {
        var info = await context.Engine.CallAsync("media.info", new { path = clip.Source }, null, ct).ConfigureAwait(false);
        return info.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
    }

    // ---- changing ----

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        if (args.SlowQuality == SlowQuality.Rife)
        {
            PictureSupport.RequireModels(ModelFeatures.SlowMotion);
        }

        if (args.Stabilize is not null and not Stabilize.Off && !FfmpegCapabilities.CanStabilize)
        {
            throw AgentException.Say("no-stabilizer");
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var lengths = new List<object>();
        if (args.Speed is not null || args.Ramp is not null || args.RampKeys is not null)
        {
            foreach (var clip in args.Scenes.Distinct().Select(id => PictureSupport.Video(context, film, args.Section, id)))
            {
                lengths.Add(new { scene = clip.Id, seconds = await LengthAsync(context, clip, ct).ConfigureAwait(false) });
            }
        }

        return await PictureSupport.EditAsync(
            context,
            args.Film,
            args.Revision,
            args.Section,
            "video.set",
            new { args.Scenes, args.Speed, args.Ramp, args.RampKeys, args.Reverse, args.Freeze, args.SlowQuality, args.Stabilize, args.Denoise, args.Turn, args.FlipHorizontal, args.FlipVertical, lengths },
            ct,
            edited => args.Scenes.Distinct().Select(id => new { scene = id, seconds = Math.Round(PictureSupport.Scene(edited, args.Section, id).Duration, 2) })).ConfigureAwait(false);
    }

    private static void RequireMoment(Clip clip, double at)
    {
        if (at > clip.Duration + 0.001)
        {
            throw AgentException.Say("outside-scene", ("scene", Untrusted.Text(clip.Id)), ("seconds", Math.Round(clip.Duration, 2)));
        }
    }

    private static async Task<AgentReply> FreezeAsync(AgentContext context, FreezeArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        RequireMoment(clip, args.At);
        var still = await context.Engine.CallAsync("video.still", new { project = film.View(args.Section), clipId = clip.Id, at = args.At, forFilm = true }, null, ct).ConfigureAwait(false);
        var before = film.Section(args.Section).Tracks.Visual.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "video.freeze_frame", new { args.Scene, args.At, args.Seconds, still }, ct, edited => new
        {
            new_scenes = edited.Section(args.Section).Tracks.Visual.Where(c => !before.Contains(c.Id)).Select(c => new { scene = c.Id, c.Kind, seconds = Math.Round(c.Duration, 2) }),
        }).ConfigureAwait(false);
    }

    private static async Task<AgentReply> SaveFrameAsync(AgentContext context, SaveFrameArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        RequireMoment(clip, args.At);
        var still = await context.Engine.CallAsync("video.still", new { project = film.View(args.Section), clipId = clip.Id, at = args.At, @out = args.Out.Value }, null, ct).ConfigureAwait(false);
        // the video itself, without the texts and the maps of the film
        return AreaTools.Pictured(context, args.Out, "image/jpeg", noPlaces: true, new { width = still.GetProperty("width").GetInt32(), height = still.GetProperty("height").GetInt32() });
    }

    private static async Task<AgentPlan> PlanSoundAsync(AgentContext context, SoundArgs args, CancellationToken ct)
    {
        if (args.Preset is null && args.Voices is null && args.Music is null && args.Noise is null)
        {
            throw AgentException.Say("one-of", ("fields", "preset, voices, music, noise"));
        }

        var original = args is { Preset: SoundPreset.Original, Voices: null, Music: null, Noise: null };
        if (!original)
        {
            PictureSupport.RequireModels(ModelFeatures.SoundSeparation);
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        if (!original && (!clip.HasAudio || VideoFx.AudioFilter(clip) is null))
        {
            throw AgentException.Say("no-own-sound", ("scene", Untrusted.Text(clip.Id)));
        }

        return PictureSupport.Plan(film, async token =>
        {
            if (!original)
            {
                // done now, so that a preview or the film finds it ready
                await PictureSupport.CallAsync(context, "sound.separate", new { clip }, token).ConfigureAwait(false);
            }

            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "video.separate_sound", new { args.Scene, args.Preset, args.Voices, args.Music, args.Noise }, token).ConfigureAwait(false);
        });
    }

    // ---- faces ----

    private static Clip PhotoOrVideo(AgentContext context, OpenFilm film, int? section, string scene)
    {
        return PictureSupport.Scene(film, section, scene).Kind == ClipKind.Photo ? PictureSupport.Photo(context, film, section, scene) : PictureSupport.Video(context, film, section, scene);
    }

    private static async Task<AgentPlan> PlanFacesAsync(AgentContext context, FacesArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PhotoOrVideo(context, film, args.Section, args.Scene);
        var search = args.Enabled != false && (args.SearchAgain || clip.FaceBlur?.Analysis is null);
        if (search)
        {
            PictureSupport.RequireModels(ModelFeatures.Faces);
        }

        return PictureSupport.Plan(film, async token =>
        {
            JsonElement? found = null;
            var tiles = new List<string>();
            if (search)
            {
                var wanted = await context.Films.ReadAsync("video.faces_wanted", film, args.Section, new { args.Scene }, token).ConfigureAwait(false);
                var reply = await PictureSupport.CallAsync(context, "faceblur.analyze", new { project = wanted.GetProperty("project"), clipId = clip.Id }, token).ConfigureAwait(false);
                found = reply.GetProperty("spec");
                tiles = reply.GetProperty("people").EnumerateArray().Select(p => p.Str("thumb")).OfType<string>().ToList();
            }

            var edit = await context.Films.EditAsync(args.Film, args.Revision, args.Section, "video.hide_faces", JsonSerializer.SerializeToElement(new { args.Scene, args.Enabled, args.Style, args.Strength, args.Margin, args.Scope, args.People, found }, AgentJson.Rule), token).ConfigureAwait(false);
            var faces = (await PictureSupport.ReadAsync<VideoView>(context, "video.view", edit.Film, args.Section, new { args.Scene }, token).ConfigureAwait(false)).Faces;
            var people = faces?.People?.Count ?? 0;
            var pictures = context.Settings.Allows(AgentSetting.Previews) && people > 0 && tiles.Count >= people ? await FaceSheetAsync(context, tiles.Take(people).ToList(), token).ConfigureAwait(false) : null;
            return new AgentReply(new { edit.Changed, result = new { faces, people_picture = Out.Path(pictures) }, also = FilmViews.Also(edit), film = FilmViews.Summary(edit.Film) }, pictures is null ? null : new[] { new AgentImage(pictures, "image/jpeg", NoPlaces: true) });
        });
    }

    /// <summary>The people found, in the order they are counted, to choose some by sight. Made only when the person lets the agent see pictures.</summary>
    private static async Task<string> FaceSheetAsync(AgentContext context, IReadOnlyList<string> thumbs, CancellationToken ct)
    {
        var folder = Path.Combine(context.Job!.Work, "people");
        var pictures = new List<string>();
        foreach (var thumb in thumbs)
        {
            pictures.Add(Path.Combine(folder, $"{pictures.Count + 1}.jpg"));
            await context.Files.WriteAsync(pictures[^1], Convert.FromBase64String(thumb[(thumb.IndexOf(',', StringComparison.Ordinal) + 1)..]), ct).ConfigureAwait(false);
        }

        return await AreaTools.SheetAsync(context, pictures, "people", ct, 240, 240).ConfigureAwait(false);
    }

    private static async Task<AgentPlan> PlanRegionAsync(AgentContext context, RegionArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PhotoOrVideo(context, film, args.Section, args.Scene);
        RequireBox(args.Box);
        if (clip.Kind == ClipKind.Video)
        {
            RequireMoment(clip, args.At);
        }

        if (Muninn.Analysis.Faces.FaceBlurWorkflow.NeedsAnalysis(clip with { FaceBlur = (clip.FaceBlur ?? new FaceBlurSpec()) with { Enabled = true } }))
        {
            // a film that hides something looks for the faces before it is painted, and without the models it could not be made at all
            PictureSupport.RequireModels(ModelFeatures.Faces);
        }

        return PictureSupport.Plan(film, async token =>
        {
            var at = clip.Kind == ClipKind.Video ? VideoFx.SourceTimeAt(clip, args.At) : 0;
            var reply = await PictureSupport.CallAsync(context, "faceblur.addRegion", new { project = film.View(args.Section), clipId = clip.Id, at, box = Box(args.Box) }, token).ConfigureAwait(false);
            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "video.hide_region", new { scene = clip.Id, spec = reply.GetProperty("spec") }, token).ConfigureAwait(false);
        });
    }

    private static void RequireBox(BoxArg box)
    {
        if (box.W < 0.01 || box.H < 0.01 || box.X + box.W > 1.0001 || box.Y + box.H > 1.0001)
        {
            throw AgentException.Say("outside-picture", ("what", "box"));
        }
    }

    private static object Box(BoxArg box)
    {
        return new { x = box.X, y = box.Y, w = box.W, h = box.H };
    }

    // ---- removals ----

    private static async Task<AgentPlan> PlanEraseAsync(AgentContext context, EraseArgs args, CancellationToken ct)
    {
        foreach (var mark in args.Marks)
        {
            if (mark.Points is not { Count: > 0 } && mark.Box is null)
            {
                throw AgentException.Say("one-of", ("fields", "points, box"));
            }
        }

        PictureSupport.RequireModels(ModelFeatures.EraseSelect);
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        if (clip.Duration * VideoFx.SpeedOf(clip) > VideoEraseSettings.MaxSeconds + 0.3)
        {
            throw AgentException.Say("scene-too-long", ("scene", Untrusted.Text(clip.Id)), ("seconds", VideoEraseSettings.MaxSeconds));
        }

        foreach (var mark in args.Marks)
        {
            RequireMoment(clip, mark.At);
        }

        return PictureSupport.Plan(film, async token =>
        {
            var keys = new List<object>();
            foreach (var mark in args.Marks)
            {
                var time = VideoFx.SourceTimeAt(clip, mark.At);
                var found = await PictureSupport.CallAsync(context, "videoErase.select", new { source = clip.Source, time, points = mark.Points?.Select(p => new { x = p.X, y = p.Y, add = p.Add }), box = mark.Box is { } b ? Box(b) : null }, token).ConfigureAwait(false);
                if (found.GetProperty("coverage").GetDouble() <= 0)
                {
                    throw AgentException.Say("nothing-found", ("what", $"marks at {mark.At}"));
                }

                keys.Add(new { t = time, maskWidth = found.GetProperty("width"), maskHeight = found.GetProperty("height"), mask = found.GetProperty("mask") });
            }

            return await FillAsync(context, args, clip, new { args.Scene, keys, args.Grow }, token).ConfigureAwait(false);
        });
    }

    private static async Task<AgentPlan> PlanEraseChangeAsync(AgentContext context, EraseChangeArgs args, CancellationToken ct)
    {
        if (args.Change != EraseChange.FillAgain && args.Items is not { Count: > 0 })
        {
            throw AgentException.Say("one-of", ("fields", "items"));
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        var change = new { args.Scene, args.Items, args.Change };
        if ((await context.Films.ReadAsync("video.next_erases", film, args.Section, change, ct).ConfigureAwait(false)).GetProperty("active").GetInt32() > 0)
        {
            PictureSupport.RequireModels(ModelFeatures.EraseSelect);
        }

        return PictureSupport.Plan(film, token => FillAsync(context, args, clip, change, token));
    }

    /// <summary>Fills the removals and only then puts them in the film, as the panel does: the film finds the file already made.</summary>
    private static async Task<AgentReply> FillAsync(AgentContext context, FilmJobArgs args, Clip clip, object change, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var next = await context.Films.ReadAsync("video.next_erases", film, args.Section, change, ct).ConfigureAwait(false);
        string? warning = null;
        if (next.GetProperty("active").GetInt32() > 0)
        {
            var filled = await PictureSupport.CallAsync(context, "videoErase.run", new { source = clip.Source, removals = next.GetProperty("removals") }, ct).ConfigureAwait(false);
            warning = filled.Str("warning");
        }

        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "video.erase", new { scene = clip.Id, removals = next.GetProperty("removals") }, ct, told: new { warning }).ConfigureAwait(false);
    }

    // ---- following ----

    private static async Task<AgentPlan> PlanFollowAsync(AgentContext context, FollowArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        RequireBox(args.Box);
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var clip = PictureSupport.Video(context, film, args.Section, args.Scene);
        RequireMoment(clip, args.At);
        var section = film.Section(args.Section);
        if (args.Text is null == args.Layer is null)
        {
            throw AgentException.Say("one-of", ("fields", "text, layer"));
        }

        if (args.Text is not null && section.TextItems.All(t => t.Id != args.Text))
        {
            throw AgentException.Say("no-text", ("text", Untrusted.Text(args.Text)));
        }

        if (args.Layer is not null && section.Overlays.All(o => o.Id != args.Layer))
        {
            throw AgentException.Say("no-layer", ("layer", Untrusted.Text(args.Layer)));
        }

        return PictureSupport.Plan(film, async token =>
        {
            var found = await PictureSupport.CallAsync(context, "track.start", new { project = film.View(args.Section), clipId = clip.Id, box = Box(args.Box), at = args.At }, token).ConfigureAwait(false);
            var track = found.GetProperty("track");
            var told = new { lost_after_seconds = !VideoFx.IsFrozen(clip) && track.TryGetProperty("lostAt", out var lost) && lost.ValueKind == JsonValueKind.Number ? Math.Round(lost.GetDouble() / VideoFx.SourceRate(clip), 1) : (double?)null };
            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "video.follow", new { args.Text, args.Layer, args.Scene, track }, token, told: told).ConfigureAwait(false);
        });
    }
}
