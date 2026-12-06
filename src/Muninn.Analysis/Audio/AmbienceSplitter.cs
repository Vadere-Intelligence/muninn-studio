namespace Muninn.Analysis.Audio;

/// <summary>
/// Splits what is left of a recording once the voices are taken out into «music» and «noise and ambience»: wind, traffic, crowd hum and room noise
/// are steady, music moves. For every frequency the steady level is estimated as a low percentile of the magnitude over a few seconds, and the part of each
/// bin that sits at that level goes to the noise (a soft mask, so a bin is shared between the two). The two parts always add up to the input.
/// </summary>
public static class AmbienceSplitter
{
    public const int FftSize = 2048;
    public const int Hop = 512;

    /// <summary>Length of the stretch the steady level is read from, in seconds.</summary>
    public const double WindowSeconds = 4;

    /// <summary>Percentile of the magnitudes that counts as the steady level.</summary>
    public const double Percentile = 0.2;

    /// <summary>How far above the percentile the noise is still taken as noise (the percentile of a noisy bin sits under its mean).</summary>
    public const double Headroom = 1.8;

    /// <summary>Half width in bins of the neighbourhood a bin is compared with to tell a tonal peak (a note) from a noise-like bin.</summary>
    public const int TonalHalfWidth = 8;

    /// <summary>Splits stereo (or mono) samples. Returns the music and the noise, same shape as the input.</summary>
    public static (float[][] Music, float[][] Noise) Split(float[][] input, int sampleRate, double? headroom = null, CancellationToken ct = default)
    {
        var channels = input.Length;
        var length = input[0].Length;
        var music = new float[channels][];
        var noise = new float[channels][];
        if (length < FftSize * 2)
        {
            // too short to know what is steady: it is all music
            for (var c = 0; c < channels; c++)
            {
                music[c] = (float[])input[c].Clone();
                noise[c] = new float[length];
            }

            return (music, noise);
        }

        var frames = ((length + FftSize) / Hop) + 1;
        const int bins = (FftSize / 2) + 1;
        var window = new float[FftSize];
        for (var i = 0; i < FftSize; i++)
        {
            window[i] = (float)(0.5 - (0.5 * Math.Cos(2 * Math.PI * i / FftSize)));
        }

        // overlap-add gain of the squared window at this hop
        var norm = 0.0;
        for (var i = 0; i < FftSize; i += Hop)
        {
            norm += window[i] * window[i];
        }

        var spectra = new float[channels][][];
        var mag = new float[frames][];
        for (var t = 0; t < frames; t++)
        {
            mag[t] = new float[bins];
        }

        var fft = new Fft(FftSize);
        var re = new float[FftSize];
        var im = new float[FftSize];
        for (var c = 0; c < channels; c++)
        {
            spectra[c] = new float[frames][];
            for (var t = 0; t < frames; t++)
            {
                ct.ThrowIfCancellationRequested();
                var start = (t * Hop) - FftSize;
                for (var i = 0; i < FftSize; i++)
                {
                    var p = start + i;
                    re[i] = p >= 0 && p < length ? input[c][p] * window[i] : 0;
                    im[i] = 0;
                }

                fft.Transform(re, im, false);
                var spectrum = new float[bins * 2];
                for (var k = 0; k < bins; k++)
                {
                    spectrum[2 * k] = re[k];
                    spectrum[(2 * k) + 1] = im[k];
                    mag[t][k] += ((re[k] * re[k]) + (im[k] * im[k])) / channels;
                }

                spectra[c][t] = spectrum;
            }
        }

        for (var t = 0; t < frames; t++)
        {
            for (var k = 0; k < bins; k++)
            {
                mag[t][k] = MathF.Sqrt(mag[t][k]);
            }
        }

        ct.ThrowIfCancellationRequested();
        var floor = SteadyLevel(mag, bins, sampleRate, ct);
        var mask = new float[frames][];
        var around = new float[(2 * TonalHalfWidth) + 1];
        var level = (float)(headroom ?? Headroom);
        for (var t = 0; t < frames; t++)
        {
            ct.ThrowIfCancellationRequested();
            mask[t] = new float[bins];
            for (var k = 0; k < bins; k++)
            {
                var ratio = floor[t][k] * level / (mag[t][k] + 1e-9f);
                var g = Math.Min(1f, ratio);

                // A bin that stands far above its neighbours is a note, not noise (noise has no sharp peaks): it stays with the music.
                var lo = Math.Max(0, k - TonalHalfWidth);
                var hi = Math.Min(bins - 1, k + TonalHalfWidth);
                var n = hi - lo + 1;
                Array.Copy(mag[t], lo, around, 0, n);
                Array.Sort(around, 0, n);
                var peak = mag[t][k] / (around[n / 2] + 1e-9f);
                var tonal = Math.Clamp((5f - peak) / 3f, 0f, 1f);
                mask[t][k] = g * g * tonal;
            }
        }

        // a little smoothing along time keeps the mask from flickering (which would sound like bubbles)
        var smoothed = new float[frames][];
        for (var t = 0; t < frames; t++)
        {
            var a = Math.Max(0, t - 1);
            var b = Math.Min(frames - 1, t + 1);
            smoothed[t] = new float[bins];
            for (var k = 0; k < bins; k++)
            {
                smoothed[t][k] = (mask[a][k] + mask[t][k] + mask[b][k]) / 3;
            }
        }

        mask = smoothed;

        for (var c = 0; c < channels; c++)
        {
            music[c] = new float[length];
            noise[c] = new float[length];
            var outMusic = new double[length + (2 * FftSize)];
            var outNoise = new double[length + (2 * FftSize)];
            for (var t = 0; t < frames; t++)
            {
                ct.ThrowIfCancellationRequested();
                var spectrum = spectra[c][t];
                for (var pass = 0; pass < 2; pass++)
                {
                    for (var k = 0; k < bins; k++)
                    {
                        var g = pass == 0 ? 1 - mask[t][k] : mask[t][k];
                        re[k] = spectrum[2 * k] * g;
                        im[k] = spectrum[(2 * k) + 1] * g;
                    }

                    im[0] = 0;
                    im[FftSize / 2] = 0;
                    for (var k = 1; k < FftSize / 2; k++)
                    {
                        re[FftSize - k] = re[k];
                        im[FftSize - k] = -im[k];
                    }

                    fft.Transform(re, im, true);
                    var target = pass == 0 ? outMusic : outNoise;
                    var start = (t * Hop) - FftSize + FftSize;
                    for (var i = 0; i < FftSize; i++)
                    {
                        target[start + i] += re[i] / FftSize * window[i] / norm;
                    }
                }
            }

            for (var i = 0; i < length; i++)
            {
                music[c][i] = (float)outMusic[i + FftSize];
                noise[c][i] = (float)outNoise[i + FftSize];
            }
        }

        return (music, noise);
    }

