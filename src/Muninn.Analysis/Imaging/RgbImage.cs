namespace Muninn.Analysis.Imaging;

/// <summary>Packed RGB (3 bytes/pixel) image, already rotated according to EXIF.</summary>
public sealed class RgbImage
{
    public RgbImage(int width, int height, byte[] data)
    {
        if (data.Length != width * height * 3)
        {
            throw new ArgumentException("Pixel buffer length does not match dimensions.");
        }

        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Data { get; }

    /// <summary>Original (oriented) size of the source file, before downscaling.</summary>
    public int OriginalWidth { get; init; }

    public int OriginalHeight { get; init; }

    /// <summary>True when the decoder reported incomplete data (a truncated or damaged file): the pixels past the cut are grey or blank.</summary>
    public bool Damaged { get; init; }

    public float Luma(int x, int y)
    {
        var i = (y * Width + x) * 3;
        return 0.299f * Data[i] + 0.587f * Data[i + 1] + 0.114f * Data[i + 2];
    }

    /// <summary>Luma plane as floats 0..255, row major.</summary>
    public float[] ToGray()
    {
        var g = new float[Width * Height];
        for (int i = 0, p = 0; i < g.Length; i++, p += 3)
        {
            g[i] = 0.299f * Data[p] + 0.587f * Data[p + 1] + 0.114f * Data[p + 2];
        }

        return g;
    }

    /// <summary>Bilinear resize (area-aware when shrinking a lot is not needed: sources are already small).</summary>
    public RgbImage Resize(int newWidth, int newHeight)
    {
        var dst = new byte[newWidth * newHeight * 3];
        var sx = (float)Width / newWidth;
        var sy = (float)Height / newHeight;
        for (var y = 0; y < newHeight; y++)
        {
            var fy = Math.Clamp((y + 0.5f) * sy - 0.5f, 0, Height - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, Height - 1);
            var wy = fy - y0;
            for (var x = 0; x < newWidth; x++)
            {
                var fx = Math.Clamp((x + 0.5f) * sx - 0.5f, 0, Width - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, Width - 1);
                var wx = fx - x0;
                for (var c = 0; c < 3; c++)
                {
                    var a = Data[(y0 * Width + x0) * 3 + c];
                    var b = Data[(y0 * Width + x1) * 3 + c];
                    var d = Data[(y1 * Width + x0) * 3 + c];
                    var e = Data[(y1 * Width + x1) * 3 + c];
                    var v = (a * (1 - wx) + b * wx) * (1 - wy) + (d * (1 - wx) + e * wx) * wy;
                    dst[(y * newWidth + x) * 3 + c] = (byte)Math.Clamp(v + 0.5f, 0, 255);
                }
            }
        }

        return new RgbImage(newWidth, newHeight, dst) { OriginalWidth = OriginalWidth, OriginalHeight = OriginalHeight };
    }

    /// <summary>Area-averaging resize; good quality when shrinking. Falls back to bilinear when enlarging.</summary>
    public RgbImage ResizeArea(int newWidth, int newHeight)
    {
        if (newWidth >= Width || newHeight >= Height)
        {
            return Resize(newWidth, newHeight);
        }

        var dst = new byte[newWidth * newHeight * 3];
        var sx = (double)Width / newWidth;
        var sy = (double)Height / newHeight;
        for (var y = 0; y < newHeight; y++)
        {
            var y0 = y * sy;
            var y1 = (y + 1) * sy;
            for (var x = 0; x < newWidth; x++)
            {
                var x0 = x * sx;
                var x1 = (x + 1) * sx;
                double r = 0, g = 0, b = 0, wsum = 0;
                for (var yy = (int)y0; yy < Math.Min(Height, (int)Math.Ceiling(y1)); yy++)
                {
                    var wy = Math.Min(yy + 1, y1) - Math.Max(yy, y0);
                    for (var xx = (int)x0; xx < Math.Min(Width, (int)Math.Ceiling(x1)); xx++)
                    {
                        var w = wy * (Math.Min(xx + 1, x1) - Math.Max(xx, x0));
                        var i = (yy * Width + xx) * 3;
                        r += Data[i] * w;
                        g += Data[i + 1] * w;
                        b += Data[i + 2] * w;
                        wsum += w;
                    }
                }

                var o = (y * newWidth + x) * 3;
                dst[o] = (byte)(r / wsum + 0.5);
                dst[o + 1] = (byte)(g / wsum + 0.5);
                dst[o + 2] = (byte)(b / wsum + 0.5);
            }
        }

        return new RgbImage(newWidth, newHeight, dst) { OriginalWidth = OriginalWidth, OriginalHeight = OriginalHeight };
    }

    public RgbImage Crop(int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        w = Math.Clamp(w, 1, Width - x);
        h = Math.Clamp(h, 1, Height - y);
        var dst = new byte[w * h * 3];
        for (var r = 0; r < h; r++)
        {
            Buffer.BlockCopy(Data, ((y + r) * Width + x) * 3, dst, r * w * 3, w * 3);
        }

        return new RgbImage(w, h, dst) { OriginalWidth = OriginalWidth, OriginalHeight = OriginalHeight };
    }
}
