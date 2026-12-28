using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The texts of a film: titles, captions, credits and the names of its chapters. The rules are in <c>app/src/agent/textRules.ts</c>.</summary>
internal static class TextArea
{
    private const string Hex = "^#[0-9a-fA-F]{6}$";
    private const string IdHelp = "The text, by its id in text.view.";

    public enum Align
    {
        Left,
        Center,
        Right,
    }

    public enum Position
    {
        TopLeft,
        Top,
        TopRight,
        Left,
        Center,
        Right,
        BottomLeft,
        Bottom,
        BottomRight,
    }

    public enum Entrance
    {
        None,
        Fade,
        SlideUp,
        SlideDown,
        SlideLeft,
        SlideRight,
        Typewriter,
        Pop,
        BlurIn,
        Letters,
        Words,
        Zoom,
    }

    public enum Exit
    {
        None,
        Fade,
        SlideUp,
        SlideDown,
        SlideLeft,
        SlideRight,
        Pop,
        BlurOut,
    }

    public enum Emphasis
    {
        None,
        SlowZoom,
        Float,
    }

    public enum Easing
    {
        EaseOut,
        EaseOutCubic,
        EaseOutBack,
        EaseInOut,
        Linear,
    }

    /// <summary>What a text says and how it looks: every control of its panel.</summary>
    public record StyleArgs : FilmEditArgs
    {
        [Description("What it says. A line break starts a line. In a template with two lines, the second is smaller.")]
        [AgentText]
        [MaxLength(2000)]
        public string? Words { get; init; }

        [Description("Font family of text.options.")]
        [AgentText]
        public string? Font { get; init; }

        [Description("Weight of the font, one of those of its family in text.options.")]
        [Range(100, 900)]
        public int? Weight { get; init; }

        [Description("Height of the letters, as a fraction of the height of the film, 0.02 to 0.26.")]
        [Range(0.02, 0.26)]
        public double? Size { get; init; }

        [Description("Colour of the letters, as #rrggbb.")]
        [AgentText]
        [RegularExpression(Hex)]
        public string? Color { get; init; }

        [Range(0.1, 1.0)]
        public double? Opacity { get; init; }

        public bool? Uppercase { get; init; }

        [Description("Only fonts with italic in text.options.")]
        public bool? Italic { get; init; }

        [Description("Space between letters, -0.05 to 0.5.")]
        [Range(-0.05, 0.5)]
        public double? Tracking { get; init; }

        [Description("Space between lines, 0.9 to 2.")]
        [Range(0.9, 2.0)]
        public double? LineHeight { get; init; }

        public Align? Align { get; init; }

        [Description("Width of a black outline, 0 to 0.12.")]
        [Range(0.0, 0.12)]
        public double? Outline { get; init; }

        [Range(0.0, 1.0)]
        public double? Shadow { get; init; }

        [Description("A box behind the text.")]
        public bool? Box { get; init; }

        [Range(0.1, 1.0)]
        public double? BoxOpacity { get; init; }

        [Description("A colour bar beside the text.")]
        public bool? Bar { get; init; }

        [Description("Darkens the picture under the text so that it can be read, 0 to 0.9.")]
        [Range(0.0, 0.9)]
        public double? Scrim { get; init; }

        [Description("Widest the lines can be, as a fraction of the width of the film.")]
        [Range(0.3, 1.0)]
        public double? MaxWidth { get; init; }

        [Description("One of nine places inside the safe area. For any other, x and y.")]
        public Position? Position { get; init; }

        [Description("Horizontal place, 0 left edge to 1 right edge: that of the left side, the middle or the right side of the text, as align says.")]
        [Range(0.0, 1.0)]
        public double? X { get; init; }

        [Description("Vertical place of its middle, 0 top to 1 bottom.")]
        [Range(0.0, 1.0)]
        public double? Y { get; init; }

        [Description("How long it stays, in seconds.")]
        [Range(1.0, 20.0)]
        public double? Seconds { get; init; }

        [Description("How it comes in.")]
        public Entrance? In { get; init; }

        [Range(0.1, 3.0)]
        public double? InSeconds { get; init; }

        [Description("How it goes out.")]
        public Exit? Out { get; init; }

        [Range(0.1, 3.0)]
        public double? OutSeconds { get; init; }

        [Description("What it does while it stays.")]
        public Emphasis? Emphasis { get; init; }

        [Description("How the movement of coming in and going out starts and ends.")]
        public Easing? Easing { get; init; }

