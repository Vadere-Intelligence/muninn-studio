using Microsoft.ML.OnnxRuntime;
using Photostory.Analysis.Contract;
using Photostory.Analysis.Runtime;

namespace Photostory.Analysis.Video;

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

    public float[] Probabilities(float[] samples)
    {
        var state = new float[2 * 1 * 128];
        var context = new float[Context];
        var count = samples.Length / Window;
        var probs = new float[count];
        var input = new float[Context + Window];
        var sr = new long[] { SampleRate };
        using var run = new RunOptions();
        for (var i = 0; i < count; i++)
        {
            Array.Copy(context, 0, input, 0, Context);
            Array.Copy(samples, i * Window, input, Context, Window);
            using var inT = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, Context + Window });
            using var stT = OrtValue.CreateTensorValueFromMemory(state, new long[] { 2, 1, 128 });
            using var srT = OrtValue.CreateTensorValueFromMemory(sr, new long[] { });
            using var outs = _session.Run(run, new[] { "input", "state", "sr" }, new[] { inT, stT, srT }, new[] { "output", "stateN" });
            probs[i] = outs[0].GetTensorDataAsSpan<float>()[0];
            outs[1].GetTensorDataAsSpan<float>().CopyTo(state);
            Array.Copy(input, Window, context, 0, Context);
        }

        return probs;
    }

    public List<TimeRange> Speech(float[] samples, double threshold = 0.5, double minSpeech = 0.3, double mergeGap = 0.4)
    {
        var probs = Probabilities(samples);
        var step = (double)Window / SampleRate;
        var ranges = new List<TimeRange>();
        TimeRange? cur = null;
        for (var i = 0; i < probs.Length; i++)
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
