using System.Globalization;
using Muninn.Core.Directing;
using Muninn.Core.Localization;

namespace Muninn.Core.Photobook;

/// <summary>The picture as it will be cropped: after the look's own crop and quarter turns (the boxes follow).</summary>
internal sealed record EffectivePhoto(BookPhoto Photo, double Aspect, double PixelsW, double PixelsH, List<BoxN> Faces, BoxN? Subject, BoxN? Focus)
{
    public static EffectivePhoto Of(BookPhoto p)
    {
        var faces = p.Faces.ToList();
        var subject = p.Subject;
        var focus = p.Focus;
        double w = p.Width, h = p.Height;
        if (p.Look is { } look)
        {
            if (look.Rotate is 90 or 180 or 270)
            {
                for (var i = 0; i < look.Rotate / 90; i++)
                {
                    faces = faces.Select(Turn).ToList();
                    subject = subject is null ? null : Turn(subject);
                    focus = focus is null ? null : Turn(focus);
                    (w, h) = (h, w);
                }
            }

            if (look.Crop is { } c)
            {
                faces = faces.Select(b => Into(c, b)).Where(b => b is not null).Select(b => b!).ToList();
                subject = subject is null ? null : Into(c, subject);
                focus = focus is null ? null : Into(c, focus);
                w *= c.W;
                h *= c.H;
            }
        }

        return new EffectivePhoto(p, w / Math.Max(1, h), w, h, faces, subject, focus);
    }

    private static BoxN Turn(BoxN b)
    {
        return new BoxN(1 - b.Y - b.H, b.X, b.H, b.W);
    }

    private static BoxN? Into(BoxN crop, BoxN b)
    {
        var x0 = Math.Max(b.X, crop.X);
        var y0 = Math.Max(b.Y, crop.Y);
        var x1 = Math.Min(b.Right, crop.Right);
        var y1 = Math.Min(b.Bottom, crop.Bottom);
        if (x1 <= x0 || y1 <= y0)
        {
            return null;
        }

        return new BoxN((x0 - crop.X) / crop.W, (y0 - crop.Y) / crop.H, (x1 - x0) / crop.W, (y1 - y0) / crop.H);
    }
}

/// <summary>Makes the pages of a book from its groups: picks the template of each, crops the pictures and sets the text.</summary>
internal sealed class BookComposer
{
    /// <summary>Nothing printed is smaller than this (points).</summary>
    public const double MinPt = 7;

    private string Ink => _layout.Theme?.Ink ?? "#26231f";

    private string Muted => _layout.Theme?.Muted ?? "#5f5a52";

    private string White => _layout.Theme?.Light ?? "#ffffff";

    /// <summary>Secondary text on the dark pages.</summary>
    private string Soft => _layout.Theme is { } t ? t.Light : "#d8d3c9";

    /// <summary>A small line in the cover's accent colour when it reads on white, else the quiet ink.</summary>
    private string AccentOnPaper => _layout.Theme?.Accent is { } a && BookColors.Contrast(a, "#ffffff") >= 4.5 ? a : Muted;

    private string AccentOnDark => _layout.Theme?.Accent is { } a && BookColors.Contrast(a, _layout.Theme!.Bg) >= 4.5 ? a : Soft;

    private string Serif(string weight)
    {
        return _layout.Theme?.TitleFont is { } id ? BookFonts.Cover(id, weight) : "Serif-" + weight;
    }

    private readonly BookFormat _format;
    private readonly BookLayout _layout;
    private readonly double _bleed;

    public BookComposer(BookFormat format, BookLayout layout)
    {
        _format = format;
        _layout = layout;
        _bleed = layout.BleedMm;
    }

    private bool Booklet => _format.Family == BookFamily.Booklet;

