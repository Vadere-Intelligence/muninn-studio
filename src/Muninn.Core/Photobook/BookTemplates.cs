namespace Muninn.Core.Photobook;

public sealed record RectMm(double X, double Y, double W, double H)
{
    public double Right => X + W;

    public double Bottom => Y + H;

    public double Aspect => W / Math.Max(0.0001, H);
}

/// <summary>The measures of one page that the templates draw on (all in millimetres, from the top-left corner of the trim).</summary>
public sealed record PageGeo(double W, double H, double L, double T, double R, double B, double Gap, double Ts, bool LeftPage, double Footer, double CaptionH, BookFamily Family)
{
    public double LW => R - L;

    public double LH => B - T;

    /// <summary>Where pictures go: the live area without the line for the folio and the place.</summary>
    public RectMm Area => new(L, T, LW, LH - Footer);

    public static PageGeo For(BookFormat format, int pageIndex)
    {
        var m = BookFormats.MarginMm(format);
        var gutter = BookFormats.GutterMm(format);
        var left = pageIndex % 2 == 0;
        var ts = BookFormats.TypeScale(format);
        // pages: 1 is the cover (a right page), 2-3 the first spread: even pages are on the left.
        var l = m + (left ? 0 : gutter);
        var r = format.WidthMm - m - (left ? gutter : 0);
        return new PageGeo(format.WidthMm, format.HeightMm, l, m, r, format.HeightMm - m, BookFormats.GapMm(format), ts, left, 7 * ts, 13 * ts, format.Family);
    }
}

/// <summary>Where the pictures and the text of a template go.</summary>
public sealed record TemplateGeometry(List<RectMm> Slots, RectMm? Caption, RectMm? TextArea = null, bool Light = false);

/// <summary>
/// A page template: the places for N pictures on a page. The templates do not depend on the shape of the page: the layout tries all of them for the pictures it has
/// and keeps the one that crops the least (portrait pictures into tall slots, wide ones into wide slots).
/// </summary>
public sealed record BookTemplate(string Id, int Photos, string Kind, Func<PageGeo, IReadOnlyList<double>, bool, TemplateGeometry> Build, bool Hero = false, bool Adaptive = false);

public static class BookTemplates
{
    public static readonly IReadOnlyList<BookTemplate> All = Create();

    public static BookTemplate? Find(string? id)
    {
        return All.FirstOrDefault(t => t.Id == id);
    }

    private static RectMm Fit(RectMm box, double aspect, double alignY)
    {
        aspect = Math.Clamp(aspect, 0.55, 2.2);
        double w, h;
        if (box.W / box.H > aspect)
        {
            h = box.H;
            w = h * aspect;
        }
        else
        {
            w = box.W;
            h = w / aspect;
        }

        return new RectMm(box.X + ((box.W - w) / 2), box.Y + ((box.H - h) * alignY), w, h);
    }

    /// <summary>Like <see cref="Fit"/>, but the slot may be up to <paramref name="maxCrop"/> times wider or taller than the picture (the rest is cropped), so a page is not left with a white band.</summary>
    private static RectMm FitFill(RectMm box, double aspect, double alignY, double maxCrop = 1.3)
    {
        aspect = Math.Clamp(aspect, 0.55, 2.2);
        var target = Math.Clamp(box.W / box.H, aspect / maxCrop, aspect * maxCrop);
        return Fit(box, target, alignY);
    }

    private static List<RectMm> Split(RectMm a, bool columns, double gap, params double[] shares)
    {
        var total = shares.Sum();
        var list = new List<RectMm>();
        var span = (columns ? a.W : a.H) - (gap * (shares.Length - 1));
        var at = columns ? a.X : a.Y;
        foreach (var s in shares)
        {
            var size = span * s / total;
            list.Add(columns ? new RectMm(at, a.Y, size, a.H) : new RectMm(a.X, at, a.W, size));
            at += size + gap;
        }

        return list;
    }

    private static RectMm CaptionUnder(PageGeo g, RectMm slot)
    {
        return new RectMm(slot.X, slot.Bottom + (g.Gap * 0.8), Math.Min(slot.W, Math.Max(60 * g.Ts, slot.W)), g.CaptionH);
    }

