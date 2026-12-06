using Muninn.Core.Localization;
using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>How a render is done.</summary>
public sealed record RenderSettings
{
    /// <summary>Pixels per canvas unit used to size the pictures (dpi / 25.4 on paper; 1 for the thumbnail).</summary>
    public double PixelsPerUnit { get; init; } = 300 / 25.4;

    /// <summary>The longest side a picture is read at.</summary>
    public int MaxImagePx { get; init; } = 6000;

    /// <summary>Collected while drawing: pictures printed under the wanted resolution.</summary>
    public List<string> Warnings { get; init; } = new();

    public double TargetDpi { get; init; } = 300;
    public bool Print { get; init; } = true;
    public CoverGeo? Geo { get; init; }
}

/// <summary>What a style draws into: a panel with its colours, in millimetres (or pixels) with the origin at the panel's top-left.</summary>
public sealed class PanelContext
{
    public required SKCanvas Canvas { get; init; }
    public required CoverDesign Design { get; init; }
    public required CoverImageCache Images { get; init; }
    public required RenderSettings Settings { get; init; }
    public required PanelRole Role { get; init; }
    public required float W { get; init; }
    public required float H { get; init; }

    /// <summary>The panel plus the bleed on its outer sides (local coordinates; negative at the left and top).</summary>
    public required SKRect Outer { get; init; }

    /// <summary>The art runs in a circle (a disc) of this diameter at the middle; the hole is <see cref="HoleDiameter"/>.</summary>
    public bool Round { get; init; }
    public float HoleDiameter { get; init; }

    public SKColor Bg => CoverAnalysis.Parse(Design.Palette.Bg);
    public SKColor Ink => CoverAnalysis.Parse(Design.Palette.Ink);
    public SKColor Accent => CoverAnalysis.Parse(Design.Palette.Accent);
    public SKColor Paper => CoverAnalysis.Parse(Design.Palette.Paper);
    public SKColor PaperInk => CoverAnalysis.Parse(Design.Palette.PaperInk);

    public SKRect Local => new(0, 0, W, H);

    /// <summary>The hole as a fraction of the disc.</summary>
    public float HoleFraction => W > 0 ? HoleDiameter / W : 0;

    /// <summary>Where, as a fraction of the height, the free part of a disc below its hole starts.</summary>
    public float BelowHole => 0.5f + (HoleFraction / 2) + 0.03f;

    /// <summary>Millimetres per 1 % of the shorter side: a unit that makes type and spacing scale with the panel.</summary>
    public float U => Math.Min(W, H) / 100f;

    /// <summary>The panel is a case or booklet page (not a disc and not a screen): it carries the line about the disc.</summary>
    public bool IsCase => !Round && Role == PanelRole.Front && H >= 100;

    public string Lang => Design.Lang;

    public SKTypeface TitleFace(string styleFont, bool bold = true)
    {
        var id = Design.Font == "auto" ? styleFont : Design.Font;
        return bold ? CoverFonts.Bold(id) : CoverFonts.Regular(id);
    }

    public string Text(string key, params (string Name, object? Value)[] args) => Loc.For(Lang, key, args);
}

/// <summary>The pieces every style shares: pictures, the back, the spine, the line about the disc, the hole.</summary>
public static class CoverPainter
{
    public static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>Draws a picture so that it covers <paramref name="dest"/> (crop and zoom of the picture honoured). Notes the resolution it gets.</summary>
    public static void Picture(PanelContext c, CoverImage image, SKRect dest, CoverCrop? crop = null, string? warnAs = null, SKColorFilter? filter = null)
    {
        var use = crop is null ? AutoCrop(image, c.Round ? 0.16 : 0) : image with { Crop = crop };
        var need = (int)Math.Ceiling(Math.Max(dest.Width, dest.Height) * c.Settings.PixelsPerUnit * Math.Max(1, use.Crop.Zoom));
        need = Math.Clamp(((need + 255) / 256) * 256, 256, c.Settings.MaxImagePx);
        var bitmap = c.Images.Get(image.Path, need);
        if (bitmap is null)
        {
            using var missing = new SKPaint { Color = new SKColor(60, 60, 64) };
            c.Canvas.DrawRect(dest, missing);
            return;
        }

        var info = use with { Width = bitmap.Width, Height = bitmap.Height };
        var visible = CoverAnalysis.Visible(info, dest.Width / dest.Height);
        var src = new SKRect((float)(visible.X * bitmap.Width), (float)(visible.Y * bitmap.Height), (float)(visible.Right * bitmap.Width), (float)(visible.Bottom * bitmap.Height));
        using var sk = SKImage.FromBitmap(bitmap);
        using var paint = new SKPaint { IsAntialias = true, ColorFilter = filter };
        c.Canvas.DrawImage(sk, src, dest, Smooth, paint);

        if (c.Settings.Print && image.Width > 0)
        {
            var visibleW = visible.W * image.Width;
            var dpi = visibleW / (dest.Width / 25.4);
            if (dpi < c.Settings.TargetDpi * 0.9)
            {
                var name = warnAs ?? Path.GetFileName(image.Path);
                var text = c.Text("covers.warn.lowRes", ("file", name), ("dpi", (int)Math.Round(dpi)), ("target", (int)c.Settings.TargetDpi));
                if (!c.Settings.Warnings.Contains(text))
                {
                    c.Settings.Warnings.Add(text);
                }
            }
        }
    }

