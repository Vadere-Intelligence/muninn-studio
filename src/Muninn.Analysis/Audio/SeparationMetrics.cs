namespace Muninn.Analysis.Audio;

/// <summary>Quality numbers of a separation against a known clean signal.</summary>
public static class SeparationMetrics
{
    /// <summary>Scale-invariant signal-to-distortion ratio in dB of <paramref name="estimate"/> against <paramref name="reference"/> (channels averaged, same length).</summary>
    public static double SiSdr(float[][] estimate, float[][] reference)
    {
        double signal = 0;
        double noise = 0;
        for (var c = 0; c < reference.Length; c++)
        {
            var n = Math.Min(estimate[c].Length, reference[c].Length);
            double dot = 0;
            double energy = 1e-12;
            for (var i = 0; i < n; i++)
            {
                dot += (double)estimate[c][i] * reference[c][i];
                energy += (double)reference[c][i] * reference[c][i];
            }

            var scale = dot / energy;
            for (var i = 0; i < n; i++)
            {
                var target = scale * reference[c][i];
                var error = estimate[c][i] - target;
                signal += target * target;
                noise += error * error;
            }
        }

        return 10 * Math.Log10((signal + 1e-12) / (noise + 1e-12));
    }

    /// <summary>Signal-to-distortion ratio in dB (not scale invariant: a wrong level counts as distortion).</summary>
    public static double Sdr(float[][] estimate, float[][] reference)
    {
        double signal = 0;
        double noise = 0;
        for (var c = 0; c < reference.Length; c++)
        {
            var n = Math.Min(estimate[c].Length, reference[c].Length);
            for (var i = 0; i < n; i++)
            {
                signal += (double)reference[c][i] * reference[c][i];
                var error = estimate[c][i] - reference[c][i];
                noise += error * error;
            }
        }

        return 10 * Math.Log10((signal + 1e-12) / (noise + 1e-12));
    }
}
