using SkiaSharp;

namespace Muninn.Disc;

/// <summary>Draws the menu background pictures (a frame of the film with a gentle dark overlay, texts, thumbnails) with Skia.</summary>
public sealed class MenuPainter : IDisposable
{
    private readonly SKTypeface _regular;
    private readonly SKTypeface _bold;

    public MenuPainter(string? fontOverride = null, string? openBdAuthDir = null)
    {
        var regular = FindFont(fontOverride, false, openBdAuthDir);
        var bold = FindFont(fontOverride, true, openBdAuthDir);
        _regular = SKTypeface.FromFile(regular) ?? throw new FileNotFoundException("Cannot load the menu font.", regular);
        _bold = SKTypeface.FromFile(bold) ?? _regular;
    }

    /// <summary>Menu font: $MUNINN_FONT, then Noto Sans (system, or the copy shipped with OpenBDAuth), then DejaVu / Liberation.</summary>
    public static string FindFont(string? overridePath, bool bold, string? openBdAuthDir)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(overridePath))
        {
            candidates.Add(overridePath);
        }

        var env = (Environment.GetEnvironmentVariable("MUNINN_FONT") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_FONT"));
        if (!string.IsNullOrEmpty(env))
        {
            candidates.Add(env);
        }

        // The fonts that travel with the packaged app (NotoSans-Regular.ttf / NotoSans-Bold.ttf).
        var fontDir = Environment.GetEnvironmentVariable("MUNINN_FONT_DIR");
        if (!string.IsNullOrEmpty(fontDir))
        {
            candidates.Add(Path.Combine(fontDir, bold ? "NotoSans-Bold.ttf" : "NotoSans-Regular.ttf"));
        }

        if (bold)
        {
            candidates.AddRange(new[] { "/usr/share/fonts/noto/NotoSans-Bold.ttf", "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf", "/usr/share/fonts/liberation/LiberationSans-Bold.ttf" });
        }

        candidates.AddRange(new[] { "/usr/share/fonts/noto/NotoSans-Regular.ttf", "/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/liberation/LiberationSans-Regular.ttf" });
        if (openBdAuthDir is not null)
        {
            candidates.Add(Path.Combine(openBdAuthDir, "assets", "fonts", "NotoSans-Regular.ttf"));
            candidates.Add(Path.Combine(openBdAuthDir, "assets", "fonts", "LiberationSans-Regular.ttf"));
        }

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("No menu font found. Set MUNINN_FONT to a .ttf file.");
    }

    private static SKColor Color(string hex)
    {
        return SKColor.Parse(hex);
    }

    public string Paint(MenuPageDef page, string outputPng)
    {
        using var bitmap = new SKBitmap(MenuLayout.Width, MenuLayout.Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(12, 12, 14));
        DrawBackground(canvas, page);

        foreach (var draw in page.Draws)
        {
            switch (draw)
            {
                case MenuImage image:
                    DrawThumbnail(canvas, image);
                    break;
                case MenuText text:
                    DrawText(canvas, text);
                    break;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPng))!);
        using var snapshot = SKImage.FromBitmap(bitmap);
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(outputPng, data.ToArray());
        return outputPng;
    }

    private static void DrawBackground(SKCanvas canvas, MenuPageDef page)
    {
        using var frame = SKBitmap.Decode(page.BackgroundFrame);
        var target = new SKRect(0, 0, MenuLayout.Width, MenuLayout.Height);
        if (frame is not null)
        {
            var scale = Math.Max(target.Width / frame.Width, target.Height / frame.Height);
            var w = frame.Width * scale;
            var h = frame.Height * scale;
            var dest = new SKRect((target.Width - w) / 2, (target.Height - h) / 2, ((target.Width - w) / 2) + w, ((target.Height - h) / 2) + h);
            using var image = SKImage.FromBitmap(frame);
            using var paint = new SKPaint { IsAntialias = true };
            if (page.Darkness > 0.5)
            {
                // Text-heavy pages: soften the picture so the thumbnails and texts stand out.
                paint.ImageFilter = SKImageFilter.CreateBlur(10, 10);
            }

            canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }

        // Gentle dark overlay: a flat veil plus a left-to-right gradient behind the texts.
        using var veil = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(255 * page.Darkness)) };
        canvas.DrawRect(target, veil);
        using var gradient = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(MenuLayout.Width * 0.62f, 0),
                new[] { new SKColor(0, 0, 0, 170), new SKColor(0, 0, 0, 0) },
                SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(target, gradient);
        using var vignette = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, MenuLayout.Height * 0.72f),
                new SKPoint(0, MenuLayout.Height),
                new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 140) },
                SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(target, vignette);
    }

    private void DrawThumbnail(SKCanvas canvas, MenuImage image)
    {
        var rect = new SKRect(image.Rect.X, image.Rect.Y, image.Rect.X + image.Rect.W, image.Rect.Y + image.Rect.H);
        using var bitmap = SKBitmap.Decode(image.Path);
        if (bitmap is not null)
        {
            var scale = Math.Max(rect.Width / bitmap.Width, rect.Height / bitmap.Height);
            var w = bitmap.Width * scale;
            var h = bitmap.Height * scale;
            using var picture = SKImage.FromBitmap(bitmap);
            canvas.Save();
            canvas.ClipRect(rect);
            canvas.DrawImage(picture, new SKRect(rect.MidX - (w / 2), rect.MidY - (h / 2), rect.MidX + (w / 2), rect.MidY + (h / 2)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            canvas.Restore();
        }

        using var border = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = new SKColor(255, 255, 255, 120), IsAntialias = true };
        canvas.DrawRect(rect, border);
    }

    private void DrawText(SKCanvas canvas, MenuText text)
    {
        using var font = new SKFont(text.Bold ? _bold : _regular, text.Size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 150), IsAntialias = true };
        using var paint = new SKPaint { Color = Color(text.Color), IsAntialias = true };
        var align = text.Align switch
        {
            MenuTextAlign.Center => SKTextAlign.Center,
            MenuTextAlign.Right => SKTextAlign.Right,
            _ => SKTextAlign.Left,
        };
        canvas.DrawText(text.Text, text.X + 2, text.Y + 2, align, font, shadow);
        canvas.DrawText(text.Text, text.X, text.Y, align, font, paint);
    }

    public void Dispose()
    {
        _regular.Dispose();
        if (!ReferenceEquals(_bold, _regular))
        {
            _bold.Dispose();
        }
    }
}
