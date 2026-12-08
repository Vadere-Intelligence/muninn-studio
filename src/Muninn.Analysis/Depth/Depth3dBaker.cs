using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Analysis.Depth;

/// <summary>
/// «Foto en 3D»: bakes the depth map (Depth Anything V2 Small) and the background behind the foreground (LaMa, see <see cref="Depth3dLayers"/>) of a photo. Everything is cached
/// under <c>photos-depth3d</c> by the file's version: the model's raw depth apart (so the cheap facts the director reads and the bake share one run of the model), the facts, and
/// the two PNG layers by how the band was filled (so installing the inpainting model later bakes again, nothing else does). Writes go through <see cref="CacheFile"/>.
/// </summary>
public sealed class Depth3dBaker : IPhotoDepth3d
{
    private const string Version = "d3g";

    /// <summary>Long side of the layers (and of the picture the layers are made from).</summary>
    public const int LayerSide = 1024;

    /// <summary>Long side of the picture the facts are measured on (the director's pass: cheap).</summary>
    public const int FactsSide = 512;

    private readonly DepthAnythingRunner _depth;
    private readonly IInpainter? _inpainter;
    private readonly bool _fillModelRequired;

    /// <param name="inpainter">The engine that fills the uncovered band. Null: LaMa when its model is installed, a plain edge stretch otherwise.</param>
    public Depth3dBaker(DepthAnythingRunner? depth = null, IInpainter? inpainter = null)
    {
        _depth = depth ?? new DepthAnythingRunner();
        _fillModelRequired = inpainter is null;
        _inpainter = inpainter ?? new LamaInpainter();
    }

    public bool Available => DepthAnythingRunner.ModelInstalled;

    public bool FillAvailable => !_fillModelRequired || LamaInpainter.ModelInstalled;

    /// <summary>Where the model runs.</summary>
    public string Device => _depth.Device;

    private static string KeyOf(string sourcePath)
    {
        var info = new FileInfo(sourcePath);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{Version}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
    }

    private static string Dir(string cacheDir) => Path.Combine(cacheDir, "photos-depth3d");

    /// <summary>Where the PNG layers of a photo are, for the way the band is filled.</summary>
    public static (string Depth, string Background, string Marker) Paths(string sourcePath, string cacheDir, string fill)
    {
        var stem = Path.Combine(Dir(cacheDir), $"{KeyOf(sourcePath)}.{fill}");
        return (stem + ".depth.png", stem + ".bg.png", stem + ".json");
    }

    public async Task<Depth3dFacts?> AnalyseAsync(string sourcePath, string cacheDir, CancellationToken ct)
    {
        if (!Available || !File.Exists(sourcePath))
        {
            return null;
        }

        var factsPath = Path.Combine(Dir(cacheDir), KeyOf(sourcePath) + ".facts.json");
        if (File.Exists(factsPath))
        {
            try
            {
                return JsonSerializer.Deserialize<Depth3dFacts>(await File.ReadAllTextAsync(factsPath, ct).ConfigureAwait(false));
            }
            catch (JsonException)
            {
                // damaged entry: measured again below
            }
        }

        return await CacheFile.SingleFlightAsync(
            "depth3d-facts|" + factsPath,
            token => Task.Run(
                () =>
                {
                    var image = ImageLoader.Load(sourcePath, FactsSide);
                    var (depth, w, h, contrast) = RawDepth(sourcePath, cacheDir, image, token);
                    var (_, facts, _) = Depth3dLayers.Refine(image, depth, w, h, contrast);
                    WriteText(factsPath, JsonSerializer.Serialize(facts));
                    return (Depth3dFacts?)facts;
                },
                token),
            ct).ConfigureAwait(false);
    }

