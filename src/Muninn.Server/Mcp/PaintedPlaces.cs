using System.Text.RegularExpressions;
using Muninn.Core.Covers;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Photobook;
using Muninn.Core.Pipeline;
using Muninn.Disc;
using Muninn.Server.Mcp.Areas;

namespace Muninn.Server.Mcp;

/// <summary>
/// Whether a picture shows the name of a place that Muninn worked out from the photos. Every action that makes a picture with texts asks here, says the answer in
/// its <see cref="AgentImage"/>, and <see cref="AgentAnswer"/> keeps the picture from the agent when place names are off.
/// <para>
/// A text the agent or the person typed does not count. A project does not say who wrote the name of a film, the card at the start or an automatic text that was
/// touched, so those count when they have the name of a place of the film. A map always counts.
/// </para>
/// </summary>
internal static partial class PaintedPlaces
{
    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex Word();

    /// <summary>The names of places a project has: those of its photos and maps, and what Muninn wrote with them in the card at the start and in the chapters.</summary>
    public static IReadOnlyList<string> NamesIn(params IEnumerable<Project> projects)
    {
        var names = new List<string>();
        foreach (var film in projects.SelectMany(p => p.Films))
        {
            foreach (var clip in film.Tracks.Visual)
            {
                names.AddRange(new[] { clip.Place, clip.Pair?.Place }.OfType<ClipPlace>().SelectMany(p => PlaceFormat.Names(p.Name, p.Region, p.Country)));
                names.AddRange(clip.Map?.Stops.Select(s => s.Label) ?? Array.Empty<string>());
            }

            // the photos may have been taken out of the film since these were written
            if (film.Intro is { Locked: false, Place: { } place })
            {
                names.Add(place);
            }

            names.AddRange(film.Chapters.SelectMany(c => PlacesOf(c.Title)));
        }

        return names.Select(Words).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether a text has one of the names, as whole words.</summary>
    public static bool IsNamed(IReadOnlyList<string> names, string? text)
    {
        var words = $" {Words(text)} ";
        return names.Any(n => words.Contains($" {n} ", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A film, or one moment of it.</summary>
    /// <param name="view">The section that is painted.</param>
    /// <param name="at">Second of the only picture; null = pictures of the whole film.</param>
    /// <param name="typed">What the agent has written in it.</param>
    public static bool InFilm(Project view, double? at = null, TypedTexts? typed = null)
    {
        var names = NamesIn(view);
        var film = view.Films[0];
        var opening = typed?.HasOpening(film) == true;
        var plan = PreviewBuilder.SourcePlan(film, view.Output);
        bool IsSeen(int start, int frames)
        {
            // a frame more at each end: the picture is taken where the seconds are rounded to
            return at is not { } second || (second * plan.Fps.Value >= start - 1 && second * plan.Fps.Value <= start + frames + 1);
        }

        return plan.Clips.Any(c => IsSeen(c.StartFrame, c.Frames) && (c.Map is not null || c.MiniMap is not null || (!opening && IsNamed(names, c.Intro?.Place)) || IsNamed(names, c.Intro?.Date)))
            || plan.Titles.Any(t => IsSeen(t.StartFrame, t.Frames) && IsNamed(names, t.Text))
            || plan.Texts.Any(t => IsSeen(t.StartFrame, t.Frames) && t.Item.Auto is not null && typed?.Has($"{film.Id}/text/{t.Item.Id}", t.Item.Text) != true && IsNamed(names, t.Item.Text));
    }

    /// <summary>One moment of a scene: the frame a preview of it takes (<see cref="PreviewPicker"/>).</summary>
    public static bool InScene(Project view, string scene, double fraction, TypedTexts? typed = null)
    {
        var plan = PreviewBuilder.SourcePlan(view.Films[0], view.Output);
        return PreviewPicker.PickClips(plan, new[] { scene }, fraction).Any(p => InFilm(view, p.Frame / plan.Fps.Value, typed));
    }

    /// <summary>The menu of a disc, all its pages.</summary>
    /// <param name="title">The title of the disc, when it was typed.</param>
    /// <param name="typed">What was typed for the menu.</param>
    /// <param name="own">What the agent has written in each film.</param>
    public static bool InMenu(IReadOnlyList<Project> projects, string? title = null, MenuCustomization? typed = null, IReadOnlyList<TypedTexts>? own = null)
    {
        var names = NamesIn(projects);
        var films = AppMethods.LoadSources(projects.Select(p => new DiscFilmRef(p)).ToList()).Select(s => s.Film).ToList();
        bool Has(string label, string text)
        {
            return string.IsNullOrWhiteSpace(typed?.Labels?.GetValueOrDefault(label)) && IsNamed(names, text);
        }

        return (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(typed?.Title) && own?[0].Has("title", projects[0].Name) != true && IsNamed(names, projects[0].Name))
            || films.Where((film, f) => (own?.Any(o => o.Has($"{film.Id}/name", film.Name)) != true && Has($"film{f + 1}", film.Name)) || DiscBuilder.DiscChapters(film).Where((c, i) => !c.InsideScene && Has($"film{f + 1}_c{i + 1}", c.Title)).Any()).Any();
    }

    /// <summary>A cover, in any of its formats.</summary>
    public static bool InCover(Drafts.Cover draft)
    {
        var design = draft.Design.As<CoverDesign>();
        // a design that was saved does not say who wrote its texts: only those Muninn would write today are known to be its own
        bool Has(string field, string text)
        {
            return text.Length > 0 && !draft.Own.Contains(field) && (IsNamed(draft.Places, text) || draft.Basics?.Str(field) != text);
        }

        return design.Style == "map" || IsTitleNamed(draft) || Has("subtitle", design.Subtitle) || Has("synopsis", design.Synopsis)
            || (design.BackMode == "chapters" && design.Chapters.Any(c => IsNamed(draft.Places, c.Title) || PlacesOf(c.Title).Any()));
    }

    public static bool IsTitleNamed(Drafts.Cover draft)
    {
        return !draft.Own.Contains("title") && IsNamed(draft.Places, draft.Design.Str("title"));
    }

    /// <summary>Some pages of a book.</summary>
    public static bool InBook(Drafts.Book draft, IEnumerable<int> pages)
    {
        var shown = pages.ToHashSet();
        return draft.Layout.As<BookLayout>().Pages.Where(p => shown.Contains(p.Index)).Any(p => p.Map is not null || p.Texts.Any(t => !draft.Own.Contains(t.Text) && IsNamed(draft.Places, t.Text)));
    }

    public static bool IsTitleNamed(Drafts.Book draft)
    {
        return draft.Layout.Str("title") is { } title && !draft.Own.Contains(title) && IsNamed(draft.Places, title);
    }

    /// <summary>What is left of the title of a chapter without its dates and the words Muninn uses when it knows nothing. It may be a place: nothing says that it is not.</summary>
    private static IEnumerable<string> PlacesOf(string title)
    {
        return title.Split(" · ").Where(part => !IntroText.IsDate(part) && !Plain.Value.Contains(WithoutNumbers(part)));
    }

    private static readonly Lazy<HashSet<string>> Plain = new(() => new[] { Loc.English, Loc.Spanish }
        .SelectMany(l => new[] { "core.chapter.start", "disc.chapter.start", "core.chapter.part", "analysis.chapter.number" }.Select(k => WithoutNumbers(Loc.For(l, k, ("n", 1)))))
        .Append(string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static string WithoutNumbers(string text)
    {
        return string.Join(' ', Words(text).Split(' ').Where(w => !w.All(char.IsAsciiDigit)));
    }

    private static string Words(string? text)
    {
        return string.Join(' ', Word().Matches(text ?? string.Empty).Select(m => m.Value));
    }
}
