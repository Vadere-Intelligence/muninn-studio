using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>Draws a design into a format. Everything is in millimetres (the thumbnail in pixels), origin at the top-left corner of the trim.</summary>
public static class CoverRenderer
{
    public static CoverDesign ForFormat(CoverDesign design, CoverFormat format)
    {
        var tech = format switch
        {
            CoverFormat.BluRayCase => design.Tech,
            CoverFormat.DvdCase => string.IsNullOrWhiteSpace(design.TechDvd) ? design.Tech : design.TechDvd,
            _ => string.Empty,
        };
        return design.Tech == tech ? design : design with { Tech = tech };
    }

    /// <summary>Draws the art of a format. With <paramref name="bleed"/> the art runs past the trim on every outer side.</summary>
    public static void DrawArt(SKCanvas canvas, CoverDesign design, FormatSpec spec, CoverImageCache images, RenderSettings settings, bool bleed)
    {
        if (design.Hero is null)
        {
            throw new ArgumentException("A cover needs a hero picture.", nameof(design));
        }

        var d = ForFormat(design, spec.Format);
        var style = CoverStyles.Find(d.Style);
        if (!style.Available(d, settings.Geo))
        {
            style = CoverStyles.Find("poster");
        }

        var b = bleed ? (float)spec.BleedMm : 0f;
        switch (spec.Format)
        {
            case CoverFormat.YouTube:
                Thumbnail(canvas, d, spec, images, settings);
                return;
            case CoverFormat.DiscPrint:
            case CoverFormat.DiscLabelSheet:
                for (var i = 0; i < spec.Panels.Count; i++)
                {
                    DrawDisc(canvas, d, spec, spec.Panels[i].Rect, style, images, settings, bleed ? (float)CoverFormats.BleedDiscMm : 0f);
                }

                return;
        }

        var sheet = new SKRect(-b, -b, (float)spec.TrimW + b, (float)spec.TrimH + b);
        var bgCtx = Context(canvas, d, images, settings, PanelRole.Back, (float)spec.TrimW, (float)spec.TrimH, sheet, round: false, hole: 0);
        canvas.Save();
        canvas.ClipRect(sheet);
        style.WrapBackground(bgCtx, sheet);
        canvas.Restore();

        foreach (var panel in spec.Panels)
        {
            var r = panel.Rect;
            var left = r.X <= 0.01 ? b : 0;
            var right = r.Right >= spec.TrimW - 0.01 ? b : 0;
            var outer = new SKRect(-left, -b, (float)r.W + right, (float)r.H + b);
            canvas.Save();
            canvas.Translate((float)r.X, (float)r.Y);
            canvas.ClipRect(outer);
            var ctx = Context(canvas, d, images, settings, panel.Role, (float)r.W, (float)r.H, outer, round: false, hole: 0);
            switch (panel.Role)
            {
                case PanelRole.Front:
                    style.Front(ctx);
                    break;
                case PanelRole.Back:
                    CoverPainter.Back(ctx, style.LightBack);
                    break;
                default:
                    if (panel.Mirrored)
                    {
                        // the second spine of the CD tray card reads the other way: the same spine turned half round, its bleed kept where it is
                        canvas.RotateDegrees(180, (float)r.W / 2, (float)r.H / 2);
                        ctx = Context(canvas, d, images, settings, panel.Role, (float)r.W, (float)r.H, new SKRect((float)r.W - outer.Right, (float)r.H - outer.Bottom, (float)r.W - outer.Left, (float)r.H - outer.Top), round: false, hole: 0);
                    }

                    CoverPainter.Spine(ctx, style.SpineColour(ctx), style.SpineInk(ctx), ctx.Accent, panel.Mirrored);
                    break;
            }

            canvas.Restore();
        }
    }

    private static PanelContext Context(SKCanvas canvas, CoverDesign d, CoverImageCache images, RenderSettings settings, PanelRole role, float w, float h, SKRect outer, bool round, float hole)
    {
        return new PanelContext { Canvas = canvas, Design = d, Images = images, Settings = settings, Role = role, W = w, H = h, Outer = outer, Round = round, HoleDiameter = hole };
    }

