using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>A picture of the thumbnail: where it goes, how it is cropped, how it is tilted.</summary>
public sealed record ThumbPic(CoverImage Image, SKRect Dest, CoverCrop Crop, float Angle = 0);

/// <summary>
/// How a thumbnail is laid out: the pictures, the area the title block may use, and where the faces fall. The title area never meets a face; tests check it for every style.
/// </summary>
public sealed record ThumbPlan(string Style, IReadOnlyList<ThumbPic> Pics, SKRect Title, TextAlign Align, IReadOnlyList<SKRect> Faces, string ShownTitle, string? Chip, SKRect Panel, SKRect Map, bool TitleOnLeft, bool Band);

/// <summary>
/// The YouTube thumbnail, one treatment per style: the poster puts a big condensed title on the side of the picture the faces leave free, the editorial gives the title
/// a panel of its own, the minimal one a small title on paper, the mosaic a grid of stills, the polaroid a tilted print on a blurred backdrop and the map a route strip.
/// </summary>
public static class CoverThumbnails
{
    public const float Width = 1280;
    public const float Height = 720;

    private static NRect? Focus(CoverImage image)
    {
        if (image.Faces.Count > 0)
        {
            return CoverProposals.Union(image.Faces);
        }

        return image.Subject;
    }

    /// <summary>
    /// The crop that shows the faces (or the subject) at a given size with their middle at <paramref name="share"/> of the frame's width: 0.3 puts them on the left,
    /// so the title goes on the right. <paramref name="wanted"/> is the share of the frame's height the faces fill.
    /// </summary>
    public static CoverCrop CropAt(CoverImage hero, double aspect, double share, double wanted)
    {
        var focus = Focus(hero);
        if (focus is null)
        {
            return new CoverCrop(hero.Crop.X, hero.Crop.Y, Math.Max(1, hero.Crop.Zoom));
        }

        var baseView = CoverAnalysis.Visible(hero with { Crop = new CoverCrop() }, aspect);
        var zoom = Math.Clamp(wanted * baseView.H / Math.Max(0.02, focus.H), 1, 3);
        var vw = baseView.W / zoom;
        var vh = baseView.H / zoom;
        var cx = focus.CenterX + ((0.5 - share) * vw);
        var cy = focus.CenterY + (hero.Faces.Count > 0 ? 0.04 * vh : 0);
        return new CoverCrop(Math.Clamp(cx, 0, 1), Math.Clamp(cy, 0, 1), zoom);
    }

    /// <summary>Few words are read at a glance; the panels of the other styles take a little more than the poster.</summary>
    public static string TitleFor(string title, bool poster)
    {
        return poster ? CoverRenderer.ShortTitle(title) : Shorten(title, 6, 36);
    }