        [Description("The scene it goes on, by its id in scene.list; it moves with it.")]
        [AgentText]
        public string? Scene { get; init; }

        [Description("Seconds after its scene begins, 0 to 12 (0.5 in a new one).")]
        [Range(0.0, 12.0)]
        public double? Start { get; init; }

        [Description("Instead of scene and start: when it appears, in seconds of the section.")]
        [Range(0.0, 36000.0)]
        public double? At { get; init; }
    }

    public sealed record AddArgs : StyleArgs
    {
        [Description("Template of text.options: its look, and what it says if there are no words. Some say the place and the date of the scene.")]
        [AgentText]
        public required string Template { get; init; }
    }

    public sealed record SetArgs : StyleArgs
    {
        [Description(IdHelp)]
        [AgentText]
        public required string Text { get; init; }

        [Description("Another template of text.options: the words and the times stay, and the look is all new.")]
        [AgentText]
        public string? Template { get; init; }
    }

    public sealed record RemoveArgs : FilmEditArgs
    {
        [Description("The texts, by their id in text.view.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Texts { get; init; }
    }

    public sealed record ViewArgs : FilmReadArgs
    {
        [Description("Only this text, with everything about it.")]
        [AgentText]
        public string? Text { get; init; }

        [Description("Only the texts of this scene.")]
        [AgentText]
        public string? Scene { get; init; }
    }

    public sealed record CreditsArg
    {
        public bool? Enabled { get; init; }

        [Description("One of for_credits in text.options.")]
        [AgentText]
        public string? Template { get; init; }

        [Description("The last words.")]
        [AgentText]
        [MaxLength(200)]
        public string? Closing { get; init; }

        [Description("Lists the songs of the film.")]
        public bool? ShowMusic { get; init; }

        [Description("The lines, in order, instead of those there were.")]
        [AgentText]
        [MaxLength(200)]
        public IReadOnlyList<string>? Lines { get; init; }
    }

    public sealed record AutomaticArgs : FilmEditArgs
    {
        [Description("Writes the place and the date at the beginning of each chapter.")]
        public bool? Captions { get; init; }

        [Description("One of for_captions in text.options.")]
        [AgentText]
        public string? CaptionTemplate { get; init; }

        [Description("The credits at the end. Only what is given changes.")]
        public CreditsArg? Credits { get; init; }
    }

    public sealed record ChapterArgs : FilmEditArgs
    {
        [Description("Which chapter, from 1, as text.view counts them.")]
        [Range(1, 999)]
        public required int Chapter { get; init; }

        [Description("Its name. The caption Muninn wrote at its beginning says it too.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(80)]
        public required string Title { get; init; }
    }

    public enum SuggestFor
    {
        Scene,
        Chapter,
        Film,
    }

    public sealed record SuggestArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("What the words are for.")]
        public required SuggestFor For { get; init; }

        [Description("For a scene: its id in scene.list.")]
        [AgentText]
        public string? Scene { get; init; }

        [Description("For a chapter: which one, from 1.")]
        [Range(1, 999)]
        public int? Chapter { get; init; }

        [Range(1, 8)]
        public int Count { get; init; } = 3;

        [Description("Another number gives other ideas.")]
        [Range(0, 1000)]
        public int Seed { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("text.options", "Lists the text templates and the fonts.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<ViewArgs>("text.view", "Lists the texts of the film with their ids, the automatic ones, the credits and the chapters. Words that name a place are left out unless the person allowed it.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<AddArgs>("text.add", "Puts a text over the film, on a scene or at a moment, with a template and any change to it.", AgentEffect.Edits, (context, args, ct) => SetAsync(context, args, "text.add", ct));
        yield return AgentAction.Create<SetArgs>("text.set", "Changes a text: words, look, place, times, how it comes in and goes out. Only what is given changes. An automatic text changed by hand is no longer refreshed.", AgentEffect.Edits, (context, args, ct) => SetAsync(context, args, "text.set", ct));
        yield return AgentAction.Edit<RemoveArgs>("text.remove", "Takes texts away. An automatic one comes back when Muninn refreshes them: switch it off with text.automatic.");
        yield return AgentAction.Edit<AutomaticArgs>("text.automatic", "Switches the captions of the chapters and the credits on or off, and changes them.");
        yield return AgentAction.Create<ChapterArgs>("text.chapter_name", "Names a chapter of the film (its menu on the disc has it too).", AgentEffect.Edits, ChapterAsync);
        yield return AgentAction.Planned<SuggestArgs>("text.suggest", "Suggests words for a scene, a chapter or the film, from its places, its dates and what its photos show. Nothing changes.", AgentEffect.Reads, longJob: true, PlanSuggestAsync, setting: AgentSetting.PlaceNames);
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        return new AgentReply(await PictureSupport.ReadAsync<TextOptions>(context, "text.options", null, null, args, ct).ConfigureAwait(false));
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        if (args.Scene is { } scene)
        {
            PictureSupport.Scene(film, args.Section, scene);
        }

        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            view = await PictureSupport.ReadAsync<TextsView>(context, "text.view", film, args.Section, new { args.Text, args.Scene, starts = PictureSupport.Starts(film, args.Section) }, ct).ConfigureAwait(false),
            names_hidden = PictureSupport.NamesHidden(context, film.Section(args.Section).Chapters.Count > 0),
        });
    }

    private static async Task<AgentReply> SetAsync(AgentContext context, StyleArgs args, string rule, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var before = film.Section(args.Section).TextItems.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var given = JsonSerializer.SerializeToNode(args, args.GetType(), AgentJson.Rule)!.AsObject();
        given["starts"] = JsonSerializer.SerializeToNode(PictureSupport.Starts(film, args.Section), AgentJson.Rule);
        given["filmSeconds"] = PictureSupport.FilmSeconds(film, args.Section);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, rule, given, ct, edited => args is SetArgs set
            ? new { text = set.Text }
            : new { text = edited.Section(args.Section).TextItems.Single(t => !before.Contains(t.Id)).Id }).ConfigureAwait(false);
    }

