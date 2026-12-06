using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>Reads pictures for the covers: the camera's rotation applied, never bigger than asked, kept while one render needs them.</summary>
public sealed class CoverImageCache : IDisposable
{
    private readonly Dictionary<(string Path, int Max), SKBitmap?> _bitmaps = new();

    public static SKBitmap? Decode(string path, int maxSide)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null)
            {
                return null;
            }

            var origin = codec.EncodedOrigin;
            var size = codec.Info.Size;
            var scale = 1f;
            var longSide = Math.Max(size.Width, size.Height);
            if (maxSide > 0 && longSide > maxSide)
            {
                scale = (float)maxSide / longSide;
            }

            var target = codec.GetScaledDimensions(scale);
            var info = new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            // a picture too big for the memory left is «cannot be read», never a failed export
            var bitmap = new SKBitmap();
            if (!bitmap.TryAllocPixels(info))
            {
                bitmap.Dispose();
                return null;
            }

            var result = codec.GetPixels(info, bitmap.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                bitmap.Dispose();
                return null;
            }

            var oriented = Orient(bitmap, origin);
            if (maxSide > 0 && Math.Max(oriented.Width, oriented.Height) > maxSide)
            {
                var s = (double)maxSide / Math.Max(oriented.Width, oriented.Height);
                var small = oriented.Resize(new SKImageInfo(Math.Max(1, (int)Math.Round(oriented.Width * s)), Math.Max(1, (int)Math.Round(oriented.Height * s)), SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                oriented.Dispose();
                return small;
            }

            return oriented;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The pixel size of a picture as shown (rotation applied), read from the header only.</summary>
    public static (int Width, int Height)? SizeOf(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null)
            {
                return null;
            }

            var swap = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
            return swap ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return source;
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        {
            switch (origin)
            {
                case SKEncodedOrigin.TopRight:
                    canvas.Translate(w, 0);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.BottomRight:
                    canvas.Translate(w, h);
                    canvas.RotateDegrees(180);
                    break;
                case SKEncodedOrigin.BottomLeft:
                    canvas.Translate(0, h);
                    canvas.Scale(1, -1);
                    break;
                case SKEncodedOrigin.LeftTop:
                    canvas.SetMatrix(new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1));
                    break;
                case SKEncodedOrigin.RightTop:
                    canvas.Translate(w, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightBottom:
                    canvas.SetMatrix(new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1));
                    break;
                case SKEncodedOrigin.LeftBottom:
                    canvas.Translate(0, h);
                    canvas.RotateDegrees(-90);
                    break;
            }

            canvas.DrawBitmap(source, 0, 0);
        }

        source.Dispose();
        return result;
    }

    private readonly Dictionary<string, SKBitmap?> _blurred = new();

    /// <summary>
    /// A soft version of a picture for washes under the back and the spine: read small, blurred and enlarged in memory, so the printed file holds a smooth picture
    /// (a tiny picture stretched by the PDF viewer would show its pixels).
    /// </summary>
    public SKBitmap? Blurred(string path)
    {
        if (_blurred.TryGetValue(path, out var cached))
        {
            return cached;
        }

        SKBitmap? result = null;
        var small = Get(path, 96);
        if (small is not null)
        {
            var w = small.Width * 3;
            var h = small.Height * 3;
            result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(result);
            using var image = SKImage.FromBitmap(small);
            using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(7, 7), IsAntialias = true };
            canvas.DrawImage(image, new SKRect(-12, -12, w + 12, h + 12), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        }

        _blurred[path] = result;
        return result;
    }

    private readonly Dictionary<string, float[]> _importance = new();

    /// <summary>The importance map (see <see cref="CoverAnalysis.Importance"/>) of a picture, kept.</summary>
    public float[]? Importance(CoverImage image)
    {
        if (_importance.TryGetValue(image.Path, out var cached))
        {
            return cached;
        }

        var bitmap = Get(image.Path, 192);
        if (bitmap is null)
        {
            return null;
        }

        var map = CoverAnalysis.Importance(bitmap, image);
        _importance[image.Path] = map;
        return map;
    }

    public SKBitmap? Get(string path, int maxSide)
    {
        if (!_bitmaps.TryGetValue((path, maxSide), out var bitmap))
        {
            bitmap = Decode(path, maxSide);
            _bitmaps[(path, maxSide)] = bitmap;
        }

        return bitmap;
    }

    public void Dispose()
    {
        foreach (var b in _bitmaps.Values)
        {
            b?.Dispose();
        }

        foreach (var b in _blurred.Values)
        {
            b?.Dispose();
        }

        _blurred.Clear();
        _bitmaps.Clear();
    }
}
