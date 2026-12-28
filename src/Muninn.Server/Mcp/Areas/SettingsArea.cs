using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What a film is like as a whole: its name, style, times and shape, and what Muninn does by itself.</summary>
internal static class SettingsArea
{
    public enum Pace
    {
        Soft,
        Travel,
        Energetic,
    }

    public enum MotionPhotos
    {
        Still,
        Motion,
        MotionStill,
    }

    public enum Misfit
    {
        Smart,
        Centre,
        Bands,
    }

    public sealed record LongVideosArg
    {
        [Description("Whether videos longer than 30 seconds are cut to their best moments when they are added.")]
        public bool? Cut { get; init; }

        [Description("Seconds kept of each one, 3 to 20.")]
        [Range(3, 20)]
        public int? Seconds { get; init; }

        [Description("In how many pieces, 1 to 3.")]
        [Range(1, 3)]
        public int? Pieces { get; init; }
    }

    public sealed record SetArgs : FilmEditArgs
    {
        [Description("The name of the whole film (a section is named with section.rename).")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(120)]
        public string? Title { get; init; }

        [Description("The style of the section, by its id in settings.options, or none. It sets pace, transitions, captions, opening, colour and map.")]
        [AgentText]
        [MaxLength(60)]
        public string? Theme { get; init; }

        [Description("How long photos are seen and what the transitions are like, when it is not what the theme says.")]
        public Pace? Pace { get; init; }

        [Description("The same seconds for every photo that has no length of its own, 1 to 12.")]
        [Range(1.0, 12.0)]
        public double? PhotoSeconds { get; init; }

        [Description("Photos last again what the music and the pace ask.")]
        public bool PhotoSecondsAutomatic { get; init; }

        [Description("Seconds of every transition, 0 to 3. 0 is a plain cut.")]
        [Range(0.0, 3.0)]
        public double? TransitionSeconds { get; init; }

        [Description("Transitions last again what the music and the pace ask.")]
        public bool TransitionSecondsAutomatic { get; init; }

        [Description("Photos that a phone took with a short clip: the photo, the clip, or the clip and then the photo.")]
        public MotionPhotos? MotionPhotos { get; init; }

        [Description("What happens to long videos that are added.")]
        public LongVideosArg? LongVideos { get; init; }
    }

    public sealed record ShapeArgs : FilmJobArgs
    {
        [Description("Shape of the picture of the whole film: 16:9, 9:16 (upright), 1:1, 4:5, 4:3 or 21:9.")]
        [AgentText]
        public string? Shape { get; init; }

        [Description("Photos and videos of another shape: smart fills the picture following who or what is in them, centre fills it with their middle, bands shows them whole over a blurred copy.")]
        public Misfit? Misfit { get; init; }
    }

    public sealed record AutomaticArgs : FilmJobArgs
    {
        [Description("Puts upright photos of the same moment two by two (only in films wider than tall). Off, it splits them.")]
        public bool? Pairs { get; init; }

        [Description("Shows in 3D the photos with something clear in front, one scene in four at most.")]
        public bool? Depth { get; init; }

        [Description("Cuts where the parts of each song change, and not only on the beat.")]
        public bool? SongStructure { get; init; }
    }

    private sealed record PairsView(bool On, bool Possible, int Scenes, int ClosePhotos, int Minutes);

    private sealed record DepthView(bool On, int Photos);

    private sealed record StructureView(bool On, bool Applies);

    private sealed record LongVideosView(bool Cut, double Seconds, int Pieces);

    private sealed record OpeningView(bool Shown, ToldView? Title, ToldView? Subtitle, string? Transition, double? TransitionSeconds);

    private sealed record SettingsView(string Pace, string? Theme, string Shape, string Misfit, double? PhotoSeconds, double? TransitionSeconds, PairsView Pairs, DepthView Depth, StructureView Structure, LongVideosView LongVideos, string? MotionPhotos, OpeningView Opening);

    private sealed record ThemeView(string Id, string Name, string Feels, string Pace);