    private static async Task<AgentReply> ChapterAsync(AgentContext context, ChapterArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        // the scene its caption is on, as the panel asks for it; its ideas are not needed, so no model looks at the photos
        var reply = await context.Engine.CallAsync("text.suggest", new { project = film.View(args.Section), kind = "chapter", count = 1, captions = false }, null, ct).ConfigureAwait(false);
        var first = reply.TryGetProperty("chapters", out var chapters)
            ? chapters.EnumerateArray().Where(c => c.GetProperty("index").GetInt32() == args.Chapter - 1).SelectMany(c => c.GetProperty("clipIds").EnumerateArray()).Select(id => id.GetString()).FirstOrDefault()
            : null;
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "text.chapter_name", new { args.Chapter, args.Title, firstClip = first }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentPlan> PlanSuggestAsync(AgentContext context, SuggestArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var section = film.Section(args.Section);
        if ((args.For == SuggestFor.Scene) != args.Scene is not null || (args.For == SuggestFor.Chapter) != args.Chapter is not null)
        {
            throw AgentException.Say("one-of", ("fields", "scene, chapter"));
        }

        if (args.Scene is { } scene && PictureSupport.Scene(film, args.Section, scene).Kind is not (Core.Model.ClipKind.Photo or Core.Model.ClipKind.Video))
        {
            throw AgentException.Say("photo-or-video-only", ("scene", scene));
        }

        if (args.Chapter > section.Chapters.Count)
        {
            throw AgentException.Say("no-item", ("what", "chapter"), ("position", args.Chapter), ("count", section.Chapters.Count));
        }

        return PictureSupport.Plan(film, async token =>
        {
            var kind = args.For switch { SuggestFor.Scene => "photo", SuggestFor.Chapter => "chapter", _ => "film" };
            var reply = await PictureSupport.CallAsync(context, "text.suggest", new { project = film.View(args.Section), kind, clipIds = args.Scene is null ? null : new[] { args.Scene }, args.Seed, args.Count }, token).ConfigureAwait(false);
            var options = args.For switch
            {
                SuggestFor.Scene => reply.GetProperty("photos")[0].GetProperty("options"),
                SuggestFor.Chapter => reply.GetProperty("chapters").EnumerateArray().FirstOrDefault(c => c.GetProperty("index").GetInt32() == args.Chapter - 1) is { ValueKind: JsonValueKind.Object } found ? found.GetProperty("options") : default,
                _ => reply.GetProperty("options"),
            };
            return new AgentReply(new
            {
                ideas = options.ValueKind == JsonValueKind.Array ? ReadViews.To<IReadOnlyList<IdeaView>>(options) : Array.Empty<IdeaView>(),
                note = reply.GetProperty("modelMissing").GetBoolean() ? Out.Say(Loc.T("mcp.text.withoutCaptions", ("extra", Loc.T("mcp.extra.captions")))) : null,
            });
        });
    }
}
