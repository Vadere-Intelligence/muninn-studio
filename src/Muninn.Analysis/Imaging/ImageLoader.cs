using System.Diagnostics;
using SkiaSharp;

namespace Muninn.Analysis.Imaging;

/// <summary>
/// Decodes images with SkiaSharp (MIT, fast, JPEG DCT-domain downscale, EXIF orientation).
/// HEIC/HEIF and anything Skia cannot read go through ffmpeg.
/// </summary>
public static class ImageLoader
{
    public static readonly string[] PhotoExtensions =
        { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".heic", ".heif", ".avif", ".tif", ".tiff" };

    private static readonly string[] AllPhotoExtensions = PhotoExtensions.Concat(Muninn.Core.Media.RawDeveloper.Extensions).ToArray();

    public static bool IsPhoto(string path) => AllPhotoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Decode and downscale so the long side is at most <paramref name="maxSide"/>.</summary>
    public static RgbImage Load(string path, int maxSide = 1024)
    {
        path = Muninn.Core.Media.RawDeveloper.Resolve(path);
        if (IsHeif(path))
        {
            // ffmpeg only decodes the first 512x512 tile of iPhone HEICs; libheif's heif-convert gives the whole picture.
            var viaHeif = TryLoadWithHeifConvert(path, maxSide);
            if (viaHeif != null)
            {
                return viaHeif;
            }
        }

        try
        {
            using var codec = SKCodec.Create(path);
            if (codec != null)
            {
                return LoadFromCodec(codec, maxSide);
            }
        }
        catch (Exception) when (!Directory.Exists(path))
        {
            // fall through to ffmpeg
        }

        return LoadWithFfmpeg(path, maxSide);
    }

    private static bool IsHeif(string path) => Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif" or ".hif" or ".avif";

