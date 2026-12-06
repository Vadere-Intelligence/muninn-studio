using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>A look for the front of a cover. The back, the spine and the pieces are common (see <see cref="CoverPainter"/>); a style says how the front is composed.</summary>
public abstract class CoverStyle
{
    public abstract string Id { get; }

    /// <summary>The title font when the design says "auto".</summary>
    public abstract string DefaultFont { get; }

    /// <summary>The back is on light paper with dark type.</summary>
    public virtual bool LightBack => false;

    public virtual bool Available(CoverDesign design, CoverGeo? geo) => design.Hero is not null;

    public abstract void Front(PanelContext c);

    /// <summary>What lies under the back and the spine of a wrap: by default the hero as a dark soft wash.</summary>
    public virtual void WrapBackground(PanelContext c, SKRect sheet)
    {
        if (LightBack)
        {
            CoverPainter.Fill(c.Canvas, sheet, c.Paper);
            return;
        }

        CoverPainter.Wash(c, c.Design.Hero, sheet, c.Bg, 0.78f);
    }

    public virtual SKColor SpineColour(PanelContext c) => LightBack ? c.Paper : CoverAnalysis.Mix(c.Bg, SKColors.Black, 0.25);

    public virtual SKColor SpineInk(PanelContext c) => LightBack ? c.PaperInk : c.Ink;

    protected static IReadOnlyList<TitleZone> Zones(PanelContext c, float stripFraction = 0)
    {
        if (c.Round)
        {
            var below = Math.Min(c.BelowHole, 0.74f);
            var aboveEnd = 0.5 - (c.HoleFraction / 2) - 0.03;
            return new[] { new TitleZone("bottom", 0.17, below, 0.66, Math.Min(0.2, 0.87 - below)), new TitleZone("top", 0.17, 0.17, 0.66, Math.Max(0.1, Math.Min(0.2, aboveEnd - 0.17))) };
        }

        return PortraitZones(c.H > c.W * 1.15f, stripFraction);
    }

    /// <summary>The two places a title can go on a case front: under the picture's busy middle, or above it.</summary>
    public static IReadOnlyList<TitleZone> PortraitZones(bool tall, double stripFraction = 0)
    {
        var h = tall ? 0.27 : 0.30;
        return new[]
        {
            new TitleZone("bottom", 0.08, 1 - 0.07 - h, 0.84, h),
            new TitleZone("top", 0.08, 0.05 + stripFraction, 0.84, h),
        };
    }

    /// <summary>The small band with the line about the disc, at the top of a case front.</summary>
    protected static float TechStrip(PanelContext c, SKColor colour, SKColor ink)
    {
        if (!c.IsCase || string.IsNullOrWhiteSpace(c.Design.Tech))
        {
            return 0;
        }

        var h = 7.5f;
        CoverPainter.Fill(c.Canvas, new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, h), colour);
        CoverPainter.TechLine(c, ink, 0, (h / 2) + (0.9f * c.U) + 0.3f, c.W, TextAlign.Center);
        return h / c.H;
    }
}

public static class CoverStyles
{
    public static IReadOnlyList<CoverStyle> All { get; } = new CoverStyle[] { new PosterStyle(), new EditorialStyle(), new MinimalStyle(), new MosaicStyle(), new PolaroidStyle(), new MapStyle() };

    public static CoverStyle Find(string? id)
    {
        return All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }

    public static bool Exists(string? id) => All.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Cinematic poster: the picture to the edges, the title in capitals in the quietest part of it.</summary>
public sealed class PosterStyle : CoverStyle
{
    public override string Id => "poster";
    public override string DefaultFont => "cinzel";

    public override void Front(PanelContext c)
    {
        var hero = c.Design.Hero!;
        var canvas = c.Canvas;
        CoverPainter.Picture(c, hero, c.Outer);
        using (var vignette = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(c.W / 2, c.H / 2), Math.Max(c.W, c.H) * 0.78f, new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(95) }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(c.Outer, vignette);
        }

        var strip = TechStrip(c, CoverAnalysis.Mix(c.Bg, SKColors.Black, 0.2).WithAlpha(235), c.Ink);
        var plan = CoverPainter.PlanTitle(c, hero, Zones(c, (float)strip), c.Outer, c.Ink, keepColour: true);
        if (!plan.Clear)
        {
            // Nowhere on the picture is free of faces or of the subject: the picture keeps its place and the title goes on a band of its own.
            Band(c, hero, strip);
            return;
        }

