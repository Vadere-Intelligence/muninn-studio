using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Video;

namespace Muninn.Analysis.Music;

/// <summary>Beats, downbeats, BPM and an energy curve for a song (beat_this ONNX + RMS).</summary>
public sealed class MusicAnalyzer : IDisposable
{
    private const int ChunkSize = 1500;
    private const int Border = 6;

    private readonly InferenceSession _session;
    private readonly MelSpectrogram _mel;

    public MusicAnalyzer(OnnxRuntimeFactory factory)
    {
        _session = factory.Create(ModelLocator.Model("beat_this.onnx"));
        _mel = new MelSpectrogram(ModelLocator.Model("beat_this_melfb_513x128.f32"));
    }

    /// <summary>
    /// Longest stretch of a song that is analysed, in seconds (default 20 minutes, MUNINN_BEAT_MAX_MINUTES overrides it, 0 = no limit).
    /// The spectrogram of a two-hour recording took 6 GB of memory; beats past the window are extrapolated at the tempo found.
    /// </summary>
    public double MaxAnalysedSeconds { get; set; } = DefaultMaxAnalysedSeconds();

    private static double DefaultMaxAnalysedSeconds()
    {
        var env = Environment.GetEnvironmentVariable("MUNINN_BEAT_MAX_MINUTES");
        return double.TryParse(env, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minutes) && minutes >= 0 ? minutes * 60 : 20 * 60;
    }

    public BeatAnalysis Analyze(string path)
    {
        var audio = Ffmpeg.ReadAudio(path, MelSpectrogram.SampleRate, MaxAnalysedSeconds);
        if (audio.Length < MelSpectrogram.SampleRate)
        {
            throw new InvalidDataException($"Audio too short or unreadable: {path}");
        }

        var analysed = (double)audio.Length / MelSpectrogram.SampleRate;
        var (beats, downbeats) = DetectBeats(audio);
        var energy = EnergyCurve(audio, MelSpectrogram.SampleRate);
        var total = analysed;
        if (MaxAnalysedSeconds > 0 && analysed >= MaxAnalysedSeconds - 1)
        {
            // the window is full: the song may go on. Its real length comes from the container (a couple of milliseconds, no decoding).
            var real = RealDuration(path);
            if (real > analysed + 1)
            {
                total = real;
                (beats, downbeats) = ExtrapolateBeats(beats, downbeats, analysed, real);
                ExtendEnergy(energy, analysed, real);
            }
        }

        return new BeatAnalysis
        {
            File = Path.GetFullPath(path),
            Duration = Math.Round(total, 3),
            Bpm = Math.Round(EstimateBpm(beats), 2),
            Beats = beats.Select(b => Math.Round(b, 3)).ToList(),
            Downbeats = downbeats.Select(b => Math.Round(b, 3)).ToList(),
            Energy = energy,
        };
    }