    private static RgbImage? TryLoadWithHeifConvert(string path, int maxSide)
    {
        var tmpDir = Path.Combine(Pipeline.AnalysisCache.DefaultDirectory(), "tmp");
        Directory.CreateDirectory(tmpDir);
        var tmpPrefix = Guid.NewGuid().ToString("N");
        var tmp = Path.Combine(tmpDir, tmpPrefix + ".jpg");
        try
        {
            var psi = new ProcessStartInfo("heif-convert") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-q", "90", path, tmp })
            {
                psi.ArgumentList.Add(a);
            }

            using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi);
            if (proc == null)
            {
                return null;
            }

            proc.StandardOutput.ReadToEndAsync();
            proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();
            // Files with several top-level images (e.g. spatial photos) are written as name-1.jpg, name-2.jpg ...: keep the largest.
            var produced = Directory.GetFiles(tmpDir, Path.GetFileNameWithoutExtension(tmp) + "*.jpg");
            if (proc.ExitCode != 0 || produced.Length == 0)
            {
                return null;
            }

            tmp = produced.OrderByDescending(f => new FileInfo(f).Length).First();
            using var codec = SKCodec.Create(tmp);
            return codec == null ? null : LoadFromCodec(codec, maxSide);
        }
        catch (Exception)
        {
            return null; // heif-convert not installed or failed: fall back to ffmpeg
        }
        finally
        {
            foreach (var f in Directory.GetFiles(tmpDir, tmpPrefix + "*.jpg"))
            {
                try
                {
                    File.Delete(f);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static RgbImage LoadFromCodec(SKCodec codec, int maxSide)
    {
        var origin = codec.EncodedOrigin;
        var info = codec.Info;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var origW = swap ? info.Height : info.Width;
        var origH = swap ? info.Width : info.Height;

        // JPEG supports 1/2, 1/4, 1/8 decoding scales; pick the smallest that still has >= maxSide on the long side.
        var scale = 1.0f;
        foreach (var s in new[] { 0.125f, 0.25f, 0.5f })
        {
            if (Math.Max(info.Width, info.Height) * s >= maxSide)
            {
                scale = s;
                break;
            }
        }

        var scaled = scale < 1 ? codec.GetScaledDimensions(scale) : new SKSizeI(info.Width, info.Height);
        var decodeInfo = new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bmp = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, bmp.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException($"Skia could not decode image: {result}");
        }

        var oriented = ApplyOrigin(bmp, origin);
        try
        {
            return ToRgb(oriented, maxSide, origW, origH);
        }
        finally
        {
            if (!ReferenceEquals(oriented, bmp))
            {
                oriented.Dispose();
            }
        }
    }

    private static SKBitmap ApplyOrigin(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return src;
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? src.Height : src.Width;
        var h = swap ? src.Width : src.Height;
        var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(dst);
        var m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, src.Width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, src.Width, 0, -1, src.Height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, src.Height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, src.Height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, src.Height, -1, 0, src.Width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, src.Width, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        canvas.SetMatrix(m);
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }

    private static RgbImage ToRgb(SKBitmap bmp, int maxSide, int origW, int origH)
    {
        var w = bmp.Width;
        var h = bmp.Height;
        SKBitmap? resized = null;
        try
        {
            var src = bmp;
            var longSide = Math.Max(w, h);
            if (longSide > maxSide)
            {
                var k = (float)maxSide / longSide;
                var nw = Math.Max(1, (int)Math.Round(w * k));
                var nh = Math.Max(1, (int)Math.Round(h * k));
                resized = bmp.Resize(new SKImageInfo(nw, nh, SKColorType.Rgba8888, SKAlphaType.Unpremul), SKSamplingOptions.Default);
                if (resized != null)
                {
                    src = resized;
                    w = nw;
                    h = nh;
                }
            }

            var px = src.GetPixelSpan();
            var rgb = new byte[w * h * 3];
            for (int i = 0, o = 0; i < w * h; i++, o += 3)
            {
                rgb[o] = px[i * 4];
                rgb[o + 1] = px[i * 4 + 1];
                rgb[o + 2] = px[i * 4 + 2];
            }

            return new RgbImage(w, h, rgb) { OriginalWidth = origW, OriginalHeight = origH };
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private static RgbImage LoadWithFfmpeg(string path, int maxSide)
    {
        // Output a PNG that Skia can read; ffmpeg applies the rotation itself for HEIC.
        var psi = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[]
                 {
                     "-v", "error", "-i", path, "-map", "0:v:0", "-frames:v", "1",
                     "-vf", $"scale='min({maxSide},iw)':-2", "-f", "image2pipe", "-c:v", "png", "-",
                 })
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffmpeg not available");
        using var ms = new MemoryStream();
        var err = proc.StandardError.ReadToEndAsync();
        proc.StandardOutput.BaseStream.CopyTo(ms);
        proc.WaitForExit();
        if (ms.Length == 0)
        {
            throw new InvalidDataException($"Cannot decode '{path}': {err.Result.Trim()}");
        }

        ms.Position = 0;
        using var bmp = SKBitmap.Decode(ms) ?? throw new InvalidDataException("Cannot decode ffmpeg PNG.");
        using var rgba = bmp.Copy(SKColorType.Rgba8888) ?? throw new InvalidDataException("Colour conversion failed.");
        return ToRgb(rgba, maxSide, rgba.Width, rgba.Height);
    }

    /// <summary>Encode an <see cref="RgbImage"/> as JPEG bytes (used for report thumbnails).</summary>
    public static byte[] EncodeJpeg(RgbImage image, int quality = 80)
    {
        using var bmp = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var span = bmp.GetPixelSpan();
        for (int i = 0, p = 0; i < image.Width * image.Height; i++, p += 3)
        {
            span[i * 4] = image.Data[p];
            span[i * 4 + 1] = image.Data[p + 1];
            span[i * 4 + 2] = image.Data[p + 2];
            span[i * 4 + 3] = 255;
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }
}
