using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Depth;

/// <summary>
/// Depth Anything V2 Small (Apache-2.0) through ONNX Runtime: <c>depth_anything_v2_small.onnx</c> from onnx-community/depth-anything-v2-small. The input is the photo at a size
/// that is a multiple of 14 (long side 518, the proportions kept) normalised like ImageNet; the output is relative inverse depth (larger = nearer) at the same size.
/// GPU when CUDA loads, CPU otherwise (about a second per photo on a laptop CPU).
/// </summary>
public sealed class DepthAnythingRunner
{
    public const string ModelFile = "depth_anything_v2_small.onnx";

    /// <summary>Long side the model sees: its training size.</summary>
    public const int LongSide = 518;

    private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public DepthAnythingRunner(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public static bool ModelInstalled => ModelLocator.HasModel(ModelFile);

    /// <summary>Where the model runs ("CUDA (ONNX Runtime GPU)" or "CPU").</summary>
    public string Device => _factory.DeviceDescription;

    /// <summary>The size the model works at for a photo: long side <see cref="LongSide"/>, both sides a multiple of 14.</summary>
    public static (int Width, int Height) WorkingSize(int width, int height)
    {
        var scale = (double)LongSide / Math.Max(width, height);
        var w = Math.Max(14, (int)Math.Round(width * scale / 14.0) * 14);
        var h = Math.Max(14, (int)Math.Round(height * scale / 14.0) * 14);
        return (w, h);
    }

    /// <summary>Raw inverse depth of the photo (larger = nearer), row major, at the size of <see cref="WorkingSize"/>.</summary>
    public (float[] Raw, int Width, int Height) Run(RgbImage image, CancellationToken ct)
    {
        var (w, h) = WorkingSize(image.Width, image.Height);
        var sized = image.Width > w || image.Height > h ? image.ResizeArea(w, h) : image.Resize(w, h);
        var plane = w * h;
        var pixels = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                pixels[(c * plane) + i] = ((sized.Data[(i * 3) + c] / 255f) - Mean[c]) / Std[c];
            }
        }

        ct.ThrowIfCancellationRequested();
        // a full graphics card: the idle models make room, else the depth runs on the processor
        var depth = _model.Run(session =>
        {
            var inputName = session.InputMetadata.Keys.First();
            var outputName = session.OutputMetadata.Keys.First();
            using var input = OrtValue.CreateTensorValueFromMemory(pixels, new long[] { 1, 3, h, w });
            using var run = new RunOptions();
            using var result = session.Run(run, new[] { inputName }, new[] { input }, new[] { outputName });
            var span = result[0].GetTensorDataAsSpan<float>();
            if (span.Length != plane)
            {
                throw new InvalidOperationException($"Depth model answered {span.Length} values for a {w}x{h} photo.");
            }

            return span.ToArray();
        });
        return (depth, w, h);
    }
}
