using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Erase;

/// <summary>
/// big-lama (Apache-2.0) through ONNX Runtime: <c>lama_fp32.onnx</c> from the Carve/LaMa-ONNX export, fixed 512x512 input (<c>image</c> RGB 0..1,
/// <c>mask</c> 1 = hole) and <c>output</c> RGB 0..255. GPU when CUDA loads, CPU otherwise.
/// </summary>
public sealed class LamaInpainter : IInpainter
{
    public const string ModelFile = "lama_fp32.onnx";
    private const int Size = 512;

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public LamaInpainter(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public static bool ModelInstalled => ModelLocator.HasModel(ModelFile);

    public int InputSize => Size;

    /// <summary>Where the model runs ("CUDA (ONNX Runtime GPU)" or "CPU").</summary>
    public string Device => _factory.DeviceDescription;

    public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct)
    {
        if (image.Width != Size || image.Height != Size || mask.Length != Size * Size)
        {
            throw new ArgumentException($"LaMa works on {Size}x{Size} pictures.");
        }

        var plane = Size * Size;
        var pixels = new float[3 * plane];
        var hole = new float[plane];
        for (var i = 0; i < plane; i++)
        {
            // The hole is blanked: the network is not trusted to ignore what is under it (a ghost of the object would come through).
            var keep = mask[i] != 0 ? 0f : 1f;
            pixels[i] = image.Data[i * 3] / 255f * keep;
            pixels[plane + i] = image.Data[(i * 3) + 1] / 255f * keep;
            pixels[(2 * plane) + i] = image.Data[(i * 3) + 2] / 255f * keep;
            hole[i] = 1f - keep;
        }

        ct.ThrowIfCancellationRequested();
        // a full graphics card: the idle models make room, else LaMa runs on the processor
        return _model.Run(session =>
        {
            using var input = OrtValue.CreateTensorValueFromMemory(pixels, new long[] { 1, 3, Size, Size });
            using var holeInput = OrtValue.CreateTensorValueFromMemory(hole, new long[] { 1, 1, Size, Size });
            using var run = new RunOptions();
            using var result = session.Run(run, new[] { "image", "mask" }, new[] { input, holeInput }, new[] { "output" });
            var span = result[0].GetTensorDataAsSpan<float>();
            var data = new byte[plane * 3];
            for (var i = 0; i < plane; i++)
            {
                data[i * 3] = ToByte(span[i]);
                data[(i * 3) + 1] = ToByte(span[plane + i]);
                data[(i * 3) + 2] = ToByte(span[(2 * plane) + i]);
            }

            return new RgbImage(Size, Size, data);
        });
    }

    private static byte ToByte(float v)
    {
        return (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
    }
}