    public async Task<Depth3dBake> BakeAsync(string sourcePath, string cacheDir, CancellationToken ct)
    {
        if (!Available)
        {
            _ = ModelLocator.Model(DepthAnythingRunner.ModelFile);
        }

        var useLama = FillAvailable;
        var fill = useLama ? Depth3dLayers.FillLama : Depth3dLayers.FillStretch;
        var (depthPath, backgroundPath, markerPath) = Paths(sourcePath, cacheDir, fill);
        if (ReadBake(depthPath, backgroundPath, markerPath) is { } cached)
        {
            return cached;
        }

        return await CacheFile.SingleFlightAsync(
            "depth3d-bake|" + markerPath,
            token => Task.Run(
                () =>
                {
                    if (ReadBake(depthPath, backgroundPath, markerPath) is { } again)
                    {
                        return again;
                    }

                    Directory.CreateDirectory(Dir(cacheDir));
                    var image = ImageLoader.Load(sourcePath, LayerSide);
                    var (depth, dw, dh, contrast) = RawDepth(sourcePath, cacheDir, image, token);
                    var layers = Depth3dLayers.Build(image, depth, dw, dh, contrast, useLama ? _inpainter : null, token);
                    var partDepth = CacheFile.TempPath(depthPath);
                    var partBackground = CacheFile.TempPath(backgroundPath);
                    var partMarker = CacheFile.TempPath(markerPath);
                    try
                    {
                        SavePng(layers.Depth, layers.Width, layers.Height, partDepth, opaque: true);
                        SavePng(layers.Background, layers.BackgroundWidth, layers.BackgroundHeight, partBackground, opaque: false);
                        File.WriteAllText(partMarker, JsonSerializer.Serialize(new Marker(layers.Fill, layers.Layered, layers.Facts)));
                        CacheFile.Commit(partDepth, depthPath);
                        CacheFile.Commit(partBackground, backgroundPath);
                        CacheFile.Commit(partMarker, markerPath);
                    }
                    finally
                    {
                        CacheFile.DeleteQuietly(partDepth);
                        CacheFile.DeleteQuietly(partBackground);
                        CacheFile.DeleteQuietly(partMarker);
                    }

                    return ReadBake(depthPath, backgroundPath, markerPath) ?? throw new IOException("The 3D layers could not be written.");
                },
                token),
            ct).ConfigureAwait(false);
    }

    private sealed record Marker(string Fill, bool Layered, Depth3dFacts Facts);

    private static Depth3dBake? ReadBake(string depthPath, string backgroundPath, string markerPath)
    {
        if (!File.Exists(markerPath) || !File.Exists(depthPath) || !File.Exists(backgroundPath))
        {
            return null;
        }

        try
        {
            var marker = JsonSerializer.Deserialize<Marker>(File.ReadAllText(markerPath));
            return marker is null ? null : new Depth3dBake(PhotoNormalizer.ReadPngSize(backgroundPath), PhotoNormalizer.ReadPngSize(depthPath), marker.Fill, marker.Facts);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    /// <summary>The stretched depth of a photo (cached raw: one run of the model per file version), with the contrast of the raw output.</summary>
    private (float[] Depth, int Width, int Height, double Contrast) RawDepth(string sourcePath, string cacheDir, RgbImage image, CancellationToken ct)
    {
        var (w, h) = DepthAnythingRunner.WorkingSize(image.Width, image.Height);
        var rawPath = Path.Combine(Dir(cacheDir), $"{KeyOf(sourcePath)}.{w}x{h}.depth");
        float[]? raw = null;
        if (File.Exists(rawPath))
        {
            try
            {
                var bytes = File.ReadAllBytes(rawPath);
                if (bytes.Length == w * h * sizeof(float))
                {
                    raw = new float[w * h];
                    Buffer.BlockCopy(bytes, 0, raw, 0, bytes.Length);
                }
            }
            catch (IOException)
            {
                raw = null;
            }
        }

        if (raw is null)
        {
            raw = _depth.Run(image, ct).Raw;
            Directory.CreateDirectory(Dir(cacheDir));
            var partial = CacheFile.TempPath(rawPath);
            try
            {
                var bytes = new byte[raw.Length * sizeof(float)];
                Buffer.BlockCopy(raw, 0, bytes, 0, bytes.Length);
                File.WriteAllBytes(partial, bytes);
                CacheFile.Commit(partial, rawPath);
            }
            finally
            {
                CacheFile.DeleteQuietly(partial);
            }
        }

        var (depth, contrast) = DepthMaps.Normalise(raw);
        return (depth, w, h, contrast);
    }

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = CacheFile.TempPath(path);
        try
        {
            File.WriteAllText(partial, text);
            CacheFile.Commit(partial, path);
        }
        finally
        {
            CacheFile.DeleteQuietly(partial);
        }
    }

    /// <summary>RGBA bytes to a PNG without premultiplying (the colours of transparent pixels are kept).</summary>
    public static void SavePng(byte[] rgba, int width, int height, string path, bool opaque)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var snapshot = SKImage.FromBitmap(bitmap);
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        encoded.SaveTo(file);
    }
}
