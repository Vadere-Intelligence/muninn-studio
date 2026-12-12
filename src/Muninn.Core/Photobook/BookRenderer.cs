using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>Draws the pages of a <see cref="BookLayout"/> on a Skia canvas, in millimetres. The same code makes the PDF and the preview pictures.</summary>
public sealed class BookRenderer
{
    private readonly BookLayout _layout;
    private readonly IBookImages _images;
    private readonly BookFormat _format;
    private readonly double _ts;

    public BookRenderer(BookLayout layout, IBookImages images)
    {
        _layout = layout;
        _images = images;
        _format = BookFormats.Find(layout.Format);
        _ts = BookFormats.TypeScale(_format);
    }

    /// <summary>
    /// Draws one page with its top-left trim corner at the canvas origin (millimetres). Everything is cut to <paramref name="clip"/>: the trim plus the bleed in
    /// a PDF, the trim alone in a preview. <paramref name="dpi"/> is the density of the pictures put in the file (a PDF) or the preview.
    /// </summary>
    public void DrawPage(SKCanvas canvas, BookPage page, SKRect clip, double dpi, bool pdf)
    {
        canvas.Save();
        canvas.ClipRect(clip);
        using (var paper = new SKPaint { Color = page.Background == "ink" ? SKColor.Parse(InkBackground()) : SKColors.White })
        {
            canvas.DrawRect(clip, paper);
        }

        foreach (var slot in page.Slots)
        {
            DrawSlot(canvas, slot, dpi, pdf);
        }

        if (page.Scrim > 0)
        {
            var top = (float)(_layout.HeightMm * 0.42);
            var bottom = (float)(_layout.HeightMm + _layout.BleedMm);
            // eased: the darkness builds up slowly, so the picture does not show a band
            var strong = (byte)(255 * Math.Clamp(page.Scrim, 0, 1));
            var colors = new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha((byte)(strong * 0.35)), SKColors.Black.WithAlpha((byte)(strong * 0.8)), SKColors.Black.WithAlpha(strong) };
            using var shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom), colors, new[] { 0f, 0.4f, 0.75f, 1f }, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(new SKRect(clip.Left, top, clip.Right, bottom), paint);
        }

        if (page.Ruled)
        {
            var g = PageGeo.For(_format, page.Index);
            using var rule = new SKPaint { Color = SKColor.Parse("#ddd8cd"), StrokeWidth = 0.15f, IsAntialias = true, Style = SKPaintStyle.Stroke };
            for (var y = g.T + (22 * _ts); y <= g.B - (2 * _ts); y += 7.5 * _ts)
            {
                canvas.DrawLine((float)g.L, (float)y, (float)g.R, (float)y, rule);
            }
        }

        if (page.Map is { } map)
        {
            BookMap.Draw(canvas, map, _ts, BookFonts.Get("Sans-Regular"));
        }

        foreach (var text in page.Texts)
        {
            DrawText(canvas, text);
        }

        canvas.Restore();
    }

    private string InkBackground()
    {
        return BookColors.TryParse(_layout.Theme?.Bg, out _) ? _layout.Theme!.Bg : "#1d1b18";
    }

    // ---------- pictures ----------

    private void DrawSlot(SKCanvas canvas, BookSlot slot, double dpi, bool pdf)
    {
        if (!_layout.Photos.TryGetValue(slot.PhotoId, out var photo))
        {
            return;
        }

        var dest = new SKRect((float)slot.X, (float)slot.Y, (float)(slot.X + slot.W), (float)(slot.Y + slot.H));
        using var image = PrepareImage(photo, slot, dpi, pdf);
        if (image is null)
        {
            using var missing = new SKPaint { Color = SKColor.Parse("#d9d5cc") };
            canvas.DrawRect(dest, missing);
            return;
        }

        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    /// <summary>The cropped picture at the density asked (never enlarged), with the colour adjustments of its look. For a PDF it is a JPEG, which Skia puts in the file as it is.</summary>
    internal SKImage? PrepareImage(BookPhoto photo, BookSlot slot, double dpi, bool pdf)
    {
        var look = photo.Look;
        var lookCrop = look?.Crop;
        var wantedW = slot.W / 25.4 * dpi;
        var wantedH = slot.H / 25.4 * dpi;
        // how many pixels of the whole picture the slot asks for
        var fullW = wantedW / Math.Max(0.01, slot.Crop.W * (lookCrop?.W ?? 1));
        var fullH = wantedH / Math.Max(0.01, slot.Crop.H * (lookCrop?.H ?? 1));
        var turns = look is { Rotate: 90 or 270 };
        var longSide = (int)Math.Ceiling(Math.Max(fullW, fullH)) + 2;
        using var loaded = _images.Load(photo, longSide);
        if (loaded is null)
        {
            return null;
        }

        // the faces the film hides are hidden in print too, on the picture as decoded (where their positions are), before the look turns it
        BookFaceHider.Apply(loaded, photo.Hide);
        var source = loaded;
        SKBitmap? turned = null;
        if (look is { Rotate: 90 or 180 or 270 })
        {
            turned = Turn(loaded, look.Rotate);
            source = turned;
        }

        try
        {
            _ = turns;
            var frame = lookCrop is null ? new SKRect(0, 0, source.Width, source.Height) : new SKRect((float)(lookCrop.X * source.Width), (float)(lookCrop.Y * source.Height), (float)(lookCrop.Right * source.Width), (float)(lookCrop.Bottom * source.Height));
            var src = new SKRect(
                (float)(frame.Left + (slot.Crop.X * frame.Width)),
                (float)(frame.Top + (slot.Crop.Y * frame.Height)),
                (float)(frame.Left + (slot.Crop.Right * frame.Width)),
                (float)(frame.Top + (slot.Crop.Bottom * frame.Height)));
            var outW = (int)Math.Max(8, Math.Min(Math.Round(wantedW), Math.Floor(src.Width)));
            var outH = (int)Math.Max(8, Math.Min(Math.Round(wantedH), Math.Floor(src.Height)));
            // keep the shape of the slot when one side is limited by the source
            var ratio = slot.W / slot.H;
            if (outW / (double)outH > ratio)
            {
                outW = Math.Max(8, (int)Math.Round(outH * ratio));
            }
            else
            {
                outH = Math.Max(8, (int)Math.Round(outW / ratio));
            }

            using var surface = SKSurface.Create(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
            var canvas = surface.Canvas;
            using var filter = BookLookFilter.Create(look);
            using var paint = new SKPaint { IsAntialias = true, ColorFilter = filter };
            using var sourceImage = SKImage.FromBitmap(source);
            canvas.DrawImage(sourceImage, src, new SKRect(0, 0, outW, outH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            if (!pdf)
            {
                return surface.Snapshot();
            }

            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 92);
            return SKImage.FromEncodedData(encoded);
        }
        finally
        {
            turned?.Dispose();
        }
    }

    private static SKBitmap Turn(SKBitmap source, int degrees)
    {
        var swap = degrees is 90 or 270;
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        using var canvas = new SKCanvas(result);
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    // ---------- text ----------

    private static float MmOf(double pt)
    {
        return (float)(pt * 25.4 / 72);
    }

    private void DrawText(SKCanvas canvas, BookText t)
    {
        var text = t.Uppercase ? t.Text.ToUpperInvariant() : t.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var typeface = BookFonts.Get(t.Font);
        var size = MmOf(t.SizePt);
        List<string> lines;
        using var font = new SKFont(typeface, size) { Edging = SKFontEdging.SubpixelAntialias, Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        lines = Wrap(text, font, t.Tracking, (float)t.W);
        // shrink to fit the box, to 70 % at most; then cut with an ellipsis
        var step = size * (float)t.LineHeight;
        var shrink = 1f;
        while (t.H > 0 && (lines.Count * step) > t.H + (size * 0.4f) && shrink > 0.7f)
        {
            shrink -= 0.04f;
            font.Size = size * shrink;
            lines = Wrap(text, font, t.Tracking, (float)t.W);
            step = size * shrink * (float)t.LineHeight;
        }

        if (t.H > 0)
        {
            var fit = Math.Max(1, (int)Math.Floor((t.H + (font.Size * 0.4f)) / step));
            if (lines.Count > fit)
            {
                lines = lines.Take(fit).ToList();
                lines[^1] = lines[^1].TrimEnd(' ', ',', '.', ';', ':') + "…";
            }
        }

        var color = SKColor.Parse(t.Color).WithAlpha((byte)(255 * Math.Clamp(t.Opacity, 0, 1)));
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var first = t.BottomAnchor
            ? (float)(t.Y + t.H) - font.Size * 0.22f - ((lines.Count - 1) * step)
            : (float)t.Y + (font.Size * 0.86f);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var width = Measure(line, font, t.Tracking);
            var x = t.Align switch
            {
                "right" => (float)(t.X + t.W) - width,
                "center" => (float)t.X + (((float)t.W - width) / 2),
                _ => (float)t.X,
            };
            if (t.Shadow)
            {
                // a soft dark halo and a faint drop: the light letters stay readable over a busy picture
                using var halo = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(150 * Math.Clamp(t.Opacity, 0, 1))), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, font.Size * 0.12f) };
                DrawLine(canvas, line, x, first + (i * step) + (font.Size * 0.04f), font, t.Tracking, halo);
            }

            DrawLine(canvas, line, x, first + (i * step), font, t.Tracking, paint);
        }
    }

    /// <summary>Height a text takes at its size when wrapped in its width (lines × line height, in millimetres), before any shrinking to fit its box.</summary>
    internal static double TextHeightMm(string text, string fontName, double sizePt, double widthMm, double lineHeight, double tracking = 0)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var size = MmOf(sizePt);
        using var font = new SKFont(BookFonts.Get(fontName), size) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        return Wrap(text, font, tracking, (float)widthMm).Count * size * lineHeight;
    }

    /// <summary>
    /// Width of a line at the size of the font, with the tracking between letters and a little more after each space when the line is tracked. The characters the
    /// embedded face lacks are measured (and drawn) in a face that has them (<see cref="Muninn.Core.Text.FallbackText"/>).
    /// </summary>
    private static float Measure(string line, SKFont font, double tracking)
    {
        return Muninn.Core.Text.FallbackText.Measure(line, font, (float)(tracking * font.Size), tracking > 0 ? (float)(0.14 * font.Size) : 0);
    }

    private static void DrawLine(SKCanvas canvas, string line, float x, float y, SKFont font, double tracking, SKPaint paint)
    {
        Muninn.Core.Text.FallbackText.Draw(canvas, line, x, y, font, paint, (float)(tracking * font.Size), tracking > 0 ? (float)(0.14 * font.Size) : 0);
    }

    /// <summary>A word wider than the box on its own (a long name, a web address) in pieces that fit, so it never runs past the margin into the bleed.</summary>
    private static IEnumerable<string> Split(string word, SKFont font, double tracking, float width)
    {
        if (width <= 0 || Measure(word, font, tracking) <= width)
        {
            yield return word;
            yield break;
        }

        var piece = new System.Text.StringBuilder();
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(word);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (piece.Length > 0 && Measure(piece + element, font, tracking) > width)
            {
                yield return piece.ToString();
                piece.Clear();
            }

            piece.Append(element);
        }

        if (piece.Length > 0)
        {
            yield return piece.ToString();
        }
    }

    private static List<string> Wrap(string text, SKFont font, double tracking, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", string.Empty).Split('\n'))
        {
            if (paragraph.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var current = string.Empty;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(w => Split(w, font, tracking, width)))
            {
                var trial = current.Length == 0 ? word : current + " " + word;
                if (Measure(trial, font, tracking) <= width || current.Length == 0)
                {
                    current = trial;
                }
                else
                {
                    lines.Add(current);
                    current = word;
                }
            }

            lines.Add(current);
        }

        return lines;
    }
}