    private sealed record ShapeView(string Aspect, string? Reframe);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<FilmReadArgs>("settings.view", "What a section is like: style, times, shape, opening slide and what Muninn does by itself. A time that is not there is automatic.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<NoArgs>("settings.options", "The styles a film can have, with what they feel like, and the shapes of its picture.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<SetArgs>("settings.set", "Changes the name, the style, the pace, the times and how added media are treated. Only what is given changes, all in one step.", AgentEffect.Edits, SetAsync);
        yield return AgentAction.Planned<ShapeArgs>("settings.shape", "Changes the shape of the picture of the whole film, or how what does not fit in it is cut. Every photo is framed again.", AgentEffect.Edits, longJob: true, PlanShapeAsync);
        yield return AgentAction.Planned<AutomaticArgs>("settings.automatic", "Switches on or off what Muninn does by itself in a section: pairs of upright photos, photos in 3D and cuts that follow the parts of the songs. The answer says how many scenes changed.", AgentEffect.Edits, longJob: true, PlanAutomaticAsync);
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, FilmReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var said = await PictureSupport.ReadAsync<SettingsView>(context, "settings.view", film, args.Section, new { }, ct).ConfigureAwait(false);
        var output = film.Project.Output;
        return new AgentReply(new { film = film.Handle, film.Revision, title = film.Project.Name, section = film.Section(args.Section).Name, settings = said, width = output.Width, height = output.Height, frames_per_second = Math.Round((double)output.Fps.Num / output.Fps.Den, 2) });
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        var themes = (await context.Engine.CallAsync("theme.list", args, null, ct).ConfigureAwait(false)).GetProperty("themes");
        return new AgentReply(new
        {
            themes = await PictureSupport.ReadAsync<IReadOnlyList<ThemeView>>(context, "settings.themes", null, null, new { themes }, ct).ConfigureAwait(false),
            shapes = CanvasAspects.All.Select(a => a.Name).ToList(),
        });
    }

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        if (args.Theme is not null and not "none" && FilmThemes.Find(args.Theme) is null)
        {
            throw AgentException.Say("unknown-theme", ("theme", Untrusted.Text(args.Theme)), ("known", string.Join(", ", FilmThemes.All.Select(t => t.Id))));
        }

        if ((args.PhotoSeconds is not null && args.PhotoSecondsAutomatic) || (args.TransitionSeconds is not null && args.TransitionSecondsAutomatic))
        {
            throw AgentException.Say("one-of", ("fields", args.PhotoSeconds is not null && args.PhotoSecondsAutomatic ? "photo_seconds, photo_seconds_automatic" : "transition_seconds, transition_seconds_automatic"));
        }

        return await MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            // the title is that of the whole film; the rest is of one section, and it has to be said which
            if (args.Section is not null || args with { Title = null } != new SetArgs { Film = args.Film, Revision = args.Revision })
            {
                draft.Film.Section(args.Section);
            }

            if (args.Title is not null)
            {
                await draft.ArrangeAsync("settings.title", new { args.Title }, ct).ConfigureAwait(false);
            }

            if (args.Theme is not null)
            {
                await draft.RuleAsync(args.Section, "settings.theme", new { args.Theme }, ct).ConfigureAwait(false);
            }

            if (args.Pace is not null)
            {
                await draft.RuleAsync(args.Section, "settings.pace", new { args.Pace }, ct).ConfigureAwait(false);
            }

            var photos = Time(args.PhotoSeconds, args.PhotoSecondsAutomatic);
            var transitions = Time(args.TransitionSeconds, args.TransitionSecondsAutomatic);
            if (photos is not null || transitions is not null)
            {
                await draft.RuleAsync(args.Section, "settings.times", new { photoSeconds = photos, transitionSeconds = transitions }, ct).ConfigureAwait(false);
            }

            if (args.MotionPhotos is not null)
            {
                await draft.RuleAsync(args.Section, "settings.motion_photos", new { show = args.MotionPhotos }, ct).ConfigureAwait(false);
            }

