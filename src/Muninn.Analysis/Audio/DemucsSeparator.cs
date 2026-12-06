using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Muninn.Analysis.Runtime;
using Muninn.Core.Media;
using Muninn.Core.Processing;

namespace Muninn.Analysis.Audio;

/// <summary>
/// «Separar sonido» with HTDemucs (Meta, MIT; the ONNX conversion with the STFT inside the graph, <c>htdemucs.onnx</c>). The model splits a stereo 44.1 kHz recording into
/// drums, bass, other and vocals. Only the vocals are taken from it: the voices are the vocals, and everything else is the recording minus the voices (so the three parts add up
/// to the original exactly), which <see cref="AmbienceSplitter"/> shares between music and noise. The recording goes through in overlapping 7.8 s segments with a triangular
/// cross-fade, as the Demucs reference does. GPU through ONNX Runtime CUDA when it loads, CPU otherwise.
/// </summary>
public sealed class DemucsSeparator : ISoundSeparator, IDisposable
{
    public const string ModelFile = "htdemucs.onnx";
    public const int SampleRate = 44100;

    /// <summary>Segment length the graph was exported with when its input does not say (7.8 s).</summary>
    public const int DefaultSegment = 343980;

    /// <summary>How far above the steady level the voice stem is still taken as noise (less than for the rest: speech must not lose its body).</summary>
    public const double VoiceNoiseHeadroom = 1.2;

    private const double Overlap = 0.25;
    private const int VocalsIndex = 3;

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public DemucsSeparator(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile), frugal: true));
    }

    public bool Available => ModelLocator.HasModel(ModelFile);

    public string DeviceDescription => _factory.DeviceDescription;

    public void Dispose()
    {
        IdleModels.ReleaseIdle(TimeSpan.Zero);
    }

    public async Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        Directory.CreateDirectory(outputDir);
        var raw = Path.Combine(outputDir, "input.f32");
        try
        {
            var seconds = Math.Max(0.1, end - start);
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", Invariant(start), "-t", Invariant(seconds), "-i", source, "-vn", "-map", "0:a:0", "-ac", "2", "-ar", SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture), "-f", "f32le", raw }, cancellationToken: ct).ConfigureAwait(false);
            var mix = WavFile.ReadRawFloat(raw, 2);
            File.Delete(raw);
            if (mix[0].Length < SampleRate / 10)
            {
                throw new InvalidOperationException("The file has no sound in that part.");
            }

            var stems = await Task.Run(() => Separate(mix, progress, ct), ct).ConfigureAwait(false);
            WavFile.Write16(Path.Combine(outputDir, SoundStems.VoicesFile), stems.Voices, SampleRate);
            WavFile.Write16(Path.Combine(outputDir, SoundStems.MusicFile), stems.Music, SampleRate);
            WavFile.Write16(Path.Combine(outputDir, SoundStems.NoiseFile), stems.Noise, SampleRate);
            progress?.Invoke(1);
            return new SoundSeparationOutcome(mix[0].Length / (double)SampleRate, watch.Elapsed.TotalSeconds, _factory.DeviceDescription);
        }
        finally
        {
            if (File.Exists(raw))
            {
                File.Delete(raw);
            }
        }
    }

    /// <summary>Splits a stereo 44.1 kHz recording. The three results add up to the input.</summary>
    public (float[][] Voices, float[][] Music, float[][] Noise) Separate(float[][] mix, Action<double>? progress, CancellationToken ct)
    {
        var vocals = Vocals(mix, fraction => progress?.Invoke(fraction * 0.9), ct);
        var length = mix[0].Length;

        // Wind or hum that stays under the speech is steady too: the same split takes it out of the voices and hands it to the noise.
        ct.ThrowIfCancellationRequested();
        var (voices, _) = AmbienceSplitter.Split(vocals, SampleRate, VoiceNoiseHeadroom);
        var rest = new float[2][];
        for (var c = 0; c < 2; c++)
        {
            rest[c] = new float[length];
            for (var i = 0; i < length; i++)
            {
                rest[c][i] = mix[c][i] - voices[c][i];
            }
        }

        ct.ThrowIfCancellationRequested();
        var (music, noise) = AmbienceSplitter.Split(rest, SampleRate);
        progress?.Invoke(0.98);
        return (voices, music, noise);
    }

    /// <summary>The vocals of a stereo 44.1 kHz recording: overlapping segments through the model, cross-faded with a triangular weight.</summary>
    public float[][] Vocals(float[][] mix, Action<double>? progress, CancellationToken ct)
    {
        var length = mix[0].Length;

        // The reference normalises the whole recording by the mean and standard deviation of its mono mix.
        double mean = 0;
        for (var i = 0; i < length; i++)
        {
            mean += (mix[0][i] + mix[1][i]) * 0.5;
        }

        mean /= length;
        double variance = 0;
        for (var i = 0; i < length; i++)
        {
            var d = ((mix[0][i] + mix[1][i]) * 0.5) - mean;
            variance += d * d;
        }

        var std = Math.Sqrt(variance / Math.Max(1, length - 1));
        if (std < 1e-7)
        {
            return new[] { new float[length], new float[length] };
        }

        using var lease = _model.Use();
        var session = lease.Value;
        var inputName = session.InputMetadata.Keys.First();
        var outputName = session.OutputMetadata.Keys.First();
        var dims = session.InputMetadata[inputName].Dimensions;
        var segment = dims.Length == 3 && dims[2] > 0 ? dims[2] : DefaultSegment;
        var stride = (int)(segment * (1 - Overlap));
        var weight = new float[segment];
        for (var i = 0; i < segment / 2; i++)
        {
            weight[i] = i + 1;
        }

        for (var i = segment / 2; i < segment; i++)
        {
            weight[i] = segment - i;
        }

        var peak = weight.Max();
        for (var i = 0; i < segment; i++)
        {
            weight[i] /= peak;
        }

        var sum = new float[2][] { new float[length], new float[length] };
        var total = new float[length];
        var offsets = new List<int>();
        for (var o = 0; o < length; o += stride)
        {
            offsets.Add(o);
            if (o + segment >= length)
            {
                break;
            }
        }

        var input = new float[2 * segment];
        for (var n = 0; n < offsets.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            var offset = offsets[n];
            var len = Math.Min(segment, length - offset);
            Array.Clear(input);
            for (var c = 0; c < 2; c++)
            {
                for (var i = 0; i < len; i++)
                {
                    input[(c * segment) + i] = (float)((mix[c][offset + i] - mean) / std);
                }
            }

            using var tensor = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, 2, segment });
            using var run = new RunOptions();
            using var results = session.Run(run, new[] { inputName }, new[] { tensor }, new[] { outputName });
            var output = results[0].GetTensorDataAsSpan<float>();
            var stems = output.Length / (2 * segment);
            var vocals = Math.Min(VocalsIndex, stems - 1);
            for (var c = 0; c < 2; c++)
            {
                var baseIndex = (((vocals * 2) + c) * segment);
                for (var i = 0; i < len; i++)
                {
                    sum[c][offset + i] += output[baseIndex + i] * weight[i];
                }
            }

            for (var i = 0; i < len; i++)
            {
                total[offset + i] += weight[i];
            }

            progress?.Invoke((n + 1) / (double)offsets.Count);
        }

        for (var c = 0; c < 2; c++)
        {
            for (var i = 0; i < length; i++)
            {
                sum[c][i] = (float)((sum[c][i] / Math.Max(total[i], 1e-9f) * std) + mean);
            }
        }

        return sum;
    }

    private static string Invariant(double v)
    {
        return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }
}