    private static string Shorten(string title, int words, int chars)
    {
        var kept = new List<string>();
        var length = 0;
        foreach (var word in (title ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (kept.Count >= words || (kept.Count > 0 && length + word.Length + 1 > chars))
            {
                break;
            }

            kept.Add(word);
            length += word.Length + 1;
        }

        return string.Join(' ', kept);
    }

    /// <summary>
    /// The line under the title: the parts of the subtitle (place, dates) that the title does not already say, or null when there is nothing to add.
    /// A place that is in the title is not repeated: the dates are shown instead.
    /// </summary>
    public static string? Chip(string title, string shownTitle, string subtitle)
    {
        var parts = (subtitle ?? string.Empty).Split(" · ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var keep = parts.Where(p => !title.Contains(p, StringComparison.CurrentCultureIgnoreCase) && !shownTitle.Contains(p, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return keep.Count == 0 ? null : string.Join(" · ", keep);
    }

    public static ThumbPlan Plan(CoverDesign d, string style, float w = Width, float h = Height)
    {
        var hero = d.ThumbHero ?? d.Hero!;
        return style switch
        {
            "editorial" => Editorial(d, hero, w, h),
            "minimal" => Minimal(d, hero, w, h),
            "mosaic" => Mosaic(d, hero, w, h),
            "polaroid" => Polaroid(d, hero, w, h),
            "map" => Map(d, hero, w, h),
            _ => Poster(d, hero, w, h),
        };
    }

    private static List<SKRect> Faces(params ThumbPic[] pics)
    {
        var faces = new List<SKRect>();
        foreach (var pic in pics)
        {
            faces.AddRange(CoverPainter.FaceBoxes(pic.Image, pic.Crop, pic.Dest, 0.08));
        }

        return faces;
    }

    private static CoverImage? Other(CoverDesign d, CoverImage hero, int skip = 0, bool noFaces = false)
    {
        var list = d.Images.Where(i => i.Path != hero.Path && (!noFaces || i.Faces.Count == 0)).Skip(skip).ToList();
        return list.Count > 0 ? list[0] : null;
    }

    // ---------------- poster: the picture to the edges, the title on the side the faces leave free ----------------

    private static ThumbPlan Poster(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, true);
        var chip = Chip(d.Title, shown, d.Subtitle);
        var full = new SKRect(0, 0, w, h);
        var aspect = w / h;
        var focus = Focus(hero);
        if (focus is null)
        {
            var crop = new CoverCrop(hero.Crop.X, hero.Crop.Y, Math.Max(1, hero.Crop.Zoom));
            return new ThumbPlan("poster", new[] { new ThumbPic(hero, full, crop) }, new SKRect(0.04f * w, 0.1f * h, 0.5f * w, 0.84f * h), TextAlign.Left, Array.Empty<SKRect>(), shown, chip, SKRect.Empty, SKRect.Empty, true, false);
        }

        var preferLeft = focus.CenterX > 0.5;
        ThumbPlan? best = null;
        var bestWidth = 0f;
        foreach (var onLeft in new[] { preferLeft, !preferLeft })
        {
            foreach (var size in new[] { 1.0, 0.85, 0.7, 0.55 })
            {
                foreach (var share in onLeft ? new[] { 0.74, 0.8, 0.68 } : new[] { 0.26, 0.2, 0.32 })
                {
                    var crop = CropAt(hero, aspect, share, (hero.Faces.Count > 0 ? 0.5 : 0.75) * size);
                    var pic = new ThumbPic(hero, full, crop);
                    var faces = Faces(pic);
                    if (faces.Count == 0)
                    {
                        continue;
                    }

                    var rect = onLeft
                        ? new SKRect(0.04f * w, 0.1f * h, faces.Min(f => f.Left) - (0.03f * w), 0.84f * h)
                        : new SKRect(faces.Max(f => f.Right) + (0.03f * w), 0.1f * h, 0.96f * w, 0.84f * h);
                    if (rect.Width < 0.3f * w)
                    {
                        continue;
                    }

                    var plan = new ThumbPlan("poster", new[] { pic }, rect, TextAlign.Left, faces, shown, chip, SKRect.Empty, SKRect.Empty, onLeft, false);
                    // The first arrangement that gives the title 40 % of the width wins: the faces are as big as they can be.
                    if (rect.Width >= 0.4f * w)
                    {
                        return plan;
                    }

                    if (rect.Width > bestWidth)
                    {
                        bestWidth = rect.Width;
                        best = plan;
                    }
                }
            }
        }

        if (best is not null)
        {
            return best;
        }

        // Nowhere beside the faces: the picture keeps the top and the title goes on a band of its own below it.
        var dest = new SKRect(0, 0, w, 0.72f * h);
        var bandCrop = CropAt(hero, dest.Width / dest.Height, 0.5, 0.62);
        var bandPic = new ThumbPic(hero, dest, bandCrop);
        return new ThumbPlan("poster", new[] { bandPic }, new SKRect(0.05f * w, 0.74f * h, 0.95f * w, 0.97f * h), TextAlign.Center, Faces(bandPic), shown, chip, new SKRect(0, 0.72f * h, w, h), SKRect.Empty, false, true);
    }

    // ---------------- editorial: the picture on one side, the title on a panel of its own ----------------

    private static ThumbPlan Editorial(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, false);
        var split = 0.57f * w;
        var dest = new SKRect(0, 0, split, h);
        var pic = new ThumbPic(hero, dest, CropAt(hero, dest.Width / dest.Height, 0.5, 0.5));
        var panel = new SKRect(split, 0, w, h);
        var title = new SKRect(split + (0.045f * w), 0.14f * h, w - (0.04f * w), 0.88f * h);
        return new ThumbPlan("editorial", new[] { pic }, title, TextAlign.Left, Faces(pic), shown, Chip(d.Title, shown, d.Subtitle), panel, SKRect.Empty, false, false);
    }

