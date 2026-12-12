using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using SkiaSharp;

namespace Muninn.Analysis.Enhance;

/// <summary>
/// Restoration of old and blurry portraits. Faces are found with YuNet, aligned to the FFHQ 512 template (similarity transform of the 5 landmarks),
/// restored by GFPGAN v1.4 (Apache-2.0, ONNX, GPU through ONNX Runtime CUDA when available) and pasted back through a soft mask.
/// Dust and scratches are removed beforehand with a classic filter. Results are cached on disk by file version, settings and model version.
/// </summary>
public sealed class FaceRestorer : IPhotoRestorer, IDisposable
{
    public const string ModelFile = "gfpgan_v14.onnx";
    private const string CacheVersion = "fr1";

    /// <summary>Faces whose eyes are closer than this (pixels) are left alone: there is nothing for the model to work with.</summary>
    public const double MinEyeDistance = 12;

    private readonly OnnxRuntimeFactory _factory;
    private readonly object _gate = new();
    private readonly IdleModel<InferenceSession> _model;
    private FaceService? _faces;

    public FaceRestorer(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public bool Available => ModelLocator.HasModel(ModelFile) && ModelLocator.HasModel("yunet.onnx") && ModelLocator.HasModel("sface.onnx");

    /// <summary>Where the result of a step lives: the key holds the file version, the step, its settings and the code version.</summary>
    public static string CachePath(NormalizedAsset source, string step, string settings, string cacheDir)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{step}|{settings}|{CacheVersion}";
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "photos-" + step, key + ".png");
    }

    public static string AmountKey(double amount)
    {
        return Math.Round(Math.Clamp(amount, 0, 1) * 20).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public Task<NormalizedAsset> CleanAsync(NormalizedAsset source, string cacheDir, CancellationToken ct)
    {
        var output = CachePath(source, "clean", string.Empty, cacheDir);
        return CachedAsync(source, output, () =>
        {
            ct.ThrowIfCancellationRequested();
            var (cleaned, replaced) = DustCleaner.Clean(ImageLoader.Load(source.Path, 8192));
            return replaced == 0 ? null : cleaned;
        }, ct);
    }

    public Task<NormalizedAsset> RestoreFacesAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
    {
        var output = CachePath(source, "faces", AmountKey(amount), cacheDir);
        return CachedAsync(source, output, () =>
        {
            var (restored, count) = RestoreImage(ImageLoader.Load(source.Path, 8192), amount, ct);
            return count == 0 ? null : restored;
        }, ct);
    }

    /// <summary>Runs <paramref name="work"/> unless the result is cached. A null result (nothing to change) is remembered with an empty marker file.</summary>
    private static async Task<NormalizedAsset> CachedAsync(NormalizedAsset source, string output, Func<RgbImage?> work, CancellationToken ct)
    {
        var marker = output + ".same";
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        if (File.Exists(marker))
        {
            return source;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var result = await Task.Run(work, ct).ConfigureAwait(false);
        if (result is null)
        {
            File.WriteAllBytes(marker, Array.Empty<byte>());
            return source;
        }

        var partial = output + "." + Guid.NewGuid().ToString("N")[..8] + ".part.png";
        try
        {
            SavePng(result, partial);
            File.Move(partial, output, overwrite: true);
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

    public static void SavePng(RgbImage image, string path)
    {
        var rgba = new byte[image.Width * image.Height * 4];
        for (int i = 0, s = 0, d = 0; i < image.Width * image.Height; i++, s += 3, d += 4)
        {
            rgba[d] = image.Data[s];
            rgba[d + 1] = image.Data[s + 1];
            rgba[d + 2] = image.Data[s + 2];
            rgba[d + 3] = 255;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var snapshot = SKImage.FromBitmap(bitmap);
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        encoded.SaveTo(file);
    }

    public static void SaveJpeg(RgbImage image, string path, int quality = 90)
    {
        var rgba = new byte[image.Width * image.Height * 4];
        for (int i = 0, s = 0, d = 0; i < image.Width * image.Height; i++, s += 3, d += 4)
        {
            rgba[d] = image.Data[s];
            rgba[d + 1] = image.Data[s + 1];
            rgba[d + 2] = image.Data[s + 2];
            rgba[d + 3] = 255;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var snapshot = SKImage.FromBitmap(bitmap);
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, quality);
        using var file = File.Create(path);
        encoded.SaveTo(file);
    }

    private FaceService Faces()
    {
        lock (_gate)
        {
            return _faces ??= new FaceService(_factory);
        }
    }

    /// <summary>Faces found by YuNet in the picture (normalised coordinates).</summary>
    public List<DetectedFace> DetectFaces(RgbImage image)
    {
        return Faces().Detect(image);
    }

    /// <summary>The whole pipeline on an image in memory: returns the restored copy and how many faces were restored.</summary>
    public (RgbImage Image, int Faces) RestoreImage(RgbImage image, double amount, CancellationToken ct = default)
    {
        var data = (byte[])image.Data.Clone();
        var count = 0;
        foreach (var face in DetectFaces(image))
        {
            ct.ThrowIfCancellationRequested();
            var landmarks = new double[10];
            for (var i = 0; i < 5; i++)
            {
                landmarks[2 * i] = face.Landmarks[2 * i] * image.Width;
                landmarks[(2 * i) + 1] = face.Landmarks[(2 * i) + 1] * image.Height;
            }

            if (FaceAlignment.EyeDistance(landmarks) < MinEyeDistance)
            {
                continue;
            }

            var toCrop = FaceAlignment.ToCrop(landmarks);
            var crop = SampleCrop(image, toCrop);
            var restored = Infer(crop);
            Paste(data, image.Width, image.Height, toCrop, restored, Math.Clamp(amount, 0, 1));
            count++;
        }

        return (new RgbImage(image.Width, image.Height, data) { OriginalWidth = image.OriginalWidth, OriginalHeight = image.OriginalHeight }, count);
    }

    /// <summary>The 512x512 aligned crop as planar float RGB in -1..1 (what the network takes).</summary>
    private static float[] SampleCrop(RgbImage image, Similarity toCrop)
    {
        var size = FaceAlignment.CropSize;
        var back = toCrop.Inverse();
        var source = image;
        var scale = toCrop.Scale;
        double ox = 0, oy = 0, fx = 1, fy = 1;
        if (scale < 0.7)
        {
            // The face is bigger than the crop: average the pixels first so the sampling does not alias.
            var corners = new[] { back.Apply(0, 0), back.Apply(size, 0), back.Apply(0, size), back.Apply(size, size) };
            var x0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.X)) - 2);
            var y0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.Y)) - 2);
            var x1 = Math.Min(image.Width, (int)Math.Ceiling(corners.Max(c => c.X)) + 2);
            var y1 = Math.Min(image.Height, (int)Math.Ceiling(corners.Max(c => c.Y)) + 2);
            var region = image.Crop(x0, y0, Math.Max(2, x1 - x0), Math.Max(2, y1 - y0));
            var nw = Math.Max(2, (int)Math.Round(region.Width * scale));
            var nh = Math.Max(2, (int)Math.Round(region.Height * scale));
            if (nw < region.Width && nh < region.Height)
            {
                source = region.ResizeArea(nw, nh);
                ox = x0;
                oy = y0;
                fx = (double)nw / region.Width;
                fy = (double)nh / region.Height;
            }
        }

        var plane = size * size;
        var result = new float[3 * plane];
        for (var v = 0; v < size; v++)
        {
            for (var u = 0; u < size; u++)
            {
                var (x, y) = back.Apply(u + 0.5, v + 0.5);
                var sx = (((x - ox) * fx) - 0.5);
                var sy = (((y - oy) * fy) - 0.5);
                var (r, g, b) = Bilinear(source.Data, source.Width, source.Height, sx, sy);
                var o = (v * size) + u;
                result[o] = (float)(((r / 255) - 0.5) / 0.5);
                result[plane + o] = (float)(((g / 255) - 0.5) / 0.5);
                result[(2 * plane) + o] = (float)(((b / 255) - 0.5) / 0.5);
            }
        }

        return result;
    }

    private float[] Infer(float[] crop)
    {
        var size = FaceAlignment.CropSize;
        using var input = OrtValue.CreateTensorValueFromMemory(crop, new long[] { 1, 3, size, size });
        using var run = new RunOptions();
        // a full graphics card: the idle models make room, else GFPGAN runs on the processor
        return _model.Run(session =>
        {
            using var result = session.Run(run, new[] { "face" }, new[] { input }, new[] { "restored" });
            return result[0].GetTensorDataAsSpan<float>().ToArray();
        });
    }

    /// <summary>Blends the restored crop (planar, -1..1) into the picture through the soft mask.</summary>
    private static void Paste(byte[] data, int width, int height, Similarity toCrop, float[] restored, double amount)
    {
        var size = FaceAlignment.CropSize;
        var back = toCrop.Inverse();
        var corners = new[] { back.Apply(0, 0), back.Apply(size, 0), back.Apply(0, size), back.Apply(size, size) };
        var x0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.X)));
        var y0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.Y)));
        var x1 = Math.Min(width - 1, (int)Math.Ceiling(corners.Max(c => c.X)));
        var y1 = Math.Min(height - 1, (int)Math.Ceiling(corners.Max(c => c.Y)));
        var scale = toCrop.Scale;
        // Each photo pixel covers (1 / scale) crop pixels per side: average a few taps so a big restored face shrinks without aliasing.
        var taps = Math.Clamp((int)Math.Ceiling(scale), 1, 6);
        var plane = size * size;
        Parallel.For(y0, y1 + 1, y =>
        {
            for (var x = x0; x <= x1; x++)
            {
                double weight = 0;
                double r = 0, g = 0, b = 0;
                for (var ty = 0; ty < taps; ty++)
                {
                    for (var tx = 0; tx < taps; tx++)
                    {
                        var (u, v) = toCrop.Apply(x + ((tx + 0.5) / taps), y + ((ty + 0.5) / taps));
                        if (u < 0 || v < 0 || u > size - 1 || v > size - 1)
                        {
                            continue;
                        }

                        var m = FaceAlignment.MaskWeight(u, v);
                        if (m <= 0)
                        {
                            continue;
                        }

                        var (pr, pg, pb) = BilinearPlanar(restored, plane, size, Math.Max(0, u - 0.5), Math.Max(0, v - 0.5));
                        weight += m;
                        r += pr * m;
                        g += pg * m;
                        b += pb * m;
                    }
                }

                if (weight <= 0)
                {
                    continue;
                }

                var alpha = weight / (taps * taps) * amount;
                var i = ((y * width) + x) * 3;
                data[i] = Blend(data[i], r / weight, alpha);
                data[i + 1] = Blend(data[i + 1], g / weight, alpha);
                data[i + 2] = Blend(data[i + 2], b / weight, alpha);
            }
        });
    }

    private static byte Blend(byte original, double restoredUnit, double alpha)
    {
        var restored = Math.Clamp((restoredUnit + 1) * 127.5, 0, 255);
        return (byte)Math.Clamp((original * (1 - alpha)) + (restored * alpha) + 0.5, 0, 255);
    }

    private static (double R, double G, double B) BilinearPlanar(float[] planar, int plane, int size, double x, double y)
    {
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, size - 1);
        var y1 = Math.Min(y0 + 1, size - 1);
        var wx = x - x0;
        var wy = y - y0;
        var result = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var o = c * plane;
            var top = (planar[o + (y0 * size) + x0] * (1 - wx)) + (planar[o + (y0 * size) + x1] * wx);
            var bottom = (planar[o + (y1 * size) + x0] * (1 - wx)) + (planar[o + (y1 * size) + x1] * wx);
            result[c] = (top * (1 - wy)) + (bottom * wy);
        }

        return (result[0], result[1], result[2]);
    }

    private static (double R, double G, double B) Bilinear(byte[] data, int width, int height, double x, double y)
    {
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var wx = x - x0;
        var wy = y - y0;
        var result = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var top = (data[(((y0 * width) + x0) * 3) + c] * (1 - wx)) + (data[(((y0 * width) + x1) * 3) + c] * wx);
            var bottom = (data[(((y1 * width) + x0) * 3) + c] * (1 - wx)) + (data[(((y1 * width) + x1) * 3) + c] * wx);
            result[c] = (top * (1 - wy)) + (bottom * wy);
        }

        return (result[0], result[1], result[2]);
    }

    public void Dispose()
    {
        _model.ReleaseIfIdle(TimeSpan.Zero);
        _faces?.Dispose();
    }
}
