using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>
/// One-click "Auto": reads the histogram of a small RGB copy of the photo and suggests exposure, contrast, shadows / highlights, white balance
/// and a touch of vibrance and sharpness. Deterministic and conservative: a photo that is already fine comes back almost untouched.
/// </summary>
public static class AutoEnhance
{
    public static Look Suggest(byte[] rgb, int width, int height)
    {
        if (rgb.Length != width * height * 3 || width * height == 0)
        {
            throw new ArgumentException("Pixel buffer length does not match dimensions.");
        }

        var count = width * height;
        var hist = new int[256];
        double sumR = 0;
        double sumG = 0;
        double sumB = 0;
        double sumLinear = 0;
        for (var i = 0; i < count; i++)
        {
            double r = rgb[i * 3];
            double g = rgb[(i * 3) + 1];
            double b = rgb[(i * 3) + 2];
            sumR += r;
            sumG += g;
            sumB += b;
            var l = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
            hist[(int)Math.Clamp(Math.Round(l), 0, 255)]++;
            sumLinear += l / 255.0;
        }

        double Percentile(double p)
        {
            var target = p * count;
            var acc = 0;
            for (var v = 0; v < 256; v++)
            {
                acc += hist[v];
                if (acc >= target)
                {
                    return v / 255.0;
                }
            }

            return 1;
        }

        var p01 = Percentile(0.01);
        var p05 = Percentile(0.05);
        var p95 = Percentile(0.95);
        var p99 = Percentile(0.99);
        var meanGamma = Math.Max(0.01, sumLinear / count);

        // Exposure: bring the average towards a pleasant middle, damped, and never blow the highlights.
        var exposure = Math.Log2(Math.Pow(0.48 / meanGamma, 2.2)) * 0.6;
        var headroom = p99 > 0.001 ? Math.Log2(0.985 / p99) : 1;
        exposure = Math.Clamp(Math.Min(exposure, Math.Max(headroom, 0.0) + 0.15), -1, 1);
        if (Math.Abs(exposure) < 0.12)
        {
            exposure = 0;
        }

        // Contrast: stretch a flat histogram, leave a punchy one alone.
        var spread = p99 - p01;
        var contrast = spread < 0.82 ? Math.Min(0.3, (0.82 - spread) * 0.7) : 0;

        // Open up dark shadows and calm bright highlights.
        var shadows = p05 < 0.08 ? Math.Min(0.5, (0.08 - p05) * 5) : 0;
        var highlights = p95 > 0.95 ? -Math.Min(0.4, (p95 - 0.95) * 8) : 0;

        // Grey-world white balance, damped and limited so sunsets and tungsten light keep their mood.
        var mean = Math.Max(1e-3, (sumR + sumG + sumB) / (3.0 * count));
        var warmth = Math.Clamp(((sumB - sumR) / count) / mean * 0.9, -0.35, 0.35);
        var tint = Math.Clamp((((sumR + sumB) / 2.0) - sumG) / count / mean * 0.9, -0.2, 0.2);
        if (Math.Abs(warmth) < 0.04)
        {
            warmth = 0;
        }

        if (Math.Abs(tint) < 0.04)
        {
            tint = 0;
        }

        static double R(double v) => Math.Round(v, 2);
        return new Look
        {
            Exposure = R(exposure),
            Contrast = R(contrast),
            Shadows = R(shadows),
            Highlights = R(highlights),
            Warmth = R(warmth),
            Tint = R(tint),
            Vibrance = 0.2,
            Sharpen = 0.25,
        };
    }

    /// <summary>
    /// Writes the suggestion into a look, replacing only the fields Auto owns (the user's filter, frame, crop... stay).
    /// </summary>
    public static Look Apply(Look? existing, Look suggestion)
    {
        var look = existing ?? new Look();
        return look with
        {
            Exposure = suggestion.Exposure,
            Contrast = suggestion.Contrast,
            Shadows = suggestion.Shadows,
            Highlights = suggestion.Highlights,
            Warmth = suggestion.Warmth,
            Tint = suggestion.Tint,
            Vibrance = suggestion.Vibrance,
            Sharpen = suggestion.Sharpen,
        };
    }
}
