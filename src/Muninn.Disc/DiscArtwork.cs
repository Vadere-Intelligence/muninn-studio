using SkiaSharp;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>What goes on a disc label and a case cover: the film's title, its pictures and its chapter list.</summary>
public sealed record DiscArtworkContent(string Title, string Subtitle, IReadOnlyList<string> Photos, IReadOnlyList<(string Title, string Time)> Chapters, MenuTheme Theme);

/// <summary>A case whose cover is printed: a Blu-ray case (148 mm high) or a DVD case (183 mm).</summary>
public enum CaseKind
{
    BluRay,
    Dvd,
}

/// <summary>Sizes in millimetres.</summary>
public static class ArtworkGeometry
{
    /// <summary>Printable disc: outer edge 118 mm (the printable area of a disc is 117 to 118 mm) and a 41 mm centre hole (hub ring), as printable media are made.</summary>
    public const double LabelOuter = 118;
    public const double LabelHole = 41;

    public const double Bleed = 3;
    public const double A4Width = 210;
    public const double A4Height = 297;

    /// <summary>A rectangle in millimetres from the top-left corner of the sheet.</summary>
    public sealed record Mm(double X, double Y, double W, double H)
    {
        public double Right => X + W;
        public double Bottom => Y + H;
    }

    /// <summary>The wrap-around cover: back, spine, front (left to right). Blu-ray: 273 x 148 mm with a 15 mm spine; DVD: 273 x 183 mm with a 15 mm spine (129 mm panels).</summary>
    public sealed record CoverLayout(double Width, double Height, Mm Back, Mm Spine, Mm Front);

    public static CoverLayout Cover(CaseKind kind)
    {
        const double panel = 129;
        const double spine = 15;
        var height = kind == CaseKind.BluRay ? 148 : 183;
        return new CoverLayout(panel + spine + panel, height, new Mm(0, 0, panel, height), new Mm(panel, 0, spine, height), new Mm(panel + spine, 0, panel, height));
    }

    public static (double Width, double Height) CoverSheet(CaseKind kind, bool bleed)
    {
        var c = Cover(kind);
        return bleed ? (c.Width + (2 * Bleed), c.Height + (2 * Bleed)) : (c.Width, c.Height);
    }
}

/// <summary>
/// Printable artwork made from the film's own pictures and titles, with Skia: a round disc label (PNG with a transparent hole, or a PDF page with cut marks)
/// and a wrap-around case cover (front, spine, back) as PNG or PDF. Everything is procedural; the colours and the typeface come from the menu template.
/// </summary>
public static class DiscArtwork
{
    private const float PointsPerMm = 72f / 25.4f;

    // ---------------- label ----------------

    public static void SaveLabelPng(DiscArtworkContent content, string path, int dpi = 300, string? font = null)
    {
        var px = (int)Math.Round(ArtworkGeometry.LabelOuter / 25.4 * dpi);
        using var painter = new MenuPainter(font);
        using var bitmap = new SKBitmap(px, px, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(px / (float)ArtworkGeometry.LabelOuter);
            DrawLabel(canvas, content, painter, true);
        }

        Write(bitmap, path);
    }

    /// <summary>An A4 page with the label centred (and a thin outline of the cut so the person can check the print), 1 mm = 2.83 pt.</summary>
    public static void SaveLabelPdf(DiscArtworkContent content, string path, string? font = null)
    {
        using var painter = new MenuPainter(font);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        using var pdf = SKDocument.CreatePdf(stream);
        using var canvas = pdf.BeginPage((float)ArtworkGeometry.A4Width * PointsPerMm, (float)ArtworkGeometry.A4Height * PointsPerMm);
        canvas.Scale(PointsPerMm);
        canvas.Translate((float)((ArtworkGeometry.A4Width - ArtworkGeometry.LabelOuter) / 2), 40);
        DrawLabel(canvas, content, painter, false);
        pdf.EndPage();
        pdf.Close();
    }

