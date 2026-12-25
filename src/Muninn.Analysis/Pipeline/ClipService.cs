using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Pipeline;

/// <summary>CLIP ViT-L/14 image encoder + LAION aesthetic predictor + zero-shot tags.</summary>
public sealed class ClipService : IDisposable
{
    public const int Size = 224;
    private static readonly float[] Mean = { 0.48145466f, 0.4578275f, 0.40821073f };
    private static readonly float[] Std = { 0.26862954f, 0.26130258f, 0.27577711f };

    private readonly InferenceSession _image;
    private readonly InferenceSession _aesthetic;
    private readonly object _gate = new();

    /// <param name="cpuThreads">Cores the image model may use when there is no graphics card for it; 0 = all.</param>
    public ClipService(OnnxRuntimeFactory factory, int cpuThreads = 0)
    {
        _image = factory.Create(ModelLocator.Model("clip_vit_l14_image.onnx"), cpuThreads: cpuThreads);
        // 4 MB MLP: CPU is enough and avoids another GPU context.
        _aesthetic = factory.Create(ModelLocator.Model("aesthetic_l14.onnx"), allowGpu: false, cpuThreads: 2);
    }

    /// <summary>True when both models are on disk.</summary>
    public static bool ModelsInstalled => ModelLocator.HasModel("clip_vit_l14_image.onnx") && ModelLocator.HasModel("aesthetic_l14.onnx");

    /// <summary>CLIP preprocessing: shortest side to 224 (area/bicubic-like), centre crop, normalise.</summary>
    public static void Preprocess(RgbImage image, Span<float> dest)
    {
        var k = (double)Size / Math.Min(image.Width, image.Height);
        var nw = Math.Max(Size, (int)Math.Round(image.Width * k));
        var nh = Math.Max(Size, (int)Math.Round(image.Height * k));
        var resized = image.ResizeArea(nw, nh);
        var x0 = (nw - Size) / 2;
        var y0 = (nh - Size) / 2;
        var plane = Size * Size;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var i = ((y0 + y) * nw + x0 + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    dest[c * plane + y * Size + x] = (resized.Data[i + c] / 255f - Mean[c]) / Std[c];
                }
            }
        }
    }

    /// <summary>Returns L2-normalised embeddings and raw aesthetic scores for a batch of preprocessed tensors.</summary>
    public (float[][] embeddings, float[] aesthetic) Encode(float[] batch, int count)
    {
        lock (_gate)
        {
            using var input = OrtValue.CreateTensorValueFromMemory(batch, new long[] { count, 3, Size, Size });
            using var run = new RunOptions();
            using var outputs = _image.Run(run, new[] { "pixel_values" }, new[] { input }, new[] { "embedding" });
            var raw = outputs[0].GetTensorDataAsSpan<float>().ToArray();
            var dim = raw.Length / count;
            using var aesInput = OrtValue.CreateTensorValueFromMemory(raw, new long[] { count, dim });
            using var aesOut = _aesthetic.Run(run, new[] { "clip_embedding" }, new[] { aesInput }, new[] { "score" });
            var aes = aesOut[0].GetTensorDataAsSpan<float>().ToArray();

            var embs = new float[count][];
            for (var n = 0; n < count; n++)
            {
                var e = new float[dim];
                Array.Copy(raw, n * dim, e, 0, dim);
                Normalize(e);
                embs[n] = e;
            }

            return (embs, aes);
        }
    }

    public static float Dot(float[] a, float[] b)
    {
        float s = 0;
        for (var i = 0; i < a.Length; i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }

    public static void Normalize(float[] v)
    {
        double n = 0;
        foreach (var x in v)
        {
            n += x * x;
        }

        var inv = (float)(1.0 / Math.Max(Math.Sqrt(n), 1e-12));
        for (var i = 0; i < v.Length; i++)
        {
            v[i] *= inv;
        }
    }

    public void Dispose()
    {
        _image.Dispose();
        _aesthetic.Dispose();
    }
}
