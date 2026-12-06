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

    /// <summary>The smallest type that is printed legibly: 7 pt, in millimetres.</summary>
    public const float MinPrintMm = 7f * 25.4f / 72f;

    /// <summary>Printed text is never smaller than 7 pt (the thumbnail is in pixels and sizes its own type).</summary>
    public float Floor(float mm) => Role == PanelRole.Thumb ? mm : Math.Max(mm, MinPrintMm);

    /// <summary>Nothing important goes inside this radius of the middle of a disc: half the hole plus 3 mm (the printer and the hub clamp are not exact).</summary>
    public float KeepOutRadius => Round ? (HoleDiameter / 2) + 3f : 0f;

    public SKTypeface TitleFace(string styleFont, bool bold = true)
    {
        var id = Design.Font == "auto" ? styleFont : Design.Font;
        return bold ? CoverFonts.Bold(id) : CoverFonts.Regular(id);
    }

    public string Text(string key, params (string Name, object? Value)[] args) => Loc.For(Lang, key, args);
}

/// <summary>The pieces every style shares: pictures, the back, the spine, the line about the disc, the hole.</summary>
public static partial class CoverPainter
{
    public static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>Draws a picture so that it covers <paramref name="dest"/> (crop and zoom of the picture honoured). Notes the resolution it gets.</summary>
    public static void Picture(PanelContext c, CoverImage image, SKRect dest, CoverCrop? crop = null, string? warnAs = null, SKColorFilter? filter = null)
    {
        var use = crop is null ? (c.Round ? HoleAwareCrop(c, image, dest) : AutoCrop(image, 0)) : image with { Crop = crop };
        var need = (int)Math.Ceiling(Math.Max(dest.Width, dest.Height) * c.Settings.PixelsPerUnit * Math.Max(1, use.Crop.Zoom));
        need = Math.Clamp(((need + 255) / 256) * 256, 256, c.Settings.MaxImagePx);
        var bitmap = c.Images.Get(image.Path, need);
        if (bitmap is null)
        {
            using var missing = new SKPaint { Color = new SKColor(60, 60, 64) };
            c.Canvas.DrawRect(dest, missing);
            var warning = c.Text("covers.warn.missingPicture", ("file", warnAs ?? Path.GetFileName(image.Path)));
            if (!c.Settings.Warnings.Contains(warning))
            {
                c.Settings.Warnings.Add(warning);
            }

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

    /// <summary>Where the faces of a picture fall in <paramref name="dest"/> with this crop (canvas units), grown by <paramref name="grow"/>; only the parts inside <paramref name="dest"/>.</summary>
    public static List<SKRect> FaceBoxes(CoverImage image, CoverCrop crop, SKRect dest, double grow = 0)
    {
        var boxes = new List<SKRect>();
        var focus = image.Faces.Count > 0 ? image.Faces : (image.Subject is { } s ? new List<NRect> { s } : new List<NRect>());
        if (focus.Count == 0 || dest.Width <= 0 || dest.Height <= 0)
        {
            return boxes;
        }

        var visible = CoverAnalysis.Visible(image with { Crop = crop }, dest.Width / dest.Height);
        foreach (var face in focus)
        {
            var g = face.Grow(grow);
            var r = new SKRect(
                dest.Left + (float)((g.X - visible.X) / visible.W * dest.Width),
                dest.Top + (float)((g.Y - visible.Y) / visible.H * dest.Height),
                dest.Left + (float)((g.Right - visible.X) / visible.W * dest.Width),
                dest.Top + (float)((g.Bottom - visible.Y) / visible.H * dest.Height));
            if (r.IntersectsWith(dest))
            {
                r.Intersect(dest);
                boxes.Add(r);
            }
        }

        return boxes;
    }

    /// <summary>The share (0..1) of a rectangle that lies inside a circle, by sampling.</summary>
    public static double ShareInCircle(SKRect r, float cx, float cy, float radius)
    {
        if (r.Width <= 0 || r.Height <= 0)
        {
            return 0;
        }

        var inside = 0;
        const int n = 10;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var x = r.Left + ((i + 0.5f) / n * r.Width);
                var y = r.Top + ((j + 0.5f) / n * r.Height);
                if (((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) < radius * radius)
                {
                    inside++;
                }
            }
        }

        return inside / (double)(n * n);
    }

    /// <summary>
    /// The crop of a picture on a disc whose crop was never set: the faces (or the subject) are moved, and the picture zoomed in a little when that helps, so that
    /// as little of them as possible lies under the hole (plus its margin). The middle of the disc is where the person's eye goes, and there is a hole in it.
    /// </summary>
    public static CoverImage HoleAwareCrop(PanelContext c, CoverImage image, SKRect dest)
    {
        if (image.Crop != new CoverCrop())
        {
            return image;
        }

        var focus = image.Faces.Count > 0 ? CoverProposals.Union(image.Faces) : image.Subject;
        if (focus is null || c.HoleDiameter <= 0 || dest.Width <= 0 || dest.Height <= 0)
        {
            return AutoCrop(image, 0.16);
        }

        var cx = c.W / 2;
        var cy = c.H / 2;
        var radius = c.KeepOutRadius;
        var visible0 = CoverAnalysis.Visible(image, dest.Width / dest.Height);
        CoverCrop? best = null;
        var bestScore = double.MaxValue;
        foreach (var zoom in new[] { 1.0, 1.25, 1.6 })
        {
            // How far the view may travel: the centre of the view is clamped so the view stays in the picture.
            var vw = visible0.W / zoom;
            var vh = visible0.H / zoom;
            foreach (var tx in new[] { 0.5, 0.3, 0.7, 0.2, 0.8 })
            {
                foreach (var ty in new[] { 0.45, 0.35, 0.25, 0.55, 0.65, 0.75 })
                {
                    // Put the middle of the focus at (tx, ty) of the view.
                    var crop = new CoverCrop(
                        Math.Clamp(focus.CenterX + ((0.5 - tx) * vw), vw / 2, 1 - (vw / 2)),
                        Math.Clamp(focus.CenterY + ((0.5 - ty) * vh), vh / 2, 1 - (vh / 2)),
                        zoom);
                    var boxes = FaceBoxes(image, crop, dest, 0);
                    if (boxes.Count == 0)
                    {
                        continue;
                    }

                    var hidden = boxes.Sum(b => ShareInCircle(b, cx, cy, radius) * b.Width * b.Height) / Math.Max(1e-6, boxes.Sum(b => b.Width * b.Height));
                    // A face cut by the edge of the picture area is nearly as bad as one under the hole.
                    var shown = boxes.Sum(b => b.Width * b.Height);
                    var wanted = FaceBoxesFull(image, crop, dest);
                    var cut = 1 - (shown / Math.Max(1e-6, wanted));
                    // Nor may it run off the rim of the disc.
                    var offRim = boxes.Sum(b => (1 - ShareInCircle(b, cx, cy, (c.W / 2) - 1.5f)) * b.Width * b.Height) / Math.Max(1e-6, shown);
                    var score = (hidden * 4) + (cut * 3) + (offRim * 3) + ((zoom - 1) * 0.4) + (Math.Abs(tx - 0.5) * 0.15);
                    if (score < bestScore - 1e-9)
                    {
                        bestScore = score;
                        best = crop;
                    }
                }
            }
        }

        return best is null ? AutoCrop(image, 0.16) : image with { Crop = best };
    }

    private static double FaceBoxesFull(CoverImage image, CoverCrop crop, SKRect dest)
    {
        var focus = image.Faces.Count > 0 ? image.Faces : (image.Subject is { } s ? new List<NRect> { s } : new List<NRect>());
        var visible = CoverAnalysis.Visible(image with { Crop = crop }, dest.Width / dest.Height);
        return focus.Sum(f => f.W / visible.W * dest.Width * (f.H / visible.H * dest.Height));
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

        CoverText.Line(c.Canvas, c.Design.Tech.ToUpperInvariant(), CoverFonts.Bold("jakarta"), c.Floor(2.1f * c.U), c.Floor(1.6f * c.U), width, colour, x, baseline, align, 0.18f);
    }

    /// <summary>Where the title goes: the zone with the least on it, the text fitted into it, and the veil that keeps it readable.</summary>
    public sealed record TitlePlan(TitleZone Zone, SKRect Rect, SKColor Text, SKColor Veil, float VeilAlpha, bool AtTop, bool Clear);

    public static TitlePlan PlanTitle(PanelContext c, CoverImage hero, IReadOnlyList<TitleZone> zones, SKRect frame, SKColor preferred, bool keepColour = false)
    {
        var map = c.Images.Importance(hero);
        var aspect = frame.Width / frame.Height;

        // The picture is drawn with the crop its faces and the hole ask for: the zones are judged on that same view.
        hero = c.Round ? HoleAwareCrop(c, hero, frame) : AutoCrop(hero, 0);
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
        CoverText.Line(canvas, title, face, size, Math.Min(size, Math.Max(size * 0.5f, PanelContext.MinPrintMm)), avail * (w > 9 ? 0.72f : 1f), ink, 0, 0, TextAlign.Left);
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
            CoverText.Line(canvas, text, CoverFonts.Bold("jakarta"), small, Math.Min(small, PanelContext.MinPrintMm), tw, ink.WithAlpha(210), 0, 0, TextAlign.Left, 0.12f);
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