        var face = c.TitleFace(DefaultFont);
        var regular = CoverFonts.Regular("jakarta");
        var u = c.U;
        var title = CoverText.Fit(CoverText.Prepare(c.Design.Title, true), face, plan.Rect.Width, plan.Rect.Height * 0.68f, 3, 15f * u, 4.2f * u, 0.07f, 1.12f);
        var hasSub = !string.IsNullOrWhiteSpace(c.Design.Subtitle);
        var subSize = Math.Clamp(title.Size * 0.3f, 2.3f * u, 3.4f * u);
        var stack = title.Height + (hasSub ? (3.2f * u) + subSize : 0);
        var top = plan.AtTop ? plan.Rect.Top : plan.Rect.Bottom - stack;

        // The veil: solid as far as the text goes and as strong as the picture needs for the lettering to be readable (never under 0.3, for the mood),
        // then fading out over the picture.
        var alpha = Math.Max(0.3f, plan.VeilAlpha);
        var fade = 9 * u;
        var solidEnd = plan.AtTop ? plan.Rect.Top + stack + (2 * u) : plan.Rect.Bottom - stack - (2 * u);
        var band = plan.AtTop ? new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, solidEnd + fade) : new SKRect(c.Outer.Left, solidEnd - fade, c.Outer.Right, c.Outer.Bottom);
        var colours = plan.AtTop ? new[] { plan.Veil.WithAlpha((byte)(255 * alpha)), plan.Veil.WithAlpha((byte)(255 * alpha)), plan.Veil.WithAlpha(0) } : new[] { plan.Veil.WithAlpha(0), plan.Veil.WithAlpha((byte)(255 * alpha)), plan.Veil.WithAlpha((byte)(255 * alpha)) };
        var cut = Math.Clamp(plan.AtTop ? (solidEnd - band.Top) / band.Height : (fade / band.Height), 0.05f, 0.95f);
        var stops = plan.AtTop ? new[] { 0f, cut, 1f } : new[] { 0f, 1 - cut, 1f };
        using (var veil = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, band.Top), new SKPoint(0, band.Bottom), colours, stops, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(band, veil);
        }

        CoverText.Draw(canvas, title, face, plan.Text, plan.Rect.Left, top, plan.Rect.Width, TextAlign.Center, 0.25f * u, SKColors.Black.WithAlpha(110));
        if (hasSub)
        {
            var ruleY = top + title.Height + (1.4f * u);
            CoverPainter.Fill(canvas, new SKRect((c.W / 2) - (6 * u), ruleY, (c.W / 2) + (6 * u), ruleY + (0.35f * u)), c.Accent);
            CoverText.Line(canvas, CoverText.Prepare(c.Design.Subtitle, true), regular, subSize, 1.8f * u, plan.Rect.Width, plan.Text.WithAlpha(235), plan.Rect.Left, ruleY + (3f * u) + (subSize * 0.7f), TextAlign.Center, 0.22f);
        }
    }

    /// <summary>The picture above and a solid band below with the title, so the lettering never touches a face.</summary>
    private void Band(PanelContext c, CoverImage hero, float strip)
    {
        var u = c.U;
        var split = c.H * (c.Round ? Math.Max(0.6f, c.BelowHole - 0.02f) : 0.70f);
        CoverPainter.Fill(c.Canvas, c.Outer, c.Bg);
        c.Canvas.Save();
        var area = new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, split);
        c.Canvas.ClipRect(area);
        CoverPainter.Picture(c, hero, area);
        CoverPainter.Fade(c.Canvas, new SKRect(area.Left, split - (8 * u), area.Right, split), c.Bg, 0, 1);
        c.Canvas.Restore();
        TechStrip(c, CoverAnalysis.Mix(c.Bg, SKColors.Black, 0.2).WithAlpha(235), c.Ink);
        var m = c.Round ? c.W * 0.2f : 8 * u;
        var w = c.W - (2 * m);
        var top = split + (c.Round ? 1.5f * u : 2f * u);
        var room = c.H - top - (c.Round ? c.H * 0.1f : 7 * u);
        var face = c.TitleFace(DefaultFont);
        var hasSub = !string.IsNullOrWhiteSpace(c.Design.Subtitle);
        var title = CoverText.Fit(CoverText.Prepare(c.Design.Title, true), face, w, room * (hasSub ? 0.66f : 0.95f), 2, 10f * u, 3.6f * u, 0.07f, 1.12f);
        CoverText.Draw(c.Canvas, title, face, c.Ink, m, top, w, TextAlign.Center);
        if (hasSub)
        {
            var size = Math.Clamp(title.Size * 0.32f, 2.2f * u, 3.4f * u);
            CoverText.Line(c.Canvas, CoverText.Prepare(c.Design.Subtitle, true), CoverFonts.Regular("jakarta"), size, 1.6f * u, w, c.Ink.WithAlpha(225), m, top + title.Height + (1.2f * u) + size, TextAlign.Center, 0.2f);
        }
    }
}

