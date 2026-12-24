using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Video;

/// <summary>Silero VAD v5 (MIT) on 16 kHz mono audio. Returns speech time ranges.</summary>
public sealed class SileroVad : IDisposable
{
    public const int SampleRate = 16000;
    private const int Window = 512;
    private const int Context = 64;
    private readonly InferenceSession _session;

    public SileroVad(OnnxRuntimeFactory factory)
    {
        _session = factory.Create(ModelLocator.Model("silero_vad.onnx"), allowGpu: false, cpuThreads: 1);
    }

    /// <summary>Listens to sound that arrives in blocks of any length; the ranges are the same as with all of it at once.</summary>
    public sealed class Listener
    {
        private readonly SileroVad _vad;
        private readonly float[] _state = new float[2 * 1 * 128];
        private readonly float[] _input = new float[Context + Window];
        private readonly List<float> _probabilities = new();
        private int _filled;

        internal Listener(SileroVad vad)
        {
            _vad = vad;
        }

        public void Add(ReadOnlySpan<float> samples)
        {
            while (samples.Length > 0)
            {
                var n = Math.Min(samples.Length, Window - _filled);
                samples[..n].CopyTo(_input.AsSpan(Context + _filled));
                samples = samples[n..];
                _filled += n;
                if (_filled == Window)
                {
                    _probabilities.Add(_vad.Step(_input, _state));
                    // the end of this window is the context of the next one
                    Array.Copy(_input, Window, _input, 0, Context);
                    _filled = 0;
                }
            }
        }

        public List<TimeRange> Speech() => Ranges(_probabilities);
    }

    public Listener Listen() => new(this);

    private float Step(float[] input, float[] state)
    {
        using var run = new RunOptions();
        using var inT = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, Context + Window });
        using var stT = OrtValue.CreateTensorValueFromMemory(state, new long[] { 2, 1, 128 });
        using var srT = OrtValue.CreateTensorValueFromMemory(new long[] { SampleRate }, Array.Empty<long>());
        using var outs = _session.Run(run, new[] { "input", "state", "sr" }, new[] { inT, stT, srT }, new[] { "output", "stateN" });
        outs[1].GetTensorDataAsSpan<float>().CopyTo(state);
        return outs[0].GetTensorDataAsSpan<float>()[0];
    }

    private static List<TimeRange> Ranges(List<float> probs, double threshold = 0.5, double minSpeech = 0.3, double mergeGap = 0.4)
    {
        var step = (double)Window / SampleRate;
        var ranges = new List<TimeRange>();
        TimeRange? cur = null;
        for (var i = 0; i < probs.Count; i++)
        {
            var t = i * step;
            if (probs[i] >= threshold)
            {
                if (cur == null)
                {
                    cur = new TimeRange { Start = t, End = t + step };
                }
                else
                {
                    cur.End = t + step;
                }
            }
            else if (cur != null)
            {
                ranges.Add(cur);
                cur = null;
            }
        }

        if (cur != null)
        {
            ranges.Add(cur);
        }

        var merged = new List<TimeRange>();
        foreach (var r in ranges)
        {
            if (merged.Count > 0 && r.Start - merged[^1].End <= mergeGap)
            {
                merged[^1].End = r.End;
            }
            else
            {
                merged.Add(r);
            }
        }

        return merged.Where(r => r.End - r.Start >= minSpeech)
            .Select(r => new TimeRange { Start = Math.Round(r.Start, 2), End = Math.Round(r.End, 2) }).ToList();
    }

    public void Dispose() => _session.Dispose();
}
