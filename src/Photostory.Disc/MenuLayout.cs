using System.Globalization;

namespace Photostory.Disc;

/// <summary>
/// Pure geometry and Spanish texts of the disc menus (1920x1080, inside the 90 % title-safe area).
/// Main menu: "Reproducir todo", one entry per film, "Capítulos", "Audio". Chapter pages: thumbnails of the chapter starts, two film rows per page,
/// "Anterior"/"Siguiente" when there are several pages. Audio page: one row per film with one option per audio track.
/// </summary>
public static class MenuLayout
{
    public const int Width = 1920;
    public const int Height = 1080;
    public const int MarginX = 120;
    public const int ThumbWidth = 300;
    public const int ThumbHeight = 169;
    public const int ThumbGap = 36;
    public const int ThumbsPerRow = 5;
    public const int RowsPerPage = 2;

    public const string MainId = "menu_main";
    public const string AudioId = "menu_audio";

    public static string ChapterPageId(int index)
    {
        return $"menu_chapters_{index + 1}";
    }

    public static string Truncate(string text, int max)
    {
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }

    public static string FormatDuration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}:{2:D2}", (int)t.TotalHours, t.Minutes, t.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}", t.Minutes, t.Seconds);
    }

    /// <summary>Rough text width, good enough to size underlines.</summary>
    public static int TextWidth(string text, int size)
    {
        return (int)Math.Ceiling(text.Length * size * 0.56);
    }

    /// <param name="playAllTarget">Film id the "Reproducir todo" button starts (the first copy of the play-all chain); null with a single film.</param>
    public static MenuSet Build(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets, string? playAllTarget)
    {
        var chapterPages = BuildChapterPages(disc);
        var audio = BuildAudio(disc, playTargets);
        var main = BuildMain(disc, playTargets, playAllTarget, chapterPages.Count > 0, audio is not null);
        return new MenuSet(main, chapterPages, audio);
    }

    private static MenuPageDef BuildMain(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets, string? playAllTarget, bool hasChapters, bool hasAudio)
    {
        var draws = new List<MenuDraw>
        {
            new MenuText(Truncate(disc.Title, 30), MarginX, 170, 78, Bold: true),
            new MenuText(Summary(disc), MarginX + 2, 228, 30, "#C8C8C8"),
        };
        var buttons = new List<MenuButtonDef>();
        var y = 350;
        const int step = 84;

        // Durations share one right-aligned column, placed after the widest label.
        var labels = new List<string>();
        var durations = new List<string>();
        if (playAllTarget is not null)
        {
            labels.Add("Reproducir todo");
            durations.Add(FormatDuration(disc.Films.Sum(f => f.Duration)));
        }

        foreach (var film in disc.Films)
        {
            labels.Add(Truncate(film.Title, 26));
            durations.Add(FormatDuration(film.Duration));
        }

        var durationRight = MarginX + 58 + labels.Max(l => TextWidth(l, 46)) + 34 + durations.Max(d => TextWidth(d, 32));

        void Item(string id, string label, string? target, string? right = null)
        {
            draws.Add(new MenuText(label, MarginX + 58, y, 46));
            if (right is not null)
            {
                draws.Add(new MenuText(right, durationRight, y, 32, "#BDBDBD", Align: MenuTextAlign.Right));
            }

            buttons.Add(new MenuButtonDef(id, MenuButtonRole.Navigate, label, new MenuRect(MarginX - 2, y - 40, 34, 40), target));
            y += step;
        }

        if (playAllTarget is not null)
        {
            Item("btn_play_all", "Reproducir todo", playAllTarget, FormatDuration(disc.Films.Sum(f => f.Duration)));
        }

        for (var i = 0; i < disc.Films.Count; i++)
        {
            var film = disc.Films[i];
            Item($"btn_film_{i + 1}", Truncate(film.Title, 26), playTargets[film.Id], FormatDuration(film.Duration));
        }

        y += 24;
        if (hasChapters)
        {
            Item("btn_chapters", "Capítulos", ChapterPageId(0));
        }

        if (hasAudio)
        {
            Item("btn_audio", "Audio", AudioId);
        }

        return new MenuPageDef(MainId, "Menú principal", disc.Films[0].BackgroundFrame, 0.30, MenuButtonShape.TriangleRight, draws, buttons);
    }

    private static string Summary(DiscSpec disc)
    {
        var n = disc.Films.Count;
        var total = FormatDuration(disc.Films.Sum(f => f.Duration));
        return n == 1 ? $"1 película · {total}" : $"{n} películas · {total}";
    }

    private sealed record Row(DiscFilm Film, int First, int Count, bool Continued);

    /// <summary>Rows of up to <see cref="ThumbsPerRow"/> chapters per film, grouped <see cref="RowsPerPage"/> to a page.</summary>
    public static List<List<(DiscFilm Film, int First, int Count)>> PlanChapterRows(DiscSpec disc)
    {
        var rows = new List<Row>();
        foreach (var film in disc.Films)
        {
            for (var first = 0; first < film.Chapters.Count; first += ThumbsPerRow)
            {
                rows.Add(new Row(film, first, Math.Min(ThumbsPerRow, film.Chapters.Count - first), first > 0));
            }
        }

        var pages = new List<List<(DiscFilm, int, int)>>();
        for (var i = 0; i < rows.Count; i += RowsPerPage)
        {
            pages.Add(rows.Skip(i).Take(RowsPerPage).Select(r => (r.Film, r.First, r.Count)).ToList());
        }

        return pages;
    }

    private static List<MenuPageDef> BuildChapterPages(DiscSpec disc)
    {
        var plan = PlanChapterRows(disc);
        var pages = new List<MenuPageDef>();
        for (var p = 0; p < plan.Count; p++)
        {
            var draws = new List<MenuDraw> { new MenuText("Capítulos", MarginX, 130, 64, Bold: true) };
            var buttons = new List<MenuButtonDef>();
            for (var r = 0; r < plan[p].Count; r++)
            {
                var (film, first, count) = plan[p][r];
                var labelY = 235 + (r * 330);
                var thumbY = labelY + 24;
                draws.Add(new MenuText(Truncate(film.Title, 50) + (first > 0 ? " (continuación)" : string.Empty), MarginX, labelY, 34, "#E6E6E6"));
                var rowWidth = (count * ThumbWidth) + ((count - 1) * ThumbGap);
                var x0 = MarginX;
                for (var c = 0; c < count; c++)
                {
                    var index = first + c;
                    var x = x0 + (c * (ThumbWidth + ThumbGap));
                    draws.Add(new MenuImage(film.ChapterThumbnails[index], new MenuRect(x, thumbY, ThumbWidth, ThumbHeight)));
                    // "Tags · date" titles take two lines so a long tag list never hides the date.
                    var full = film.Chapters[index].Title;
                    var split = full.LastIndexOf(" · ", StringComparison.Ordinal);
                    var head = split > 0 ? full[..split] : full;
                    var title = $"{index + 1}. {Truncate(head, 19)}";
                    draws.Add(new MenuText(title, x, thumbY + ThumbHeight + 54, 26, "#F0F0F0"));
                    if (split > 0)
                    {
                        draws.Add(new MenuText(Truncate(full[(split + 3)..], 24), x + 34, thumbY + ThumbHeight + 90, 22, "#BDBDBD"));
                    }

                    buttons.Add(new MenuButtonDef($"btn_ch_{film.Id}_{index + 1}", MenuButtonRole.Chapter, title, new MenuRect(x, thumbY + ThumbHeight + 10, ThumbWidth, 8), FilmId: film.Id, ContentRef: $"{film.Id}_c{index + 1}"));
                }

                _ = rowWidth;
            }

            const int footerY = 990;
            draws.Add(new MenuText("Menú principal", MarginX, footerY, 32));
            buttons.Add(new MenuButtonDef("btn_back_main", MenuButtonRole.Navigate, "Menú principal", new MenuRect(MarginX, footerY + 12, TextWidth("Menú principal", 32), 8), MainId));
            if (p > 0)
            {
                draws.Add(new MenuText("Anterior", 1430, footerY, 32));
                buttons.Add(new MenuButtonDef("btn_prev", MenuButtonRole.Navigate, "Anterior", new MenuRect(1430, footerY + 12, TextWidth("Anterior", 32), 8), ChapterPageId(p - 1)));
            }

            if (p < plan.Count - 1)
            {
                draws.Add(new MenuText("Siguiente", 1650, footerY, 32));
                buttons.Add(new MenuButtonDef("btn_next", MenuButtonRole.Navigate, "Siguiente", new MenuRect(1650, footerY + 12, TextWidth("Siguiente", 32), 8), ChapterPageId(p + 1)));
            }

            pages.Add(new MenuPageDef(ChapterPageId(p), $"Capítulos {p + 1}", plan[p][0].Film.BackgroundFrame, 0.72, MenuButtonShape.Line, draws, buttons));
        }

        return pages;
    }

    private static MenuPageDef? BuildAudio(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets)
    {
        if (disc.Films.All(f => f.Audio.Count < 2))
        {
            return null;
        }

        // The chosen track number (PSR1) applies to whichever film is played next, so the page is one list of options, not one per film.
        var draws = new List<MenuDraw> { new MenuText("Audio", MarginX, 130, 64, Bold: true) };
        draws.Add(new MenuText("La pista que elijas se usa al reproducir cualquier película.", MarginX + 2, 185, 28, "#C8C8C8"));
        var buttons = new List<MenuButtonDef>();
        var maxTracks = disc.Films.Max(f => f.Audio.Count);
        for (var t = 0; t < maxTracks; t++)
        {
            var film = disc.Films.First(f => f.Audio.Count > t);
            var y = 340 + (t * 100);
            draws.Add(new MenuText($"{t + 1}. {film.Audio[t].Label}", MarginX + 58, y, 46));
            buttons.Add(new MenuButtonDef($"btn_audio_{t + 1}", MenuButtonRole.Audio, film.Audio[t].Label, new MenuRect(MarginX - 2, y - 40, 34, 40), FilmId: playTargets[film.Id], ContentRef: film.Audio[t].Id));
        }

        const int footerY = 990;
        draws.Add(new MenuText("Menú principal", MarginX + 58, footerY, 36));
        buttons.Add(new MenuButtonDef("btn_back_main", MenuButtonRole.Navigate, "Menú principal", new MenuRect(MarginX - 2, footerY - 36, 34, 40), MainId));
        return new MenuPageDef(AudioId, "Audio", disc.Films[0].BackgroundFrame, 0.72, MenuButtonShape.TriangleRight, draws, buttons);
    }
}
