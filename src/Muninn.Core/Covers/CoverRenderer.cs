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
        WarnAboutText(d, settings);
        var style = CoverStyles.Find(d.Style);
        if (!style.Available(d, settings.Geo))
        {
            style = CoverStyles.Find("poster");
        }

        var b = bleed ? (float)spec.BleedMm : 0f;
        switch (spec.Format)
        {
            case CoverFormat.YouTube:
                Thumbnail(canvas, d, spec, images, settings, style.Id);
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
                        // the left (non-hinge) spine of the CD tray card reads the other way: the same spine turned half round, its bleed kept where it is
                        canvas.RotateDegrees(180, (float)r.W / 2, (float)r.H / 2);
                        ctx = Context(canvas, d, images, settings, panel.Role, (float)r.W, (float)r.H, new SKRect((float)r.W - outer.Right, (float)r.H - outer.Bottom, (float)r.W - outer.Left, (float)r.H - outer.Top), round: false, hole: 0);
                    }

                    CoverPainter.Spine(ctx, style.SpineColour(ctx), style.SpineInk(ctx), ctx.Accent, panel.Mirrored);
                    break;
            }

            canvas.Restore();
        }
    }

    /// <summary>
    /// Adds a warning when some letter of the design's texts has no face that can draw it (it would print as a box), and another when a text is in a
    /// script that needs shaping (Arabic, Hebrew, the Indic scripts…): those are drawn letter by letter, unjoined.
    /// </summary>
    private static void WarnAboutText(CoverDesign d, RenderSettings settings)
    {
        var texts = new[] { d.Title, d.Subtitle, d.Synopsis, d.Tech, d.Duration }
            .Concat(d.Chapters.Select(c => c.Title))
            .Concat(d.Credits)
            .Concat(d.Route.Select(r => r.Name));
        var (missing, shaping) = Muninn.Core.Text.FallbackText.Check(CoverFonts.Regular("jakarta"), texts);
        foreach (var key in new[] { missing ? "covers.warn.glyphs" : null, shaping ? "covers.warn.shaping" : null })
        {
            if (key is null)
            {
                continue;
            }

            var text = Muninn.Core.Localization.Loc.For(d.Lang, key);
            if (!settings.Warnings.Contains(text))
            {
                settings.Warnings.Add(text);
            }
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
    /// YouTube thumbnail, one treatment per style (see <see cref="CoverThumbnails"/>): the title never sits on a face, and a subtitle part that the title already says
    /// is not repeated. The type is sized to stay readable at 168 x 94 px.
    /// </summary>
    private static void Thumbnail(SKCanvas canvas, CoverDesign d, FormatSpec spec, CoverImageCache images, RenderSettings settings, string style)
    {
        var w = (float)spec.TrimW;
        var h = (float)spec.TrimH;
        var ctx = Context(canvas, d, images, settings, PanelRole.Thumb, w, h, new SKRect(0, 0, w, h), false, 0);
        var plan = CoverThumbnails.Plan(d, style, w, h);
        CoverThumbnails.Draw(canvas, ctx, plan, d);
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
}