/// <summary>Editorial: picture above, a solid band with a serif title below.</summary>
public sealed class EditorialStyle : CoverStyle
{
    public override string Id => "editorial";
    public override string DefaultFont => "playfair";

    public override void Front(PanelContext c)
    {
        var hero = c.Design.Hero!;
        var split = c.H * (c.Round ? Math.Max(0.5f, c.BelowHole - 0.03f) : c.H > c.W * 1.1f ? 0.60f : 0.58f);
        CoverPainter.Fill(c.Canvas, c.Outer, c.Bg);
        c.Canvas.Save();
        c.Canvas.ClipRect(new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, split));
        CoverPainter.Picture(c, hero, new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, split));
        c.Canvas.Restore();
        CoverPainter.Fill(c.Canvas, new SKRect(c.Outer.Left, split, c.Outer.Right, split + (0.8f * c.U)), c.Accent);
        var u = c.U;
        var strip = TechStrip(c, c.Bg.WithAlpha(215), c.Ink);
        var m = c.Round ? c.W * 0.16f : 8f * u;
        var w = c.W - (2 * m);
        var top = split + (c.Round ? 3f * u : 5.5f * u);
        var face = c.TitleFace(DefaultFont);
        var italic = CoverFonts.Italic(c.Design.Font == "auto" ? DefaultFont : c.Design.Font);
        var room = c.H - top - (c.IsCase ? 9f * u : 8f * u);
        var title = CoverText.Fit(c.Design.Title, face, w, room * 0.72f, 3, 11f * u, 4.2f * u, 0, 1.08f);
        var align = c.Round ? TextAlign.Center : TextAlign.Left;
        CoverText.Draw(c.Canvas, title, face, c.Ink, m, top, w, align);
        if (!string.IsNullOrWhiteSpace(c.Design.Subtitle))
        {
            var size = Math.Clamp(title.Size * 0.42f, 2.6f * u, 4.2f * u);
            var accent = CoverAnalysis.Mix(c.Accent, c.Ink, 0.15);
            CoverText.Line(c.Canvas, c.Design.Subtitle, italic, size, 2f * u, w, accent, m, top + title.Height + (1.6f * u) + size, align);
        }

        _ = strip;
    }

    public override SKColor SpineColour(PanelContext c) => c.Bg;
}

/// <summary>Minimal: light paper, the picture as a plate, quiet type under it.</summary>
public sealed class MinimalStyle : CoverStyle
{
    public override string Id => "minimal";
    public override string DefaultFont => "jakarta";
    public override bool LightBack => true;

    public override void Front(PanelContext c)
    {
        var hero = c.Design.Hero!;
        var u = c.U;
        CoverPainter.Fill(c.Canvas, c.Outer, c.Paper);
        var face = c.TitleFace(DefaultFont);
        var regular = CoverFonts.Regular("jakarta");
        var ink = c.PaperInk;
        var accent = CoverAnalysis.Mix(c.Accent, c.PaperInk, 0.2);
        if (c.Round)
        {
            var split = c.H * Math.Max(0.56f, c.BelowHole - 0.03f);
            CoverPainter.Picture(c, hero, new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, split));
            var tw = c.W * 0.62f;
            var tx = (c.W - tw) / 2;
            var t = CoverText.Fit(c.Design.Title, face, tw, c.H * (0.9f - split / c.H) * 0.66f, 2, 7f * u, 3.0f * u, 0, 1.1f);
            CoverText.Draw(c.Canvas, t, face, ink, tx, split + (3f * u), tw, TextAlign.Center);
            if (!string.IsNullOrWhiteSpace(c.Design.Subtitle))
            {
                CoverText.Line(c.Canvas, c.Design.Subtitle, regular, 2.8f * u, 1.8f * u, tw, ink.WithAlpha(170), tx, split + (3f * u) + t.Height + (3f * u), TextAlign.Center);
            }

            return;
        }

