using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Colorize;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;

namespace Muninn.Analysis.Enhance;

/// <summary>
/// Colourises black and white and sepia photos with DDColor-T (Apache-2.0, ONNX, GPU through ONNX Runtime CUDA when available). The model sees the
/// lightness of the photo at 512 x 512 and answers with the colour (Lab a and b) at that size; <see cref="ChromaTransfer"/> carries that colour to the
/// full-size lightness of the photo, so the detail of the original is untouched. The colour the model made is cached apart from the strength, so moving
/// the strength slider only repeats the cheap transfer.
/// </summary>
public sealed class DdColorizer : IPhotoColorizer, IDisposable
{
    public const string ModelFile = "ddcolor_tiny.onnx";

    /// <summary>Side of the square the model works at (fixed by the exported graph).</summary>
    public const int ModelSize = 512;

    private const string CacheVersion = "dd1";

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public DdColorizer(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public bool Available => ModelLocator.HasModel(ModelFile);

    public static string AmountKey(double amount)
    {
        return Math.Round(Math.Clamp(amount, 0, 1) * 20).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string KeyOf(NormalizedAsset source, string extra)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{extra}|{CacheVersion}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
    }

    /// <summary>Where the colourised picture of a photo lives (the key holds the file version, the strength and the code version).</summary>
    public static string CachePath(NormalizedAsset source, double amount, string cacheDir)
    {
        return Path.Combine(cacheDir, "photos-color", KeyOf(source, "png" + AmountKey(amount)) + ".png");
    }

    /// <summary>Where the colour the model made for a photo lives, whatever the strength.</summary>
    public static string ChromaPath(NormalizedAsset source, string cacheDir)
    {
        return Path.Combine(cacheDir, "photos-color", KeyOf(source, "ab") + ".ab");
    }

    public async Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
    {
        amount = Math.Round(Math.Clamp(amount, 0, 1) * 20) / 20;
        if (amount <= 0)
        {
            return source;
        }

        var output = CachePath(source, amount, cacheDir);
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var partial = output + "." + Guid.NewGuid().ToString("N")[..8] + ".part.png";
        try
        {
            await Task.Run(
                () =>
                {
                    var image = ImageLoader.Load(source.Path, 8192);
                    var lightness = ChromaTransfer.Lightness(image);
                    var ab = LoadOrMakeChroma(source, image, lightness, cacheDir, ct);
                    var result = ChromaTransfer.Apply(lightness, image.Width, image.Height, ab, ModelSize, ModelSize, amount);
                    FaceRestorer.SavePng(result, partial);
                    File.Move(partial, output, overwrite: true);
                },
                ct).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }

        return PhotoNormalizer.ReadPngSize(output);
    }

    private float[] LoadOrMakeChroma(NormalizedAsset source, RgbImage image, float[] lightness, string cacheDir, CancellationToken ct)
    {
        var path = ChromaPath(source, cacheDir);
        var expected = 2 * ModelSize * ModelSize;
        if (File.Exists(path) && new FileInfo(path).Length == expected * sizeof(float))
        {
            var bytes = File.ReadAllBytes(path);
            var cached = new float[expected];
            Buffer.BlockCopy(bytes, 0, cached, 0, bytes.Length);
            return cached;
        }

        ct.ThrowIfCancellationRequested();
        var ab = Infer(ChromaTransfer.ModelInput(lightness, image.Width, image.Height, ModelSize, ModelSize));
        var raw = new byte[ab.Length * sizeof(float)];
        Buffer.BlockCopy(ab, 0, raw, 0, raw.Length);
        var partial = Muninn.Core.Processing.CacheFile.TempPath(path);
        File.WriteAllBytes(partial, raw);
        File.Move(partial, path, overwrite: true);
        return ab;
    }

    /// <summary>Runs the network: grey picture (planar RGB 0..1, 512 x 512) in, Lab a and b planes (512 x 512 each) out.</summary>
    public float[] Infer(float[] gray)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(gray, new long[] { 1, 3, ModelSize, ModelSize });
        using var run = new RunOptions();
        // a full graphics card: the idle models make room, else the colouring runs on the processor
        return _model.Run(session =>
        {
            using var result = session.Run(run, new[] { "gray" }, new[] { input }, new[] { "ab" });
            return result[0].GetTensorDataAsSpan<float>().ToArray();
        });
    }

    public void Dispose()
    {
        _model.ReleaseIfIdle(TimeSpan.Zero);
    }
}