    /// <summary>Draws the label in a square of <see cref="ArtworkGeometry.LabelOuter"/> mm with the origin at its top-left corner.</summary>
    public static void DrawLabel(SKCanvas canvas, DiscArtworkContent content, MenuPainter painter, bool transparentHole)
    {
        var d = (float)ArtworkGeometry.LabelOuter;
        var r = d / 2;
        var hole = (float)ArtworkGeometry.LabelHole / 2;
        var theme = content.Theme;
        canvas.Save();
        using var clip = new SKPath();
        clip.AddCircle(r, r, r);
        if (transparentHole)
        {
            clip.AddCircle(r, r, hole);
            clip.FillType = SKPathFillType.EvenOdd;
        }

        canvas.ClipPath(clip, SKClipOperation.Intersect, true);
        using (var fill = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(d, d), new[] { SKColor.Parse(theme.Top), SKColor.Parse(theme.Bottom) }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(0, 0, d, d, fill);
        }

        // Pictures: up to four wedges around the centre, like a pie.
        var photos = content.Photos.Where(File.Exists).Take(4).ToList();
        for (var i = 0; i < photos.Count; i++)
        {
            using var bitmap = SKBitmap.Decode(photos[i]);
            if (bitmap is null)
            {
                continue;
            }

            var start = (360f / photos.Count * i) - 90f;
            var sweep = 360f / photos.Count;
            canvas.Save();
            using var wedge = new SKPath();
            wedge.MoveTo(r, r);
            wedge.ArcTo(new SKRect(0, 0, d, d), start, sweep, false);
            wedge.Close();
            canvas.ClipPath(wedge, SKClipOperation.Intersect, true);
            using var paint = new SKPaint { IsAntialias = true };
            Cover(canvas, bitmap, new SKRect(0, 0, d, d), paint);
            canvas.Restore();
            if (photos.Count > 1)
            {
                var angle = (start + 90) * Math.PI / 180;
                using var rule = new SKPaint { Color = SKColors.White.WithAlpha(230), StrokeWidth = 0.7f, IsAntialias = true };
                canvas.DrawLine(r, r, r + (float)(Math.Sin(angle) * r), r - (float)(Math.Cos(angle) * r), rule);
            }
        }

        // A dark ring behind the lettering and a soft centre so the hub area stays calm.
        using (var shade = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(r, r), r, new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(150) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(0, 0, d, d, shade);
        }

        var textColor = theme.Light ? SKColor.Parse("#FFFFFF") : SKColor.Parse(theme.Text);
        var face = painter.Typeface(theme.Font, theme.Font == MenuFont.Sans);
        var title = theme.UpperCaseTitle ? content.Title.ToUpperInvariant() : content.Title;
        DrawArcText(canvas, Fit(title, face, 6.4f, 88f), face, 6.4f, r, r - 5.5f, SKColors.Black.WithAlpha(160), bottom: true, shadow: true);
        DrawArcText(canvas, Fit(title, face, 6.4f, 88f), face, 6.4f, r, r - 6.2f, textColor, bottom: true, shadow: false);
        if (!string.IsNullOrWhiteSpace(content.Subtitle))
        {
            var small = painter.Typeface(theme.Font, false);
            DrawArcText(canvas, Fit(content.Subtitle, small, 3.6f, 54f), small, 3.6f, r, r - 6.6f, textColor.WithAlpha(230), bottom: false, shadow: false);
        }

        canvas.Restore();

        // The hole: a hairline guide in the PDF, nothing in the PNG (it is transparent there).
        using var guide = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.25f, Color = new SKColor(120, 120, 120), IsAntialias = true };
        if (!transparentHole)
        {
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawCircle(r, r, hole, white);
            canvas.DrawCircle(r, r, hole, guide);
            canvas.DrawCircle(r, r, r, guide);
        }
    }

    private static string Fit(string text, SKTypeface face, float sizeMm, float maxMm)
    {
        using var font = new SKFont(face, sizeMm);
        var t = text.Trim();
        if (font.MeasureText(t) <= maxMm)
        {
            return t;
        }

        while (t.Length > 1 && font.MeasureText(t + "…") > maxMm)
        {
            t = t[..^1].TrimEnd();
        }

        return t + "…";
    }

    /// <summary>Text along an arc of radius <paramref name="radius"/> around (r, r): along the bottom (reading left to right) or along the top.</summary>
    private static void DrawArcText(SKCanvas canvas, string text, SKTypeface face, float size, float centre, float radius, SKColor color, bool bottom, bool shadow)
    {
        using var font = new SKFont(face, size) { Subpixel = true };
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var total = font.MeasureText(text);
        var span = total / radius; // radians
        var angle = bottom ? (Math.PI / 2) + (span / 2) : (-Math.PI / 2) - (span / 2);
        foreach (var ch in text)
        {
            var s = ch.ToString();
            var w = font.MeasureText(s);
            var half = w / radius / 2;
            var a = bottom ? angle - half : angle + half;
            var x = centre + (float)(Math.Cos(a) * radius);
            var y = centre + (float)(Math.Sin(a) * radius) + (shadow ? 0.25f : 0);
            canvas.Save();
            canvas.Translate(x, y);
            // Along the bottom the glyph's up points to the centre; along the top, away from it.
            canvas.RotateRadians((float)(bottom ? a - (Math.PI / 2) : a + (Math.PI / 2)));
            canvas.DrawText(s, -w / 2, 0, SKTextAlign.Left, font, paint);
            canvas.Restore();
            angle += bottom ? -(w / radius) : (w / radius);
        }
    }

    // ---------------- case cover ----------------

    public static void SaveCoverPng(DiscArtworkContent content, CaseKind kind, string path, int dpi = 200, bool bleed = false, string? font = null)
    {
        var (w, h) = ArtworkGeometry.CoverSheet(kind, bleed);
        var scale = (float)(dpi / 25.4);
        using var painter = new MenuPainter(font);
        using var bitmap = new SKBitmap((int)Math.Round(w * scale), (int)Math.Round(h * scale), SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Scale(scale);
            DrawCover(canvas, content, kind, painter, bleed);
        }

        Write(bitmap, path);
    }

    /// <summary>The cover on a page of its own size (so it prints at 100 %), with the folds marked.</summary>
    public static void SaveCoverPdf(DiscArtworkContent content, CaseKind kind, string path, bool bleed = false, string? font = null)
    {
        var (w, h) = ArtworkGeometry.CoverSheet(kind, bleed);
        using var painter = new MenuPainter(font);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        using var pdf = SKDocument.CreatePdf(stream);
        using var canvas = pdf.BeginPage((float)w * PointsPerMm, (float)h * PointsPerMm);
        canvas.Scale(PointsPerMm);
        DrawCover(canvas, content, kind, painter, bleed);
        pdf.EndPage();
        pdf.Close();
    }

    public static void DrawCover(SKCanvas canvas, DiscArtworkContent content, CaseKind kind, MenuPainter painter, bool bleed)
    {
        var layout = ArtworkGeometry.Cover(kind);
        var theme = content.Theme;
        var b = bleed ? (float)ArtworkGeometry.Bleed : 0f;
        canvas.Translate(b, b);
        var sheet = new SKRect(-b, -b, (float)layout.Width + b, (float)layout.Height + b);
        using (var fill = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint((float)layout.Width, (float)layout.Height), new[] { SKColor.Parse(theme.Top), SKColor.Parse(theme.Bottom) }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(sheet, fill);
        }

        var photos = content.Photos.Where(File.Exists).ToList();
        var ink = theme.Light ? SKColor.Parse(theme.Text) : SKColor.Parse(theme.Text);
        var face = painter.Typeface(theme.Font, theme.Font == MenuFont.Sans);
        var regular = painter.Typeface(theme.Font, false);

        // Front: the first picture over the whole panel (and the bleed on the free sides), a veil at the bottom for the title.
        var front = layout.Front;
        var frontRect = new SKRect((float)front.X, -b, (float)front.Right + b, (float)front.Bottom + b);
        if (photos.Count > 0 && SKBitmap.Decode(photos[0]) is { } hero)
        {
            canvas.Save();
            canvas.ClipRect(frontRect);
            using var paint = new SKPaint { IsAntialias = true };
            Cover(canvas, hero, frontRect, paint);
            canvas.Restore();
            hero.Dispose();
        }

        using (var veil = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, (float)front.Y + ((float)front.H * 0.45f)), new SKPoint(0, (float)front.Bottom + b), new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(215) }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(frontRect, veil);
        }

        var title = theme.UpperCaseTitle ? content.Title.ToUpperInvariant() : content.Title;
        var frontText = SKColors.White;
        DrawWrapped(canvas, title, face, 11f, (float)front.X + 10, (float)front.Bottom - 34, (float)front.W - 20, frontText, 2);
        if (!string.IsNullOrWhiteSpace(content.Subtitle))
        {
            using var sub = new SKFont(regular, 4.6f);
            using var p = new SKPaint { Color = frontText.WithAlpha(225), IsAntialias = true };
            canvas.DrawText(Fit(content.Subtitle, regular, 4.6f, (float)front.W - 20), (float)front.X + 10, (float)front.Bottom - 12, SKTextAlign.Left, sub, p);
        }

        // Spine: the title turned 90 degrees, a thin accent rule at each end.
        var spine = layout.Spine;
        using (var band = new SKPaint { Color = SKColor.Parse(theme.Accent).WithAlpha(235) })
        {
            canvas.DrawRect(new SKRect((float)spine.X, -b, (float)spine.Right, (float)spine.Bottom + b), band);
        }

        canvas.Save();
        canvas.Translate((float)spine.X + ((float)spine.W / 2) + 2.2f, 12);
        canvas.RotateDegrees(90);
        using (var f = new SKFont(face, 6.2f))
        using (var p = new SKPaint { Color = ContrastOn(SKColor.Parse(theme.Accent)), IsAntialias = true })
        {
            canvas.DrawText(Fit(title, face, 6.2f, (float)spine.H - 26), 0, 0, SKTextAlign.Left, f, p);
        }

        canvas.Restore();

        // Back: up to six little pictures, the chapter list and a line of credit.
        var back = layout.Back;
        var backRect = new SKRect(-b, -b, (float)back.Right, (float)back.Bottom + b);
        using (var tint = new SKPaint { Color = SKColors.Black.WithAlpha(theme.Light ? (byte)0 : (byte)60) })
        {
            canvas.DrawRect(backRect, tint);
        }

        var tiles = photos.Skip(1).Take(6).ToList();
        if (tiles.Count == 0)
        {
            tiles = photos.Take(6).ToList();
        }

        var tileW = ((float)back.W - 30 - 6) / 3;
        var tileH = tileW * 9 / 16;
        for (var i = 0; i < tiles.Count; i++)
        {
            var x = 15 + ((i % 3) * (tileW + 3));
            var y = 14 + ((i / 3) * (tileH + 3));
            using var bmp = SKBitmap.Decode(tiles[i]);
            if (bmp is null)
            {
                continue;
            }

            canvas.Save();
            var rect = new SKRect(x, y, x + tileW, y + tileH);
            canvas.ClipRect(rect);
            using var paint = new SKPaint { IsAntialias = true };
            Cover(canvas, bmp, rect, paint);
            canvas.Restore();
        }

        var textTop = 14 + (tiles.Count > 3 ? (2 * (tileH + 3)) : tileH + 3) + 10;
        using (var head = new SKFont(face, 5f))
        using (var line = new SKFont(regular, 3.4f))
        using (var number = new SKPaint { Color = SKColor.Parse(theme.Accent), IsAntialias = true })
        using (var text = new SKPaint { Color = ink, IsAntialias = true })
        {
            canvas.DrawText(Fit(title, face, 5f, (float)back.W - 30), 15, textTop, SKTextAlign.Left, head, text);
            var y = textTop + 8;
            var max = (int)Math.Floor(((float)back.Bottom - 16 - y) / 5.2f);
            foreach (var (c, i) in content.Chapters.Take(Math.Max(0, max)).Select((c, i) => (c, i)))
            {
                canvas.DrawText($"{i + 1:00}", 15, y, SKTextAlign.Left, line, number);
                canvas.DrawText(Fit(c.Title, regular, 3.4f, (float)back.W - 30 - 22), 25, y, SKTextAlign.Left, line, text);
                canvas.DrawText(c.Time, (float)back.W - 15, y, SKTextAlign.Right, line, text);
                y += 5.2f;
            }

            canvas.DrawText(Loc.T("disc.artwork.madeWith"), 15, (float)back.Bottom - 8, SKTextAlign.Left, line, number);
        }

        // Fold marks.
        if (bleed)
        {
            using var mark = new SKPaint { Color = new SKColor(255, 255, 255, 200), StrokeWidth = 0.15f };
            canvas.DrawLine((float)spine.X, -b, (float)spine.X, -b + 2, mark);
            canvas.DrawLine((float)spine.Right, -b, (float)spine.Right, -b + 2, mark);
        }
    }

    private static SKColor ContrastOn(SKColor c)
    {
        var luma = ((0.299 * c.Red) + (0.587 * c.Green) + (0.114 * c.Blue)) / 255;
        return luma > 0.6 ? new SKColor(20, 20, 20) : SKColors.White;
    }

    private static void DrawWrapped(SKCanvas canvas, string text, SKTypeface face, float size, float x, float baseline, float width, SKColor color, int maxLines)
    {
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        var current = string.Empty;
        foreach (var word in words)
        {
            var next = current.Length == 0 ? word : current + " " + word;
            if (font.MeasureText(next) > width && current.Length > 0)
            {
                lines.Add(current);
                current = word;
            }
            else
            {
                current = next;
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        if (lines.Count > maxLines)
        {
            lines = lines.Take(maxLines).ToList();
            lines[^1] = Fit(lines[^1] + "…", face, size, width);
        }

        var y = baseline - ((lines.Count - 1) * size * 1.1f);
        foreach (var line in lines)
        {
            canvas.DrawText(Fit(line, face, size, width), x, y, SKTextAlign.Left, font, paint);
            y += size * 1.1f;
        }
    }

    private static void Cover(SKCanvas canvas, SKBitmap source, SKRect target, SKPaint paint)
    {
        var scale = Math.Max(target.Width / source.Width, target.Height / source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect(target.MidX - (w / 2), target.MidY - (h / 2), target.MidX + (w / 2), target.MidY + (h / 2)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    private static void Write(SKBitmap bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
