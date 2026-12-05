using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Video;

namespace Muninn.Analysis.Music;

/// <summary>What a song sounds like, in numbers: used to place it in the mood space.</summary>
public sealed class AudioFeatures
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public double Duration { get; set; }

    /// <summary>Beats per minute from beat_this (0 = unknown).</summary>
    public double Bpm { get; set; }

    /// <summary>Mean loudness of the frames that are not silent, in dB relative to full scale (about -40 quiet, -12 loud).</summary>
    public double RmsDb { get; set; }

    /// <summary>How much the loudness moves (standard deviation of the frame loudness in dB).</summary>
    public double DynamicsDb { get; set; }

    /// <summary>Spectral centroid in Hz (bright music is higher).</summary>
    public double CentroidHz { get; set; }

    /// <summary>Estimated mode from the pitch classes: -1 clearly minor, +1 clearly major.</summary>
    public double Mode { get; set; }

    /// <summary>Overall liveliness, 0..1, from loudness, tempo and brightness.</summary>
    public double Energy { get; set; }
}

/// <summary>Computes <see cref="AudioFeatures"/> from mono samples (a small FFT, no models).</summary>
public static class AudioFeatureExtractor
{
    public const int SampleRate = 22050;
    private const int Fft = 2048;
    private const int Hop = 1024;

    // Krumhansl-Kessler key profiles (C major / C minor).
    private static readonly double[] MajorProfile = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
    private static readonly double[] MinorProfile = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };

    public static AudioFeatures Compute(float[] samples, int sampleRate, double bpm)
    {
        var frames = (samples.Length - Fft) / Hop + 1;
        var window = new double[Fft];
        for (var i = 0; i < Fft; i++)
        {
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Fft - 1));
        }

        var db = new List<double>();
        var centroidSum = 0.0;
        var centroidWeight = 0.0;
        var chroma = new double[12];
        var re = new double[Fft];
        var im = new double[Fft];
        var binHz = (double)sampleRate / Fft;
        for (var f = 0; f < Math.Max(frames, 0); f++)
        {
            var offset = f * Hop;
            double sq = 0;
            for (var i = 0; i < Fft; i++)
            {
                var s = samples[offset + i];
                sq += s * s;
                re[i] = s * window[i];
                im[i] = 0;
            }

            var rms = Math.Sqrt(sq / Fft);
            var frameDb = 20 * Math.Log10(Math.Max(rms, 1e-7));
            if (frameDb < -55)
            {
                continue; // silence says nothing about the song
            }

            db.Add(frameDb);
            Transform(re, im);
            double mag = 0, weighted = 0;
            for (var k = 1; k < Fft / 2; k++)
            {
                var m = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                var hz = k * binHz;
                mag += m;
                weighted += m * hz;
                if (hz is >= 60 and <= 2000)
                {
                    var pc = (int)Math.Round(12 * Math.Log2(hz / 440.0) + 69) % 12;
                    chroma[(pc + 12) % 12] += m;
                }
            }

            centroidSum += weighted;
            centroidWeight += mag;
        }

        var features = new AudioFeatures { Duration = samples.Length / (double)sampleRate, Bpm = bpm, RmsDb = -90 };
        if (db.Count > 0)
        {
            var mean = db.Average();
            features.RmsDb = Math.Round(mean, 2);
            features.DynamicsDb = Math.Round(Math.Sqrt(db.Sum(d => (d - mean) * (d - mean)) / db.Count), 2);
            features.CentroidHz = Math.Round(centroidWeight > 0 ? centroidSum / centroidWeight : 0, 1);
            features.Mode = Math.Round(EstimateMode(chroma), 3);
        }

        features.Energy = Math.Round(EnergyOf(features), 3);
        return features;
    }

    /// <summary>Loudness, tempo and brightness folded into one 0..1 figure (a tempo of 0 counts as an average one).</summary>
    public static double EnergyOf(AudioFeatures f)
    {
        var loud = Moods.Clamp01((f.RmsDb + 32) / 20.0);
        var tempo = f.Bpm > 0 ? Moods.Clamp01((f.Bpm - 60) / 100.0) : 0.45;
        var bright = Moods.Clamp01((f.CentroidHz - 600) / 2400.0);
        return 0.4 * loud + 0.4 * tempo + 0.2 * bright;
    }

    /// <summary>Best major key correlation minus best minor key correlation, scaled to about -1..1.</summary>
    public static double EstimateMode(double[] chroma)
    {
        double bestMajor = -1, bestMinor = -1;
        for (var tonic = 0; tonic < 12; tonic++)
        {
            var rotated = new double[12];
            for (var i = 0; i < 12; i++)
            {
                rotated[i] = chroma[(i + tonic) % 12];
            }

            bestMajor = Math.Max(bestMajor, Correlation(rotated, MajorProfile));
            bestMinor = Math.Max(bestMinor, Correlation(rotated, MinorProfile));
        }

        return Math.Max(-1, Math.Min(1, (bestMajor - bestMinor) * 4));
    }

    private static double Correlation(double[] a, double[] b)
    {
        var ma = a.Average();
        var mb = b.Average();
        double num = 0, da = 0, db = 0;
        for (var i = 0; i < a.Length; i++)
        {
            num += (a[i] - ma) * (b[i] - mb);
            da += (a[i] - ma) * (a[i] - ma);
            db += (b[i] - mb) * (b[i] - mb);
        }

        return da < 1e-12 || db < 1e-12 ? 0 : num / Math.Sqrt(da * db);
    }

    /// <summary>In-place radix-2 FFT.</summary>
    internal static void Transform(double[] re, double[] im)
    {
        var n = re.Length;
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
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    var ur = re[i + k];
                    var ui = im[i + k];
                    var vr = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci;
                    var vi = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr;
                    re[i + k] = ur + vr;
                    im[i + k] = ui + vi;
                    re[i + k + len / 2] = ur - vr;
                    im[i + k + len / 2] = ui - vi;
                    var nr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = nr;
                }
            }
        }
    }
}

