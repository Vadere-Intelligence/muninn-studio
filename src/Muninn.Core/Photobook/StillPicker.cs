using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>Chooses the picture that stands for a video in print: among a few frames, the sharpest one (the variance of the Laplacian of a small grey copy), slightly preferring the middle of the scene.</summary>
public static class StillPicker
{
    /// <summary>Index of the best candidate file, or -1 when none can be read.</summary>
    public static int Pick(IReadOnlyList<string> files)
    {
        var best = -1;
        var bestScore = double.MinValue;
        for (var i = 0; i < files.Count; i++)
        {
            var sharpness = Sharpness(files[i]);
            if (sharpness < 0)
            {
                continue;
            }

            // a black or burnt-out frame (a fade, a title card) is never the picture of the scene while another one exists
            if (Brightness(files[i]) is < 0.06 or > 0.96)
            {
                sharpness *= 0.05;
            }

            // a frame from the middle of the stretch is more likely to show what the scene is about than the first or last one
            var position = files.Count <= 1 ? 0.5 : (double)i / (files.Count - 1);
            var score = Math.Log(1 + sharpness) * (1 - (0.12 * Math.Abs(position - 0.5)));
            if (score > bestScore + 1e-9)
            {
                bestScore = score;
                best = i;
            }
        }

        return best;
    }

    /// <summary>Mean brightness 0..1 of a small copy of the file; 0.5 when it cannot be read.</summary>
    public static double Brightness(string file)
    {
        try
        {
            using var bitmap = FileBookImages.Decode(file, 64);
            if (bitmap is null)
            {
                return 0.5;
            }

            double sum = 0;
            var n = 0;
            for (var y = 0; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 24))
            {
                for (var x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 24))
                {
                    var c = bitmap.GetPixel(x, y);
                    sum += ((0.2126 * c.Red) + (0.7152 * c.Green) + (0.0722 * c.Blue)) / 255.0;
                    n++;
                }
            }

            return n == 0 ? 0.5 : sum / n;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0.5;
        }
    }

    /// <summary>Variance of the Laplacian on a grey copy at most 320 pixels wide; -1 when the file cannot be read.</summary>
    public static double Sharpness(string file)
    {
        try
        {
            using var bitmap = FileBookImages.Decode(file, 320);
            return bitmap is null ? -1 : Sharpness(bitmap);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    public static double Sharpness(SKBitmap source)
    {
        var scale = Math.Min(1.0, 320.0 / Math.Max(source.Width, source.Height));
        var w = Math.Max(8, (int)(source.Width * scale));
        var h = Math.Max(8, (int)(source.Height * scale));
        using var small = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul)))
        {
            using var image = SKImage.FromBitmap(source);
            surface.Canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            using var snapshot = surface.Snapshot();
            using var pixmap = small.PeekPixels();
            snapshot.ReadPixels(pixmap.Info, pixmap.GetPixels(), pixmap.RowBytes, 0, 0);
        }

        var pixels = small.GetPixelSpan();
        double sum = 0;
        double sumSquares = 0;
        long n = 0;
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var c = pixels[(y * w) + x];
                var l = pixels[(y * w) + x - 1] + pixels[(y * w) + x + 1] + pixels[((y - 1) * w) + x] + pixels[((y + 1) * w) + x] - (4 * c);
                sum += l;
                sumSquares += (double)l * l;
                n++;
            }
        }

        var mean = sum / Math.Max(1, n);
        return (sumSquares / Math.Max(1, n)) - (mean * mean);
    }
}