    private static void DrawDisc(SKCanvas canvas, CoverDesign d, FormatSpec spec, MmRect rect, CoverStyle style, CoverImageCache images, RenderSettings settings, float bleed)
    {
        var diameter = (float)spec.OuterDiameter;
        var outer = new SKRect(-bleed, -bleed, diameter + bleed, diameter + bleed);
        canvas.Save();
        canvas.Translate((float)rect.X, (float)rect.Y);
        using var clip = CoverPainter.RingPath(diameter / 2, diameter / 2, diameter + (2 * bleed), (float)spec.InnerDiameter);
        canvas.ClipPath(clip, SKClipOperation.Intersect, true);
        var ctx = Context(canvas, d, images, settings, PanelRole.Disc, diameter, diameter, outer, round: true, hole: (float)spec.InnerDiameter);
        style.Front(ctx);
        canvas.Restore();
    }

    // ---------------- the thumbnail ----------------

    /// <summary>
    /// YouTube thumbnail: the picture tight on the faces (or the subject) and kept on the side opposite to the title, a big heavy title with an outline, and a short
    /// line in a chip. The type is sized to stay readable at 168 x 94 px.
    /// </summary>
    private static void Thumbnail(SKCanvas canvas, CoverDesign d, FormatSpec spec, CoverImageCache images, RenderSettings settings)
    {
        var w = (float)spec.TrimW;
        var h = (float)spec.TrimH;
        var hero = d.ThumbHero ?? d.Hero!;
        var outer = new SKRect(0, 0, w, h);
        var ctx = Context(canvas, d, images, settings, PanelRole.Thumb, w, h, outer, false, 0);
        var aspect = w / h;
        var crop = ThumbnailCrop(hero, aspect, titleOnLeft: hero.Faces.Count > 0 || hero.Subject is not null ? (hero.Faces.Count > 0 ? hero.Faces.Average(f => f.CenterX) : hero.Subject!.CenterX) > 0.5 : true);
        var framed = hero with { Crop = crop };
        using var lift = SKColorFilter.CreateColorMatrix(Lift(1.16f, 1.07f));
        CoverPainter.Picture(ctx, framed, outer, crop, filter: lift);
        var zones = new[] { new TitleZone("left", 0.04, 0.1, 0.46, 0.62), new TitleZone("right", 0.5, 0.1, 0.46, 0.62) };
        var plan = CoverPainter.PlanTitle(ctx, framed, zones, outer, SKColors.White);
        var left = plan.Zone.Id == "left";

        using (var scrim = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(left ? 0 : w, 0), new SKPoint(left ? w * 0.7f : w * 0.3f, 0), new[] { SKColors.Black.WithAlpha(140), SKColors.Black.WithAlpha(0) }, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawRect(outer, scrim);
        }

        using (var vignette = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(w / 2, h / 2), w * 0.7f, new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(90) }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(outer, vignette);
        }