    public List<BookPage> Compose(IReadOnlyList<BookGroup> groups, out List<BookWarning> warnings)
    {
        warnings = new List<BookWarning>();
        var pages = new List<BookPage>();
        var previous = new List<string>();
        string? lastLine = null;
        for (var i = 0; i < groups.Count; i++)
        {
            var index = i + 1;
            var group = groups[i];
            var page = group.Kind switch
            {
                PageKinds.Cover => Cover(group, index),
                PageKinds.Back => Back(group, index),
                PageKinds.Map => MapPage(group, index),
                PageKinds.Opener => Opener(group, index),
                PageKinds.Tracks => Tracks(group, index),
                PageKinds.Journal => Journal(group, index),
                PageKinds.Notes => Notes(group, index),
                PageKinds.Blank => new BookPage { Index = index, Kind = PageKinds.Blank },
                _ => Photos(group, index, previous, ref lastLine),
            };
            pages.Add(page);
            previous.Add(page.TemplateId ?? page.Kind);
        }

        // Two full-height pictures facing each other would leave the middle of the spread white: they move against the spine and meet there.
        for (var i = 1; i + 1 < pages.Count; i++)
        {
            if (pages[i].Index % 2 == 0 && pages[i].TemplateId == "one-tall" && pages[i + 1].TemplateId == "one-tall" && string.IsNullOrEmpty(groups[i].Template) && string.IsNullOrEmpty(groups[i + 1].Template))
            {
                string? line = null;
                pages[i] = Photos(groups[i] with { Template = "one-tall-inner" }, pages[i].Index, previous.Take(i).ToList(), ref line);
                line = null;
                pages[i + 1] = Photos(groups[i + 1] with { Template = "one-tall-inner" }, pages[i + 1].Index, previous.Take(i + 1).ToList(), ref line);
                i++;
            }
        }

        foreach (var page in pages)
        {
            foreach (var slot in page.Slots)
            {
                if (slot.Dpi > 0 && slot.Dpi < _layout.Dpi - 0.5)
                {
                    warnings.Add(new BookWarning("dpi", page.Index, slot.PhotoId, Math.Round(slot.Dpi)));
                }
            }
        }

        return pages;
    }

    // ---------- geometry helpers ----------

    private PageGeo Geo(int index)
    {
        return PageGeo.For(_format, index);
    }

    private (BookSlot Slot, CropResult Crop) MakeSlot(EffectivePhoto e, RectMm rect, bool allowBleed = true)
    {
        var x0 = rect.X;
        var y0 = rect.Y;
        var x1 = rect.Right;
        var y1 = rect.Bottom;
        var bleeds = false;
        if (allowBleed)
        {
            const double eps = 0.3;
            if (x0 <= eps)
            {
                x0 = -_bleed;
                bleeds = true;
            }

            if (y0 <= eps)
            {
                y0 = -_bleed;
                bleeds = true;
            }

            if (x1 >= _format.WidthMm - eps)
            {
                x1 = _format.WidthMm + _bleed;
                bleeds = true;
            }

            if (y1 >= _format.HeightMm - eps)
            {
                y1 = _format.HeightMm + _bleed;
                bleeds = true;
            }
        }

        var w = x1 - x0;
        var h = y1 - y0;
        var crop = SafeCrop.Compute(e.Aspect, w / h, e.Faces, e.Subject, e.Focus);
        var dpi = Math.Min(e.PixelsW * crop.Crop.W / (w / 25.4), e.PixelsH * crop.Crop.H / (h / 25.4));
        return (new BookSlot { PhotoId = e.Photo.Id, X = Math.Round(x0, 2), Y = Math.Round(y0, 2), W = Math.Round(w, 2), H = Math.Round(h, 2), Crop = crop.Crop, Dpi = Math.Round(dpi, 1), Bleeds = bleeds }, crop);
    }

    private EffectivePhoto Effective(string id)
    {
        return EffectivePhoto.Of(_layout.Photos[id]);
    }

    private BookText Text(string role, string text, RectMm box, string font, double pt, string? color = null, string align = "left", double tracking = 0, bool upper = false, bool bottom = false, double lineHeight = 1.3, double opacity = 1, bool shadow = false)
    {
        return new BookText { Role = role, Text = text, X = Math.Round(box.X, 2), Y = Math.Round(box.Y, 2), W = Math.Round(box.W, 2), H = Math.Round(box.H, 2), Font = font, SizePt = Math.Round(Math.Max(MinPt, pt), 2), Color = color ?? Ink, Align = align, Tracking = tracking, Uppercase = upper, BottomAnchor = bottom, LineHeight = lineHeight, Opacity = opacity, Shadow = shadow };
    }