    // ---------------- minimal: paper, a plate, a small title with room around it ----------------

    private static ThumbPlan Minimal(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, false);
        var dest = new SKRect(0.47f * w, 0.1f * h, 0.94f * w, 0.9f * h);
        var pic = new ThumbPic(hero, dest, CropAt(hero, dest.Width / dest.Height, 0.5, 0.5));
        var title = new SKRect(0.07f * w, 0.3f * h, 0.43f * w, 0.72f * h);
        return new ThumbPlan("minimal", new[] { pic }, title, TextAlign.Left, Faces(pic), shown, Chip(d.Title, shown, d.Subtitle), SKRect.Empty, SKRect.Empty, true, false);
    }

    // ---------------- mosaic: the hero big, two stills, the title on a panel ----------------

    private static ThumbPlan Mosaic(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, false);
        var g = 8f;
        var heroDest = new SKRect(0, 0, (0.5f * w) - (g / 2), h);
        var pics = new List<ThumbPic> { new(hero, heroDest, CropAt(hero, heroDest.Width / heroDest.Height, 0.5, 0.5)) };
        var others = d.Images.Where(i => i.Path != hero.Path).Take(2).ToList();
        var cells = new[] { new SKRect((0.5f * w) + (g / 2), 0, (0.75f * w) - (g / 2), (0.5f * h) - (g / 2)), new SKRect((0.75f * w) + (g / 2), 0, w, (0.5f * h) - (g / 2)) };
        for (var i = 0; i < others.Count && i < cells.Length; i++)
        {
            pics.Add(new ThumbPic(others[i], cells[i], CropAt(others[i], cells[i].Width / cells[i].Height, 0.5, 0.55)));
        }

        var panel = new SKRect((0.5f * w) + (g / 2), (0.5f * h) + (g / 2), w, h);
        var title = new SKRect(panel.Left + (0.035f * w), panel.Top + (0.035f * h), panel.Right - (0.035f * w), panel.Bottom - (0.035f * h));
        return new ThumbPlan("mosaic", pics, title, TextAlign.Left, Faces(pics.ToArray()), shown, Chip(d.Title, shown, d.Subtitle), panel, SKRect.Empty, false, false);
    }

    // ---------------- polaroid: a tilted print on a blurred backdrop, a hand-written title ----------------

    private static ThumbPlan Polaroid(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, false);
        var spot = PrintSpot(w, h);
        var pics = new List<ThumbPic> { new(hero, spot.Photo, CoverPainter.AutoCrop(hero, 0).Crop, spot.Angle) };
        var faces = new List<SKRect>();
        foreach (var f in CoverPolaroid.FacesInPrint(hero, spot))
        {
            faces.Add(Bounds(new[] { spot.ToCanvas(f.Left, f.Top), spot.ToCanvas(f.Right, f.Top), spot.ToCanvas(f.Right, f.Bottom), spot.ToCanvas(f.Left, f.Bottom) }));
        }

        var corners = spot.Corners();
        var bounds = Bounds(corners);
        var title = new SKRect(0.05f * w, 0.2f * h, bounds.Left - (0.04f * w), 0.82f * h);
        return new ThumbPlan("polaroid", pics, title, TextAlign.Left, faces, shown, Chip(d.Title, shown, d.Subtitle), bounds, SKRect.Empty, true, false);
    }

    /// <summary>The print of the polaroid thumbnail: on the right, a little tilted.</summary>
    public static PolaroidSpot PrintSpot(float w, float h) => new(0, 0.73f * w, 0.5f * h, 0.35f * w, 4f);

    private static SKRect Bounds(IReadOnlyList<SKPoint> pts) => new(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));

    // ---------------- map: the route on a strip beside the picture ----------------

    private static ThumbPlan Map(CoverDesign d, CoverImage hero, float w, float h)
    {
        var shown = TitleFor(d.Title, false);
        var split = 0.5f * w;
        var dest = new SKRect(split, 0, w, h);
        var pic = new ThumbPic(hero, dest, CropAt(hero, dest.Width / dest.Height, 0.5, 0.5));
        var title = new SKRect(0.04f * w, 0.07f * h, split - (0.03f * w), 0.45f * h);
        var map = new SKRect(0.03f * w, 0.5f * h, split - (0.02f * w), 0.96f * h);
        return new ThumbPlan("map", new[] { pic }, title, TextAlign.Left, Faces(pic), shown, Chip(d.Title, shown, d.Subtitle), new SKRect(0, 0, split, h), map, true, false);
    }

    // ---------------- drawing ----------------

    public static void Draw(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d)
    {
        var w = ctx.W;
        var h = ctx.H;
        switch (plan.Style)
        {
            case "editorial":
                DrawEditorial(canvas, ctx, plan, d, w, h);
                break;
            case "minimal":
                DrawMinimal(canvas, ctx, plan, d, w, h);
                break;
            case "mosaic":
                DrawMosaic(canvas, ctx, plan, d, w, h);
                break;
            case "polaroid":
                DrawPolaroid(canvas, ctx, plan, d, w, h);
                break;
            case "map":
                DrawMap(canvas, ctx, plan, d, w, h);
                break;
            default:
                DrawPoster(canvas, ctx, plan, d, w, h);
                break;
        }
    }

    private static SKTypeface Face(CoverDesign d, string styleFont) => d.Font == "auto" ? CoverFonts.Bold(styleFont) : CoverFonts.Bold(d.Font);

    private static void Plate(PanelContext ctx, ThumbPic pic, SKColorFilter? filter = null)
    {
        ctx.Canvas.Save();
        ctx.Canvas.ClipRect(pic.Dest);
        CoverPainter.Picture(ctx, pic.Image, pic.Dest, pic.Crop, filter: filter);
        ctx.Canvas.Restore();
    }

    /// <summary>The title fitted into <paramref name="rect"/> (leaving room for the line under it) and drawn from its top, centred vertically when there is room.</summary>
    private static (float Bottom, float Size) Block(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, SKRect rect, SKTypeface face, bool upper, SKColor ink, SKColor? outline, float tracking, float maxSize, float minSize, float lineHeight, int maxLines, SKColor chipInk, bool chipAsText, SKColor chipBg, bool vcentre = true)
    {
        var hasChip = plan.Chip is not null;
        var reserve = hasChip ? 90f : 0f;
        var text = CoverText.Prepare(plan.ShownTitle, upper);
        var block = CoverText.Fit(text, face, rect.Width, Math.Max(40, rect.Height - reserve), maxLines, maxSize, minSize, tracking, lineHeight);
        var stack = block.Height + (hasChip ? reserve : 0);
        var top = vcentre ? rect.Top + Math.Max(0, (rect.Height - stack) / 2) : rect.Top;
        var left = rect.Left;
        if (outline is { } o)
        {
            DrawOutlined(canvas, block, face, ink, o, left, top, rect.Width, plan.Align);
        }
        else
        {
            CoverText.Draw(canvas, block, face, ink, left, top, rect.Width, plan.Align);
        }

        var bottom = top + block.Height;
        if (hasChip)
        {
            var size = 44f;
            var chip = plan.Chip!;
            using var font = CoverText.Font(CoverFonts.Bold("jakarta"), size);
            var avail = rect.Width - (chipAsText ? 0 : 44);
            while (CoverText.Measure(font, chip, 0.04f) > avail && chip.Contains(" · ", StringComparison.Ordinal))
            {
                chip = chip[..chip.LastIndexOf(" · ", StringComparison.Ordinal)];
            }

            if (chipAsText)
            {
                CoverText.Line(canvas, chip, CoverFonts.Bold("jakarta"), size, 28, rect.Width, chipInk, rect.Left, bottom + 14 + size, TextAlign.Left, 0.04f);
            }
            else
            {
                var tw = Math.Min(rect.Width, CoverText.Measure(font, chip, 0.04f) + 44);
                var box = new SKRect(rect.Left, bottom + 16, rect.Left + tw, bottom + 16 + 66);
                using var chipPaint = new SKPaint { Color = chipBg, IsAntialias = true };
                canvas.DrawRoundRect(box, 12, 12, chipPaint);
                CoverText.Line(canvas, chip, CoverFonts.Bold("jakarta"), size, 28, tw - 44, chipInk, box.Left + 22, box.Top + 46, TextAlign.Left, 0.04f);
            }

            bottom += reserve;
        }

        return (bottom, block.Size);
    }

    private static void DrawPoster(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        var outer = new SKRect(0, 0, w, h);
        using var lift = SKColorFilter.CreateColorMatrix(Lift(1.16f, 1.07f));
        var pic = plan.Pics[0];
        if (plan.Band)
        {
            CoverPainter.Fill(canvas, outer, ctx.Bg);
            Plate(ctx, pic, lift);
            CoverPainter.Fade(canvas, new SKRect(0, plan.Panel.Top - 40, w, plan.Panel.Top), ctx.Bg, 0, 1);
        }
        else
        {
            Plate(ctx, pic, lift);
            var left = plan.TitleOnLeft;
            using (var scrim = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(left ? 0 : w, 0), new SKPoint(left ? w * 0.7f : w * 0.3f, 0), new[] { SKColors.Black.WithAlpha(150), SKColors.Black.WithAlpha(0) }, SKShaderTileMode.Clamp) })
            {
                canvas.DrawRect(outer, scrim);
            }

            using var vignette = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(w / 2, h / 2), w * 0.7f, new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(90) }, SKShaderTileMode.Clamp) };
            canvas.DrawRect(outer, vignette);
        }

        var face = Face(d, "bebas");
        var plan2 = plan.Band ? plan with { Align = TextAlign.Center } : plan;
        var accent = ctx.Accent;
        var (chipInk, _, _) = CoverAnalysis.ReadableOn(accent, SKColors.White);
        Block(canvas, ctx, plan2, plan.Title, face, true, SKColors.White, new SKColor(10, 10, 12), 0.02f, plan.Band ? 130 : 230, plan.Band ? 60 : 96, 0.98f, plan.Band ? 1 : 3, chipInk, false, accent, !plan.Band);
    }

    private static void DrawEditorial(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        CoverPainter.Fill(canvas, new SKRect(0, 0, w, h), ctx.Bg);
        Plate(ctx, plan.Pics[0]);
        CoverPainter.Fill(canvas, new SKRect(plan.Panel.Left, 0, plan.Panel.Left + 8, h), ctx.Accent);
        // A short accent rule and a serif title in the dark panel.
        CoverPainter.Fill(canvas, new SKRect(plan.Title.Left, plan.Title.Top - 36, plan.Title.Left + 96, plan.Title.Top - 30), ctx.Accent);
        var face = Face(d, "playfair");
        Block(canvas, ctx, plan, plan.Title, face, false, ctx.Ink, null, 0, 150, 62, 1.06f, 4, CoverAnalysis.Mix(ctx.Accent, ctx.Ink, 0.2), true, ctx.Accent);
    }

    private static void DrawMinimal(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        CoverPainter.Fill(canvas, new SKRect(0, 0, w, h), ctx.Paper);
        var pic = plan.Pics[0];
        var shadow = new SKRect(pic.Dest.Left + 10, pic.Dest.Top + 16, pic.Dest.Right + 10, pic.Dest.Bottom + 18);
        CoverPainter.Fill(canvas, shadow, SKColors.Black.WithAlpha(34));
        Plate(ctx, pic);
        var face = Face(d, "jakarta");
        var accent = CoverAnalysis.Mix(ctx.Accent, ctx.PaperInk, 0.2);
        CoverPainter.Fill(canvas, new SKRect(plan.Title.Left, plan.Title.Top - 40, plan.Title.Left + 72, plan.Title.Top - 34), accent);
        Block(canvas, ctx, plan, plan.Title, face, false, ctx.PaperInk, null, 0, 84, 44, 1.08f, 4, ctx.PaperInk.WithAlpha(215), true, accent);
    }

    private static void DrawMosaic(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        CoverPainter.Fill(canvas, new SKRect(0, 0, w, h), ctx.Bg);
        using var lift = SKColorFilter.CreateColorMatrix(Lift(1.1f, 1.04f));
        foreach (var pic in plan.Pics)
        {
            Plate(ctx, pic, lift);
        }

        CoverPainter.Fill(canvas, plan.Panel, ctx.Accent);
        var (ink, _, _) = CoverAnalysis.ReadableOn(ctx.Accent, ctx.Ink);
        var face = Face(d, "jakarta");
        Block(canvas, ctx, plan, plan.Title, face, true, ink, null, 0.01f, 120, 44, 1.04f, 3, ink.WithAlpha(230), true, ctx.Accent);
    }

    private static void DrawPolaroid(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        var outer = new SKRect(0, 0, w, h);
        CoverPainter.Wash(ctx, plan.Pics[0].Image, outer, ctx.Paper, 0.86f);
        var pic = plan.Pics[0];
        var spot = PrintSpot(w, h);
        var frameW = spot.FrameW;
        var frameH = spot.FrameH;
        canvas.Save();
        canvas.Translate(spot.Cx, spot.Cy);
        canvas.RotateDegrees(spot.Angle);
        var frame = new SKRect(-frameW / 2, -frameH / 2, frameW / 2, frameH / 2);
        for (var i = 4; i >= 1; i--)
        {
            var grow = i * 3f;
            CoverPainter.Fill(canvas, new SKRect(frame.Left - grow + 4, frame.Top - grow + (7 * i), frame.Right + grow + 4, frame.Bottom + grow + (7 * i)), SKColors.Black.WithAlpha(20));
        }

        CoverPainter.Fill(canvas, frame, new SKColor(251, 250, 246));
        canvas.Save();
        canvas.ClipRect(spot.Photo);
        CoverPainter.Picture(ctx, pic.Image, spot.Photo, pic.Crop);
        canvas.Restore();
        canvas.Restore();
        var face = d.Font == "auto" ? CoverFonts.Regular("caveat") : CoverFonts.Bold(d.Font);
        var ink = ctx.PaperInk;
        Block(canvas, ctx, plan, plan.Title, face, false, ink, null, 0, 190, 80, 0.98f, 3, CoverAnalysis.Mix(ctx.Accent, ink, 0.45), true, ctx.Accent);
    }

    private static void DrawMap(SKCanvas canvas, PanelContext ctx, ThumbPlan plan, CoverDesign d, float w, float h)
    {
        CoverPainter.Fill(canvas, new SKRect(0, 0, w, h), ctx.Bg);
        using var lift = SKColorFilter.CreateColorMatrix(Lift(1.1f, 1.04f));
        Plate(ctx, plan.Pics[0], lift);
        CoverPainter.Fill(canvas, new SKRect(plan.Panel.Right - 5, 0, plan.Panel.Right + 5, h), ctx.Accent);
        var geo = ctx.Settings.Geo;
        if (geo is not null && d.Route.Count >= 2)
        {
            using var font = CoverText.Font(CoverFonts.Bold("jakarta"), 26);
            var mp = CoverMap.Plan(d.Route, plan.Map, 26, 9, t => Muninn.Core.Text.FallbackText.Measure(t, font), null, 0, 3.5f);
            CoverMap.Draw(canvas, geo, d.Route, mp, plan.Map, ctx.Bg, ctx.Ink, ctx.Accent, 7, 9, 26, 2.5f);
        }

        var face = Face(d, "bebas");
        Block(canvas, ctx, plan, plan.Title, face, true, ctx.Ink, null, 0.03f, 200, 80, 0.98f, 3, ctx.Accent, true, ctx.Accent, false);
    }

    private static void DrawOutlined(SKCanvas canvas, TextBlock block, SKTypeface face, SKColor fill, SKColor outline, float x, float top, float width, TextAlign align)
    {
        using var font = CoverText.Font(face, block.Size);
        using var stroke = new SKPaint { Color = outline, IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = block.Size * 0.09f, StrokeJoin = SKStrokeJoin.Round };
        using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(130), IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = block.Size * 0.09f, StrokeJoin = SKStrokeJoin.Round };
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        var baseline = top + (block.LineHeight * 0.5f) + (block.Size * 0.36f);
        foreach (var line in block.Lines)
        {
            var lw = CoverText.Measure(font, line, block.Tracking);
            var lx = align switch { TextAlign.Center => x + ((width - lw) / 2), TextAlign.Right => x + width - lw, _ => x };
            CoverText.DrawTracked(canvas, line, font, shadow, lx + (block.Size * 0.035f), baseline + (block.Size * 0.05f), block.Tracking);
            CoverText.DrawTracked(canvas, line, font, stroke, lx, baseline, block.Tracking);
            CoverText.DrawTracked(canvas, line, font, paint, lx, baseline, block.Tracking);
            baseline += block.LineHeight;
        }
    }

    /// <summary>A colour matrix: more saturation and a little contrast, so the picture holds up when the thumbnail is tiny.</summary>
    public static float[] Lift(float saturation, float contrast)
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
}