        var face = d.Font == "auto" ? CoverFonts.Bold("bebas") : CoverFonts.Bold(d.Font);
        var text = ShortTitle(d.Title);
        var block = CoverText.Fit(CoverText.Prepare(text, true), face, plan.Rect.Width, plan.Rect.Height, 3, 230, 96, 0.02f, 0.98f);
        var stack = block.Height;
        var hasSub = !string.IsNullOrWhiteSpace(d.Subtitle);
        var top = plan.Rect.Top + Math.Max(0, (plan.Rect.Height - stack - (hasSub ? 84 : 0)) / 2);
        DrawOutlined(canvas, block, face, SKColors.White, new SKColor(10, 10, 12), plan.Rect.Left, top, plan.Rect.Width);
        if (hasSub)
        {
            var size = 46f;
            var sub = CoverText.Prepare(d.Subtitle, true);
            using var font = CoverText.Font(CoverFonts.Bold("jakarta"), size);
            // A long line (places and dates) keeps only its first part: it must be read at a glance.
            while (CoverText.Measure(font, sub, 0.06f) + 44 > plan.Rect.Width && sub.Contains(" · ", StringComparison.Ordinal))
            {
                sub = sub[..sub.LastIndexOf(" · ", StringComparison.Ordinal)];
            }

            var tw = Math.Min(plan.Rect.Width, CoverText.Measure(font, sub, 0.06f) + 44);
            var chip = new SKRect(plan.Rect.Left, top + stack + 14, plan.Rect.Left + tw, top + stack + 14 + 70);
            var accent = ctx.Accent;
            var (ink, _, _) = CoverAnalysis.ReadableOn(accent, SKColors.White);
            using var chipPaint = new SKPaint { Color = accent, IsAntialias = true };
            canvas.DrawRoundRect(chip, 12, 12, chipPaint);
            CoverText.Line(canvas, sub, CoverFonts.Bold("jakarta"), size, 28, tw - 44, ink, chip.Left + 22, chip.Top + 49, TextAlign.Left, 0.06f);
        }
    }

    /// <summary>A colour matrix: more saturation and a little contrast, so the picture holds up when the thumbnail is tiny.</summary>
    private static float[] Lift(float saturation, float contrast)
    {
        float lr = 0.2126f, lg = 0.7152f, lb = 0.0722f;
        var s = saturation;
        var k = contrast;
        return new[]
        {
            k * (((1 - s) * lr) + s), k * (1 - s) * lg, k * (1 - s) * lb, 0, 0,
            k * (1 - s) * lr, k * (((1 - s) * lg) + s), k * (1 - s) * lb, 0, 0,
            k * (1 - s) * lr, k * (1 - s) * lg, k * (((1 - s) * lb) + s), 0, 0,
            0, 0, 0, 1, 0,
        };
    }

    /// <summary>Few words are read at a glance: at most four words and about 26 characters.</summary>
    public static string ShortTitle(string title)
    {
        var words = (title ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>();
        var length = 0;
        foreach (var word in words)
        {
            if (kept.Count >= 4 || (kept.Count > 0 && length + word.Length + 1 > 26))
            {
                break;
            }

            kept.Add(word);
            length += word.Length + 1;
        }

        return string.Join(' ', kept);
    }

    /// <summary>The crop of the thumbnail: the faces fill about half the height; the subject sits on the side away from the title.</summary>
    public static CoverCrop ThumbnailCrop(CoverImage hero, double aspect, bool titleOnLeft)
    {
        NRect? focus = null;
        if (hero.Faces.Count > 0)
        {
            var x0 = hero.Faces.Min(f => f.X);
            var y0 = hero.Faces.Min(f => f.Y);
            var x1 = hero.Faces.Max(f => f.Right);
            var y1 = hero.Faces.Max(f => f.Bottom);
            focus = new NRect(x0, y0, x1 - x0, y1 - y0);
        }
        else if (hero.Subject is { } s)
        {
            focus = s;
        }

        var baseView = CoverAnalysis.Visible(hero with { Crop = new CoverCrop() }, aspect);
        if (focus is null)
        {
            return new CoverCrop(hero.Crop.X, hero.Crop.Y, Math.Max(1, hero.Crop.Zoom));
        }

        var isFace = hero.Faces.Count > 0;
        var wanted = isFace ? 0.5 : 0.75;
        var zoom = Math.Clamp(wanted * baseView.H / Math.Max(0.02, focus.H), 1, 3);
        // At zoom z the view is baseView / z; put the subject centre at 62 % (title left) or 38 % of the width.
        var vw = baseView.W / zoom;
        var share = titleOnLeft ? 0.70 : 0.30;
        var cx = focus.CenterX + ((0.5 - share) * vw);
        var cy = focus.CenterY + (isFace ? 0.04 * baseView.H / zoom : 0);
        return new CoverCrop(Math.Clamp(cx, 0, 1), Math.Clamp(cy, 0, 1), zoom);
    }

    private static void DrawOutlined(SKCanvas canvas, TextBlock block, SKTypeface face, SKColor fill, SKColor outline, float x, float top, float width)
    {
        using var font = CoverText.Font(face, block.Size);
        using var stroke = new SKPaint { Color = outline, IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = block.Size * 0.09f, StrokeJoin = SKStrokeJoin.Round };
        using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(130), IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = block.Size * 0.09f, StrokeJoin = SKStrokeJoin.Round };
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        var baseline = top + (block.LineHeight * 0.5f) + (block.Size * 0.36f);
        foreach (var line in block.Lines)
        {
            CoverText.DrawTracked(canvas, line, font, shadow, x + (block.Size * 0.035f), baseline + (block.Size * 0.05f), block.Tracking);
            CoverText.DrawTracked(canvas, line, font, stroke, x, baseline, block.Tracking);
            CoverText.DrawTracked(canvas, line, font, paint, x, baseline, block.Tracking);
            baseline += block.LineHeight;
        }
    }
}