    // ---------- fixed pages ----------

    private BookPage Cover(BookGroup group, int index)
    {
        var g = Geo(index);
        var page = new BookPage { Index = index, Kind = PageKinds.Cover, TemplateId = Booklet ? "bk-cover" : "hero", Scrim = 0.78 };
        var slots = new List<BookSlot>();
        if (group.PhotoIds.Count > 0)
        {
            slots.Add(MakeSlot(Effective(group.PhotoIds[0]), new RectMm(0, 0, g.W, g.H)).Slot);
        }
        else
        {
            page = page with { Background = "ink", Scrim = 0 };
        }

        var ts = g.Ts;
        var titleSize = (Booklet ? 24 : 40) * ts;
        var subtitleSize = (Booklet ? 7.5 : 9.5) * ts;
        var texts = new List<BookText>();
        var bottom = g.H - g.T;
        var subtitleBox = new RectMm(g.L, bottom - (6 * ts), g.LW, 6 * ts);
        if (!string.IsNullOrWhiteSpace(group.Subtitle))
        {
            texts.Add(Text("subtitle", group.Subtitle!, subtitleBox, "Sans-Regular", subtitleSize, White, "left", 0.2, true, false, 1.2, 1, true));
        }

        var titleBox = new RectMm(g.L, bottom - (12 * ts) - (g.H * 0.34), g.LW * (Booklet ? 1 : 0.8), g.H * 0.34);
        texts.Add(Text("title", group.Title ?? string.Empty, titleBox, Serif("Bold"), titleSize, White, "left", 0, false, true, 1.08, 1, true));
        return page with { Slots = slots, Texts = texts };
    }

    private BookPage Back(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var texts = new List<BookText>();
        var y = g.T + (g.H * 0.12);
        if (!string.IsNullOrWhiteSpace(group.Title))
        {
            texts.Add(Text("title", group.Title!, new RectMm(g.L, y, g.LW, 30 * ts), Serif("Bold"), (Booklet ? 15 : 24) * ts, White, "left", 0, false, false, 1.15));
        }

        if (!string.IsNullOrWhiteSpace(group.Subtitle))
        {
            texts.Add(Text("subtitle", group.Subtitle!, new RectMm(g.L, y + ((Booklet ? 17 : 22) * ts), g.LW, 8 * ts), "Sans-Regular", (Booklet ? 7 : 8.5) * ts, AccentOnDark, "left", 0.16, true, false, 1.2));
        }

        if (group.Lines.Count > 0)
        {
            var top = y + ((Booklet ? 30 : 42) * ts);
            texts.Add(Text("credits", string.Join('\n', group.Lines), new RectMm(g.L, top, g.LW * (Booklet ? 1 : 0.62), g.B - top - (10 * ts)), "Sans-Regular", (Booklet ? 7.5 : 8.5) * ts, Soft, "left", 0, false, false, 1.5));
        }

        texts.Add(Text("footer", Loc.T("photobook.madeWith"), new RectMm(g.L, g.B - (4 * ts), g.LW, 4 * ts), "Sans-Regular", MinPt * Math.Max(1, ts), Soft, "left", 0.14, true, false, 1.2));
        return new BookPage { Index = index, Kind = PageKinds.Back, Background = "ink", Texts = texts };
    }

    private BookPage MapPage(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var texts = new List<BookText>
        {
            Text("title", group.Title ?? Loc.T("photobook.map"), new RectMm(g.L, g.T, g.LW, 14 * ts), Serif("Regular"), (Booklet ? 15 : 22) * ts, Ink, "left", 0, false, false, 1.1),
        };
        if (!string.IsNullOrWhiteSpace(group.Subtitle))
        {
            texts.Add(Text("subtitle", group.Subtitle!, new RectMm(g.L, g.T + (Booklet ? 9 : 12) * ts, g.LW, 6 * ts), "Sans-Regular", (Booklet ? 7 : 8.5) * ts, Muted, "left", 0.16, true, false, 1.2));
        }

        var top = g.T + ((Booklet ? 17 : 24) * ts);
        var map = new BookMapSpec(g.L, top, g.LW, g.B - top - g.Footer, _layout.Stops, _layout.Track, false);
        return new BookPage { Index = index, Kind = PageKinds.Map, Map = map, Texts = texts.Concat(Footer(g, index, null)).ToList() };
    }

