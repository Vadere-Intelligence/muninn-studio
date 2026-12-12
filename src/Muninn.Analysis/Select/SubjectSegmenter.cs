using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Model;

namespace Muninn.Analysis.Select;

/// <summary>
/// The main subject of a photo («Sujeto») with ISNet (DIS, "general use", Apache-2.0) through ONNX Runtime, on the GPU when CUDA loads. The network sees
/// the photo squashed to 1024 x 1024 and answers with a saliency map; that is scaled to the size of a baked selection and snapped to the photo's edges
/// with a guided filter, so hair and outlines are followed.
/// </summary>
public sealed class SubjectSegmenter : IDisposable
{
    public const string ModelFile = "isnet-general-use.onnx";
    private const int ModelSize = 1024;

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public SubjectSegmenter(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free; the processor when the card is full
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public static bool ModelInstalled => ModelLocator.HasModel(ModelFile);

    /// <summary>The subject of the photo as a baked selection (long side <see cref="MaskRaster.LongSide"/>).</summary>
    public (byte[] Plane, int Width, int Height) Segment(string path, CancellationToken ct = default)
    {
        var big = ImageLoader.Load(path, ModelSize);
        var (w, h) = MaskRaster.SizeFor((double)big.Width / big.Height);
        var small = big.Width == w && big.Height == h ? big : big.Resize(w, h);
        var saliency = Infer(big, ct);
        var coverage = SelectionTools.Resize(saliency, ModelSize, ModelSize, w, h);
        return (SelectionTools.Refine(coverage, small, Math.Max(3, w / 120), 150f), w, h);
    }

    /// <summary>The saliency map (0..1, 1024 x 1024) of a picture.</summary>
    public float[] Infer(RgbImage picture, CancellationToken ct = default)
    {
        var squashed = picture.Width == ModelSize && picture.Height == ModelSize ? picture : picture.Resize(ModelSize, ModelSize);
        var plane = ModelSize * ModelSize;
        var input = new float[3 * plane];
        float[] mean = [0.485f, 0.456f, 0.406f];
        for (var i = 0; i < plane; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                input[(c * plane) + i] = (squashed.Data[(i * 3) + c] / 255f) - mean[c];
            }
        }

        ct.ThrowIfCancellationRequested();
        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1, 3, ModelSize, ModelSize]);
        using var run = new RunOptions();
        var raw = _model.Run(session =>
        {
            using var result = session.Run(run, [session.InputNames[0]], [tensor], [session.OutputNames[0]]);
            return result[0].GetTensorDataAsSpan<float>().ToArray();
        });
        float min = float.MaxValue, max = float.MinValue;
        foreach (var v in raw)
        {
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }

        var range = Math.Max(1e-6f, max - min);
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = (raw[i] - min) / range;
        }

        return raw;
    }

    /// <summary>True while the network is loaded (it is freed after a few idle minutes).</summary>
    public bool Loaded => _model.Loaded;

    public void Dispose()
    {
        _model.ReleaseIfIdle(TimeSpan.Zero);
    }
}