    /// <summary>A picture whose crop was never set shows its faces (or its subject) rather than the middle: the crop is centred on them.</summary>
    public static CoverImage AutoCrop(CoverImage image, double lift = 0)
    {
        if (image.Crop != new CoverCrop())
        {
            return image;
        }

        NRect? focus = null;
        if (image.Faces.Count > 0)
        {
            var x0 = image.Faces.Min(f => f.X);
            var y0 = image.Faces.Min(f => f.Y);
            var x1 = image.Faces.Max(f => f.Right);
            var y1 = image.Faces.Max(f => f.Bottom);
            focus = new NRect(x0, y0, x1 - x0, y1 - y0);
        }
        else if (image.Subject is { } subject)
        {
            focus = subject;
        }

        // On a disc the hole sits in the middle: the lift moves the face up, clear of it.
        return focus is null ? image : image with { Crop = new CoverCrop(focus.CenterX, Math.Clamp(focus.CenterY + lift, 0, 1), 1) };
    }

    /// <summary>A picture shown softly, as a wash: read very small and stretched, which blurs it without a filter (so it stays vector-friendly in a PDF).</summary>
    public static void Wash(PanelContext c, CoverImage? image, SKRect dest, SKColor tint, float tintAlpha)
    {
        using (var fill = new SKPaint { Color = tint })
        {
            c.Canvas.DrawRect(dest, fill);
        }

        if (image is not null && c.Images.Blurred(image.Path) is { } bitmap)
        {
            using var sk = SKImage.FromBitmap(bitmap);
            var scale = Math.Max(dest.Width / bitmap.Width, dest.Height / bitmap.Height);
            var w = bitmap.Width * scale;
            var h = bitmap.Height * scale;
            using var paint = new SKPaint { IsAntialias = true };
            c.Canvas.Save();
            c.Canvas.ClipRect(dest);
            c.Canvas.DrawImage(sk, new SKRect(dest.MidX - (w / 2), dest.MidY - (h / 2), dest.MidX + (w / 2), dest.MidY + (h / 2)), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
            c.Canvas.Restore();
            using var veil = new SKPaint { Color = tint.WithAlpha((byte)(255 * tintAlpha)) };
            c.Canvas.DrawRect(dest, veil);
        }
    }

    /// <summary>Gradient from transparent to a colour, vertical or horizontal.</summary>
    public static void Fade(SKCanvas canvas, SKRect rect, SKColor colour, float fromAlpha, float toAlpha, bool downwards = true)
    {
        var a = colour.WithAlpha((byte)(255 * fromAlpha));
        var b = colour.WithAlpha((byte)(255 * toAlpha));
        var p0 = downwards ? new SKPoint(0, rect.Top) : new SKPoint(rect.Left, 0);
        var p1 = downwards ? new SKPoint(0, rect.Bottom) : new SKPoint(rect.Right, 0);
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(p0, p1, new[] { a, b }, SKShaderTileMode.Clamp) };
        canvas.DrawRect(rect, paint);
    }

    public static void Fill(SKCanvas canvas, SKRect rect, SKColor colour)
    {
        using var paint = new SKPaint { Color = colour };
        canvas.DrawRect(rect, paint);
    }