            if (args.LongVideos is not null)
            {
                await draft.RuleAsync(args.Section, "settings.long_videos", args.LongVideos, ct).ConfigureAwait(false);
            }
        }, ct, edited =>
        {
            // the title alone is of a film of several sections, and touches no song
            var one = args.Section is not null || edited.Project.Films.Count == 1;
            return one && (args.PhotoSeconds is not null || args.TransitionSeconds is not null) ? MontageSupport.KeptFitted(edited, args.Section) : null;
        }).ConfigureAwait(false);
    }

    /// <summary>A time as the project has it: seconds, or «auto». Null when nothing was said.</summary>
    private static object? Time(double? seconds, bool automatic)
    {
        return automatic ? "auto" : seconds;
    }

    private static async Task<AgentPlan> PlanShapeAsync(AgentContext context, ShapeArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        if (args.Shape is null && args.Misfit is null)
        {
            throw AgentException.Say("one-of", ("fields", "shape, misfit"));
        }

        if (args.Shape is not null && !CanvasAspects.TryParse(args.Shape, out _, out _))
        {
            throw AgentException.Say("unknown-option", ("name", "shape"), ("value", Untrusted.Text(args.Shape)), ("known", string.Join(", ", CanvasAspects.All.Select(a => a.Name))));
        }

        // the shape is that of the whole film, so any of its sections says it
        var to = await PictureSupport.ReadAsync<ShapeView>(context, "settings.shape", film, 1, new { args.Shape, args.Misfit }, ct).ConfigureAwait(false);
        return PictureSupport.Plan(film, work => MontageSupport.EditAsync(context, args.Film, args.Revision, draft => draft.EngineAsync("canvas.set", project => new { project, aspect = to.Aspect, reframe = to.Reframe, includePlan = false }, null, work), work, edited => new
        {
            width = edited.Project.Output.Width,
            height = edited.Project.Output.Height,
            // without them videos are cut around their middle
            needs_extras = to.Reframe == ReframeModes.Smart && !PictureSupport.Has(ModelFeatures.Faces) ? PictureSupport.Extras(ModelFeatures.Faces) : null,
        }));
    }

    private static async Task<AgentPlan> PlanAutomaticAsync(AgentContext context, AutomaticArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        if (args.Pairs is null && args.Depth is null && args.SongStructure is null)
        {
            throw AgentException.Say("one-of", ("fields", "pairs, depth, song_structure"));
        }

        var now = await PictureSupport.ReadAsync<SettingsView>(context, "settings.view", film, args.Section, new { }, ct).ConfigureAwait(false);
        if (args.Pairs == true && !now.Pairs.Possible)
        {
            throw AgentException.Say("pairs-only-wide");
        }

        if (args.SongStructure == true && !now.Structure.Applies)
        {
            throw AgentException.Say("structure-needs-automatic");
        }

        if (args.Depth == true)
        {
            PictureSupport.RequireModels(ModelFeatures.Depth3d);
        }

        return PictureSupport.Plan(film, work => MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            foreach (var (enabled, method) in new[] { (args.Pairs, "pair.apply"), (args.Depth, "depth3d.apply"), (args.SongStructure, "structure.apply") })
            {
                if (enabled is not null)
                {
                    await draft.EngineAsync(args.Section, method, project => new { project, enabled }, AreaTools.Follow(context, stage: "photos"), work).ConfigureAwait(false);
                }
            }
        }, work, edited =>
        {
            var scenes = edited.Section(args.Section).Tracks.Visual;
            return new
            {
                scenes_of_two_photos = scenes.Count(c => c.Pair is not null),
                photos_in_3d = scenes.Count(c => c.Depth3d is { Enabled: true }),
                // two photos taken further apart than this are never put together, nor two that do not look like the same moment
                pairs_within_minutes = args.Pairs == true ? now.Pairs.Minutes : (int?)null,
            };
        }));
    }
}