/// <summary>Features of the songs on this machine, cached by file hash so a song is analysed once.</summary>
public sealed class SongFeatureService
{
    /// <summary>Only this much of a song is listened to (from the start), in seconds.</summary>
    public const double ListenSeconds = 150;

    private readonly string _dir;

    public SongFeatureService(string cacheDirectory)
    {
        _dir = cacheDirectory;
        Directory.CreateDirectory(_dir);
    }

    public static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public AudioFeatures? TryGet(string path)
    {
        return TryRead(Path.Combine(_dir, HashFile(path) + ".song.json"));
    }

    /// <summary>Cached features, or computed now (decode, FFT features, and the tempo when the beat model is installed) and cached.</summary>
    public AudioFeatures Get(string path, OnnxRuntimeFactory? factory = null)
    {
        var cachePath = Path.Combine(_dir, HashFile(path) + ".song.json");
        if (TryRead(cachePath) is { } cached)
        {
            return cached;
        }

        var audio = Ffmpeg.ReadAudio(path, AudioFeatureExtractor.SampleRate, ListenSeconds);
        if (audio.Length < AudioFeatureExtractor.SampleRate * 2)
        {
            throw new InvalidDataException($"Audio too short or unreadable: {path}");
        }

        var bpm = 0.0;
        var duration = 0.0;
        if (ModelLocator.HasModel("beat_this.onnx") && ModelLocator.HasModel("beat_this_melfb_513x128.f32"))
        {
            try
            {
                using var analyzer = new MusicAnalyzer(factory ?? new OnnxRuntimeFactory(ComputeMode.Auto)) { MaxAnalysedSeconds = ListenSeconds };
                var beats = analyzer.Analyze(path);
                bpm = beats.Bpm;
                duration = beats.Duration;
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or OnnxRuntimeException)
            {
                // no tempo: the other features still place the song
            }
        }

        var features = AudioFeatureExtractor.Compute(audio, AudioFeatureExtractor.SampleRate, bpm);
        if (duration > 0)
        {
            features.Duration = duration;
        }

        var tmp = $"{cachePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(features));
        File.Move(tmp, cachePath, true);
        return features;
    }

    private static AudioFeatures? TryRead(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var f = JsonSerializer.Deserialize<AudioFeatures>(File.ReadAllText(path));
            return f is { Version: AudioFeatures.CurrentVersion } ? f : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