    public static SKColor Tint(SKColor c, SKColor over, float alpha)
    {
        return CoverAnalysis.Mix(c, over, alpha);
    }

    /// <summary>The small line about the disc («Blu-ray · 4K UHD»): plain text, no logos.</summary>
    public static void TechLine(PanelContext c, SKColor colour, float x, float baseline, float width, TextAlign align)
    {
        if (string.IsNullOrWhiteSpace(c.Design.Tech))
        {
            return;
        }

        CoverText.Line(c.Canvas, c.Design.Tech.ToUpperInvariant(), CoverFonts.Bold("jakarta"), 2.1f * c.U, 1.4f * c.U, width, colour, x, baseline, align, 0.18f);
    }

    /// <summary>Where the title goes: the zone with the least on it, the text fitted into it, and the veil that keeps it readable.</summary>
    public sealed record TitlePlan(TitleZone Zone, SKRect Rect, SKColor Text, SKColor Veil, float VeilAlpha, bool AtTop, bool Clear);

    public static TitlePlan PlanTitle(PanelContext c, CoverImage hero, IReadOnlyList<TitleZone> zones, SKRect frame, SKColor preferred, bool keepColour = false)
    {
        var map = c.Images.Importance(hero);
        var aspect = frame.Width / frame.Height;
        var zone = zones[0];
        var clear = map is null;
        if (map is not null)
        {
            var choice = CoverAnalysis.ChooseZone(zones, map, hero, aspect);
            zone = choice.Zone;
            clear = choice.Clear;
        }

        var rect = new SKRect(frame.Left + (float)(zone.X * frame.Width), frame.Top + (float)(zone.Y * frame.Height), frame.Left + (float)((zone.X + zone.W) * frame.Width), frame.Top + (float)((zone.Y + zone.H) * frame.Height));
        var visible = CoverAnalysis.Visible(hero, aspect);
        var area = new NRect(visible.X + (zone.X * visible.W), visible.Y + (zone.Y * visible.H), zone.W * visible.W, zone.H * visible.H);
        var small = c.Images.Get(hero.Path, 192);
        var worst = small is null ? new SKColor(90, 90, 90) : CoverAnalysis.WorstCase(small, area, lightText: CoverAnalysis.Luminance(preferred) > 0.4);
        var (text, veil, alpha) = keepColour ? (preferred, SKColors.Black, CoverAnalysis.VeilFor(worst, preferred)) : CoverAnalysis.ReadableOn(worst, preferred);
        return new TitlePlan(zone, rect, text, veil, (float)alpha, zone.Y + (zone.H / 2) < 0.5, clear);
    }

    // ---------------- the back ----------------

