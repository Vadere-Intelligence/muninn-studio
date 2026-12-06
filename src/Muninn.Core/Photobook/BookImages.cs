using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>Where the renderer gets the pixels of a photo.</summary>
public interface IBookImages
{
    /// <summary>
    /// The upright picture as an sRGB bitmap whose long side is at least <paramref name="minLongSide"/> pixels when the file has that many (it may be bigger:
    /// a JPEG is decoded at 1/2, 1/4 or 1/8 size when that is enough). Null when the file cannot be read.
    /// </summary>
    SKBitmap? Load(BookPhoto photo, int minLongSide);
}

/// <summary>Reads the files of the photos with Skia: turned upright by their EXIF orientation and converted to sRGB. A map can point a photo to another file (a converted copy of a HEIC or RAW).</summary>
public sealed class FileBookImages : IBookImages
{
    private readonly IReadOnlyDictionary<string, string>? _paths;

    public FileBookImages(IReadOnlyDictionary<string, string>? paths = null)
    {
        _paths = paths;
    }

    public SKBitmap? Load(BookPhoto photo, int minLongSide)
    {
        var path = _paths is not null && _paths.TryGetValue(photo.Id, out var mapped) ? mapped : photo.Path;
        return Decode(path, minLongSide);
    }

    public static SKBitmap? Decode(string path, int minLongSide)
    {
        try
        {
            // the file is mapped, not read into memory twice
            using var data = SKData.Create(path);
            using var codec = data is null ? null : SKCodec.Create(data);
            if (codec is null)
            {
                return null;
            }

            var info = codec.Info;
            var origin = codec.EncodedOrigin;
            var scale = 1.0f;
            if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
            {
                foreach (var s in new[] { 0.125f, 0.25f, 0.5f })
                {
                    if (Math.Max(info.Width, info.Height) * s >= minLongSide)
                    {
                        scale = s;
                        break;
                    }
                }
            }

            var size = scale < 1 ? codec.GetScaledDimensions(scale) : new SKSizeI(info.Width, info.Height);
            var target = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
            // a picture too big for the memory left is «cannot be read» (a grey slot and a warning), never a failed export
            var bitmap = new SKBitmap();
            if (!bitmap.TryAllocPixels(target))
            {
                bitmap.Dispose();
                return null;
            }

            var result = codec.GetPixels(target, bitmap.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                bitmap.Dispose();
                return null;
            }

            if (origin == SKEncodedOrigin.TopLeft)
            {
                return bitmap;
            }

            var turned = Orient(bitmap, origin);
            bitmap.Dispose();
            return turned;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        using var canvas = new SKCanvas(result);
        var m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, w, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, h, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        canvas.SetMatrix(m);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}

/// <summary>The colour adjustments of a clip's look as one Skia colour matrix (exposure, brightness, contrast, saturation, vibrance, warmth, tint).</summary>
public static class BookLookFilter
{
    public static SKColorFilter? Create(BookLook? look)
    {
        if (look is null || look.IsNeutral)
        {
            return null;
        }

        // a 4x5 matrix in the 0..1 range, applied in this order
        var m = Identity();
        m = Mul(Gain(Math.Pow(2, look.Exposure)), m);
        m = Mul(Offset(look.Brightness * 0.2), m);
        if (look.Contrast != 0)
        {
            var k = 1 + (look.Contrast * 0.6);
            m = Mul(Scale(k, 0.5 - (0.5 * k)), m);
        }

        var saturation = 1 + look.Saturation + (look.Vibrance * 0.5);
        if (Math.Abs(saturation - 1) > 1e-6)
        {
            m = Mul(Saturate(Math.Max(0, saturation)), m);
        }

        if (look.Warmth != 0 || look.Tint != 0)
        {
            m = Mul(Channels(1 + (0.14 * look.Warmth), 1 - (0.06 * look.Tint), 1 - (0.14 * look.Warmth)), m);
        }

        return SKColorFilter.CreateColorMatrix(m);
    }

    private static float[] Identity()
    {
        return new float[] { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0 };
    }

    private static float[] Gain(double g)
    {
        return Channels(g, g, g);
    }

    private static float[] Channels(double r, double g, double b)
    {
        return new float[] { (float)r, 0, 0, 0, 0, 0, (float)g, 0, 0, 0, 0, 0, (float)b, 0, 0, 0, 0, 0, 1, 0 };
    }

    private static float[] Offset(double o)
    {
        return new float[] { 1, 0, 0, 0, (float)o, 0, 1, 0, 0, (float)o, 0, 0, 1, 0, (float)o, 0, 0, 0, 1, 0 };
    }

    private static float[] Scale(double k, double offset)
    {
        return new float[] { (float)k, 0, 0, 0, (float)offset, 0, (float)k, 0, 0, (float)offset, 0, 0, (float)k, 0, (float)offset, 0, 0, 0, 1, 0 };
    }

    private static float[] Saturate(double s)
    {
        const double r = 0.2126, g = 0.7152, b = 0.0722;
        var a = (1 - s) * r;
        var c = (1 - s) * g;
        var d = (1 - s) * b;
        return new float[]
        {
            (float)(a + s), (float)c, (float)d, 0, 0,
            (float)a, (float)(c + s), (float)d, 0, 0,
            (float)a, (float)c, (float)(d + s), 0, 0,
            0, 0, 0, 1, 0,
        };
    }

    /// <summary>The matrix that does <paramref name="a"/> after <paramref name="b"/>.</summary>
    private static float[] Mul(float[] a, float[] b)
    {
        var r = new float[20];
        for (var row = 0; row < 4; row++)
        {
            for (var col = 0; col < 5; col++)
            {
                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    sum += a[(row * 5) + k] * b[(k * 5) + col];
                }

                if (col == 4)
                {
                    sum += a[(row * 5) + 4];
                }

                r[(row * 5) + col] = (float)sum;
            }
        }

        return r;
    }
}
