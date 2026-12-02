using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Colorize;

/// <summary>What kind of colour a photo has.</summary>
public enum ColorKind
{
    /// <summary>A normal colour photo.</summary>
    Color,

    /// <summary>Black and white (or so close to it that it makes no difference).</summary>
    Gray,

    /// <summary>One tint over the whole picture (sepia, cyanotype, a toned print): colour only along one hue.</summary>
    Tinted,
}

/// <summary>The result of <see cref="ColorDetector.Analyze"/>: the verdict and the numbers behind it (useful in tests and logs).</summary>
public sealed record ColorAnalysis(ColorKind Kind, double MeanChroma, double ColorfulShare, double HueConcentration, double LightnessFit = 0)
{
    /// <summary>True when colourising makes sense (black and white or toned).</summary>
    public bool Suggest => Kind != ColorKind.Color;
}

/// <summary>
/// Finds black and white and sepia photos by their chroma in Lab: a grey photo has almost none, a toned one has some but all of it along a single hue
/// (the chroma vectors of the pixels point the same way), a colour photo spreads over many hues or is far more colourful.
/// </summary>
public static class ColorDetector
{
    /// <summary>Mean chroma (Lab) below which a photo is black and white.</summary>
    public const double GrayMeanChroma = 3.0;

    /// <summary>Share of pixels with a visible chroma (above <see cref="VisibleChroma"/>) that a black and white photo may have (film grain, colour casts in the darks).</summary>
    public const double GrayColorfulShare = 0.04;

    public const double VisibleChroma = 9.0;

    /// <summary>Most chroma a toned photo may have on average (a strong sepia reaches about 30).</summary>
    public const double TintedMeanChroma = 36.0;

    /// <summary>Resultant length of the chroma directions (1 = all the same hue) from which a photo counts as toned.</summary>
    public const double TintedHueConcentration = 0.95;

    /// <summary>
    /// Share of the variance of the colour (a, b) that the lightness alone explains (20 lightness bands) from which a photo counts as toned: in a toned print the
    /// colour is a function of the tone (about 0.9 or more), in a colour photo that happens to have one dominant hue (a forest, a sunset) objects add their own (0.7 at most in the test set).
    /// </summary>
    public const double TintedLightnessFit = 0.8;

    private const int Bands = 20;

    /// <summary>Pixels with less chroma than this carry no hue worth counting.</summary>
    private const double HueFloor = 2.0;

    public static ColorAnalysis Analyze(RgbImage image)
    {
        var count = image.Width * image.Height;
        if (count == 0)
        {
            return new ColorAnalysis(ColorKind.Gray, 0, 0, 1);
        }

        double chromaSum = 0;
        long visible = 0;
        double vx = 0, vy = 0, weight = 0;
        var n = new double[Bands];
        var sa = new double[Bands];
        var sb = new double[Bands];
        var saa = new double[Bands];
        var sbb = new double[Bands];
        for (int i = 0, p = 0; i < count; i++, p += 3)
        {
            var (l, a, b) = ColorSpace.ToLab(image.Data[p], image.Data[p + 1], image.Data[p + 2]);
            var band = Math.Clamp((int)(l / 100 * Bands), 0, Bands - 1);
            n[band]++;
            sa[band] += a;
            sb[band] += b;
            saa[band] += a * a;
            sbb[band] += b * b;
            var chroma = Math.Sqrt((a * a) + (b * b));
            chromaSum += chroma;
            if (chroma > VisibleChroma)
            {
                visible++;
            }

            if (chroma >= HueFloor)
            {
                // Weighted by chroma: the vivid pixels decide, noise in the darks does not.
                vx += a;
                vy += b;
                weight += chroma;
            }
        }

        var mean = chromaSum / count;
        var share = (double)visible / count;
        var concentration = weight > 0 ? Math.Sqrt((vx * vx) + (vy * vy)) / weight : 1;
        var fit = LightnessFit(n, sa, sb, saa, sbb, count);
        var kind = ColorKind.Color;
        if (mean <= GrayMeanChroma && share <= GrayColorfulShare)
        {
            kind = ColorKind.Gray;
        }
        else if (mean <= TintedMeanChroma && concentration >= TintedHueConcentration && fit >= TintedLightnessFit)
        {
            kind = ColorKind.Tinted;
        }

        return new ColorAnalysis(kind, mean, share, concentration, fit);
    }

    /// <summary>1 minus (variance of (a, b) inside the lightness bands) / (total variance): how much of the colour the tone explains.</summary>
    private static double LightnessFit(double[] n, double[] sa, double[] sb, double[] saa, double[] sbb, int count)
    {
        double totalA = 0, totalB = 0, totalAA = 0, totalBB = 0, inside = 0;
        for (var k = 0; k < Bands; k++)
        {
            totalA += sa[k];
            totalB += sb[k];
            totalAA += saa[k];
            totalBB += sbb[k];
            if (n[k] > 0)
            {
                inside += (saa[k] - (sa[k] * sa[k] / n[k])) + (sbb[k] - (sb[k] * sb[k] / n[k]));
            }
        }

        var total = (totalAA - (totalA * totalA / count)) + (totalBB - (totalB * totalB / count));
        return total <= 1e-9 ? 1 : 1 - (inside / total);
    }
}
