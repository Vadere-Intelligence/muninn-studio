using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// Pure geometry and the texts of the disc menus in the current language (1920x1080, inside the 90 % title-safe area), shaped by a <see cref="MenuTheme"/> and a <see cref="MenuCustomization"/>.
/// Pure geometry and Spanish texts of the disc menus (1920x1080, inside the 90 % title-safe area), shaped by a <see cref="MenuTheme"/> and a <see cref="MenuCustomization"/>.
/// Main menu: "Play all", one entry per film, "Chapters", "Audio". Chapter pages: thumbnails of the chapter starts, two film rows per page,
/// "Previous"/"Next" when there are several pages. Audio page: one row per audio track.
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

    // Title-safe area (90 %) of the 1920x1080 canvas: nothing a remote can select lies outside it.
    public const int SafeLeft = 96;
    public const int SafeRight = 1824;
    public const int SafeTop = 54;
    public const int SafeBottom = 1026;

    /// <summary>Smallest text of any menu at 1080 lines: readable from the sofa on a TV (UX-54).</summary>
    public const int MinTextSize = 28;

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
    public static int TextWidth(string text, int size, int tracking = 0)
    {
        return (int)Math.Ceiling((text.Length * size * 0.56) + (text.Length * tracking));
    }

    /// <summary>Largest size (down to <paramref name="min"/>) at which a title fits <paramref name="maxWidth"/>; a title that still does not fit is cut with an ellipsis by the caller.</summary>
    public static int FitTitleSize(string text, int size, int tracking, int maxWidth, int min = 48)
    {
        // Upper case and bold letters are wider than the 0.56 average of <see cref="TextWidth"/>.
        var factor = text.Any(char.IsLower) ? 0.62 : 0.72;
        while (size > min && Width(size) > maxWidth)
        {
            size -= 2;
        }

        return size;

        double Width(int s)
        {
            return (text.Length * s * factor) + (text.Length * tracking);
        }
    }

    /// <summary>Cuts a title that does not fit even at the smallest title size.</summary>
    public static string FitTitle(string text, int tracking, int maxWidth, int min = 48)
    {
        var factor = text.Any(char.IsLower) ? 0.62 : 0.72;
        var fit = (int)(maxWidth / ((min * factor) + tracking));
        return text.Length <= fit ? text : Truncate(text, Math.Max(8, fit));
    }

    /// <param name="playAllTarget">Id of the title the "Play all" button starts (see <see cref="ObdaProject.PlayAllTarget"/>); null with a single film.</param>
    public static MenuSet Build(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets, string? playAllTarget, MenuTheme? theme = null, MenuCustomization? custom = null)
    {
        theme ??= MenuThemes.FindOrDefault(custom?.Template);
        custom ??= new MenuCustomization { Template = theme.Id };
        var collage = CollageOf(disc, custom);
        var chapterPages = BuildChapterPages(disc, theme, custom, collage);
        var audio = BuildAudio(disc, playTargets, theme, custom, collage);
        var main = BuildMain(disc, playTargets, playAllTarget, chapterPages.Count > 0, audio is not null, theme, custom, collage);
        return new MenuSet(main, chapterPages, audio);
    }

    private static List<string> CollageOf(DiscSpec disc, MenuCustomization custom)
    {
        var all = new List<string>();
        if (custom.BackgroundImage is { Length: > 0 } own)
        {
            all.Add(own);
        }

        foreach (var film in disc.Films)
        {
            all.Add(film.BackgroundFrame);
            all.AddRange(film.ChapterThumbnails);
        }

        return all.Distinct(StringComparer.Ordinal).Take(14).ToList();
    }

    private static string Background(DiscSpec disc, MenuCustomization custom)
    {
        return custom.BackgroundImage is { Length: > 0 } own ? own : disc.Films[0].BackgroundFrame;
    }

    /// <summary>The selectable rectangle of a text entry, by button shape (a marker left of the text or an underline).</summary>
    public static MenuRect ItemRect(MenuButtonShape shape, int textLeft, int textWidth, int baseline, int size)
    {
        if (shape == MenuButtonShape.Line)
        {
            return new MenuRect(textLeft, baseline + 14, Math.Max(40, textWidth), 8);
        }

        var h = (int)(size * 0.87);
        var w = (int)(size * 0.74);
        return new MenuRect(textLeft - (int)(size * 1.3), baseline - h, w, h);
    }

    private sealed record Entry(string Id, string Label, string? Target, string? Right, bool Aux);

    private static int FitStep(int count, int top, int bottom, int gap, int preferred)
    {
        var step = preferred;
        if ((count * step) + gap > bottom - top)
        {
            step = Math.Max(44, (bottom - top - gap) / Math.Max(1, count));
        }

        return step;
    }

    private static MenuRect ClampSafe(MenuRect r)
    {
        var x = Math.Clamp(r.X, SafeLeft, SafeRight - 1);
        var y = Math.Clamp(r.Y, SafeTop, SafeBottom - 1);
        return new MenuRect(x, y, Math.Min(r.W, SafeRight - x), Math.Min(r.H, SafeBottom - y));
    }

    private static MenuPageDef BuildMain(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets, string? playAllTarget, bool hasChapters, bool hasAudio, MenuTheme theme, MenuCustomization custom, List<string> collage)
    {
        var layout = theme.Layout == MenuLayoutKind.Cards && disc.Films.Count > 4 ? MenuLayoutKind.Left : theme.Layout;
        var draws = new List<MenuDraw>();
        var buttons = new List<MenuButtonDef>();

        var title = custom.Title is { Length: > 0 } t ? t.Trim() : disc.Title;
        if (theme.UpperCaseTitle)
        {
            title = title.ToUpperInvariant();
        }

        var subtitle = custom.Subtitle is { } sub ? sub.Trim() : Summary(disc);
        var totalDuration = FormatDuration(disc.Films.Sum(f => f.Duration));

        var entries = new List<Entry>();
        if (playAllTarget is not null)
        {
            entries.Add(new Entry("btn_play_all", Truncate(custom.Label("play_all", Loc.T("disc.menu.playAll")), 26), playAllTarget, totalDuration, false));
        }

        for (var i = 0; i < disc.Films.Count; i++)
        {
            var film = disc.Films[i];
            entries.Add(new Entry($"btn_film_{i + 1}", Truncate(custom.Label(film.Id, film.Title), 26), playTargets[film.Id], FormatDuration(film.Duration), false));
        }

        if (hasChapters)
        {
            entries.Add(new Entry("btn_chapters", Truncate(custom.Label("chapters", Loc.T("disc.menu.chapters")), 26), ChapterPageId(0), null, true));
        }

        if (hasAudio)
        {
            entries.Add(new Entry("btn_audio", Truncate(custom.Label("audio", Loc.T("disc.menu.audio")), 26), AudioId, null, true));
        }

        if (layout == MenuLayoutKind.Cards)
        {
            BuildCards(disc, entries, theme, title, subtitle, draws, buttons);
        }
        else
        {
            BuildColumn(entries, layout, theme, title, subtitle, draws, buttons);
        }

        return new MenuPageDef(MainId, Loc.T("disc.menu.mainMenu"), Background(disc, custom), theme.Veil, layout == MenuLayoutKind.Cards ? MenuButtonShape.Line : theme.Shape, draws, buttons)
        {
            Theme = theme,
            Collage = collage,
        };
    }

    private static void BuildColumn(List<Entry> entries, MenuLayoutKind layout, MenuTheme theme, string title, string subtitle, List<MenuDraw> draws, List<MenuButtonDef> buttons)
    {
        var font = theme.Font;
        var bold = font == MenuFont.Sans && theme.Id != "minimal";
        var centre = layout == MenuLayoutKind.Center;
        var right = layout == MenuLayoutKind.Right;
        var align = centre ? MenuTextAlign.Center : right ? MenuTextAlign.Right : MenuTextAlign.Left;
        var titleX = centre ? Width / 2 : right ? 1800 : MarginX;
        var titleY = centre ? 290 : 170;
        var titleWidth = centre ? SafeRight - SafeLeft : right ? 1800 - SafeLeft : SafeRight - MarginX;
        title = FitTitle(title, theme.Tracking, titleWidth);
        draws.Add(new MenuText(title, titleX, titleY, FitTitleSize(title, centre ? 84 : 78, theme.Tracking, titleWidth), theme.Text, bold, align, font, theme.Tracking));
        draws.Add(new MenuText(subtitle, titleX + (align == MenuTextAlign.Left ? 2 : 0), titleY + 58, 30, theme.Muted, false, align, font));

        var top = centre ? 490 : 350;
        const int bottom = 1000;
        const int gap = 24;
        var step = FitStep(entries.Count, top, bottom, gap, 84);
        var size = Math.Min(46, (int)(step * 0.56));
        var y = top + (size - 6);
        var durationSize = Math.Max(MinTextSize, (int)(size * 0.7));
        var line = theme.Shape == MenuButtonShape.Line;
        var durationSlot = TextWidth("0:00:00", durationSize);

        var labelWidth = entries.Where(e => !e.Aux).DefaultIfEmpty(entries[0]).Max(e => TextWidth(e.Label, size));
        var durationWidth = entries.Where(e => e.Right is not null).Select(e => TextWidth(e.Right!, durationSize)).DefaultIfEmpty(0).Max();
        var auxGapDone = false;
        foreach (var e in entries)
        {
            if (e.Aux && !auxGapDone)
            {
                y += gap;
                auxGapDone = true;
            }

            var tw = TextWidth(e.Label, size);
            int textLeft;
            var underlineWidth = tw;
            if (centre)
            {
                textLeft = (Width / 2) - (tw / 2);
                draws.Add(new MenuText(e.Label, Width / 2, y, size, theme.Text, false, MenuTextAlign.Center, font));
                if (e.Right is not null)
                {
                    draws.Add(new MenuText(e.Right, (Width / 2) + (tw / 2) + 28, y, durationSize, theme.Muted, false, MenuTextAlign.Left, font));
                }
            }
            else if (right)
            {
                var labelRight = 1800 - (durationWidth > 0 ? durationWidth + 30 : 0);
                textLeft = labelRight - tw;
                draws.Add(new MenuText(e.Label, labelRight, y, size, theme.Text, false, MenuTextAlign.Right, font));
                if (e.Right is not null)
                {
                    draws.Add(new MenuText(e.Right, 1800, y, durationSize, theme.Muted, false, MenuTextAlign.Right, font));
                }
            }
            else
            {
                textLeft = MarginX + (line ? 0 : 58);
                draws.Add(new MenuText(e.Label, textLeft, y, size, theme.Text, false, MenuTextAlign.Left, font));
                if (e.Right is not null)
                {
                    draws.Add(new MenuText(e.Right, textLeft + labelWidth + 34 + durationSlot, y, durationSize, theme.Muted, false, MenuTextAlign.Right, font));
                    underlineWidth = labelWidth + 34 + durationSlot;
                }
            }

            buttons.Add(new MenuButtonDef(e.Id, MenuButtonRole.Navigate, e.Label, ClampSafe(ItemRect(theme.Shape, textLeft, underlineWidth, y, size)), e.Target));
            y += step;
        }
    }

    private static void BuildCards(DiscSpec disc, List<Entry> entries, MenuTheme theme, string title, string subtitle, List<MenuDraw> draws, List<MenuButtonDef> buttons)
    {
        var font = theme.Font;
        title = FitTitle(title, theme.Tracking, SafeRight - SafeLeft);
        draws.Add(new MenuText(title, Width / 2, 190, FitTitleSize(title, 80, theme.Tracking, SafeRight - SafeLeft), theme.Text, true, MenuTextAlign.Center, font, theme.Tracking));
        draws.Add(new MenuText(subtitle, Width / 2, 246, 30, theme.Muted, false, MenuTextAlign.Center, font));
        var films = entries.Where(e => !e.Aux && e.Id != "btn_play_all").ToList();
        var n = films.Count;
        var cardW = n <= 2 ? 520 : n == 3 ? 460 : 400;
        var cardH = (int)Math.Round(cardW * 9.0 / 16.0);
        const int gapX = 48;
        var total = (n * cardW) + ((n - 1) * gapX);
        var x0 = (Width - total) / 2;
        const int y0 = 318;
        for (var i = 0; i < n; i++)
        {
            var x = x0 + (i * (cardW + gapX));
            var film = disc.Films[i];
            draws.Add(new MenuImage(film.BackgroundFrame, new MenuRect(x, y0, cardW, cardH), theme.Thumbs));
            draws.Add(new MenuText(films[i].Label, x + (cardW / 2), y0 + cardH + 66, 34, theme.Text, true, MenuTextAlign.Center, font));
            draws.Add(new MenuText(films[i].Right ?? string.Empty, x + (cardW / 2), y0 + cardH + 102, MinTextSize, theme.Muted, false, MenuTextAlign.Center, font));
            buttons.Add(new MenuButtonDef(films[i].Id, MenuButtonRole.Navigate, films[i].Label, new MenuRect(x, y0 + cardH + 16, cardW, 8), films[i].Target));
        }

        var aux = entries.Where(e => e.Aux || e.Id == "btn_play_all").ToList();
        const int auxSize = 38;
        var widths = aux.Select(e => TextWidth(e.Label, auxSize)).ToList();
        const int auxGap = 90;
        var auxTotal = widths.Sum() + (Math.Max(0, aux.Count - 1) * auxGap);
        var ax = (Width - auxTotal) / 2;
        const int auxY = 900;
        for (var i = 0; i < aux.Count; i++)
        {
            draws.Add(new MenuText(aux[i].Label, ax, auxY, auxSize, theme.Text, false, MenuTextAlign.Left, font));
            buttons.Add(new MenuButtonDef(aux[i].Id, MenuButtonRole.Navigate, aux[i].Label, new MenuRect(ax, auxY + 14, widths[i], 8), aux[i].Target));
            ax += widths[i] + auxGap;
        }
    }

    public static string Summary(DiscSpec disc)
    {
        var n = disc.Films.Count;
        var total = FormatDuration(disc.Films.Sum(f => f.Duration));
        return Loc.T("disc.menu.summary", ("count", n), ("total", total));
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

    private static List<MenuPageDef> BuildChapterPages(DiscSpec disc, MenuTheme theme, MenuCustomization custom, List<string> collage)
    {
        var plan = PlanChapterRows(disc);
        var pages = new List<MenuPageDef>();
        var font = theme.Font;
        var bold = font == MenuFont.Sans && theme.Id != "minimal";
        var centre = theme.Layout is MenuLayoutKind.Center or MenuLayoutKind.Cards;
        var pad = theme.Thumbs switch { MenuThumbStyle.Polaroid => 24, MenuThumbStyle.Film => 16, _ => 0 };
        for (var p = 0; p < plan.Count; p++)
        {
            var heading = Truncate(custom.Label("chapters_title", custom.Label("chapters", Loc.T("disc.menu.chapters"))), 26);
            var draws = new List<MenuDraw> { new MenuText(heading, centre ? Width / 2 : MarginX, 130, 64, theme.Text, bold, centre ? MenuTextAlign.Center : MenuTextAlign.Left, font, theme.Tracking) };
            var buttons = new List<MenuButtonDef>();
            for (var r = 0; r < plan[p].Count; r++)
            {
                var (film, first, count) = plan[p][r];
                var labelY = 235 + (r * 330);
                var thumbY = labelY + 24 + (pad > 0 ? 8 : 0);
                var rowWidth = (count * ThumbWidth) + ((count - 1) * ThumbGap);
                var x0 = centre ? (Width - rowWidth) / 2 : MarginX;
                var filmTitle = Truncate(custom.Label(film.Id, film.Title), 50) + (first > 0 ? Loc.T("disc.menu.continued") : string.Empty);
                draws.Add(new MenuText(filmTitle, centre ? Width / 2 : MarginX, labelY, 34, theme.Muted, false, centre ? MenuTextAlign.Center : MenuTextAlign.Left, font));
                for (var c = 0; c < count; c++)
                {
                    var index = first + c;
                    var x = x0 + (c * (ThumbWidth + ThumbGap));
                    var chapterId = $"{film.Id}_c{index + 1}";
                    var image = custom.ChapterImages is not null && custom.ChapterImages.TryGetValue(chapterId, out var own) && !string.IsNullOrEmpty(own) ? own : film.ChapterThumbnails[index];
                    draws.Add(new MenuImage(image, new MenuRect(x, thumbY, ThumbWidth, ThumbHeight), theme.Thumbs));

                    // "Tags · date" titles take two lines so a long tag list never hides the date.
                    var full = custom.Label(chapterId, film.Chapters[index].Title);
                    var split = full.LastIndexOf(" · ", StringComparison.Ordinal);
                    var head = split > 0 ? full[..split] : full;
                    var title = $"{index + 1}. {Truncate(head, 15)}";
                    draws.Add(new MenuText(title, x, thumbY + ThumbHeight + 54 + pad, MinTextSize, theme.Text, false, MenuTextAlign.Left, font));
                    if (split > 0)
                    {
                        draws.Add(new MenuText(Truncate(full[(split + 3)..], 16), x + 34, thumbY + ThumbHeight + 90 + pad, MinTextSize, theme.Muted, false, MenuTextAlign.Left, font));
                    }

                    buttons.Add(new MenuButtonDef($"btn_ch_{film.Id}_{index + 1}", MenuButtonRole.Chapter, title, new MenuRect(x, thumbY + ThumbHeight + 10 + pad, ThumbWidth, 8), FilmId: film.Id, ContentRef: chapterId));
                }
            }

            const int footerY = 990;
            var back = Truncate(custom.Label("back", Loc.T("disc.menu.mainMenu")), 22);
            draws.Add(new MenuText(back, MarginX, footerY, 32, theme.Text, false, MenuTextAlign.Left, font));
            buttons.Add(new MenuButtonDef("btn_back_main", MenuButtonRole.Navigate, back, new MenuRect(MarginX, footerY + 12, TextWidth(back, 32), 8), MainId));
            var previous = Truncate(custom.Label("previous", Loc.T("disc.menu.previous")), 14);
            var next = Truncate(custom.Label("next", Loc.T("disc.menu.next")), 14);
            if (p > 0)
            {
                draws.Add(new MenuText(previous, 1430, footerY, 32, theme.Text, false, MenuTextAlign.Left, font));
                buttons.Add(new MenuButtonDef("btn_prev", MenuButtonRole.Navigate, previous, new MenuRect(1430, footerY + 12, TextWidth(previous, 32), 8), ChapterPageId(p - 1)));
            }

            if (p < plan.Count - 1)
            {
                draws.Add(new MenuText(next, 1650, footerY, 32, theme.Text, false, MenuTextAlign.Left, font));
                buttons.Add(new MenuButtonDef("btn_next", MenuButtonRole.Navigate, next, new MenuRect(1650, footerY + 12, Math.Min(TextWidth(next, 32), SafeRight - 1650), 8), ChapterPageId(p + 1)));
            }

            pages.Add(new MenuPageDef(ChapterPageId(p), Loc.T("disc.menu.chaptersPage", ("n", p + 1)), Background(disc, custom), Math.Max(0.72, theme.Veil), MenuButtonShape.Line, draws, buttons) { Theme = theme, Collage = collage });
        }

        return pages;
    }

    private static MenuPageDef? BuildAudio(DiscSpec disc, IReadOnlyDictionary<string, string> playTargets, MenuTheme theme, MenuCustomization custom, List<string> collage)
    {
        if (disc.Films.All(f => f.Audio.Count < 2))
        {
            return null;
        }

        var font = theme.Font;
        var bold = font == MenuFont.Sans && theme.Id != "minimal";
        var line = theme.Shape == MenuButtonShape.Line;
        // The chosen track number (PSR1) applies to whichever film is played next, so the page is one list of options, not one per film.
        var draws = new List<MenuDraw> { new MenuText(Truncate(custom.Label("audio_title", custom.Label("audio", Loc.T("disc.menu.audio"))), 26), MarginX, 130, 64, theme.Text, bold, MenuTextAlign.Left, font, theme.Tracking) };
        draws.Add(new MenuText(Loc.T("disc.menu.audioHint"), MarginX + 2, 185, 28, theme.Muted, false, MenuTextAlign.Left, font));
        var buttons = new List<MenuButtonDef>();
        var maxTracks = disc.Films.Max(f => f.Audio.Count);
        for (var t = 0; t < maxTracks; t++)
        {
            var film = disc.Films.First(f => f.Audio.Count > t);
            var y = 340 + (t * 100);
            var label = $"{t + 1}. {film.Audio[t].Label}";
            var textLeft = MarginX + (line ? 0 : 58);
            draws.Add(new MenuText(label, textLeft, y, 46, theme.Text, false, MenuTextAlign.Left, font));
            buttons.Add(new MenuButtonDef($"btn_audio_{t + 1}", MenuButtonRole.Audio, film.Audio[t].Label, ClampSafe(ItemRect(theme.Shape, textLeft, TextWidth(label, 46), y, 46)), FilmId: playTargets[film.Id], ContentRef: film.Audio[t].Id));
        }

        const int footerY = 990;
        var back = Truncate(custom.Label("back", Loc.T("disc.menu.mainMenu")), 22);
        var backLeft = MarginX + (line ? 0 : 58);
        draws.Add(new MenuText(back, backLeft, footerY, 36, theme.Text, false, MenuTextAlign.Left, font));
        buttons.Add(new MenuButtonDef("btn_back_main", MenuButtonRole.Navigate, back, ClampSafe(ItemRect(theme.Shape, backLeft, TextWidth(back, 36), footerY, 36)), MainId));
        return new MenuPageDef(AudioId, Loc.T("disc.menu.audio"), Background(disc, custom), Math.Max(0.72, theme.Veil), theme.Shape, draws, buttons) { Theme = theme, Collage = collage };
    }
}