        var strip = TechStrip(c, c.Paper, ink.WithAlpha(190));
        var m = 7.5f * u;
        var plateTop = m + (strip > 0 ? 6f : 0);
        var plateH = c.H * (c.H > c.W * 1.1f ? 0.60f : 0.56f) - (strip > 0 ? 4 : 0);
        var plate = new SKRect(m, plateTop, c.W - m, plateTop + plateH);
        CoverPainter.Fill(c.Canvas, new SKRect(plate.Left + (0.5f * u), plate.Top + (0.7f * u), plate.Right + (0.5f * u), plate.Bottom + (0.9f * u)), SKColors.Black.WithAlpha(28));
        c.Canvas.Save();
        c.Canvas.ClipRect(plate);
        CoverPainter.Picture(c, hero, plate);
        c.Canvas.Restore();
        var y = plate.Bottom + (5f * u);
        CoverPainter.Fill(c.Canvas, new SKRect(m, y, m + (6 * u), y + (0.9f * u)), accent);
        y += 3.2f * u;
        var w = c.W - (2 * m);
        var room = c.H - y - (8f * u);
        var title = CoverText.Fit(c.Design.Title, face, w, room * 0.66f, 2, 8.4f * u, 3.6f * u, 0, 1.1f);
        CoverText.Draw(c.Canvas, title, face, ink, m, y, w, TextAlign.Left);
        if (!string.IsNullOrWhiteSpace(c.Design.Subtitle))
        {
            var size = Math.Clamp(title.Size * 0.4f, 2.4f * u, 3.6f * u);
            CoverText.Line(c.Canvas, c.Design.Subtitle, regular, size, 1.8f * u, w, ink.WithAlpha(165), m, y + title.Height + (1.4f * u) + size, TextAlign.Left);
        }
    }
}

/// <summary>Mosaic: a grid of the film's pictures and a solid title panel.</summary>
public sealed class MosaicStyle : CoverStyle
{
    public override string Id => "mosaic";
    public override string DefaultFont => "jakarta";

    public override bool Available(CoverDesign design, CoverGeo? geo) => design.Hero is not null && design.Images.Count >= 2;

    public override void WrapBackground(PanelContext c, SKRect sheet)
    {
        CoverPainter.Fill(c.Canvas, sheet, c.Bg);
    }

    public override void Front(PanelContext c)
    {
        var d = c.Design;
        var pics = new List<CoverImage> { d.Hero! };
        pics.AddRange(d.Images.Where(i => i.Path != d.Hero!.Path));
        var tall = c.H > c.W * 1.15f;
        var g = 0.9f * c.U;
        IReadOnlyList<(float X, float Y, float W, float H)> cells;
        (float X, float Y, float W, float H) panel;
        if (c.Round)
        {
            var split = Math.Min(c.BelowHole, 0.74f) - 0.02f;
            cells = new[] { (0f, 0f, 0.5f, split), (0.5f, 0f, 0.5f, split) };
            panel = (0f, split, 1f, 1f - split);
        }
        else if (tall)
        {
            cells = new[] { (0f, 0f, 1f, 0.42f), (0f, 0.42f, 0.5f, 0.20f), (0.5f, 0.42f, 0.5f, 0.20f), (0f, 0.62f, 0.34f, 0.14f), (0.34f, 0.62f, 0.33f, 0.14f), (0.67f, 0.62f, 0.33f, 0.14f) };
            panel = (0f, 0.76f, 1f, 0.24f);
        }
        else
        {
            cells = new[] { (0f, 0f, 0.62f, 0.62f), (0.62f, 0f, 0.38f, 0.31f), (0.62f, 0.31f, 0.38f, 0.31f), (0f, 0.62f, 0.34f, 0.18f), (0.34f, 0.62f, 0.33f, 0.18f), (0.67f, 0.62f, 0.33f, 0.18f) };
            panel = (0f, 0.80f, 1f, 0.20f);
        }

        CoverPainter.Fill(c.Canvas, c.Outer, c.Bg);
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var rect = Cell(c, cell, g);
            var pic = pics[i % pics.Count];
            // Pictures that repeat (a short list) get another part of the picture.
            var crop = i >= pics.Count ? new CoverCrop(pic.Crop.X, pic.Crop.Y, Math.Max(1.5, pic.Crop.Zoom * 1.5)) : null;
            c.Canvas.Save();
            c.Canvas.ClipRect(rect);
            CoverPainter.Picture(c, pic, rect, crop);
            c.Canvas.Restore();
        }