    private BookPage Tracks(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var size = (Booklet ? 8 : 9) * ts;
        var texts = new List<BookText>
        {
            Text("title", group.Title ?? Loc.T("photobook.soundtrack"), new RectMm(g.L, g.T, g.LW, 14 * ts), Serif("Regular"), (Booklet ? 15 : 22) * ts, Ink, "left", 0, false, false, 1.1),
        };
        var y = g.T + ((Booklet ? 17 : 24) * ts);
        if (group.Lines.Count > 0)
        {
            var h = Math.Min(g.B - y - (18 * ts), (group.Lines.Count * size * 0.5 * 1.7) + 6);
            texts.Add(Text("tracks", string.Join('\n', group.Lines), new RectMm(g.L, y, g.LW, h), "Sans-Regular", size, Ink, "left", 0, false, false, 1.6));
            y += h + (5 * ts);
        }

        if (group.Lines2.Count > 0)
        {
            texts.Add(Text("licensed", Loc.T("photobook.musicLicensed"), new RectMm(g.L, y, g.LW, 5 * ts), "Sans-Bold", 6.5 * ts, Muted, "left", 0.16, true, false, 1.2));
            texts.Add(Text("credits", string.Join('\n', group.Lines2), new RectMm(g.L, y + (6 * ts), g.LW, Math.Max(10, g.B - y - (6 * ts) - g.Footer)), "Sans-Regular", size * 0.85, Muted, "left", 0, false, false, 1.5));
        }

        return new BookPage { Index = index, Kind = PageKinds.Tracks, Texts = texts.Concat(Footer(g, index, null)).ToList() };
    }

    private BookPage Notes(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var texts = new List<BookText>
        {
            Text("title", Loc.T("photobook.notes"), new RectMm(g.L, g.T, g.LW, 10 * ts), Serif("Regular"), (Booklet ? 13 : 18) * ts, Ink, "left", 0, false, false, 1.1),
        };
        return new BookPage { Index = index, Kind = PageKinds.Notes, Texts = texts, Ruled = true };
    }

    private BookPage Opener(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var pageAspect = g.W / g.H;
        var candidates = BookTemplates.All.Where(t => t.Kind == "opener").ToList();
        var e = group.PhotoIds.Count > 0 ? Effective(group.PhotoIds[0]) : null;
        BookTemplate best = candidates[0];
        if (!string.IsNullOrEmpty(group.Template) && BookTemplates.Find(group.Template) is { Kind: "opener" } chosen)
        {
            best = chosen;
        }
        else if (e is not null)
        {
            // The picture goes where it is cropped least: wide pictures on top, tall ones at the side.
            var bestCost = double.MaxValue;
            foreach (var t in candidates)
            {
                var rect = t.Build(g, new[] { e.Aspect }, false).Slots[0];
                var (_, crop) = MakeSlot(e, rect);
                var cost = Math.Abs(Math.Log(e.Aspect / rect.Aspect)) + (crop.CutsFace ? 6 : 0);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = t;
                }
            }
        }

        var geo = best.Build(g, new[] { e?.Aspect ?? 1.5 }, false);
        var slots = new List<BookSlot>();
        if (e is not null)
        {
            slots.Add(MakeSlot(e, geo.Slots[0]).Slot);
        }

        var area = geo.TextArea!;
        var texts = new List<BookText>();
        if (group.Number > 0)
        {
            texts.Add(Text("number", group.Number.ToString("D2", CultureInfo.InvariantCulture), new RectMm(area.X, area.Y, area.W, 8 * ts), Serif("Italic"), 13 * ts, AccentOnPaper, "left", 0.06, false, false, 1.1));
        }

