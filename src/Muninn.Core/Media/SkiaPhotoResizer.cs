using SkiaSharp;

namespace Muninn.Core.Media;

/// <summary>
/// In-process downscale of ordinary photos (JPEG, PNG, WebP...) for the editor proxies and the export intermediates: the JPEG decoder
/// itself shrinks by 1/2, 1/4 or 1/8 while decoding (a 48 MP photo becomes a 6 MP bitmap before a single pixel is resized), the EXIF
/// orientation is applied here and no process is started. HEIC and anything Skia cannot read keep going through ffmpeg / libheif.
/// The picture is converted to sRGB while it is decoded: a Display P3 photo of a phone or an Adobe RGB photo of a camera keeps its colours, because
/// the renderer reads the normalised file as sRGB (<c>colorSpaceConversion: 'none'</c>, the same in the preview and the export).
/// </summary>
public static class SkiaPhotoResizer
{
    private static readonly SKColorSpace Srgb = SKColorSpace.CreateSrgb();

    /// <summary>Extensions the fast path accepts.</summary>
    public static bool CanHandle(string path)
    {
        return System.IO.Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif";
    }

    /// <summary>
    /// Writes the upright picture, with its long side limited to each size in <paramref name="targets"/> (never enlarged), as JPEG or PNG.
    /// One decode serves every target. Returns false when the file cannot be decoded (the caller falls back to ffmpeg).
    /// </summary>
    public static bool TryWrite(string source, IReadOnlyList<(int MaxSide, string Output)> targets, bool jpeg, int jpegQuality = 86)
    {
        // outside the try: false would send it to ffmpeg, which would open it
        PictureSize.Require(source);
        try
        {
            // Read the bytes up front: SKCodec.Create(path) can keep the file open on Windows, which blocks deleting it.
            using var bytes = SKData.CreateCopy(File.ReadAllBytes(source));
            using var codec = SKCodec.Create(bytes);
            if (codec is null)
            {
                return false;
            }

            var info = codec.Info;
            var origin = codec.EncodedOrigin;
            var largest = targets.Max(t => t.MaxSide);

            // the smallest JPEG decoding scale that still has >= the largest wanted side on the long side
            var scale = 1.0f;
            if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
            {
                foreach (var s in new[] { 0.125f, 0.25f, 0.5f })
                {
                    if (Math.Max(info.Width, info.Height) * s >= largest)
                    {
                        scale = s;
                        break;
                    }
                }
            }

            var scaled = scale < 1 ? codec.GetScaledDimensions(scale) : new SKSizeI(info.Width, info.Height);
            // the decode converts from the file's own colour profile (none = sRGB) to sRGB
            using var decoded = new SKBitmap(new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb));
            var result = codec.GetPixels(decoded.Info, decoded.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                return false;
            }

            using var rotated = Orient(decoded, origin);
            var upright = rotated ?? decoded;
            foreach (var (maxSide, output) in targets.OrderByDescending(t => t.MaxSide))
            {
                using var resized = Fit(upright, maxSide);
                var sized = resized ?? upright;
                using var pixels = sized.PeekPixels();
                using var data = jpeg
                    ? pixels.Encode(new SKJpegEncoderOptions(jpegQuality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore))
                    : pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));
                if (data is null)
                {
                    return false;
                }

                var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
                try
                {
                    using (var fs = File.Create(partial))
                    {
                        data.SaveTo(fs);
                    }

                    Muninn.Core.Processing.CacheFile.Commit(partial, output);
                }
                finally
                {
                    Muninn.Core.Processing.CacheFile.DeleteQuietly(partial);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>The picture shrunk to the long side, or null when it already fits (the caller then uses the source itself, no copy).</summary>
    private static SKBitmap? Fit(SKBitmap src, int maxSide)
    {
        var longSide = Math.Max(src.Width, src.Height);
        if (longSide <= maxSide)
        {
            return null;
        }

        var k = (double)maxSide / longSide;
        var w = Math.Max(1, (int)Math.Round(src.Width * k));
        var h = Math.Max(1, (int)Math.Round(src.Height * k));
        // a cubic filter from the (already shrunk) decode: sharp enough for 1:1 viewing, no aliasing
        return src.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb), new SKSamplingOptions(SKCubicResampler.Mitchell))
            ?? throw new InvalidOperationException("Resize failed");
    }

    /// <summary>The picture turned upright, or null when it already is (no copy).</summary>
    private static SKBitmap? Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(new SKImageInfo(swap ? src.Height : src.Width, swap ? src.Width : src.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb));
        using var canvas = new SKCanvas(dst);
        canvas.SetMatrix(origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, src.Width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, src.Width, 0, -1, src.Height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, src.Height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, src.Height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, src.Height, -1, 0, src.Width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, src.Width, 0, 0, 1),
            _ => SKMatrix.Identity,
        });
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }
}