        var pr = Cell(c, panel, g);
        var bg = c.Accent;
        CoverPainter.Fill(c.Canvas, pr, bg);
        var preferred = c.Ink;
        var (text, _, _) = CoverAnalysis.ReadableOn(bg, preferred);
        var u = c.U;
        var face = c.TitleFace(DefaultFont);
        var inset = c.Round ? 4 * u : 6 * u;
        var inner = new SKRect(pr.Left + inset, pr.Top + (3f * u), pr.Right - inset, pr.Bottom - (3f * u));
        if (c.Round)
        {
            inner = new SKRect(c.W * 0.2f, pr.Top + (2f * u), c.W * 0.8f, c.H * 0.9f);
        }

        var hasSub = !string.IsNullOrWhiteSpace(d.Subtitle);
        var title = CoverText.Fit(d.Title, face, inner.Width, inner.Height * (hasSub ? 0.68f : 0.95f), 2, 9f * u, 3.4f * u, 0, 1.08f);
        CoverText.Draw(c.Canvas, title, face, text, inner.Left, inner.Top, inner.Width, c.Round ? TextAlign.Center : TextAlign.Left);
        if (hasSub)
        {
            var size = Math.Clamp(title.Size * 0.4f, 2.2f * u, 3.4f * u);
            CoverText.Line(c.Canvas, d.Subtitle, CoverFonts.Regular("jakarta"), size, 1.6f * u, inner.Width, text.WithAlpha(225), inner.Left, inner.Top + title.Height + (1.2f * u) + size, c.Round ? TextAlign.Center : TextAlign.Left);
        }
    }

    private static SKRect Cell(PanelContext c, (float X, float Y, float W, float H) f, float gap)
    {
        var l = f.X <= 0 ? c.Outer.Left : (f.X * c.W) + (gap / 2);
        var t = f.Y <= 0 ? c.Outer.Top : (f.Y * c.H) + (gap / 2);
        var r = f.X + f.W >= 0.999f ? c.Outer.Right : ((f.X + f.W) * c.W) - (gap / 2);
        var b = f.Y + f.H >= 0.999f ? c.Outer.Bottom : ((f.Y + f.H) * c.H) - (gap / 2);
        return new SKRect(l, t, r, b);
    }
}

/// <summary>Polaroid stack: three instant photos thrown on a warm table, a hand-written touch.</summary>
public sealed class PolaroidStyle : CoverStyle
{
    public override string Id => "polaroid";
    public override string DefaultFont => "playfair";
    public override bool LightBack => true;

    public override bool Available(CoverDesign design, CoverGeo? geo) => design.Hero is not null && design.Images.Count >= 2;

    public override void WrapBackground(PanelContext c, SKRect sheet)
    {
        CoverPainter.Wash(c, c.Design.Hero, sheet, c.Paper, 0.9f);
    }

