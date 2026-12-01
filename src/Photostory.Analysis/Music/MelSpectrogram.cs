using System.Numerics;

namespace Photostory.Analysis.Music;

/// <summary>
/// Log-mel spectrogram matching beat_this' torchaudio front end: 22.05 kHz, n_fft 1024, hop 441, centre=True (reflect pad),
/// periodic Hann, magnitude spectrum scaled by 1/sqrt(n_fft), Slaney mel filterbank (no area norm, 30..11000 Hz, 128 bins),
/// log1p(1000 * x). The filterbank is loaded from a file written by the export script so it is bit-identical.
/// </summary>
public sealed class MelSpectrogram
{
    public const int SampleRate = 22050;
    public const int NFft = 1024;
    public const int Hop = 441;
    public const int Bins = NFft / 2 + 1;
    public const int Mels = 128;

    private readonly float[] _filterbank; // [Bins * Mels], row = frequency
    private readonly double[] _window = new double[NFft];

    public MelSpectrogram(string filterbankPath)
    {
        var bytes = File.ReadAllBytes(filterbankPath);
        if (bytes.Length != Bins * Mels * 4)
        {
            throw new InvalidDataException($"Unexpected mel filterbank size {bytes.Length}.");
        }

        _filterbank = new float[Bins * Mels];
        Buffer.BlockCopy(bytes, 0, _filterbank, 0, bytes.Length);
        for (var i = 0; i < NFft; i++)
        {
            _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / NFft); // periodic
        }
    }

    /// <summary>Returns [frames, 128] row-major log-mel.</summary>
    public (float[] data, int frames) Compute(float[] signal)
    {
        var frames = 1 + signal.Length / Hop;
        var padded = new double[signal.Length + NFft];
        var half = NFft / 2;
        // reflect padding
        for (var i = 0; i < signal.Length; i++)
        {
            padded[half + i] = signal[i];
        }

        for (var i = 1; i <= half; i++)
        {
            padded[half - i] = signal[Math.Min(i, signal.Length - 1)];
            var src = signal.Length - 1 - i;
            padded[half + signal.Length - 1 + i] = signal[Math.Max(src, 0)];
        }

        var result = new float[frames * Mels];
        var buffer = new Complex[NFft];
        var mag = new double[Bins];
        var scale = 1.0 / Math.Sqrt(NFft);
        for (var f = 0; f < frames; f++)
        {
            var start = f * Hop;
            for (var i = 0; i < NFft; i++)
            {
                var idx = start + i;
                buffer[i] = new Complex(idx < padded.Length ? padded[idx] * _window[i] : 0, 0);
            }

            Fft(buffer);
            for (var k = 0; k < Bins; k++)
            {
                mag[k] = buffer[k].Magnitude * scale;
            }

            for (var m = 0; m < Mels; m++)
            {
                double s = 0;
                for (var k = 0; k < Bins; k++)
                {
                    s += mag[k] * _filterbank[k * Mels + m];
                }

                result[f * Mels + m] = (float)Math.Log(1 + 1000 * s);
            }
        }

        return (result, frames);
    }

    public static void Fft(Complex[] x)
    {
        var n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (x[i], x[j]) = (x[j], x[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            var wl = new Complex(Math.Cos(ang), Math.Sin(ang));
            for (var i = 0; i < n; i += len)
            {
                var w = Complex.One;
                for (var j = 0; j < len / 2; j++)
                {
                    var u = x[i + j];
                    var v = x[i + j + len / 2] * w;
                    x[i + j] = u + v;
                    x[i + j + len / 2] = u - v;
                    w *= wl;
                }
            }
        }
    }
}
