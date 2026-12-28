using SkiaSharp;

namespace Muninn.Disc;

/// <summary>There is nothing to write the menus with. It is a file of the computer that is missing, and not one of the person's.</summary>
public sealed class MenuFontMissingException(string message) : FileNotFoundException(message);

/// <summary>
/// Draws the menu pictures with Skia: the template's backdrop (a still of the film, a blurred still, a collage or a gradient), its own artwork,
/// the texts and the thumbnails. <see cref="PaintOverlay"/> draws the same page on a transparent canvas, to lay over a moving background.
/// </summary>
public sealed class MenuPainter : IDisposable
{
    private readonly Dictionary<(MenuFont Font, bool Bold), SKTypeface> _faces = new();
    private readonly string? _fontOverride;
    private readonly string? _openBdAuthDir;

    public MenuPainter(string? fontOverride = null, string? openBdAuthDir = null)
    {
        _fontOverride = fontOverride;
        _openBdAuthDir = openBdAuthDir;
        // Fail early when there is no usable font at all.
        Face(MenuFont.Sans, false);
    }

    /// <summary>Menu font: $MUNINN_FONT, then Noto Sans (system, or the copy shipped with OpenBDAuth), then DejaVu / Liberation.</summary>
    public static string FindFont(string? overridePath, bool bold, string? openBdAuthDir)
    {
        return FindFont(overridePath, bold, openBdAuthDir, MenuFont.Sans)
            ?? throw new MenuFontMissingException("No menu font found. Set MUNINN_FONT to a .ttf file.");
    }