    /// <summary>For each frame and bin, a low percentile of the magnitude in a window of a few seconds around it (computed every half second and interpolated).</summary>
    internal static float[][] SteadyLevel(float[][] mag, int bins, int sampleRate, CancellationToken ct = default)
    {
        var frames = mag.Length;
        var framesPerSecond = sampleRate / (double)Hop;
        var half = Math.Max(2, (int)(WindowSeconds * framesPerSecond / 2));
        var block = Math.Max(1, (int)(0.5 * framesPerSecond));
        var centres = new List<int>();
        for (var c = 0; c < frames; c += block)
        {
            centres.Add(c);
        }

        if (centres[^1] != frames - 1)
        {
            centres.Add(frames - 1);
        }

        var levels = new float[centres.Count][];
        var scratch = new float[(2 * half) + 1];
        for (var i = 0; i < centres.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var from = Math.Max(0, centres[i] - half);
            var to = Math.Min(frames - 1, centres[i] + half);
            var n = to - from + 1;
            levels[i] = new float[bins];
            var rank = Math.Clamp((int)(Percentile * (n - 1)), 0, n - 1);
            for (var k = 0; k < bins; k++)
            {
                for (var t = 0; t < n; t++)
                {
                    scratch[t] = mag[from + t][k];
                }

                Array.Sort(scratch, 0, n);
                levels[i][k] = scratch[rank];
            }
        }

        var result = new float[frames][];
        var seg = 0;
        for (var t = 0; t < frames; t++)
        {
            while (seg < centres.Count - 2 && t > centres[seg + 1])
            {
                seg++;
            }

            var a = centres[seg];
            var b = centres[Math.Min(seg + 1, centres.Count - 1)];
            var w = b == a ? 0f : Math.Clamp((t - a) / (float)(b - a), 0f, 1f);
            result[t] = new float[bins];
            for (var k = 0; k < bins; k++)
            {
                result[t][k] = (levels[seg][k] * (1 - w)) + (levels[Math.Min(seg + 1, centres.Count - 1)][k] * w);
            }
        }

        return result;
    }
}