    public override void Front(PanelContext c)
    {
        var d = c.Design;
        var u = c.U;
        WrapBackground(c, c.Outer);
        var strip = TechStrip(c, c.Paper.WithAlpha(235), c.PaperInk.WithAlpha(190));
        var pics = new List<CoverImage> { d.Hero! };
        pics.AddRange(d.Images.Where(i => i.Path != d.Hero!.Path));
        var rng = new Random(d.Seed * 7919);
        var face = c.TitleFace(DefaultFont);
        var ink = c.PaperInk;
        var m = 8f * u;
        var w = c.W - (2 * m);
        var top = (strip > 0 ? 11f : 0f) + (c.Round ? c.H * 0.14f : 6f * u);
        var titleRoom = c.H * (c.Round ? 0.17f : 0.17f);
        var title = CoverText.Fit(d.Title, face, c.Round ? c.W * 0.62f : w, titleRoom, 2, 9f * u, 3.6f * u, 0, 1.08f);
        CoverText.Draw(c.Canvas, title, face, ink, c.Round ? c.W * 0.19f : m, top, c.Round ? c.W * 0.62f : w, TextAlign.Center);
        var after = top + title.Height;
        if (!string.IsNullOrWhiteSpace(d.Subtitle))
        {
            CoverText.Line(c.Canvas, d.Subtitle, CoverFonts.Regular("caveat"), 4.6f * u, 2.4f * u, c.Round ? c.W * 0.62f : w, CoverAnalysis.Mix(c.Accent, ink, 0.35), c.Round ? c.W * 0.19f : m, after + (4.6f * u), TextAlign.Center);
            after += 5.5f * u;
        }

        var frameW = (c.Round ? 0.34f : c.H > c.W * 1.1f ? 0.43f : 0.34f) * c.W;
        var availTop = after + (2f * u);
        var availBottom = c.H - (c.Round ? c.H * 0.1f : 4f * u);
        var frameH = frameW * 1.2f;
        if (availBottom - availTop < frameH + (4 * u))
        {
            frameW = (availBottom - availTop - (4 * u)) / 1.2f;
            frameH = frameW * 1.2f;
        }

        var span = Math.Max(0, availBottom - availTop - frameH);
        var spots = new (float X, float T)[] { (0.33f, 0f), (0.67f, 0.45f), (0.45f, 1f) };
        var order = new[] { 1, 2, 0 };
        foreach (var idx in order)
        {
            var angle = (float)((rng.NextDouble() * 6) - 3) + (idx == 0 ? -4 : idx == 1 ? 5 : 0.5f);
            var cx = spots[idx].X * c.W;
            var cy = availTop + (frameH / 2) + (spots[idx].T * span);
            Polaroid(c, pics[idx % pics.Count], cx, cy, frameW, angle, pics[idx % pics.Count].Caption);
        }
    }

    private static void Polaroid(PanelContext c, CoverImage image, float cx, float cy, float frameW, float angle, string? caption)
    {
        var frameH = frameW * 1.2f;
        var border = frameW * 0.06f;
        var photo = frameW - (2 * border);
        var canvas = c.Canvas;
        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.RotateDegrees(angle);
        var frame = new SKRect(-frameW / 2, -frameH / 2, frameW / 2, frameH / 2);
        for (var i = 3; i >= 1; i--)
        {
            var grow = i * 0.35f;
            CoverPainter.Fill(canvas, new SKRect(frame.Left - grow + 0.4f, frame.Top - grow + (0.9f * i), frame.Right + grow + 0.4f, frame.Bottom + grow + (0.9f * i)), SKColors.Black.WithAlpha(22));
        }

        CoverPainter.Fill(canvas, frame, new SKColor(251, 250, 246));
        var pr = new SKRect(frame.Left + border, frame.Top + border, frame.Left + border + photo, frame.Top + border + photo);
        canvas.Save();
        canvas.ClipRect(pr);
        CoverPainter.Picture(c, image, pr);
        canvas.Restore();
        if (!string.IsNullOrWhiteSpace(caption))
        {
            CoverText.Line(canvas, caption!, CoverFonts.Regular("caveat"), frameW * 0.1f, frameW * 0.05f, frameW - (2 * border), new SKColor(50, 50, 60), frame.Left + border, frame.Bottom - (frameW * 0.065f), TextAlign.Center);
        }

        canvas.Restore();
    }
}

/// <summary>Map: the route of the trip drawn over the offline land outlines, with a band of the film's picture.</summary>
public sealed class MapStyle : CoverStyle
{
    public override string Id => "map";
    public override string DefaultFont => "bebas";

    public override bool Available(CoverDesign design, CoverGeo? geo) => design.Hero is not null && geo is not null && design.Route.Count >= 2;

    public override void WrapBackground(PanelContext c, SKRect sheet)
    {
        CoverPainter.Fill(c.Canvas, sheet, c.Bg);
    }

