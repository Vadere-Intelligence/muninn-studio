using Photostory.Analysis.Imaging;

namespace Photostory.Analysis.Quality;

public sealed record QualityMetrics(
    double Sharpness,
    double SharpnessRaw,
    double ExposureScore,
    double MeanLuma,
    double ClippedDark,
    double ClippedBright,
    double Noise,
    double NoiseSigma);

/// <summary>Classic image-quality measurements on a downscaled copy (normalised by resolution).</summary>
public static class QualityAnalyzer
{
    /// <summary>All measurements are taken at this long side so values are comparable across resolutions.</summary>
    public const int ReferenceLongSide = 768;

    public static QualityMetrics Analyze(RgbImage image)
    {
        var img = Normalise(image);
        var gray = img.ToGray();
        var sigma = NoiseSigma(gray, img.Width, img.Height);
        // White noise of std s adds ~20*s^2 to the Laplacian variance; remove it so noisy shots are not rated "sharp".
        var (sharpRaw, sharp) = Sharpness(gray, img.Width, img.Height, 20 * sigma * sigma);
        var exposure = Exposure(gray);
        // sigma around 1 is clean, 6+ is visibly noisy.
        var noise = Math.Clamp(sigma / 6.0, 0, 1);
        return new QualityMetrics(sharp, sharpRaw, exposure.score, exposure.mean, exposure.dark, exposure.bright, noise, sigma);
    }

    private static RgbImage Normalise(RgbImage image)
    {
        var longSide = Math.Max(image.Width, image.Height);
        if (longSide <= ReferenceLongSide)
        {
            return image;
        }

        var k = (double)ReferenceLongSide / longSide;
        return image.Resize(Math.Max(1, (int)(image.Width * k)), Math.Max(1, (int)(image.Height * k)));
    }

    /// <summary>
    /// Variance of the Laplacian per tile; the 75th percentile tile is used so a shallow depth of field
    /// (sharp subject, blurred background) is not punished. Mapped to 0..1 with a log curve.
    /// </summary>
    public static (double raw, double score) Sharpness(float[] gray, int w, int h, double noiseFloor = 0)
    {
        const int grid = 4;
        var variances = new List<double>();
        for (var ty = 0; ty < grid; ty++)
        {
            for (var tx = 0; tx < grid; tx++)
            {
                var x0 = Math.Max(1, tx * w / grid);
                var x1 = Math.Min(w - 1, (tx + 1) * w / grid);
                var y0 = Math.Max(1, ty * h / grid);
                var y1 = Math.Min(h - 1, (ty + 1) * h / grid);
                double sum = 0;
                double sum2 = 0;
                var n = 0;
                for (var y = y0; y < y1; y++)
                {
                    for (var x = x0; x < x1; x++)
                    {
                        var i = y * w + x;
                        var lap = gray[i - 1] + gray[i + 1] + gray[i - w] + gray[i + w] - 4 * gray[i];
                        sum += lap;
                        sum2 += lap * lap;
                        n++;
                    }
                }

                if (n > 0)
                {
                    var mean = sum / n;
                    variances.Add(sum2 / n - mean * mean);
                }
            }
        }

        if (variances.Count == 0)
        {
            return (0, 0);
        }

        variances.Sort();
        var raw = Math.Max(0, variances[(int)Math.Min(variances.Count - 1, variances.Count * 0.75)] - noiseFloor);
        // 3 -> ~0.15 (very blurry), 30 -> ~0.43, 150 -> 0.63, 1000 -> 0.86, 3000+ -> 1.
        var score = Math.Clamp(Math.Log10(1 + raw) / Math.Log10(1 + 3000), 0, 1);
        return (raw, score);
    }

    public static (double score, double mean, double dark, double bright) Exposure(float[] gray)
    {
        var hist = new int[256];
        double sum = 0;
        foreach (var g in gray)
        {
            var v = Math.Clamp((int)g, 0, 255);
            hist[v]++;
            sum += v;
        }

        var n = (double)gray.Length;
        var mean = sum / n;
        double dark = 0;
        double bright = 0;
        for (var i = 0; i <= 8; i++)
        {
            dark += hist[i];
        }

        for (var i = 247; i < 256; i++)
        {
            bright += hist[i];
        }

        dark /= n;
        bright /= n;
        // Penalise large clipped areas and means far from mid-grey. Dark scenes (night) are tolerated more than blown highlights.
        var clipPenalty = Math.Clamp(dark * 0.8 + bright * 2.0, 0, 1);
        var meanPenalty = Math.Clamp(Math.Abs(mean - 118) / 118.0, 0, 1) * 0.6;
        // Low dynamic range (flat histogram around one value) is also bad.
        double var = 0;
        foreach (var g in gray)
        {
            var d = g - mean;
            var += d * d;
        }

        var std = Math.Sqrt(var / n);
        var contrastPenalty = Math.Clamp((35 - std) / 35.0, 0, 1) * 0.5;
        var score = Math.Clamp(1 - clipPenalty - meanPenalty * 0.7 - contrastPenalty, 0, 1);
        return (score, mean, dark, bright);
    }

    /// <summary>
    /// Immerkaer's fast noise estimator (sigma in grey levels) evaluated per 16x16 block; the 10th percentile block is used
    /// so textured areas (which the filter mistakes for noise) do not dominate.
    /// </summary>
    public static double NoiseSigma(float[] gray, int w, int h)
    {
        const int block = 16;
        var sigmas = new List<double>();
        for (var by = 1; by + block < h - 1; by += block)
        {
            for (var bx = 1; bx + block < w - 1; bx += block)
            {
                double sum = 0;
                for (var y = by; y < by + block; y++)
                {
                    for (var x = bx; x < bx + block; x++)
                    {
                        var i = y * w + x;
                        var v = gray[i - w - 1] - 2 * gray[i - w] + gray[i - w + 1]
                                - 2 * gray[i - 1] + 4 * gray[i] - 2 * gray[i + 1]
                                + gray[i + w - 1] - 2 * gray[i + w] + gray[i + w + 1];
                        sum += Math.Abs(v);
                    }
                }

                sigmas.Add(sum * Math.Sqrt(0.5 * Math.PI) / (6.0 * block * block));
            }
        }

        if (sigmas.Count == 0)
        {
            return 0;
        }

        sigmas.Sort();
        return sigmas[(int)(sigmas.Count * 0.10)];
    }
}