    private static List<BookTemplate> Create()
    {
        var list = new List<BookTemplate>
        {
            new("hero", 1, "photos", (g, a, cap) => new TemplateGeometry(new() { new RectMm(0, 0, g.W, g.H) }, new RectMm(g.L, g.H - g.T - g.CaptionH, Math.Min(g.LW, 140 * g.Ts), g.CaptionH), null, true), Hero: true),
            new("one-framed", 1, "photos", (g, a, cap) =>
            {
                var area = g.Area;
                var avail = cap ? new RectMm(area.X, area.Y, area.W, area.H - g.CaptionH - g.Gap) : area;
                var slot = FitFill(avail, a.Count > 0 ? a[0] : 1.5, cap ? 0.0 : 0.5);
                return new TemplateGeometry(new() { slot }, cap ? CaptionUnder(g, slot) : null);
            }, Adaptive: true),
            new("one-tall", 1, "photos", (g, a, cap) =>
            {
                // a picture of its own, full height on the outer half of the page, the caption on the other half
                var w = g.W * 0.56;
                var photo = g.LeftPage ? new RectMm(0, 0, w, g.H) : new RectMm(g.W - w, 0, w, g.H);
                var gap = g.W * 0.05;
                var textX = g.LeftPage ? w + gap : g.L;
                var textW = g.LeftPage ? g.R - w - gap : g.W - w - g.L - gap;
                var caption = cap ? new RectMm(textX, g.B - g.Footer - g.CaptionH, textW, g.CaptionH) : null;
                return new TemplateGeometry(new() { photo }, caption);
            }),
            new("one-tall-inner", 1, "photos", (g, a, cap) =>
            {
                // the facing-pair form of one-tall: the picture against the spine, the caption on the outer half, so two of them meet in the middle of the spread
                var w = g.W * 0.56;
                var photo = g.LeftPage ? new RectMm(g.W - w, 0, w, g.H) : new RectMm(0, 0, w, g.H);
                var gap = g.W * 0.05;
                var textX = g.LeftPage ? g.L : w + gap;
                var textW = g.LeftPage ? g.W - w - g.L - gap : g.R - w - gap;
                var caption = cap ? new RectMm(textX, g.B - g.Footer - g.CaptionH, textW, g.CaptionH) : null;
                return new TemplateGeometry(new() { photo }, caption);
            }),
            new("one-inset", 1, "photos", (g, a, cap) =>
            {
                var area = g.Area;
                var inset = Math.Min(area.W, area.H) * 0.1;
                var box = new RectMm(area.X + inset, area.Y + inset, area.W - (2 * inset), area.H - (2 * inset) - (cap ? g.CaptionH + g.Gap : 0));
                var slot = Fit(box, a.Count > 0 ? a[0] : 1.5, cap ? 0.0 : 0.5);
                return new TemplateGeometry(new() { slot }, cap ? CaptionUnder(g, slot) : null);
            }, Adaptive: true),
            new("one-fill", 1, "photos", (g, a, cap) =>
            {
                var area = g.Area;
                var slot = cap ? new RectMm(area.X, area.Y, area.W, area.H - g.CaptionH - g.Gap) : area;
                return new TemplateGeometry(new() { slot }, cap ? CaptionUnder(g, slot) : null);
            }),
            new("two-cols", 2, "photos", (g, a, cap) => Two(g, cap, true, 1, 1)),
            new("two-rows", 2, "photos", (g, a, cap) => Two(g, cap, false, 1, 1)),
            new("two-lead-cols", 2, "photos", (g, a, cap) => Two(g, cap, true, 1.55, 1)),
            new("two-lead-rows", 2, "photos", (g, a, cap) => Two(g, cap, false, 1.55, 1)),
            new("three-lead-left", 3, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                var cols = Split(area, true, g.Gap, 1.5, 1);
                var rows = Split(cols[1], false, g.Gap, 1, 1);
                return new TemplateGeometry(new() { cols[0], rows[0], rows[1] }, Cap(g, area, cap));
            }),
            new("three-lead-top", 3, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                var rows = Split(area, false, g.Gap, 1.5, 1);
                var cols = Split(rows[1], true, g.Gap, 1, 1);
                return new TemplateGeometry(new() { rows[0], cols[0], cols[1] }, Cap(g, area, cap));
            }),
            new("three-cols", 3, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                return new TemplateGeometry(Split(area, true, g.Gap, 1, 1, 1), Cap(g, area, cap));
            }),
            new("three-rows", 3, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                return new TemplateGeometry(Split(area, false, g.Gap, 1, 1, 1), Cap(g, area, cap));
            }),
            new("four-grid", 4, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                var rows = Split(area, false, g.Gap, 1, 1);
                var top = Split(rows[0], true, g.Gap, 1, 1);
                var bottom = Split(rows[1], true, g.Gap, 1, 1);
                return new TemplateGeometry(new() { top[0], top[1], bottom[0], bottom[1] }, Cap(g, area, cap));
            }),
            new("four-lead-left", 4, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                var cols = Split(area, true, g.Gap, 1.7, 1);
                var rows = Split(cols[1], false, g.Gap, 1, 1, 1);
                return new TemplateGeometry(new() { cols[0], rows[0], rows[1], rows[2] }, Cap(g, area, cap));
            }),
            new("four-lead-top", 4, "photos", (g, a, cap) =>
            {
                var area = Body(g, cap);
                var rows = Split(area, false, g.Gap, 1.7, 1);
                var cols = Split(rows[1], true, g.Gap, 1, 1, 1);
                return new TemplateGeometry(new() { rows[0], cols[0], cols[1], cols[2] }, Cap(g, area, cap));
            }),
            new("chapter-opener-top", 1, "opener", (g, a, cap) =>
            {
                var photo = new RectMm(0, 0, g.W, g.H * 0.6);
                var text = new RectMm(g.L, photo.Bottom + (g.H * 0.05), g.LW, g.B - photo.Bottom - (g.H * 0.05));
                return new TemplateGeometry(new() { photo }, null, text);
            }),
            new("chapter-opener-side", 1, "opener", (g, a, cap) =>
            {
                var w = g.W * 0.56;
                var photo = g.LeftPage ? new RectMm(0, 0, w, g.H) : new RectMm(g.W - w, 0, w, g.H);
                var text = g.LeftPage ? new RectMm(w + (g.W * 0.05), g.T, g.R - w - (g.W * 0.05), g.LH) : new RectMm(g.L, g.T, g.W - w - g.L - (g.W * 0.05), g.LH);
                return new TemplateGeometry(new() { photo }, null, text);
            }),
            new("bk-cover", 1, "cover", (g, a, cap) => new TemplateGeometry(new() { new RectMm(0, 0, g.W, g.H) }, null, new RectMm(g.L, g.T, g.LW, g.LH), true), Hero: true),
            new("bk-1", 1, "journal", (g, a, cap) =>
            {
                var slots = JournalSlots("bk-1", g, g.LH * JournalPhotoShare);
                var bottom = slots[0].Bottom;
                return new TemplateGeometry(slots, null, new RectMm(g.L, bottom + g.Gap, g.LW, g.B - bottom - g.Gap));
            }),
            new("bk-1-bleed", 1, "journal", (g, a, cap) =>
            {
                var slot = new RectMm(0, 0, g.W, g.H * 0.64);
                return new TemplateGeometry(new() { slot }, null, new RectMm(g.L, slot.Bottom + g.Gap, g.LW, g.B - slot.Bottom - g.Gap));
            }),
            new("bk-2", 2, "journal", (g, a, cap) =>
            {
                var tall = g.H > g.W * 1.2;
                var photosH = g.LH * (tall ? JournalPhotoShare + 0.02 : JournalPhotoShare);
                var slots = JournalSlots("bk-2", g, photosH);
                var bottom = slots.Max(s => s.Bottom);
                return new TemplateGeometry(slots, null, new RectMm(g.L, bottom + g.Gap, g.LW, g.B - bottom - g.Gap));
            }),
        };
        return list;
    }

    /// <summary>
    /// The pictures of a booklet journal page inside the margins (<c>bk-1</c>, <c>bk-2</c>), taking <paramref name="photosH"/> of height from the top
    /// margin: one picture across the live width, or two side by side (stacked on a tall page).
    /// </summary>
    public static List<RectMm> JournalSlots(string id, PageGeo g, double photosH)
    {
        var box = new RectMm(g.L, g.T, g.LW, photosH);
        return id == "bk-2" ? Split(box, !(g.H > g.W * 1.2), g.Gap, 1, 1) : new List<RectMm> { box };
    }

    /// <summary>Share of the live height that the pictures of a booklet page take (about 60-65 % of the page): the text below needs the rest.</summary>
    public const double JournalPhotoShare = 0.70;

    private static RectMm Body(PageGeo g, bool caption)
    {
        var a = g.Area;
        return caption ? new RectMm(a.X, a.Y, a.W, a.H - g.CaptionH - g.Gap) : a;
    }

    private static RectMm? Cap(PageGeo g, RectMm area, bool caption)
    {
        return caption ? new RectMm(area.X, area.Bottom + (g.Gap * 0.8), area.W, g.CaptionH) : null;
    }

    private static TemplateGeometry Two(PageGeo g, bool caption, bool columns, double first, double second)
    {
        var area = Body(g, caption);
        return new TemplateGeometry(Split(area, columns, g.Gap, first, second), Cap(g, area, caption));
    }
}
