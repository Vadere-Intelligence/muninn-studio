using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;

namespace Muninn.Analysis.Style;

/// <summary>
/// Paints photos in an artistic style with the fast neural style networks of the ONNX model zoo (BSD-3-Clause; GPU through ONNX Runtime CUDA when
/// available, CPU otherwise). The network sees the photo at <see cref="StyleBlend.WorkingSide"/> (with a mirrored border that is cut off afterwards);
/// the painting is enlarged to the full photo, the photo's own fine detail is added back and the result is mixed with the photo by the strength.
/// The painting at the working size is cached apart from the strength, so moving the slider only repeats the cheap composition, and the small
/// previews of the picker come from the same cache.
/// </summary>
public sealed class OnnxStylizer : IPhotoStylizer, IDisposable
{
    private const string CacheVersion = "st1";

    private readonly OnnxRuntimeFactory _factory;
    private readonly string? _modelsDirectory;
    // One holder per style: loaded on first use, freed when idle (IdleModels), loaded again after a failure instead of failing for good.
    private readonly ConcurrentDictionary<string, IdleModel<InferenceSession>> _models = new(StringComparer.Ordinal);

    // A fixed set of locks picked by the painted file: two jobs on the same painting wait for each other, and nothing grows per photo.
    private readonly SemaphoreSlim[] _locks = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <param name="modelsDirectory">Where the <c>style_*.onnx</c> files are (null: the usual models folder).</param>
    public OnnxStylizer(OnnxRuntimeFactory? factory = null, string? modelsDirectory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        _modelsDirectory = modelsDirectory;
    }

    public string DeviceDescription => _factory.DeviceDescription;

    private string ModelPath(ArtStyle style)
    {
        return _modelsDirectory is null ? System.IO.Path.Combine(ModelLocator.ModelsDirectory(), style.ModelFile) : System.IO.Path.Combine(_modelsDirectory, style.ModelFile);
    }

    public bool IsAvailable(string styleId)
    {
        return ArtStyles.Find(styleId) is { } style && File.Exists(ModelPath(style));
    }