        var titleTop = area.Y + (group.Number > 0 ? 10 * ts : 0);
        var titleHeight = Math.Max(14 * ts, area.H - (group.Number > 0 ? 10 * ts : 0) - (Subtitle(group) ? 14 * ts : 0));
        texts.Add(Text("title", group.Title ?? string.Empty, new RectMm(area.X, titleTop, area.W, titleHeight), Serif("Bold"), 36 * ts, Ink, "left", 0, false, false, 1.1));
        if (Subtitle(group))
        {
            texts.Add(Text("subtitle", group.Subtitle!, new RectMm(area.X, area.Bottom - (11 * ts), area.W, 11 * ts), "Sans-Regular", 8.5 * ts, AccentOnPaper, "left", 0.16, true, true, 1.3));
        }

        _ = pageAspect;
        return new BookPage { Index = index, Kind = PageKinds.Opener, TemplateId = best.Id, Slots = slots, Texts = texts, Alternatives = candidates.Select(t => t.Id).ToList() };
    }

    private static bool Subtitle(BookGroup g)
    {
        return !string.IsNullOrWhiteSpace(g.Subtitle);
    }

    // ---------- booklet journal ----------

    private BookPage Journal(BookGroup group, int index)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var effective = group.PhotoIds.Select(Effective).ToList();
        if (effective.Count == 0)
        {
            var plain = new List<BookText>
            {
                Text("title", group.Title ?? string.Empty, new RectMm(g.L, g.T, g.LW, 14 * ts), Serif("Bold"), 14 * ts, Ink, "left", 0, false, false, 1.1),
                Text("caption", group.Body ?? string.Empty, new RectMm(g.L, g.T + (16 * ts), g.LW, g.LH - (16 * ts)), "Sans-Regular", 8 * ts, Ink, "left", 0, false, false, 1.45),
            };
            return new BookPage { Index = index, Kind = PageKinds.Journal, Texts = plain };
        }

        var candidates = BookTemplates.All.Where(t => t.Kind == "journal" && t.Photos == effective.Count).ToList();
        if (candidates.Count == 0)
        {
            candidates = BookTemplates.All.Where(t => t.Kind == "journal" && t.Photos == 1).ToList();
            effective = effective.Take(1).ToList();
        }

        var template = candidates.FirstOrDefault(t => t.Id == group.Template);
        if (template is null)
        {
            // an odd page gets the picture inside the margins, an even one lets it bleed: a little variety through the booklet
            template = candidates.FirstOrDefault(t => t.Id == (index % 2 == 0 ? "bk-1-bleed" : "bk-1")) ?? candidates[0];
        }

        var geo = template.Build(g, effective.Select(e => e.Aspect).ToList(), false);
        var titleH = 11 * ts;
        if (template.Id is "bk-1" or "bk-2")
        {
            geo = FillJournal(template.Id, g, geo, effective, JournalTextHeight(group, g, titleH));
        }

        var slots = new List<BookSlot>();
        for (var i = 0; i < effective.Count; i++)
        {
            slots.Add(MakeSlot(effective[i], geo.Slots[i]).Slot);
        }

        var area = geo.TextArea!;
        var texts = new List<BookText>();
        texts.Add(Text("title", group.Title ?? string.Empty, new RectMm(area.X, area.Y, area.W, titleH), Serif("Bold"), 15 * ts, Ink, "left", 0, false, false, 1.1));
        var y = area.Y + titleH + (0.5 * ts);
        if (Subtitle(group))
        {
            texts.Add(Text("subtitle", group.Subtitle!, new RectMm(area.X, y, area.W, 5 * ts), "Sans-Regular", 7 * ts, AccentOnPaper, "left", 0.12, true, false, 1.2));
            y += 7 * ts;
        }

        if (!string.IsNullOrWhiteSpace(group.Body))
        {
            texts.Add(Text("caption", group.Body!, new RectMm(area.X, y, area.W, Math.Max(8, area.Bottom - y)), "Sans-Regular", 8.5 * ts, Ink, "left", 0, false, false, 1.45));
        }

        return new BookPage { Index = index, Kind = PageKinds.Journal, TemplateId = template.Id, Slots = slots, Texts = texts, Alternatives = candidates.Select(t => t.Id).ToList() };
    }

    /// <summary>Height the title, the place line and the text of a journal page need under the pictures.</summary>
    private static double JournalTextHeight(BookGroup group, PageGeo g, double titleH)
    {
        var ts = g.Ts;
        var need = titleH + (0.5 * ts) + (Subtitle(group) ? 7 * ts : 0);
        if (!string.IsNullOrWhiteSpace(group.Body))
        {
            // the text is never given less than a third of the live height: a long one still shrinks to fit its box as before
            need += Math.Min(g.LH / 3, Math.Max(8, BookRenderer.TextHeightMm(group.Body!, "Sans-Regular", 8.5 * ts, g.LW, 1.45)));
        }

        return need;
    }

    /// <summary>
    /// A journal page inside the margins uses the whole live height: the pictures grow into the room the text below them does not need, as long as that
    /// shows more of them (a slot wider than its picture gets taller until the shapes match; one already narrower is not cropped further). Whatever room is
    /// left is shared above and below the pictures and the text (two parts above, three below), so no empty band stays at the foot of the page.
    /// </summary>
    private static TemplateGeometry FillJournal(string id, PageGeo g, TemplateGeometry geo, IReadOnlyList<EffectivePhoto> photos, double textNeed)
    {
        var start = geo.Slots.Max(s => s.Bottom) - g.T;
        var most = g.LH - g.Gap - textNeed;
        double Shown(double h)
        {
            var slots = BookTemplates.JournalSlots(id, g, h);
            var sum = 0.0;
            for (var i = 0; i < slots.Count && i < photos.Count; i++)
            {
                var s = slots[i].Aspect;
                var p = Math.Max(0.05, photos[i].Aspect);
                sum += Math.Min(s / p, p / s);
            }

            return sum;
        }

        var best = start;
        if (most > start + 0.5)
        {
            var bestShown = Shown(start);
            for (var h = start + 0.5; h <= most + 1e-6; h += 0.5)
            {
                var shown = Shown(h);
                if (shown >= bestShown - 1e-4)
                {
                    // as much of the pictures as before or more: the taller the better
                    best = h;
                    bestShown = Math.Max(bestShown, shown);
                }
            }
        }

        var room = Math.Max(0, g.LH - best - g.Gap - textNeed);
        var shift = room * 0.4;
        var placed = BookTemplates.JournalSlots(id, g, best).Select(r => r with { Y = r.Y + shift }).ToList();
        var top = placed.Max(r => r.Bottom) + g.Gap;
        return geo with { Slots = placed, TextArea = new RectMm(g.L, top, g.LW, g.B - top) };
    }

    // ---------- photo pages ----------

    private BookPage Photos(BookGroup group, int index, List<string> previous, ref string? lastLine)
    {
        var g = Geo(index);
        var ts = g.Ts;
        var ids = group.PhotoIds;
        var photos = ids.Select(id => _layout.Photos[id]).ToList();
        var caption = photos.Select(p => p.Caption).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        var line = PageLine(photos);
        var single = ids.Count == 1;
        // A single picture gets a caption: the person's own words, else the place and the date.
        var captionText = caption ?? (single ? line : null);
        var hasCaption = !string.IsNullOrWhiteSpace(captionText);

        var candidates = BookTemplates.All.Where(t => t.Kind == "photos" && t.Photos == ids.Count).ToList();
        if (candidates.Count == 0)
        {
            // more than four pictures never reach a page; a page without pictures is a blank one
            return new BookPage { Index = index, Kind = PageKinds.Blank };
        }

        var effective = ids.Select(Effective).ToList();
        (BookTemplate Template, int[] Order, double Cost)? pick = null;
        var ranked = new List<(BookTemplate Template, int[] Order, double Cost)>();
        foreach (var t in candidates)
        {
            if (t.Hero || (t.Id is "one-inset" or "one-tall-inner" && group.Template != t.Id))
            {
                // a framed picture with a wide white margin is only used when a person picks it
                continue;
            }

            if (t.Id == "one-framed" && group.Template != t.Id && single && effective[0].Aspect < 0.9 && g.W >= g.H * 0.95)
            {
                // a lone upright picture framed on a wide or square page is a small island in white: it takes the full height (one-tall) or the page (one-fill)
                continue;
            }

            var best = BestOrder(t, g, effective, hasCaption, group.Locked);
            var cost = best.Cost;
            var seen = previous.Count > 0 && previous[^1] == t.Id ? 0.9 : 0;
            seen += previous.Count > 1 && previous[^2] == t.Id ? 0.3 : 0;
            if (t.Id == "one-tall" && !g.LeftPage)
            {
                // two full-height pictures facing each other are a mirrored pair, not a repetition
                seen = 0;
            }
            cost += seen + (Jitter(_layout.Seed, index, t.Id) * 0.25);
            ranked.Add((t, best.Order, cost));
        }

        ranked = ranked.OrderBy(r => r.Cost).ThenBy(r => r.Template.Id, StringComparer.Ordinal).ToList();
        if (!string.IsNullOrEmpty(group.Template) && ranked.FirstOrDefault(r => r.Template.Id == group.Template) is { Template: not null } wanted)
        {
            pick = wanted;
        }
        else if (!string.IsNullOrEmpty(group.Template) && group.Template == "hero" && BookTemplates.Find("hero") is { } hero)
        {
            var heroBest = BestOrder(hero, g, effective, hasCaption, group.Locked);
            // a full-page picture must not cut a face: otherwise it is framed
            pick = heroBest.CutsFace && ranked.Count > 0 ? ranked[0] : (hero, heroBest.Order, heroBest.Cost);
        }
        else if (ranked.Count > 0)
        {
            pick = ranked[0];
        }

        if (pick is null)
        {
            return new BookPage { Index = index, Kind = PageKinds.Blank };
        }

        var chosen = pick.Value;
        var ordered = chosen.Order.Select(i => effective[i]).ToList();
        var geometry = chosen.Template.Build(g, ordered.Select(e => e.Aspect).ToList(), hasCaption);
        var slots = new List<BookSlot>();
        for (var i = 0; i < ordered.Count; i++)
        {
            slots.Add(MakeSlot(ordered[i], geometry.Slots[i]).Slot);
        }

        var texts = new List<BookText>();
        var hero2 = chosen.Template.Hero;
        if (hasCaption && geometry.Caption is { } box)
        {
            texts.Add(Text("caption", captionText!, box, "Sans-Regular", 9 * ts, hero2 ? White : Ink, "left", 0, false, false, 1.4, 1, hero2));
        }

        if (!hero2)
        {
            texts.AddRange(Footer(g, index, single && hasCaption && caption is null ? null : (line == lastLine ? null : line)));
            lastLine = line ?? lastLine;
        }
        else
        {
            lastLine = line ?? lastLine;
        }

        return new BookPage
        {
            Index = index,
            Kind = PageKinds.Photos,
            TemplateId = chosen.Template.Id,
            Scrim = hero2 && hasCaption ? 0.55 : 0,
            Slots = slots,
            Texts = texts,
            Alternatives = candidates.Where(t => !t.Hero || t.Id == chosen.Template.Id || ids.Count == 1).Select(t => t.Id).ToList(),
        };
    }

    private IEnumerable<BookText> Footer(PageGeo g, int index, string? line)
    {
        var ts = g.Ts;
        var left = g.LeftPage;
        var text = line is null ? index.ToString(CultureInfo.InvariantCulture) : (left ? $"{index}    {line}" : $"{line}    {index}");
        var box = new RectMm(g.L, _format.HeightMm - (g.T * 0.62) - (3.2 * ts), g.LW, 4 * ts);
        yield return Text("footer", text, box, "Sans-Regular", MinPt * Math.Max(1, ts), Muted, left ? "left" : "right", 0.1, false, false, 1.2);
    }

    /// <summary>«Gijón · 12 de agosto de 2025»: the place and the date of the pictures on the page, as far as they agree.</summary>
    private static string? PageLine(IReadOnlyList<BookPhoto> photos)
    {
        var places = photos.Select(p => p.Place).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToList();
        var days = photos.Where(p => p.TakenAt is not null).Select(p => p.TakenAt!.Value.DateTime.Date).Distinct().ToList();
        var parts = new List<string>();
        if (places.Count is >= 1 and <= 2)
        {
            parts.Add(string.Join(" · ", places!));
        }

        if (days.Count > 0 && days.Count <= 3)
        {
            if (IntroText.Date(days) is { } date)
            {
                parts.Add(date);
            }
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static double Jitter(int seed, int page, string id)
    {
        unchecked
        {
            var h = (uint)2166136261;
            foreach (var c in $"{seed}|{page}|{id}")
            {
                h = (h ^ c) * 16777619;
            }

            return (h % 1000) / 1000.0;
        }
    }

    private (int[] Order, double Cost, bool CutsFace) BestOrder(BookTemplate t, PageGeo g, List<EffectivePhoto> photos, bool hasCaption, bool locked)
    {
        var n = photos.Count;
        var best = (Order: Enumerable.Range(0, n).ToArray(), Cost: double.MaxValue, CutsFace: false);
        foreach (var order in locked ? new[] { Enumerable.Range(0, n).ToArray() } : Permutations(n))
        {
            var ordered = order.Select(i => photos[i]).ToList();
            var geo = t.Build(g, ordered.Select(e => e.Aspect).ToList(), hasCaption);
            var cost = 0.0;
            var cuts = false;
            var areas = geo.Slots.Select(s => s.W * s.H).ToList();
            var totalArea = areas.Sum();
            var totalImportance = Math.Max(1e-6, ordered.Sum(e => e.Photo.Importance + 0.05));
            for (var i = 0; i < n; i++)
            {
                var e = ordered[i];
                var slot = geo.Slots[i];
                var (made, crop) = MakeSlot(e, slot);
                var w = made.W;
                var h = made.H;
                cost += Math.Abs(Math.Log(e.Aspect / (w / h)));
                if (crop.CutsFace)
                {
                    cost += 6;
                    cuts = true;
                }

                if (crop.CutsSubject)
                {
                    cost += 1.5;
                }

                if (made.Dpi < _layout.Dpi)
                {
                    cost += Math.Min(2, (_layout.Dpi - made.Dpi) / _layout.Dpi * 2.5);
                }

                if (n == 1 && !t.Hero)
                {
                    // a picture alone on a page should fill it: no white band, no small print lost in the page
                    var page = g.Area;
                    var covered = Math.Min(1, w * h / Math.Max(1, page.W * page.H));
                    cost += 1.6 * (1 - covered);
                    if (e.Aspect < 0.9 && w < g.W * 0.45)
                    {
                        cost += 2;
                    }
                }

                if (n > 1 && totalArea > 0)
                {
                    cost += 1.4 * Math.Abs((areas[i] / totalArea) - ((e.Photo.Importance + 0.05) / totalImportance));
                }
            }

            // reading order: left to right, top to bottom, as the film
            var inversions = 0;
            for (var i = 0; i < n; i++)
            {
                for (var j = i + 1; j < n; j++)
                {
                    if (order[i] > order[j])
                    {
                        inversions++;
                    }
                }
            }

            cost += 0.45 * inversions;
            if (cost < best.Cost - 1e-9)
            {
                best = (order, cost, cuts);
            }
        }

        return best;
    }

    private static IEnumerable<int[]> Permutations(int n)
    {
        var items = Enumerable.Range(0, n).ToArray();
        return Permute(items, 0);

        static IEnumerable<int[]> Permute(int[] a, int k)
        {
            if (k == a.Length - 1 || a.Length == 0)
            {
                yield return (int[])a.Clone();
                yield break;
            }

            for (var i = k; i < a.Length; i++)
            {
                (a[k], a[i]) = (a[i], a[k]);
                foreach (var p in Permute(a, k + 1))
                {
                    yield return p;
                }

                (a[k], a[i]) = (a[i], a[k]);
            }
        }
    }
}
