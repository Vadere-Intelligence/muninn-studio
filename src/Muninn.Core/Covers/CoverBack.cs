using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>A vertical stretch of the back of a cover that holds something (head, synopsis, middle, credits, meta).</summary>
public sealed record BackBlock(string Id, float Top, float Bottom);

/// <summary>Where the parts of a back went, to check that the panel is used from the top to the bottom.</summary>
public sealed record BackPlan(IReadOnlyList<BackBlock> Blocks, float LargestGap, float Height);

/// <summary>The back panel: title, synopsis, chapters (as a row of stills or a list) or a grid of stills, music credits and the line about the disc.</summary>
public static partial class CoverPainter
{
    public static void Back(PanelContext c, bool light)
    {
        BackCore(c, light, true);
    }

    /// <summary>Lays the back out without drawing, so tests can measure the empty bands.</summary>
    public static BackPlan PlanBack(PanelContext c, bool light)
    {
        return BackCore(c, light, false);
    }

    private static BackPlan BackCore(PanelContext c, bool light, bool draw)
    {
        var canvas = c.Canvas;
        var d = c.Design;
        var u = c.U;
        var ink = light ? c.PaperInk : c.Ink;
        var muted = ink.WithAlpha(210);
        var accent = light ? CoverAnalysis.Mix(c.Accent, c.PaperInk, 0.25) : c.Accent;
        var m = Math.Max(7f * u, 8f);
        var x = m;
        var w = c.W - (2 * m);
        var titleFace = c.TitleFace("jakarta");
        var regular = CoverFonts.Regular("jakarta");
        var bold = CoverFonts.Bold("jakarta");
        var wide = c.W > c.H * 1.05f;
        var blocks = new List<BackBlock>();

        // ---- the head: rule, title, subtitle
        var top = m + (c.Round ? 0 : 1f * u);
        var y = top;
        if (draw)
        {
            Fill(canvas, new SKRect(x, y, x + (5 * u), y + (0.9f * u)), accent);
        }

        y += 3.2f * u;
        var title = CoverText.Fit(d.Title, titleFace, w, 15 * u, 2, 6.4f * u, c.Floor(3.4f * u), 0, 1.12f);
        if (draw)
        {
            CoverText.Draw(canvas, title, titleFace, ink, x, y, w, TextAlign.Left);
        }

        y += title.Height + (1.6f * u);
        if (!string.IsNullOrWhiteSpace(d.Subtitle))
        {
            var subSize = c.Floor(3.1f * u);
            if (draw)
            {
                CoverText.Line(canvas, d.Subtitle, regular, subSize, c.Floor(2.2f * u), w, muted, x, y + (subSize * 0.85f), TextAlign.Left);
            }

            y += subSize * 1.35f;
        }

        var headBottom = y;
        blocks.Add(new BackBlock("head", top, headBottom));

        // ---- the bottom: credits, then the line about the disc
        var bottom = c.H - m;
        var meta = string.Join("  ·  ", new[] { d.Duration, d.Tech.Length > 0 ? d.Tech : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var metaSize = c.Floor(2.1f * u);
        var lowest = bottom;
        if (meta.Length > 0)
        {
            if (draw)
            {
                CoverText.Line(canvas, meta.ToUpperInvariant(), bold, metaSize, c.Floor(1.6f * u), w, ink.WithAlpha(225), x, bottom, TextAlign.Left, 0.14f);
            }

            lowest = bottom - (metaSize * 0.85f);
            blocks.Add(new BackBlock("meta", lowest, bottom));
        }

        var credits = d.Credits.Where(s => !string.IsNullOrWhiteSpace(s)).Take(c.H > 150 ? 6 : 4).ToList();
        if (credits.Count > 0)
        {
            var creditSize = c.Floor(2.05f * u);
            var headerSize = c.Floor(1.9f * u);
            var lineH = creditSize * 1.38f;
            using var font = CoverText.Font(regular, creditSize);
            var wrapped = Wrap(font, credits, w);
            var lines = Math.Min(wrapped.Count, 7);
            var height = headerSize + (1.0f * u) + creditSize + ((lines - 1) * lineH) + (0.3f * creditSize);
            var creditsBottom = (meta.Length > 0 ? lowest - (2.6f * u) : bottom);
            var creditsTop = creditsBottom - height;
            if (draw)
            {
                CoverText.Line(canvas, c.Text("covers.back.music").ToUpperInvariant(), bold, headerSize, headerSize * 0.8f, w, accent, x, creditsTop + headerSize, TextAlign.Left, 0.18f);
                using var paint = new SKPaint { Color = muted, IsAntialias = true };
                var by = creditsTop + headerSize + (1.0f * u) + creditSize;
                for (var i = 0; i < lines; i++)
                {
                    CoverText.DrawText(canvas, wrapped[i], x, by, SKTextAlign.Left, font, paint);
                    by += lineH;
                }
            }

            blocks.Add(new BackBlock("credits", creditsTop, creditsBottom));
            lowest = creditsTop;
        }

        // ---- the middle: synopsis and chapters or stills, spread over what is left
        var gap = 3.2f * u;
        var synopsisSize = c.Floor((wide ? 3.2f : 3.35f) * u);
        var hasSynopsis = !string.IsNullOrWhiteSpace(d.Synopsis);
        var space = lowest - headBottom;
        var maxSynopsis = Math.Min(space * 0.55f, c.H * (wide ? 0.34f : 0.3f));
        var synopsisH = hasSynopsis ? CoverText.Paragraph(canvas, d.Synopsis, regular, synopsisSize, x, 0, w, maxSynopsis, ink, 1.45f, draw: false) : 0f;
        var midAvail = space - synopsisH - (gap * 3);
        var midH = midAvail > 8 * u ? Middle(c, canvas, x, 0, w, midAvail, ink, muted, accent, false) : 0f;
        if (midH <= 0 && hasSynopsis)
        {
            // Nothing else to show: the synopsis is set larger to fill its panel.
            for (var mult = 1.6f; mult > 1.001f; mult -= 0.1f)
            {
                var size = synopsisSize * mult;
                var h = CoverText.Paragraph(canvas, d.Synopsis, regular, size, x, 0, w, space * 0.85f, ink, 1.45f, draw: false);
                if (h <= space * 0.62f)
                {
                    synopsisSize = size;
                    synopsisH = h;
                    break;
                }
            }
        }

        var parts = (hasSynopsis ? 1 : 0) + (midH > 0 ? 1 : 0);
        var slack = Math.Max(0, space - synopsisH - midH - (gap * (parts + 1)));
        var extra = parts > 0 ? Math.Min(slack / (parts + 1), 9f * u) : 0f;
        y = headBottom + gap + extra;
        if (hasSynopsis)
        {
            if (draw)
            {
                CoverText.Paragraph(canvas, d.Synopsis, regular, synopsisSize, x, y, w, maxSynopsis > synopsisH ? maxSynopsis : synopsisH + 1, ink, 1.45f);
            }

            blocks.Add(new BackBlock("synopsis", y, y + synopsisH));
            y += synopsisH + gap + extra;
        }

        if (midH > 0)
        {
            Middle(c, canvas, x, y, w, midAvail, ink, muted, accent, draw);
            blocks.Add(new BackBlock("middle", y, y + midH));
        }

        var ordered = blocks.OrderBy(b => b.Top).ToList();
        var largest = 0f;
        for (var i = 1; i < ordered.Count; i++)
        {
            largest = Math.Max(largest, ordered[i].Top - ordered[i - 1].Bottom);
        }

        return new BackPlan(ordered, largest, c.H);
    }

    private static List<string> Wrap(SKFont font, IReadOnlyList<string> items, float width)
    {
        var wrapped = new List<string>();
        foreach (var item in items)
        {
            var line = string.Empty;
            foreach (var word in item.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Muninn.Core.Text.FallbackText.Measure(next, font) > width)
                {
                    wrapped.Add(line);
                    line = word;
                }
                else
                {
                    line = next;
                }
            }

            if (line.Length > 0)
            {
                wrapped.Add(line);
            }
        }

        return wrapped;
    }

    /// <summary>The pictures the back can show: the film's other pictures, or the hero when there is nothing else.</summary>
    private static List<CoverImage> Stills(PanelContext c)
    {
        var d = c.Design;
        var list = d.Images.Where(i => d.Hero is null || i.Path != d.Hero.Path).ToList();
        if (list.Count == 0 && d.Hero is not null)
        {
            list.Add(d.Hero);
        }

        return list;
    }

    /// <summary>Draws (or only measures) what goes in the middle of a back and returns the height it takes (at most <paramref name="h"/>).</summary>
    private static float Middle(PanelContext c, SKCanvas canvas, float x, float y, float w, float h, SKColor ink, SKColor muted, SKColor accent, bool draw)
    {
        var d = c.Design;
        if (d.BackMode == "none")
        {
            return 0;
        }

        var chapters = d.Chapters;
        if (d.BackMode == "chapters" && chapters.Count >= 2)
        {
            var cards = Stills(c).Count > 0 ? ChapterCards(c, x, y, w, h, ink, muted, accent, draw) : 0f;
            return cards > 0 ? cards : ChapterList(c, x, y, w, h, ink, muted, accent, draw);
        }

        return Grid(c, x, y, w, h, draw);
    }

    /// <summary>A grid of the film's pictures that fills the room it is given: one row of big stills when there is little room, up to three rows.</summary>
    private static float Grid(PanelContext c, float x, float y, float w, float h, bool draw)
    {
        var stills = Stills(c);
        if (c.Design.Hero is { } hero && c.Design.Images.Count > 0)
        {
            stills = new List<CoverImage>(c.Design.Images) { hero };
        }

        if (stills.Count == 0 || h < 10 * c.U)
        {
            return 0;
        }

        var cols = Math.Min(3, stills.Count);
        var gap = 1.4f * c.U;
        var cell = (w - (gap * (cols - 1))) / cols;
        var rows = Math.Min(3, (int)Math.Ceiling(Math.Min(stills.Count, 9) / (double)cols));
        while (rows > 1 && ((h - (gap * (rows - 1))) / rows) < cell * 0.5f)
        {
            rows--;
        }

        var cellH = Math.Min(cell * 0.95f, (h - (gap * (rows - 1))) / rows);
        if (cellH < 8 * c.U * 0.5f)
        {
            return 0;
        }

        var n = Math.Min(stills.Count, rows * cols);
        if (draw)
        {
            for (var i = 0; i < n; i++)
            {
                var col = i % cols;
                var r = i / cols;
                var left = x + (col * (cell + gap));
                var rect = new SKRect(left, y + (r * (cellH + gap)), left + cell, y + (r * (cellH + gap)) + cellH);
                c.Canvas.Save();
                c.Canvas.ClipRect(rect);
                Picture(c, stills[i], rect);
                c.Canvas.Restore();
            }
        }

        var shownRows = (int)Math.Ceiling(n / (double)cols);
        return (shownRows * cellH) + ((shownRows - 1) * gap);
    }

    /// <summary>One card per chapter: a still, its number and title, its time. Picks the number of columns and the still's shape that use the room best.</summary>
    private static float ChapterCards(PanelContext c, float x, float y, float w, float h, SKColor ink, SKColor muted, SKColor accent, bool draw)
    {
        var chapters = c.Design.Chapters;
        var u = c.U;
        var n = Math.Min(chapters.Count, 12);
        var headerSize = c.Floor(1.9f * u);
        var headerH = headerSize + (2.2f * u);
        var avail = h - headerH;
        var capSize = c.Floor(2.2f * u);
        var capH = (capSize * 2.6f) + (0.8f * u);
        var gapX = 2f * u;
        var gapY = 2f * u;
        (int Cols, float Cw, float Ih, float Total)? best = null;
        foreach (var cols in new[] { Math.Min(n, 5), Math.Min(n, 4), Math.Min(n, 3), 2 }.Where(k => k >= 2).Distinct())
        {
            var rows = (int)Math.Ceiling(n / (double)cols);
            var cw = (w - (gapX * (cols - 1))) / cols;
            foreach (var aspect in new[] { 1.0f, 0.85f, 0.7f, 0.58f, 0.48f })
            {
                var ih = cw * aspect;
                var total = (rows * (ih + capH)) + ((rows - 1) * gapY);
                if (total <= avail && ih >= 9f * u * 0.5f + 4f)
                {
                    if (best is null || ih > best.Value.Ih + 0.01f)
                    {
                        best = (cols, cw, ih, total);
                    }

                    break;
                }
            }
        }

        if (best is null)
        {
            return 0;
        }

        var (columns, width, imageH, totalH) = best.Value;
        if (draw)
        {
            var bold = CoverFonts.Bold("jakarta");
            var regular = CoverFonts.Regular("jakarta");
            CoverText.Line(c.Canvas, c.Text("covers.back.chapters").ToUpperInvariant(), bold, headerSize, headerSize * 0.8f, w, accent, x, y + headerSize, TextAlign.Left, 0.18f);
            var stills = Stills(c);
            using var numFont = CoverText.Font(bold, capSize);
            using var titleFont = CoverText.Font(regular, capSize);
            using var accentPaint = new SKPaint { Color = accent, IsAntialias = true };
            using var inkPaint = new SKPaint { Color = ink.WithAlpha(240), IsAntialias = true };
            using var mutedPaint = new SKPaint { Color = muted, IsAntialias = true };
            for (var i = 0; i < n; i++)
            {
                var col = i % columns;
                var row = i / columns;
                var left = x + (col * (width + gapX));
                var topY = y + headerH + (row * (imageH + capH + gapY));
                var rect = new SKRect(left, topY, left + width, topY + imageH);
                c.Canvas.Save();
                c.Canvas.ClipRect(rect);
                Picture(c, stills[i % stills.Count], rect);
                c.Canvas.Restore();
                var base1 = topY + imageH + (capSize * 1.15f);
                var number = (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                CoverText.DrawText(c.Canvas, number, left, base1, SKTextAlign.Left, numFont, accentPaint);
                var numW = Muninn.Core.Text.FallbackText.Measure(number + " ", numFont);
                CoverText.DrawText(c.Canvas, CoverText.Ellipsize(titleFont, chapters[i].Title, width - numW, 0), left + numW, base1, SKTextAlign.Left, titleFont, inkPaint);
                CoverText.DrawText(c.Canvas, chapters[i].Time, left + numW, base1 + (capSize * 1.3f), SKTextAlign.Left, titleFont, mutedPaint);
            }
        }

        return headerH + totalH;
    }

    /// <summary>The chapters as a list, set as large as the room allows (two columns when they do not fit in one).</summary>
    private static float ChapterList(PanelContext c, float x, float y, float w, float h, SKColor ink, SKColor muted, SKColor accent, bool draw)
    {
        var chapters = c.Design.Chapters;
        var u = c.U;
        var headerSize = c.Floor(1.9f * u);
        var headerH = headerSize + (3f * u);
        if (h < headerH + (4 * u))
        {
            return 0;
        }

        var avail = h - headerH;
        var size = c.Floor(2.55f * u);
        var line = size * 1.62f;
        var perColumn = (int)Math.Floor(avail / line);
        if (perColumn < 2)
        {
            return 0;
        }

        var columns = chapters.Count > perColumn ? 2 : 1;
        var shown = Math.Min(chapters.Count, perColumn * columns);
        var rows = (int)Math.Ceiling(shown / (double)columns);

        // Scale up to the room: a short list is set larger, never past 4.4 % of the panel.
        size = Math.Clamp(avail / (rows * 1.62f), size, Math.Max(size, 4.4f * u));
        line = size * 1.62f;
        if (draw)
        {
            var bold = CoverFonts.Bold("jakarta");
            var regular = CoverFonts.Regular("jakarta");
            CoverText.Line(c.Canvas, c.Text("covers.back.chapters").ToUpperInvariant(), bold, headerSize, headerSize * 0.8f, w, accent, x, y + headerSize, TextAlign.Left, 0.18f);
            var gap = 5f * u;
            var colW = (w - (gap * (columns - 1))) / columns;
            using var font = CoverText.Font(regular, size);
            using var numFont = CoverText.Font(bold, size);
            using var inkPaint = new SKPaint { Color = ink.WithAlpha(240), IsAntialias = true };
            using var mutedPaint = new SKPaint { Color = muted, IsAntialias = true };
            using var accentPaint = new SKPaint { Color = accent, IsAntialias = true };
            using var rule = new SKPaint { Color = ink.WithAlpha(60), StrokeWidth = 0.12f };
            var perCol = (int)Math.Ceiling(shown / (double)columns);
            for (var i = 0; i < shown; i++)
            {
                var col = i / perCol;
                var row = i % perCol;
                var cx = x + (col * (colW + gap));
                var by = y + headerH + (row * line) + size;
                var number = (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                CoverText.DrawText(c.Canvas, number, cx, by, SKTextAlign.Left, numFont, accentPaint);
                var timeW = Muninn.Core.Text.FallbackText.Measure(chapters[i].Time, font);
                var titleW = colW - (size * 2.4f) - timeW - (size * 0.8f);
                CoverText.DrawText(c.Canvas, CoverText.Ellipsize(font, chapters[i].Title, titleW, 0), cx + (size * 2.4f), by, SKTextAlign.Left, font, inkPaint);
                CoverText.DrawText(c.Canvas, chapters[i].Time, cx + colW, by, SKTextAlign.Right, font, mutedPaint);
                c.Canvas.DrawLine(cx, by + (size * 0.45f), cx + colW, by + (size * 0.45f), rule);
            }
        }

        return headerH + (rows * line);
    }
}