    public static void Back(PanelContext c, bool light)
    {
        var canvas = c.Canvas;
        var d = c.Design;
        var u = c.U;
        var ink = light ? c.PaperInk : c.Ink;
        var muted = ink.WithAlpha(170);
        var accent = light ? CoverAnalysis.Mix(c.Accent, c.PaperInk, 0.25) : c.Accent;
        var m = Math.Max(7f * u, 8f);
        var x = m;
        var w = c.W - (2 * m);
        var y = m + (c.Round ? 0 : 1f * u);
        var titleFace = c.TitleFace("jakarta");
        var regular = CoverFonts.Regular("jakarta");
        var bold = CoverFonts.Bold("jakarta");
        var wide = c.W > c.H * 1.05f;

        Fill(canvas, new SKRect(x, y, x + (5 * u), y + (0.9f * u)), accent);
        y += 3.2f * u;
        var title = CoverText.Fit(d.Title, titleFace, w, 15 * u, 2, 6.4f * u, 3.4f * u, 0, 1.12f);
        CoverText.Draw(canvas, title, titleFace, ink, x, y, w, TextAlign.Left);
        y += title.Height + (1.6f * u);
        if (!string.IsNullOrWhiteSpace(d.Subtitle))
        {
            CoverText.Line(canvas, d.Subtitle, regular, 3.1f * u, 2.2f * u, w, muted, x, y + (2.6f * u), TextAlign.Left);
            y += 5.6f * u;
        }

        // The bottom block first, so the middle knows how much room it has.
        var credits = d.Credits.Where(s => !string.IsNullOrWhiteSpace(s)).Take(c.H > 150 ? 6 : 4).ToList();
        var creditSize = 2.05f * u;
        var bottom = c.H - m;
        var meta = string.Join("  ·  ", new[] { d.Duration, d.Tech.Length > 0 ? d.Tech : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (meta.Length > 0)
        {
            CoverText.Line(canvas, meta.ToUpperInvariant(), bold, 2.1f * u, 1.5f * u, w, ink.WithAlpha(210), x, bottom, TextAlign.Left, 0.14f);
            bottom -= 4.4f * u;
        }

        if (credits.Count > 0)
        {
            var header = c.Text("covers.back.music");
            var lineH = creditSize * 1.38f;
            var used = 0f;
            var block = new List<string>();
            foreach (var cr in credits)
            {
                block.Add(cr);
            }

            using var font = CoverText.Font(regular, creditSize);
            var wrapped = new List<string>();
            foreach (var cr in block)
            {
                var words = cr.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var line = string.Empty;
                foreach (var word in words)
                {
                    var next = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && CoverText.Measure(font, next, 0) > w)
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

            var maxLines = (int)Math.Min(wrapped.Count, 7);
            used = (maxLines * lineH) + (3.2f * u);
            var top = bottom - used;
            CoverText.Line(canvas, header.ToUpperInvariant(), bold, 1.9f * u, 1.4f * u, w, accent, x, top + (1.8f * u), TextAlign.Left, 0.18f);
            var by = top + (1.8f * u) + (creditSize * 1.5f);
            using var paint = new SKPaint { Color = muted, IsAntialias = true };
            for (var i = 0; i < maxLines; i++)
            {
                CoverText.DrawText(canvas, wrapped[i], x, by, SKTextAlign.Left, font, paint);
                by += lineH;
            }

            bottom = top - (2.2f * u);
        }

        // Synopsis.
        var synopsisSize = (wide ? 3.2f : 3.35f) * u;
        if (!string.IsNullOrWhiteSpace(d.Synopsis))
        {
            var room = Math.Min(bottom - y, c.H * (wide ? 0.34f : 0.27f));
            var used = CoverText.Paragraph(canvas, d.Synopsis, regular, synopsisSize, x, y, w, room, ink.WithAlpha(235), 1.45f);
            y += used + (4f * u);
        }

        var space = bottom - y;
        if (d.BackMode == "grid")
        {
            Grid(c, x, y, w, space);
        }
        else if (d.BackMode == "chapters" && d.Chapters.Count > 0)
        {
            Chapters(c, x, y, w, space, ink, muted, accent);
        }
    }

    private static void Grid(PanelContext c, float x, float y, float w, float h)
    {
        var images = new List<CoverImage>();
        if (c.Design.Hero is { } hero)
        {
            images.Add(hero);
        }

        images.AddRange(c.Design.Images);
        if (images.Count == 0 || h < 12 * c.U)
        {
            return;
        }

        var cols = w > 100 ? 3 : 3;
        var gap = 1.4f * c.U;
        var cell = (w - (gap * (cols - 1))) / cols;
        var cellH = cell * 0.66f;
        var rows = (int)Math.Max(1, Math.Min(3, Math.Floor((h + gap) / (cellH + gap))));
        var n = Math.Min(images.Count, rows * cols);
        for (var i = 0; i < n; i++)
        {
            var r = i / cols;
            var col = i % cols;
            var rect = new SKRect(x + (col * (cell + gap)), y + (r * (cellH + gap)), x + (col * (cell + gap)) + cell, y + (r * (cellH + gap)) + cellH);
            c.Canvas.Save();
            c.Canvas.ClipRect(rect);
            Picture(c, images[(i + 1) % images.Count], rect, warnAs: null);
            c.Canvas.Restore();
        }
    }

    private static void Chapters(PanelContext c, float x, float y, float w, float h, SKColor ink, SKColor muted, SKColor accent)
    {
        var chapters = c.Design.Chapters;
        var u = c.U;
        var bold = CoverFonts.Bold("jakarta");
        var regular = CoverFonts.Regular("jakarta");
        var headerH = 5f * u;
        if (h < headerH + (4 * u))
        {
            return;
        }

        CoverText.Line(c.Canvas, c.Text("covers.back.chapters").ToUpperInvariant(), bold, 1.9f * u, 1.4f * u, w, accent, x, y + (1.8f * u), TextAlign.Left, 0.18f);
        y += headerH;
        h -= headerH;
        var size = 2.55f * u;
        var line = size * 1.62f;
        var perColumn = (int)Math.Floor(h / line);
        if (perColumn < 2)
        {
            return;
        }

        var columns = chapters.Count > perColumn ? 2 : 1;
        if (columns == 2 && chapters.Count > perColumn * 2)
        {
            size *= 0.86f;
            line = size * 1.5f;
            perColumn = (int)Math.Floor(h / line);
        }

        var shown = Math.Min(chapters.Count, perColumn * columns);
        var gap = 5f * u;
        var colW = (w - (gap * (columns - 1))) / columns;
        using var font = CoverText.Font(regular, size);
        using var numFont = CoverText.Font(bold, size);
        using var inkPaint = new SKPaint { Color = ink.WithAlpha(235), IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = muted, IsAntialias = true };
        using var accentPaint = new SKPaint { Color = accent, IsAntialias = true };
        using var rule = new SKPaint { Color = ink.WithAlpha(40), StrokeWidth = 0.12f };
        for (var i = 0; i < shown; i++)
        {
            var col = i / perColumn;
            var row = i % perColumn;
            var cx = x + (col * (colW + gap));
            var by = y + (row * line) + size;
            var number = (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            CoverText.DrawText(c.Canvas, number, cx, by, SKTextAlign.Left, numFont, accentPaint);
            var timeW = CoverText.Measure(font, chapters[i].Time, 0);
            var titleW = colW - (size * 2.4f) - timeW - (size * 0.8f);
            var t = CoverText.Ellipsize(font, chapters[i].Title, titleW, 0);
            CoverText.DrawText(c.Canvas, t, cx + (size * 2.4f), by, SKTextAlign.Left, font, inkPaint);
            CoverText.DrawText(c.Canvas, chapters[i].Time, cx + colW, by, SKTextAlign.Right, font, mutedPaint);
            c.Canvas.DrawLine(cx, by + (size * 0.45f), cx + colW, by + (size * 0.45f), rule);
        }
    }

    // ---------------- the spine ----------------

    public static void Spine(PanelContext c, SKColor background, SKColor ink, SKColor accent, bool mirrored)
    {
        var canvas = c.Canvas;
        var d = c.Design;
        var w = c.W;
        var h = c.H;
        Fill(canvas, c.Outer, background);
        var bar = Math.Min(w * 0.5f, 3.2f);
        Fill(canvas, new SKRect(0, c.Outer.Top, w, c.Outer.Top + 6f + bar), accent);
        var face = c.TitleFace("jakarta");
        var size = Math.Min(w * 0.5f, 7f);
        var pad = 12f;
        var avail = h - (2 * pad) - 10f;
        canvas.Save();
        canvas.Translate((w / 2) - (size * 0.34f), pad + 10f);
        canvas.RotateDegrees(90);
        var title = CoverText.Prepare(d.Title, false);
        CoverText.Line(canvas, title, face, size, size * 0.5f, avail * (w > 9 ? 0.72f : 1f), ink, 0, 0, TextAlign.Left);
        canvas.Restore();
        if (w > 9 && !string.IsNullOrWhiteSpace(d.Duration))
        {
            var small = Math.Min(w * 0.26f, 3f);
            var text = d.Duration.ToUpperInvariant();
            using var font = CoverText.Font(CoverFonts.Bold("jakarta"), small);
            var tw = Math.Min(CoverText.Measure(font, text, 0.12f), avail * 0.26f);
            canvas.Save();
            canvas.Translate((w / 2) - (small * 0.34f), h - pad - tw);
            canvas.RotateDegrees(90);
            CoverText.Line(canvas, text, CoverFonts.Bold("jakarta"), small, 1.6f, tw, ink.WithAlpha(190), 0, 0, TextAlign.Left, 0.12f);
            canvas.Restore();
        }
    }

    /// <summary>Takes the hole out of the art: nothing is printed inside it.</summary>
    public static SKPath RingPath(float cx, float cy, float outer, float hole)
    {
        var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddCircle(cx, cy, outer / 2);
        if (hole > 0)
        {
            path.AddCircle(cx, cy, hole / 2);
        }

        return path;
    }
}