    public override void Front(PanelContext c)
    {
        var d = c.Design;
        var u = c.U;
        CoverPainter.Fill(c.Canvas, c.Outer, c.Bg);
        var bandTop = c.H * (c.Round ? Math.Max(0.72f, c.BelowHole + 0.02f) : 0.64f);
        var strip = TechStrip(c, CoverAnalysis.Mix(c.Bg, SKColors.Black, 0.2), c.Ink);
        var mapRect = new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, bandTop);
        DrawMap(c, mapRect, new SKRect(c.W * 0.07f, c.H * (c.Round ? 0.42f : 0.31f), c.W * 0.93f, bandTop - (c.H * 0.05f)));

        // The picture as a band under the map.
        var band = new SKRect(c.Outer.Left, bandTop, c.Outer.Right, c.Outer.Bottom);
        c.Canvas.Save();
        c.Canvas.ClipRect(band);
        CoverPainter.Picture(c, d.Hero!, band);
        c.Canvas.Restore();
        CoverPainter.Fill(c.Canvas, new SKRect(c.Outer.Left, bandTop - (0.4f * u), c.Outer.Right, bandTop + (0.4f * u)), c.Accent);

        var face = c.TitleFace(DefaultFont);
        var top = c.Round ? c.H * 0.14f : (strip > 0 ? 11f : 0f) + (6f * u);
        var w = c.Round ? c.W * 0.62f : c.W - (16 * u);
        var x = c.Round ? c.W * 0.19f : 8 * u;
        var title = CoverText.Fit(CoverText.Prepare(d.Title, true), face, w, c.H * 0.2f, 2, 15f * u, 5f * u, 0.04f, 1.0f);
        var hasSub = !string.IsNullOrWhiteSpace(d.Subtitle);
        var size = Math.Clamp(title.Size * 0.32f, 2.4f * u, 3.6f * u);