    private static double RealDuration(string path)
    {
        try
        {
            return Task.Run(() => Muninn.Core.Media.MediaProbe.ProbeAudioDurationAsync(path)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    /// <summary>Continues the beat and downbeat grids from the last analysed ones at their median spacing, up to <paramref name="total"/> seconds.</summary>
    public static (double[] beats, double[] downbeats) ExtrapolateBeats(double[] beats, double[] downbeats, double analysed, double total)
    {
        if (beats.Length < 3)
        {
            return (beats, downbeats);
        }

        var period = MedianInterval(beats);
        var outBeats = new List<double>(beats);
        for (var t = beats[^1] + period; t < total; t += period)
        {
            outBeats.Add(t);
        }

        var outDown = new List<double>(downbeats);
        if (downbeats.Length >= 2)
        {
            var bar = MedianInterval(downbeats);
            for (var t = downbeats[^1] + bar; t < total; t += bar)
            {
                outDown.Add(t);
            }
        }

        return (outBeats.ToArray(), outDown.ToArray());
    }

    private static double MedianInterval(double[] times)
    {
        var intervals = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++)
        {
            intervals[i - 1] = times[i] - times[i - 1];
        }

        Array.Sort(intervals);
        return intervals[intervals.Length / 2];
    }

    /// <summary>Past the analysed window the energy is the average of the window (a flat, neutral curve).</summary>
    private static void ExtendEnergy(List<EnergyPoint> energy, double analysed, double total)
    {
        if (energy.Count == 0)
        {
            return;
        }

        var mean = Math.Round(energy.Average(e => e.V), 3);
        for (var i = energy.Count; i * 0.5 < total; i++)
        {
            energy.Add(new EnergyPoint { T = i * 0.5, V = mean });
        }
    }

    public (double[] beats, double[] downbeats) DetectBeats(float[] audio22k)
    {
        var (mel, frames) = _mel.Compute(audio22k);
        var beatLogits = new float[frames];
        var downLogits = new float[frames];
        Array.Fill(beatLogits, -1000f);
        Array.Fill(downLogits, -1000f);

        // Same chunking as beat_this.split_piece (keep_first), batch of one chunk at a time.
        var starts = new List<int>();
        var step = ChunkSize - 2 * Border;
        for (var s = -Border; s < frames - Border; s += step)
        {
            starts.Add(s);
        }

        if (frames > step && starts.Count > 0)
        {
            starts[^1] = frames - (ChunkSize - Border);
        }

        var chunks = new List<(int start, float[] beat, float[] down)>();
        foreach (var start in starts)
        {
            var len = Math.Min(ChunkSize, frames - Math.Max(start, 0) + (start < 0 ? 0 : 0));
            var from = Math.Max(start, 0);
            var to = Math.Min(start + ChunkSize, frames);
            var left = Math.Max(0, -start);
            var right = Math.Max(0, Math.Min(Border, start + ChunkSize - frames));
            var chunkFrames = (to - from) + left + right;
            var input = new float[chunkFrames * MelSpectrogram.Mels];
            Array.Copy(mel, from * MelSpectrogram.Mels, input, left * MelSpectrogram.Mels, (to - from) * MelSpectrogram.Mels);
            using var tensor = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, chunkFrames, MelSpectrogram.Mels });
            using var run = new RunOptions();
            using var outs = _session.Run(run, new[] { "spect" }, new[] { tensor }, new[] { "beat", "downbeat" });
            chunks.Add((start, outs[0].GetTensorDataAsSpan<float>().ToArray(), outs[1].GetTensorDataAsSpan<float>().ToArray()));
        }

        // keep_first: earlier chunks win, so write in reverse order
        for (var c = chunks.Count - 1; c >= 0; c--)
        {
            var (start, beat, down) = chunks[c];
            var usable = beat.Length - 2 * Border;
            for (var i = 0; i < usable; i++)
            {
                var dst = start + Border + i;
                if (dst >= 0 && dst < frames)
                {
                    beatLogits[dst] = beat[Border + i];
                    downLogits[dst] = down[Border + i];
                }
            }
        }

        return BeatPostProcessor.Process(beatLogits, downLogits);
    }

    public static double EstimateBpm(double[] beats)
    {
        if (beats.Length < 3)
        {
            return 0;
        }

        var intervals = new List<double>();
        for (var i = 1; i < beats.Length; i++)
        {
            intervals.Add(beats[i] - beats[i - 1]);
        }

        var sorted = intervals.OrderBy(x => x).ToList();
        var median = sorted[sorted.Count / 2];
        var inliers = intervals.Where(x => Math.Abs(x - median) <= 0.15 * median).ToList();
        var mean = inliers.Count > 0 ? inliers.Average() : median;
        return 60.0 / mean;
    }

    /// <summary>RMS per 0.5 s window normalised so the 98th percentile is 1.0. <c>t</c> is the window start.</summary>
    public static List<EnergyPoint> EnergyCurve(float[] audio, int sampleRate)
    {
        var rms = VideoAnalyzer.RmsPerHalfSecond(audio, sampleRate);
        if (rms.Length == 0)
        {
            return new List<EnergyPoint>();
        }

        var sorted = rms.OrderBy(x => x).ToArray();
        var p98 = Math.Max(sorted[(int)Math.Min(sorted.Length - 1, sorted.Length * 0.98)], 1e-9);
        return rms.Select((v, i) => new EnergyPoint { T = i * 0.5, V = Math.Round(Math.Clamp(v / p98, 0, 1), 3) }).ToList();
    }

    public void Dispose() => _session.Dispose();
}
