using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Analysis.Erase;

/// <summary>
/// "Borrar objetos": takes the removals of a clip out of a normalised photo with LaMa through the <see cref="EraseEngine"/>. The result is a PNG
/// in <c>photos-erase</c>, keyed by the photo file, its size and the removals (masks, growth, algorithm version), so the editor preview, the
/// thumbnails and the export share it.
/// </summary>
public sealed class LamaEraser : IPhotoEraser
{
    private readonly IInpainter _inpainter;
    private readonly bool _modelRequired;
    private SdInpainter? _diffusion;

    public LamaEraser(IInpainter? inpainter = null)
    {
        _inpainter = inpainter ?? new LamaInpainter();
        _modelRequired = inpainter is null;
    }

    public bool HighQualityAvailable => _modelRequired && SdInpainter.ModelsInstalled;

    public bool Available => !_modelRequired || LamaInpainter.ModelInstalled;

    public static string CachePath(NormalizedAsset source, IReadOnlyList<EraseOp> removals, string cacheDir)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{ErasePolicy.Key(removals)}";
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "photos-erase", key + ".png");
    }

    /// <summary>The growth of one removal in pixels of a 1024 px long side: its own, or (when none was chosen) proportional to the size of the object.</summary>
    public static double GrowFor(EraseOp op, byte[] grid)
    {
        if (op.Grow is { } own)
        {
            return double.IsFinite(own) ? Math.Clamp(own, 0, ErasePolicy.MaxGrow) : ErasePolicy.DefaultGrow;
        }

        if (MaskOps.Bounds(grid, op.MaskWidth, op.MaskHeight) is not { } box)
        {
            return ErasePolicy.DefaultGrow;
        }

        var longSide = Math.Max(box.X1 - box.X0 + 1, box.Y1 - box.Y0 + 1);
        return ErasePolicy.AutoGrow(longSide * 1024.0 / Math.Max(op.MaskWidth, op.MaskHeight));
    }

    /// <summary>The union of the removals as one mask at the photo's size, every removal grown by its own amount (pixels of a 1024 px long side, scaled).</summary>
    public static byte[] BuildMask(IReadOnlyList<EraseOp> removals, int width, int height)
    {
        var mask = new byte[width * height];
        var scale = Math.Max(width, height) / 1024.0;
        foreach (var op in removals)
        {
            var grid = MaskOps.Decode(op.Mask, op.MaskWidth, op.MaskHeight);
            var sized = MaskOps.Resize(grid, op.MaskWidth, op.MaskHeight, width, height);
            var grown = MaskOps.Dilate(sized, width, height, GrowFor(op, grid) * scale);
            for (var i = 0; i < mask.Length; i++)
            {
                mask[i] |= grown[i];
            }
        }

        return mask;
    }

    public async Task<NormalizedAsset> EraseAsync(NormalizedAsset source, IReadOnlyList<EraseOp> removals, string cacheDir, CancellationToken ct, Action<double>? progress = null)
    {
        if (removals.Count == 0)
        {
            return source;
        }

        var output = CachePath(source, removals, cacheDir);
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
        try
        {
            await Task.Run(
                () =>
                {
                    var image = ImageLoader.Load(source.Path, 16384);
                    var mask = BuildMask(removals, image.Width, image.Height);
                    var grow = removals.Average(r => GrowFor(r, MaskOps.Decode(r.Mask, r.MaskWidth, r.MaskHeight))) * Math.Max(image.Width, image.Height) / 1024.0;
                    var high = removals.FirstOrDefault(ErasePolicy.IsHigh);
                    IInpainter engine = _inpainter;
                    int index = 0, count = 1;
                    var settings = new EraseSettings { GrowPixels = grow };
                    RgbImage result;
                    if (high is not null && HighQualityAvailable)
                    {
                        var diffusion = _diffusion ??= new SdInpainter();
                        engine = diffusion.Variant(high.Seed ?? 0, f => progress?.Invoke(Math.Min(1.0, (index + f) / count)));
                        result = FillWithRoom(diffusion, () => EraseEngine.Fill(image, mask, engine, settings, ct, (i, n) => { index = i; count = n; }));
                    }
                    else
                    {
                        result = EraseEngine.Fill(image, mask, engine, settings, ct, (i, n) => { index = i; count = n; });
                    }

                    SavePng(result, partial);
                },
                ct).ConfigureAwait(false);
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

    /// <summary>
    /// Runs a fill with the diffusion engine, the biggest model Muninn has: the other interactive models that are idle (the selection, LaMa,
    /// upscaling...) give their graphics memory back first, and when the card still runs out the fill is tried once more after freeing everything idle.
    /// The diffusion model itself is kept between variants (it is never freed while it paints: see <see cref="IdleModels"/>).
    /// </summary>
    internal static RgbImage FillWithRoom(IIdleReleasable diffusion, Func<RgbImage> fill)
    {
        IdleModels.ReleaseIdle(TimeSpan.Zero, keep: diffusion);
        try
        {
            return fill();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex))
        {
            IdleModels.ReleaseIdle(TimeSpan.Zero);
            return fill();
        }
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
}