    private static string KeyOf(NormalizedAsset source, string extra)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{extra}|{CacheVersion}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
    }

    /// <summary>Where the painting at the working size of a photo lives (file version, style, working size and code version in the key).</summary>
    public static string PaintedPath(NormalizedAsset source, string styleId, string cacheDir)
    {
        return System.IO.Path.Combine(cacheDir, "photos-style", KeyOf(source, $"{styleId}|small{StyleBlend.WorkingSide}") + ".png");
    }

    /// <summary>Where the finished picture lives (adds the strength, in steps of 0.05, to the key).</summary>
    public static string FinalPath(NormalizedAsset source, string styleId, double amount, string cacheDir)
    {
        return System.IO.Path.Combine(cacheDir, "photos-style", KeyOf(source, $"{styleId}|final|{(int)Math.Round(StylePolicy.Quantise(amount) * 20)}") + ".png");
    }

    /// <summary>Where the small picker picture of a photo in a style lives.</summary>
    public static string PreviewPath(NormalizedAsset source, string styleId, int side, string cacheDir)
    {
        return System.IO.Path.Combine(cacheDir, "style-preview", KeyOf(source, $"{styleId}|thumb{side}") + ".jpg");
    }

    public async Task<NormalizedAsset> StyleAsync(NormalizedAsset source, string styleId, double amount, string cacheDir, CancellationToken ct)
    {
        amount = StylePolicy.Quantise(amount);
        var style = ArtStyles.Find(styleId) ?? throw new ArgumentException($"Unknown style '{styleId}'.", nameof(styleId));
        if (amount <= 0 || !IsAvailable(styleId))
        {
            return source;
        }

        var output = FinalPath(source, styleId, amount, cacheDir);
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output)!);
        var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
        try
        {
            await Task.Run(
                () =>
                {
                    var full = ImageLoader.Load(source.Path, 8192);
                    var (width, height) = StyleBlend.WorkingSize(full.Width, full.Height);
                    var reduced = full.ResizeArea(width, height);
                    var painted = LoadOrPaint(source, style, reduced, cacheDir, ct);
                    var result = StyleBlend.Compose(full, StyleBlend.ToPlanar(reduced), StyleBlend.ToPlanar(painted), width, height, amount);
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

    public async Task<string> PreviewAsync(string sourcePath, string styleId, int side, string cacheDir, CancellationToken ct)
    {
        var style = ArtStyles.Find(styleId) ?? throw new ArgumentException($"Unknown style '{styleId}'.", nameof(styleId));
        if (!IsAvailable(styleId))
        {
            // the app turns this into «the model is missing, download it in Settings»
            throw new ModelMissingException(style.ModelFile, System.IO.Path.GetDirectoryName(ModelPath(style)) ?? string.Empty, ModelPath(style));
        }

        // the same normalised picture the export and the editor preview start from, so the painting is shared with them
        var source = await PhotoNormalizer.NormalizeAsync(sourcePath, 3840, cacheDir, ct).ConfigureAwait(false);
        var output = PreviewPath(source, styleId, side, cacheDir);
        if (File.Exists(output))
        {
            return output;
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output)!);
        var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
        try
        {
            await Task.Run(
                () =>
                {
                    var full = ImageLoader.Load(source.Path, 8192);
                    var (width, height) = StyleBlend.WorkingSize(full.Width, full.Height);
                    var painted = LoadOrPaint(source, style, full.ResizeArea(width, height), cacheDir, ct);
                    var scale = Math.Min(1.0, (double)side / Math.Max(width, height));
                    var small = scale < 1 ? painted.ResizeArea(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale))) : painted;
                    FaceRestorer.SaveJpeg(small, partial, 88);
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

        return output;
    }

    /// <summary>The painting of the photo at the working size: from the cache or made by the network (one run per photo and style at a time).</summary>
    private RgbImage LoadOrPaint(NormalizedAsset source, ArtStyle style, RgbImage reduced, string cacheDir, CancellationToken ct)
    {
        var path = PaintedPath(source, style.Id, cacheDir);
        var gate = _locks[(int)((uint)StringComparer.Ordinal.GetHashCode(path) % (uint)_locks.Length)];
        gate.Wait(ct);
        try
        {
            if (File.Exists(path))
            {
                return ImageLoader.Load(path, 8192);
            }

            ct.ThrowIfCancellationRequested();
            var painted = Paint(style, reduced);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var partial = Muninn.Core.Processing.CacheFile.TempPath(path);
            FaceRestorer.SavePng(painted, partial);
            File.Move(partial, path, overwrite: true);
            return painted;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Runs the network on a picture (with mirrored padding) and returns the painting at the same size.</summary>
    public RgbImage Paint(ArtStyle style, RgbImage picture)
    {
        var padded = StyleBlend.PadReflect(StyleBlend.ToPlanar(picture), picture.Width, picture.Height, StyleBlend.Padding);
        var pw = picture.Width + (2 * StyleBlend.Padding);
        var ph = picture.Height + (2 * StyleBlend.Padding);
        using var input = OrtValue.CreateTensorValueFromMemory(padded, new long[] { 1, 3, ph, pw });
        using var run = new RunOptions();
        // a full graphics card: the idle models make room, else the style runs on the processor
        var output = Model(style).Run(session =>
        {
            using var result = session.Run(run, new[] { session.InputNames[0] }, new[] { input }, new[] { session.OutputNames[0] });
            return result[0].GetTensorDataAsSpan<float>().ToArray();
        });
        if (output.Length != padded.Length)
        {
            throw new InvalidOperationException($"The style model answered with {output.Length} values for {padded.Length} expected.");
        }

        return StyleBlend.FromPlanar(StyleBlend.CropPadding(output, pw, ph, StyleBlend.Padding), picture.Width, picture.Height);
    }

    private IdleModel<InferenceSession> Model(ArtStyle style)
    {
        return _models.GetOrAdd(style.Id, _ => new IdleModel<InferenceSession>(() => _factory.Create(ModelPath(style)), () => _factory.Create(ModelPath(style), allowGpu: false)));
    }

    /// <summary>True while the network of the style is loaded.</summary>
    internal bool IsLoaded(string styleId)
    {
        return _models.TryGetValue(styleId, out var model) && model.Loaded;
    }

    public void Dispose()
    {
        foreach (var model in _models.Values)
        {
            model.ReleaseIfIdle(TimeSpan.Zero);
        }
    }
}