        // A soft shade of the background over the top of the map, so the lettering never fights the coast line.
        var textBottom = top + title.Height + (hasSub ? (1.6f * u) + size : 0) + (4f * u);
        CoverPainter.Fade(c.Canvas, new SKRect(c.Outer.Left, c.Outer.Top, c.Outer.Right, textBottom + (7 * u)), c.Bg, 0.94f, 0);
        CoverText.Draw(c.Canvas, title, face, c.Ink, x, top, w, c.Round ? TextAlign.Center : TextAlign.Left);
        if (hasSub)
        {
            CoverText.Line(c.Canvas, CoverText.Prepare(d.Subtitle, true), CoverFonts.Bold("jakarta"), size, 1.8f * u, w, c.Accent, x, top + title.Height + (1.6f * u) + size, c.Round ? TextAlign.Center : TextAlign.Left, 0.2f);
        }
    }

    private static void DrawMap(PanelContext c, SKRect clip, SKRect box)
    {
        var geo = c.Settings.Geo;
        var pts = c.Design.Route;
        if (geo is null || pts.Count < 2)
        {
            return;
        }

        var minLon = pts.Min(p => p.Lon);
        var maxLon = pts.Max(p => p.Lon);
        var minLat = pts.Min(p => p.Lat);
        var maxLat = pts.Max(p => p.Lat);
        var midLat = (minLat + maxLat) / 2;
        var k = Math.Cos(midLat * Math.PI / 180);
        var spanLon = Math.Max(maxLon - minLon, 0.8);
        var spanLat = Math.Max(maxLat - minLat, 0.8 * k);
        var pad = 0.28;
        var scale = (float)Math.Min(box.Width / (spanLon * k * (1 + (2 * pad))), box.Height / (spanLat * (1 + (2 * pad))));
        var cx = (minLon + maxLon) / 2;
        var cy = (minLat + maxLat) / 2;
        SKPoint Project(double lon, double lat) => new((float)(box.MidX + ((lon - cx) * k * scale)), (float)(box.MidY - ((lat - cy) * scale)));

        var halfLon = (box.Width / 2) / (k * scale) + 1;
        var halfLat = (box.Height / 2) / scale + 1;
        using var land = geo.Land(cx - halfLon - 5, cy - halfLat - 5, cx + halfLon + 5, cy + halfLat + 5);
        var matrix = SKMatrix.CreateScale((float)(k * scale), -scale);
        matrix = matrix.PostConcat(SKMatrix.CreateTranslation((float)(box.MidX - (cx * k * scale)), (float)(box.MidY + (cy * scale))));
        land.Transform(matrix);
        var canvas = c.Canvas;
        canvas.Save();
        canvas.ClipRect(clip);
        // A soft sea glow behind the land.
        using (var glow = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(box.MidX, box.MidY), Math.Max(box.Width, box.Height) * 0.75f, new[] { CoverAnalysis.Mix(c.Bg, c.Accent, 0.16), c.Bg }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(clip, glow);
        }

        // A faint graticule, every 0.5, 1, 2, 5 or 10 degrees, whichever gives about four lines across.
        var step = new[] { 0.5, 1, 2, 5, 10 }.First(st => st * 4 >= spanLon * 1.6 || st == 10);
        using (var grid = new SKPaint { Color = c.Ink.WithAlpha(22), StrokeWidth = 0.15f, IsAntialias = true })
        {
            for (var lon = Math.Floor((cx - halfLon) / step) * step; lon <= cx + halfLon; lon += step)
            {
                var x = Project(lon, cy).X;
                canvas.DrawLine(x, clip.Top, x, clip.Bottom, grid);
            }

            for (var lat = Math.Floor((cy - halfLat) / step) * step; lat <= cy + halfLat; lat += step)
            {
                var y = Project(cx, lat).Y;
                canvas.DrawLine(clip.Left, y, clip.Right, y, grid);
            }
        }

        using (var fill = new SKPaint { Color = CoverAnalysis.Mix(c.Bg, c.Ink, 0.1), IsAntialias = true })
        {
            canvas.DrawPath(land, fill);
        }

        using (var coastGlow = new SKPaint { Color = c.Accent.WithAlpha(34), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeJoin = SKStrokeJoin.Round })
        {
            canvas.DrawPath(land, coastGlow);
        }

        using (var stroke = new SKPaint { Color = CoverAnalysis.Mix(c.Bg, c.Ink, 0.5), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.25f })
        {
            canvas.DrawPath(land, stroke);
        }

        using var route = new SKPath();
        var first = true;
        foreach (var p in pts)
        {
            var q = Project(p.Lon, p.Lat);
            if (first)
            {
                route.MoveTo(q);
                first = false;
            }
            else
            {
                route.LineTo(q);
            }
        }

        using (var halo = new SKPaint { Color = c.Accent.WithAlpha(60), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f * c.U * 0.5f, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round })
        {
            canvas.DrawPath(route, halo);
        }

        using (var line = new SKPaint { Color = c.Accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f * c.U * 0.5f, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round, PathEffect = SKPathEffect.CreateDash(new[] { 1.6f * c.U * 0.5f, 1.1f * c.U * 0.5f }, 0) })
        {
            canvas.DrawPath(route, line);
        }

        using var dot = new SKPaint { Color = c.Accent, IsAntialias = true };
        using var ring = new SKPaint { Color = c.Ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.35f };
        foreach (var p in pts)
        {
            var q = Project(p.Lon, p.Lat);
            canvas.DrawCircle(q, 1.1f * c.U * 0.55f, dot);
            canvas.DrawCircle(q, 1.1f * c.U * 0.55f, ring);
        }

        // The names of the places, beside their dots (right for the odd ones, left for the even ones, so neighbours do not collide).
        var label = CoverFonts.Bold("jakarta");
        var size = 2.3f * c.U;
        using var font = CoverText.Font(label, size);
        using var text = new SKPaint { Color = c.Ink.WithAlpha(235), IsAntialias = true };
        using var halo2 = new SKPaint { Color = c.Bg.WithAlpha(210), IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = size * 0.28f, StrokeJoin = SKStrokeJoin.Round };
        for (var i = 0; i < pts.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(pts[i].Name))
            {
                continue;
            }

            var q = Project(pts[i].Lon, pts[i].Lat);
            var right = i % 2 == 0;
            var tx = right ? q.X + (2f * c.U * 0.7f) : q.X - (2f * c.U * 0.7f);
            var align = right ? SKTextAlign.Left : SKTextAlign.Right;
            CoverText.DrawText(canvas, pts[i].Name!, tx, q.Y + (size * 0.35f), align, font, halo2);
            CoverText.DrawText(canvas, pts[i].Name!, tx, q.Y + (size * 0.35f), align, font, text);
        }

        canvas.Restore();
    }
}
