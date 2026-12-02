using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>Brightness, contrast and colour of one picture in CIE Lab (D65): means and spread, enough to say how far two shots are apart.</summary>
public sealed record ToneStats(double MeanL, double StdL, double MeanA, double MeanB, double MeanChroma);

/// <summary>
/// "Igualar tonos" (Shot Match): a mean / spread transfer in Lab between neighbouring photos, written as ordinary look adjustments
/// (exposure, contrast, warmth, tint, saturation) so the preview and the export show exactly the same and the user can still tweak them.
/// The target of a photo is the average of its group (a selection) or of its neighbours (a whole film), so a lone dark shot is pulled towards the
/// rest without flattening the film. Deliberately damped and clamped: it evens out jumps, it does not repaint.
/// </summary>
public static class ShotMatch
{
    public const string Group = "group";
    public const string Neighbours = "neighbours";

    /// <summary>How many photos on each side count as neighbours.</summary>
    public const int NeighbourRadius = 2;

    private static readonly double[] LinearLut = Enumerable.Range(0, 256).Select(v =>
    {
        var c = v / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }).ToArray();

    public static ToneStats Measure(byte[] rgb, int width, int height)
    {
        if (rgb.Length != width * height * 3 || width * height == 0)
        {
            throw new ArgumentException("Pixel buffer length does not match dimensions.");
        }

        var count = width * height;
        double sumL = 0;
        double sumL2 = 0;
        double sumA = 0;
        double sumB = 0;
        double sumC = 0;
        for (var i = 0; i < count; i++)
        {
            var (l, a, b) = ToLab(LinearLut[rgb[i * 3]], LinearLut[rgb[(i * 3) + 1]], LinearLut[rgb[(i * 3) + 2]]);
            sumL += l;
            sumL2 += l * l;
            sumA += a;
            sumB += b;
            sumC += Math.Sqrt((a * a) + (b * b));
        }

        var meanL = sumL / count;
        return new ToneStats(meanL, Math.Sqrt(Math.Max(0, (sumL2 / count) - (meanL * meanL))), sumA / count, sumB / count, sumC / count);
    }

    /// <summary>The look adjustments that bring <paramref name="stats"/> towards <paramref name="target"/>.</summary>
    public static Look Adjustment(ToneStats stats, ToneStats target, double strength = 1)
    {
        // exposure: lightness difference expressed as stops of luminance, damped
        var ev = Math.Log2(Luminance(target.MeanL) / Math.Max(1e-4, Luminance(stats.MeanL))) * 0.8 * strength;
        var exposure = Math.Clamp(ev, -1.2, 1.2);
        var contrast = Math.Clamp(((target.StdL / Math.Max(2, stats.StdL)) - 1) * 0.6 * strength, -0.35, 0.35);
        // warmth + is yellower (b*), tint + is more magenta (a*), as the shader reads them
        var warmth = Math.Clamp((target.MeanB - stats.MeanB) / 45 * strength, -0.35, 0.35);
        var tint = Math.Clamp((target.MeanA - stats.MeanA) / 50 * strength, -0.25, 0.25);
        var saturation = Math.Clamp(((target.MeanChroma / Math.Max(4, stats.MeanChroma)) - 1) * 0.5 * strength, -0.3, 0.3);
        return new Look
        {
            Exposure = Quiet(exposure, 0.06),
            Contrast = Quiet(contrast, 0.03),
            Warmth = Quiet(warmth, 0.03),
            Tint = Quiet(tint, 0.03),
            Saturation = Quiet(saturation, 0.03),
        };
    }

    /// <summary>The target of every photo: the mean of the group, or of the photo and its neighbours.</summary>
    public static IReadOnlyList<ToneStats> Targets(IReadOnlyList<ToneStats> stats, string mode)
    {
        if (stats.Count == 0)
        {
            return stats;
        }

        if (mode == Neighbours)
        {
            var result = new List<ToneStats>(stats.Count);
            for (var i = 0; i < stats.Count; i++)
            {
                var from = Math.Max(0, i - NeighbourRadius);
                var to = Math.Min(stats.Count - 1, i + NeighbourRadius);
                result.Add(Mean(stats.Skip(from).Take(to - from + 1)));
            }

            return result;
        }

        var all = Mean(stats);
        return stats.Select(_ => all).ToList();
    }

    /// <summary>Writes an adjustment into a look, replacing only the five fields Shot Match owns (filter, frame, crop... stay).</summary>
    public static Look Apply(Look? existing, Look adjustment)
    {
        return (existing ?? new Look()) with
        {
            Exposure = adjustment.Exposure,
            Contrast = adjustment.Contrast,
            Warmth = adjustment.Warmth,
            Tint = adjustment.Tint,
            Saturation = adjustment.Saturation,
        };
    }

    private static double? Quiet(double value, double deadband)
    {
        return Math.Abs(value) < deadband ? null : Math.Round(value, 2);
    }

    private static ToneStats Mean(IEnumerable<ToneStats> items)
    {
        var list = items.ToList();
        return new ToneStats(list.Average(s => s.MeanL), list.Average(s => s.StdL), list.Average(s => s.MeanA), list.Average(s => s.MeanB), list.Average(s => s.MeanChroma));
    }

    private static double Luminance(double l)
    {
        var f = (l + 16) / 116;
        return f * f * f;
    }

    private static (double L, double A, double B) ToLab(double r, double g, double b)
    {
        var x = ((0.4124564 * r) + (0.3575761 * g) + (0.1804375 * b)) / 0.95047;
        var y = (0.2126729 * r) + (0.7151522 * g) + (0.0721750 * b);
        var z = ((0.0193339 * r) + (0.1191920 * g) + (0.9503041 * b)) / 1.08883;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);
        return ((116 * fy) - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static double F(double t)
    {
        return t > 0.008856 ? Math.Cbrt(t) : (7.787 * t) + (16.0 / 116);
    }
}
