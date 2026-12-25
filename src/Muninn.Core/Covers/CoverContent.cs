using System.Globalization;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Covers;

/// <summary>The words and facts of a film that a cover shows, gathered from the project: title, dates and places, synopsis, chapters, credits, route.</summary>
public sealed record CoverBasics
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Synopsis { get; init; } = string.Empty;
    public string Duration { get; init; } = string.Empty;
    public string Tech { get; init; } = string.Empty;
    public string TechDvd { get; init; } = "DVD";
    public string Lang { get; init; } = Loc.Spanish;
    public List<CoverChapter> Chapters { get; init; } = new();
    public List<string> Credits { get; init; } = new();
    public List<CoverRoutePoint> Route { get; init; } = new();

    /// <summary>The film's style: "soft", "travel", "energetic".</summary>
    public string FilmStyle { get; init; } = "soft";

    /// <summary>Font the film's theme uses for its titles (a family name such as "Playfair Display"), when it has a theme.</summary>
    public string? FilmFont { get; init; }

    /// <summary>Colours the film already uses (its theme swatch, or the disc menu): the covers can match them.</summary>
    public CoverPalette? ThemePalette { get; init; }

    public int Seed { get; init; } = 1;
}

public static class CoverContent
{
    public static CoverBasics From(Project project, string? language = null)
    {
        if (project.Films.Count > 1)
        {
            return OfSections(project, language);
        }

        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.", nameof(project));
        var lang = Loc.Normalize(language ?? Loc.Current);
        var clips = film.Tracks.Visual.Where(c => c.Kind is ClipKind.Photo or ClipKind.Video).ToList();
        var seconds = TimelineResolver.TotalDuration(film);
        var title = string.IsNullOrWhiteSpace(film.Name) ? project.Name : film.Name;
        if (film.Intro is { Active: true } intro && !string.IsNullOrWhiteSpace(intro.Place))
        {
            title = string.IsNullOrWhiteSpace(film.Name) || film.Name == "Untitled" ? intro.Place!.Trim() : title;
        }

        var placed = clips.Where(c => c.Place is not null).Select(c => new IntroText.Located(new PlaceInfo(c.Place!.Name, c.Place.Region, c.Place.Country), c.Place.Lat, c.Place.Lon, c.TakenAt)).ToList();
        var place = !string.IsNullOrWhiteSpace(film.Intro?.Place) ? film.Intro!.Place!.Trim() : IntroText.Place(placed);
        var date = !string.IsNullOrWhiteSpace(film.Intro?.Date) ? film.Intro!.Date!.Trim() : IntroText.Date(clips.Where(c => c.TakenAt.HasValue).Select(c => c.TakenAt!.Value.Date).ToList());
        var subtitle = string.Join(" · ", new[] { place, date }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var towns = placed.GroupBy(p => p.Place.Name, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.First().TakenAt).Select(g => g.Key).Take(3).ToList();
        var minutes = Math.Max(1, (int)Math.Round(seconds / 60));
        var songs = film.Tracks.Audio.Where(t => t.Kind == AudioTrackKind.Music).SelectMany(t => t.Songs).GroupBy(s => s.File, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var chapters = FilmChapters.Of(film);
        var synopsis = Synopsis(lang, minutes, towns, chapters.Count, songs.Count);

        var credits = new List<string>();
        foreach (var song in songs)
        {
            var line = !string.IsNullOrWhiteSpace(song.Credit) ? song.Credit! : (string.IsNullOrWhiteSpace(song.Title) ? null : (string.IsNullOrWhiteSpace(song.Artist) ? song.Title : $"{song.Title} · {song.Artist}"));
            if (!string.IsNullOrWhiteSpace(line) && !credits.Contains(line, StringComparer.Ordinal))
            {
                credits.Add(LocaliseCredit(line!, lang));
            }
        }

        foreach (var line in Pipeline.AudioFx.Credits(film))
        {
            var shown = LocaliseCredit(line, lang);
            if (!credits.Contains(shown, StringComparer.Ordinal))
            {
                credits.Add(shown);
            }
        }

        var quality = project.Output.Height >= 2000 ? "4K UHD" : project.Output.Height >= 1000 ? "Full HD" : "HD";
        var theme = FilmThemes.Find(film.Theme);
        return new CoverBasics
        {
            Title = title.Trim(),
            Subtitle = subtitle,
            Synopsis = synopsis,
            Duration = DurationText(seconds, lang),
            Tech = Loc.For(lang, "covers.tech.bluray", ("quality", quality)),
            Lang = lang,
            Chapters = chapters.Select(c => new CoverChapter(c.Title, Clock(c.Time))).ToList(),
            Credits = credits,
            Route = Route(clips),
            FilmStyle = project.Style,
            FilmFont = theme?.Font,
            ThemePalette = theme is null ? null : PaletteOfSwatch(theme.Swatch),
            Seed = Math.Abs(HashCode(title)) % 9973 + 1,
        };
    }

    /// <summary>
    /// The covers of a project with several sections (one box, one disc): the project's name, what all the sections have between them (places, dates, songs,
    /// length), and the sections as the list of chapters. The look is that of the first one.
    /// </summary>
    private static CoverBasics OfSections(Project project, string? language)
    {
        var sections = ProjectSections.WithScenes(project) is { Count: > 0 } withScenes ? withScenes : ProjectSections.Views(project);
        var chapters = new List<Chapter>();
        double at = 0;
        foreach (var film in sections.Select(s => s.Films[0]))
        {
            chapters.Add(new Chapter(film.Name, at));
            at += TimelineResolver.TotalDuration(film);
        }

        var first = sections[0].Films[0];
        var whole = first with
        {
            Name = project.Name,
            Intro = null,
            Chapters = chapters,
            Tracks = new FilmTracks
            {
                // the marks inside the videos are chapters of their section: the box lists the sections
                Visual = sections.SelectMany(s => s.Films[0].Tracks.Visual).Select(c => c.ChapterMarks is null ? c : c with { ChapterMarks = null }).ToList(),
                Audio = sections.SelectMany(s => s.Films[0].Tracks.Audio).ToList(),
            },
        };
        var basics = From(ProjectSections.View(project, first) with { Films = new List<Film> { whole } }, language);
        var lang = Loc.Normalize(language ?? Loc.Current);
        return basics with { Duration = DurationText(at, lang) };
    }

    /// <summary>Two plain sentences: what the film is and where it was shot, then how it is told (chapters) and what plays in it.</summary>
    public static string Synopsis(string lang, int minutes, IReadOnlyList<string> places, int chapters, int songs)
    {
        var film = Loc.For(lang, "covers.synopsis.film", ("count", minutes));
        var first = places.Count > 0
            ? Loc.For(lang, "covers.synopsis.filmPlaces", ("film", film), ("places", JoinList(places, lang)))
            : Loc.For(lang, "covers.synopsis.filmOnly", ("film", film));
        var chapterText = chapters > 1 ? Loc.For(lang, "covers.synopsis.chapters", ("count", chapters)) : null;
        var songText = songs > 0 ? Loc.For(lang, "covers.synopsis.songs", ("count", songs)) : null;
        if (chapterText is not null && songText is not null)
        {
            return first + " " + Loc.For(lang, "covers.synopsis.both", ("chapters", chapterText), ("songs", songText));
        }

        if (chapterText is not null)
        {
            return first + " " + Loc.For(lang, "covers.synopsis.onlyChapters", ("chapters", chapterText));
        }

        return songText is not null ? first + " " + Loc.For(lang, "covers.synopsis.onlySongs", ("songs", songText)) : first;
    }

    private static readonly System.Text.RegularExpressions.Regex CreditBy = new(@"(?<=[»”""\)]) by (?=\p{L})", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The credits come from the music library in English («Title» by Artist); in another language the word «by» is translated.</summary>
    public static string LocaliseCredit(string line, string lang)
    {
        return lang == Loc.Spanish ? CreditBy.Replace(line, Loc.For(lang, "covers.credit.by"), 1) : line;
    }

    public static string DurationText(double seconds, string lang)
    {
        var total = (int)Math.Round(seconds / 60);
        return total >= 60
            ? Loc.For(lang, "covers.duration.hours", ("hours", total / 60), ("minutes", total % 60))
            : Loc.For(lang, "covers.duration.minutes", ("minutes", Math.Max(1, total)));
    }

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string JoinList(IReadOnlyList<string> items, string lang)
    {
        if (items.Count <= 1)
        {
            return items.FirstOrDefault() ?? string.Empty;
        }

        return string.Join(", ", items.Take(items.Count - 1)) + Loc.For(lang, "covers.list.and") + items[^1];
    }

    /// <summary>The places of the film in order, one per 0.25 degree cell (so a stay is one dot), at most twelve.</summary>
    public static List<CoverRoutePoint> Route(IReadOnlyList<Clip> clips)
    {
        var seen = new HashSet<(int, int)>();
        var route = new List<CoverRoutePoint>();
        foreach (var clip in clips)
        {
            if (clip.Place is { Lat: { } lat, Lon: { } lon } place && seen.Add(((int)Math.Round(lat * 4), (int)Math.Round(lon * 4))))
            {
                route.Add(new CoverRoutePoint(lat, lon, place.Name));
            }
        }

        if (route.Count > 12)
        {
            var step = route.Count / 12.0;
            route = Enumerable.Range(0, 12).Select(i => route[(int)(i * step)]).ToList();
        }

        return route;
    }

    /// <summary>A palette from a theme's three swatches (background, background 2, accent), made dark enough for white type.</summary>
    public static CoverPalette PaletteOfSwatch(IReadOnlyList<string> swatch)
    {
        var bg = CoverAnalysis.Parse(swatch[0]);
        var accent = CoverAnalysis.Parse(swatch[Math.Min(2, swatch.Count - 1)]);
        if (CoverAnalysis.Luminance(bg) > 0.08)
        {
            bg = CoverAnalysis.Mix(bg, SkiaSharp.SKColors.Black, 0.8);
        }

        if (CoverAnalysis.Contrast(accent, bg) < 3)
        {
            accent = CoverAnalysis.Mix(accent, SkiaSharp.SKColors.White, 0.35);
        }

        var paperBase = CoverAnalysis.Parse(swatch[Math.Min(1, swatch.Count - 1)]);
        return new CoverPalette { Bg = CoverAnalysis.Hex(bg), Accent = CoverAnalysis.Hex(accent), Ink = "#f7f7f7", Paper = CoverAnalysis.Hex(CoverAnalysis.Mix(paperBase, SkiaSharp.SKColors.White, 0.88)), PaperInk = "#1a1a1a" };
    }

    /// <summary>The id of the bundled font that matches a family name, or null.</summary>
    public static string? FontIdFor(string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return null;
        }

        return CoverFonts.All.FirstOrDefault(f => family.Contains(f.Name, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static int HashCode(string s)
    {
        var h = 17;
        foreach (var c in s)
        {
            h = unchecked((h * 31) + c);
        }

        return h;
    }
}