    /// <summary>Path of a menu font, or null when a serif family is not installed (the sans one is used instead).</summary>
    public static string? FindFont(string? overridePath, bool bold, string? openBdAuthDir, MenuFont family)
    {
        var candidates = new List<string>();
        if (family == MenuFont.Sans)
        {
            if (!string.IsNullOrEmpty(overridePath))
            {
                candidates.Add(overridePath);
            }

            var env = Environment.GetEnvironmentVariable("MUNINN_FONT") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_FONT");
            if (!string.IsNullOrEmpty(env))
            {
                candidates.Add(env);
            }
        }

        // The fonts that travel with the packaged app (NotoSans-Regular.ttf / NotoSans-Bold.ttf, NotoSerif-*).
        var fontDir = Environment.GetEnvironmentVariable("MUNINN_FONT_DIR");
        var name = family == MenuFont.Serif ? "NotoSerif" : "NotoSans";
        var style = bold ? "Bold" : "Regular";
        if (!string.IsNullOrEmpty(fontDir))
        {
            candidates.Add(Path.Combine(fontDir, $"{name}-{style}.ttf"));
        }

        candidates.Add($"/usr/share/fonts/noto/{name}-{style}.ttf");
        if (family == MenuFont.Serif)
        {
            candidates.AddRange(bold
                ? new[] { "/usr/share/fonts/TTF/DejaVuSerif-Bold.ttf", "/usr/share/fonts/liberation/LiberationSerif-Bold.ttf" }
                : new[] { "/usr/share/fonts/TTF/DejaVuSerif.ttf", "/usr/share/fonts/liberation/LiberationSerif-Regular.ttf" });
        }
        else
        {
            candidates.AddRange(bold
                ? new[] { "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf", "/usr/share/fonts/liberation/LiberationSans-Bold.ttf" }
                : new[] { "/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/liberation/LiberationSans-Regular.ttf" });
            candidates.AddRange(new[] { "/usr/share/fonts/noto/NotoSans-Regular.ttf", "/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/liberation/LiberationSans-Regular.ttf" });
            if (openBdAuthDir is not null)
            {
                candidates.Add(Path.Combine(openBdAuthDir, "assets", "fonts", "NotoSans-Regular.ttf"));
                candidates.Add(Path.Combine(openBdAuthDir, "assets", "fonts", "LiberationSans-Regular.ttf"));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>The typeface of a menu font (owned by the painter: do not dispose it).</summary>
    public SKTypeface Typeface(MenuFont font, bool bold)
    {
        return Face(font, bold);
    }

    private SKTypeface Face(MenuFont font, bool bold)
    {
        if (_faces.TryGetValue((font, bold), out var cached))
        {
            return cached;
        }

        var path = FindFont(_fontOverride, bold, _openBdAuthDir, font);
        SKTypeface? face = path is null ? null : SKTypeface.FromFile(path);
        if (face is null)
        {
            if (font == MenuFont.Serif)
            {
                face = Face(MenuFont.Sans, bold);
            }
            else
            {
                var regular = FindFont(_fontOverride, false, _openBdAuthDir, MenuFont.Sans) ?? throw new MenuFontMissingException("No menu font found. Set MUNINN_FONT to a .ttf file.");
                face = SKTypeface.FromFile(regular) ?? throw new MenuFontMissingException($"Cannot load the menu font {regular}.");
            }
        }

        _faces[(font, bold)] = face;
        return face;
    }

    private static SKColor Color(string hex, byte alpha = 255)
    {
        var c = SKColor.Parse(hex);
        return c.WithAlpha(alpha);
    }

    /// <summary>The page as an opaque 1920x1080 PNG.</summary>
    public string Paint(MenuPageDef page, string outputPng)
    {
        return Save(Render(page, false), outputPng);
    }

    /// <summary>The page without its photo backdrop, on a transparent canvas: veil, artwork, texts and thumbnails, to lay over a video.</summary>
    public string PaintOverlay(MenuPageDef page, string outputPng)
    {
        return Save(Render(page, true), outputPng);
    }

    private static string Save(SKBitmap bitmap, string outputPng)
    {
        using (bitmap)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPng))!);
            using var snapshot = SKImage.FromBitmap(bitmap);
            using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(outputPng, data.ToArray());
            return outputPng;
        }
    }

    public SKBitmap Render(MenuPageDef page, bool overlayOnly)
    {
        var theme = page.Theme ?? MenuThemes.Default;
        var bitmap = new SKBitmap(MenuLayout.Width, MenuLayout.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(overlayOnly ? SKColors.Transparent : new SKColor(12, 12, 14));
        var target = new SKRect(0, 0, MenuLayout.Width, MenuLayout.Height);
        if (!overlayOnly)
        {
            DrawBackdrop(canvas, page, theme, target);
        }
        else if (theme.Backdrop == MenuBackdrop.Gradient)
        {
            // Over a video the gradient themes keep their colour as a tint.
            using var tint = new SKPaint { Shader = Gradient(theme, target, 150) };
            canvas.DrawRect(target, tint);
        }

        DrawVeil(canvas, page, theme, target);
        DrawDecor(canvas, theme, page.Id);

        foreach (var draw in page.Draws)
        {
            switch (draw)
            {
                case MenuImage image:
                    DrawThumbnail(canvas, image, theme);
                    break;
                case MenuText text:
                    DrawText(canvas, text, theme);
                    break;
            }
        }

        return bitmap;
    }

    private static SKShader Gradient(MenuTheme theme, SKRect target, byte alpha)
    {
        return SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(target.Width * 0.35f, target.Height), new[] { Color(theme.Top, alpha), Color(theme.Bottom, alpha) }, SKShaderTileMode.Clamp);
    }

    private static void DrawCover(SKCanvas canvas, SKBitmap source, SKRect target, SKPaint paint, float zoom = 1f)
    {
        var scale = Math.Max(target.Width / source.Width, target.Height / source.Height) * zoom;
        var w = source.Width * scale;
        var h = source.Height * scale;
        var dest = new SKRect(target.MidX - (w / 2), target.MidY - (h / 2), target.MidX + (w / 2), target.MidY + (h / 2));
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    private static void DrawBackdrop(SKCanvas canvas, MenuPageDef page, MenuTheme theme, SKRect target)
    {
        switch (theme.Backdrop)
        {
            case MenuBackdrop.Gradient:
            {
                using var fill = new SKPaint { Shader = Gradient(theme, target, 255) };
                canvas.DrawRect(target, fill);
                using var frame = SKBitmap.Decode(page.BackgroundFrame);
                if (frame is not null)
                {
                    // The user's still stays faintly visible through the colour, so the theme never hides the film.
                    using var paint = new SKPaint { IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(5, 5), Color = new SKColor(255, 255, 255, (byte)(theme.Id == "minimal" ? 40 : 70)) };
                    DrawCover(canvas, frame, target, paint, 1.06f);
                }

                break;
            }

            case MenuBackdrop.Collage:
                DrawCollage(canvas, page, theme, target);
                break;
            default:
            {
                using var frame = SKBitmap.Decode(page.BackgroundFrame);
                if (frame is null)
                {
                    using var fill = new SKPaint { Shader = Gradient(theme, target, 255) };
                    canvas.DrawRect(target, fill);
                    break;
                }

                using var paint = new SKPaint { IsAntialias = true };
                var blur = theme.Backdrop == MenuBackdrop.Blur ? 26f : page.Darkness > 0.5 ? 10f : 0f;
                if (blur > 0)
                {
                    paint.ImageFilter = SKImageFilter.CreateBlur(blur, blur);
                }

                DrawCover(canvas, frame, target, paint, blur > 0 ? 1.12f : 1f);
                break;
            }
        }
    }

    private static void DrawCollage(SKCanvas canvas, MenuPageDef page, MenuTheme theme, SKRect target)
    {
        using var fill = new SKPaint { Shader = Gradient(theme, target, 255) };
        canvas.DrawRect(target, fill);
        var images = (page.Collage ?? new[] { page.BackgroundFrame }).Where(File.Exists).ToList();
        if (images.Count == 0)
        {
            return;
        }

        const int cols = 4;
        const int rows = 3;
        var tileW = 560f;
        var tileH = 315f;
        var rng = new Random(StableSeed(page.Id));
        var n = 0;
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                using var bmp = SKBitmap.Decode(images[n % images.Count]);
                n++;
                if (bmp is null)
                {
                    continue;
                }

                var cx = (c * (MenuLayout.Width / (cols - 1f))) - 40f + (((r % 2) * 0.5f) * 140f) + (float)((rng.NextDouble() - 0.5) * 60);
                var cy = 130f + (r * 400f) + (float)((rng.NextDouble() - 0.5) * 40);
                var angle = (float)((rng.NextDouble() - 0.5) * 9);
                canvas.Save();
                canvas.Translate(cx, cy);
                canvas.RotateDegrees(angle);
                var rect = new SKRect(-tileW / 2, -tileH / 2, tileW / 2, tileH / 2);
                using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 120), ImageFilter = SKImageFilter.CreateBlur(14, 14) };
                canvas.DrawRect(rect.Left + 8, rect.Top + 12, rect.Width, rect.Height, shadow);
                using var white = new SKPaint { Color = new SKColor(246, 246, 246) };
                canvas.DrawRect(new SKRect(rect.Left - 10, rect.Top - 10, rect.Right + 10, rect.Bottom + 10), white);
                canvas.ClipRect(rect);
                using var paint = new SKPaint { IsAntialias = true };
                DrawCover(canvas, bmp, rect, paint);
                canvas.Restore();
            }
        }

        using var soften = new SKPaint { Color = Color(theme.Bottom, 120) };
        canvas.DrawRect(target, soften);
    }

    private static int StableSeed(string text)
    {
        var h = 17;
        foreach (var ch in text)
        {
            h = (h * 31) + ch;
        }

        return h;
    }

    private static void DrawVeil(SKCanvas canvas, MenuPageDef page, MenuTheme theme, SKRect target)
    {
        var tint = theme.Light ? new SKColor(255, 255, 255) : new SKColor(0, 0, 0);
        if (page.Darkness > 0)
        {
            using var veil = new SKPaint { Color = tint.WithAlpha((byte)(255 * Math.Clamp(page.Darkness, 0, 1))) };
            canvas.DrawRect(target, veil);
        }

        // Behind the texts: a side gradient (or a centre pool for centred menus) so the letters never fight with the picture.
        var strength = theme.Light ? (byte)150 : (byte)170;
        SKShader? shader = theme.Layout switch
        {
            MenuLayoutKind.Right => SKShader.CreateLinearGradient(new SKPoint(target.Width, 0), new SKPoint(target.Width * 0.38f, 0), new[] { tint.WithAlpha(strength), tint.WithAlpha(0) }, SKShaderTileMode.Clamp),
            MenuLayoutKind.Left => SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(target.Width * 0.62f, 0), new[] { tint.WithAlpha(strength), tint.WithAlpha(0) }, SKShaderTileMode.Clamp),
            _ => SKShader.CreateRadialGradient(new SKPoint(target.MidX, target.MidY), target.Width * 0.5f, new[] { tint.WithAlpha((byte)(strength * 0.75)), tint.WithAlpha(0) }, SKShaderTileMode.Clamp),
        };
        using var gradient = new SKPaint { Shader = shader };
        canvas.DrawRect(target, gradient);
        shader.Dispose();

        using var vignette = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, target.Height * 0.72f), new SKPoint(0, target.Height), new[] { tint.WithAlpha(0), tint.WithAlpha(theme.Light ? (byte)90 : (byte)140) }, SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(target, vignette);
    }

    private static void DrawDecor(SKCanvas canvas, MenuTheme theme, string seedText)
    {
        var accent = Color(theme.Accent);
        var rng = new Random(StableSeed(seedText + theme.Id));
        switch (theme.Decor)
        {
            case MenuDecor.Cinema:
            {
                using var bar = new SKPaint { Color = new SKColor(0, 0, 0) };
                canvas.DrawRect(0, 0, MenuLayout.Width, 62, bar);
                canvas.DrawRect(0, MenuLayout.Height - 62, MenuLayout.Width, 62, bar);
                using var rule = new SKPaint { Color = accent.WithAlpha(200), StrokeWidth = 2, IsAntialias = true };
                canvas.DrawLine(0, 63, MenuLayout.Width, 63, rule);
                canvas.DrawLine(0, MenuLayout.Height - 63, MenuLayout.Width, MenuLayout.Height - 63, rule);
                break;
            }

            case MenuDecor.Frame:
            {
                using var outer = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f, Color = accent.WithAlpha(210), IsAntialias = true };
                using var inner = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = accent.WithAlpha(130), IsAntialias = true };
                canvas.DrawRect(new SKRect(62, 62, MenuLayout.Width - 62, MenuLayout.Height - 62), outer);
                canvas.DrawRect(new SKRect(76, 76, MenuLayout.Width - 76, MenuLayout.Height - 76), inner);
                break;
            }

            case MenuDecor.Snow:
            {
                for (var i = 0; i < 140; i++)
                {
                    var r = 1.5f + ((float)rng.NextDouble() * 6f);
                    using var flake = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(60 + rng.Next(150))), IsAntialias = true };
                    if (r > 5)
                    {
                        flake.ImageFilter = SKImageFilter.CreateBlur(2, 2);
                    }

                    canvas.DrawCircle((float)(rng.NextDouble() * MenuLayout.Width), (float)(rng.NextDouble() * MenuLayout.Height), r, flake);
                }

                break;
            }

            case MenuDecor.Sunset:
            {
                using var sun = new SKPaint
                {
                    IsAntialias = true,
                    Shader = SKShader.CreateRadialGradient(new SKPoint(1560, 330), 230, new[] { new SKColor(255, 224, 140, 230), new SKColor(255, 120, 70, 0) }, SKShaderTileMode.Clamp),
                };
                canvas.DrawCircle(1560, 330, 230, sun);
                for (var i = 0; i < 6; i++)
                {
                    using var band = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(18 + (i * 6))) };
                    canvas.DrawRect(0, 780 + (i * 46), MenuLayout.Width, 3 + i, band);
                }

                break;
            }

            case MenuDecor.Bokeh:
            {
                for (var i = 0; i < 16; i++)
                {
                    var r = 30f + ((float)rng.NextDouble() * 90f);
                    var useAccent = rng.NextDouble() < 0.4;
                    using var dot = new SKPaint { Color = (useAccent ? accent : new SKColor(255, 240, 220)).WithAlpha((byte)(24 + rng.Next(40))), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(3, 3) };
                    canvas.DrawCircle((float)(rng.NextDouble() * MenuLayout.Width), (float)(rng.NextDouble() * MenuLayout.Height), r, dot);
                }

                break;
            }

            case MenuDecor.Passport:
            {
                using var tick = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = accent.WithAlpha(220), IsAntialias = true };
                const int a = 60;
                const int l = 56;
                foreach (var (x, y, sx, sy) in new[] { (a, a, 1, 1), (MenuLayout.Width - a, a, -1, 1), (a, MenuLayout.Height - a, 1, -1), (MenuLayout.Width - a, MenuLayout.Height - a, -1, -1) })
                {
                    canvas.DrawLine(x, y, x + (sx * l), y, tick);
                    canvas.DrawLine(x, y, x, y + (sy * l), tick);
                }

                break;
            }
        }
    }

    private void DrawThumbnail(SKCanvas canvas, MenuImage image, MenuTheme theme)
    {
        var rect = new SKRect(image.Rect.X, image.Rect.Y, image.Rect.X + image.Rect.W, image.Rect.Y + image.Rect.H);
        var style = image.Style;
        if (style == MenuThumbStyle.Polaroid)
        {
            using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, theme.Light ? (byte)70 : (byte)130), ImageFilter = SKImageFilter.CreateBlur(10, 10) };
            var card = new SKRect(rect.Left - 12, rect.Top - 12, rect.Right + 12, rect.Bottom + 34);
            canvas.DrawRect(new SKRect(card.Left + 4, card.Top + 8, card.Right + 4, card.Bottom + 8), shadow);
            using var paper = new SKPaint { Color = new SKColor(250, 248, 244), IsAntialias = true };
            canvas.DrawRect(card, paper);
        }
        else if (style == MenuThumbStyle.Film)
        {
            var strip = new SKRect(rect.Left - 10, rect.Top - 22, rect.Right + 10, rect.Bottom + 22);
            using var black = new SKPaint { Color = new SKColor(8, 8, 8) };
            canvas.DrawRect(strip, black);
            using var hole = new SKPaint { Color = new SKColor(225, 220, 205, 230), IsAntialias = true };
            for (var x = strip.Left + 8; x < strip.Right - 12; x += 22)
            {
                canvas.DrawRoundRect(new SKRect(x, strip.Top + 5, x + 11, strip.Top + 15), 2, 2, hole);
                canvas.DrawRoundRect(new SKRect(x, strip.Bottom - 15, x + 11, strip.Bottom - 5), 2, 2, hole);
            }
        }

        using var bitmap = SKBitmap.Decode(image.Path);
        if (bitmap is not null)
        {
            canvas.Save();
            canvas.ClipRect(rect);
            using var paint = new SKPaint { IsAntialias = true };
            DrawCover(canvas, bitmap, rect, paint);
            canvas.Restore();
        }

        if (style == MenuThumbStyle.Plain)
        {
            using var border = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = theme.Light ? new SKColor(255, 255, 255, 200) : new SKColor(255, 255, 255, 120), IsAntialias = true };
            canvas.DrawRect(rect, border);
        }
    }

    /// <summary>Width of a text as drawn (with tracking), for alignment and tests.</summary>
    public float Measure(MenuText text)
    {
        using var font = new SKFont(Face(text.Font, text.Bold), text.Size) { Subpixel = true };
        return MeasureWith(font, text.Text, text.Tracking);
    }

    private static float MeasureWith(SKFont font, string text, int tracking)
    {
        return tracking <= 0 ? font.MeasureText(text) : text.Sum(ch => font.MeasureText(ch.ToString()) + tracking) - tracking;
    }

    private void DrawText(SKCanvas canvas, MenuText text, MenuTheme theme)
    {
        using var font = new SKFont(Face(text.Font, text.Bold), text.Size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, theme.Light ? (byte)0 : (byte)150), IsAntialias = true };
        using var paint = new SKPaint { Color = Color(text.Color), IsAntialias = true };
        var width = MeasureWith(font, text.Text, text.Tracking);
        var left = text.Align switch
        {
            MenuTextAlign.Center => text.X - (width / 2),
            MenuTextAlign.Right => text.X - width,
            _ => text.X,
        };
        if (text.Tracking <= 0)
        {
            if (text.Shadow && !theme.Light)
            {
                canvas.DrawText(text.Text, left + 2, text.Y + 2, SKTextAlign.Left, font, shadow);
            }

            canvas.DrawText(text.Text, left, text.Y, SKTextAlign.Left, font, paint);
            return;
        }

        var x = left;
        foreach (var ch in text.Text)
        {
            var s = ch.ToString();
            if (text.Shadow && !theme.Light)
            {
                canvas.DrawText(s, x + 2, text.Y + 2, SKTextAlign.Left, font, shadow);
            }

            canvas.DrawText(s, x, text.Y, SKTextAlign.Left, font, paint);
            x += font.MeasureText(s) + text.Tracking;
        }
    }

    public void Dispose()
    {
        foreach (var face in _faces.Values.Distinct())
        {
            face.Dispose();
        }

        _faces.Clear();
    }
}
