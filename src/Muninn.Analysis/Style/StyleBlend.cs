using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Style;

/// <summary>
/// The arithmetic around the style networks: the working size, the reflect padding that hides the borders the networks paint, and the composition
/// of the small painted picture with the full-size photo (the fine detail of the photo is added back, then the painting is mixed in by strength).
/// All planes are planar float RGB, 0..255.
/// </summary>
public static class StyleBlend
{
    /// <summary>Long side the networks work at. Strokes and tiles of these styles are drawn for roughly this size, so previews and exports use the same one.</summary>
    public const int WorkingSide = 768;

    /// <summary>Pixels of reflected photo around the network input; the painted border is cut off afterwards.</summary>
    public const int Padding = 24;

    /// <summary>How much of the photo's own fine detail (what is lost when it is shrunk to the working size) is added back to the painting.</summary>
    public const float DetailKeep = 0.5f;

    /// <summary>Working size for a photo: long side at most <paramref name="side"/> (never enlarged), both sides multiples of 4 (the networks halve the picture twice).</summary>
    public static (int Width, int Height) WorkingSize(int width, int height, int side = WorkingSide)
    {
        var scale = Math.Min(1.0, (double)side / Math.Max(width, height));
        return (Round4(width * scale), Round4(height * scale));
    }

    private static int Round4(double v)
    {
        return Math.Max(4, (int)Math.Round(v / 4) * 4);
    }

    public static float[] ToPlanar(RgbImage image)
    {
        var plane = image.Width * image.Height;
        var result = new float[3 * plane];
        for (int i = 0, p = 0; i < plane; i++, p += 3)
        {
            result[i] = image.Data[p];
            result[plane + i] = image.Data[p + 1];
            result[(2 * plane) + i] = image.Data[p + 2];
        }

        return result;
    }

    public static RgbImage FromPlanar(float[] planar, int width, int height)
    {
        var plane = width * height;
        var data = new byte[3 * plane];
        for (int i = 0, p = 0; i < plane; i++, p += 3)
        {
            data[p] = ToByte(planar[i]);
            data[p + 1] = ToByte(planar[plane + i]);
            data[p + 2] = ToByte(planar[(2 * plane) + i]);
        }

        return new RgbImage(width, height, data);
    }

    private static byte ToByte(float v)
    {
        return (byte)Math.Clamp((int)(v + 0.5f), 0, 255);
    }

    /// <summary>The planar picture with <paramref name="pad"/> pixels of mirrored border on every side.</summary>
    public static float[] PadReflect(float[] planar, int width, int height, int pad)
    {
        var pw = width + (2 * pad);
        var ph = height + (2 * pad);
        var result = new float[3 * pw * ph];
        for (var c = 0; c < 3; c++)
        {
            var src = c * width * height;
            var dst = c * pw * ph;
            for (var y = 0; y < ph; y++)
            {
                var sy = Mirror(y - pad, height);
                for (var x = 0; x < pw; x++)
                {
                    result[dst + (y * pw) + x] = planar[src + (sy * width) + Mirror(x - pad, width)];
                }
            }
        }

        return result;
    }

    /// <summary>Cuts <paramref name="pad"/> pixels off every side of a padded planar picture.</summary>
    public static float[] CropPadding(float[] padded, int paddedWidth, int paddedHeight, int pad)
    {
        var width = paddedWidth - (2 * pad);
        var height = paddedHeight - (2 * pad);
        var result = new float[3 * width * height];
        for (var c = 0; c < 3; c++)
        {
            for (var y = 0; y < height; y++)
            {
                Array.Copy(padded, (c * paddedWidth * paddedHeight) + ((y + pad) * paddedWidth) + pad, result, (c * width * height) + (y * width), width);
            }
        }

        return result;
    }

    private static int Mirror(int i, int n)
    {
        if (n == 1)
        {
            return 0;
        }

        var period = 2 * (n - 1);
        var m = ((i % period) + period) % period;
        return m < n ? m : period - m;
    }

    /// <summary>One bilinear sample of a plane at the centre of destination pixel (<paramref name="x"/>, <paramref name="y"/>) of a picture of another size.</summary>
    private static float Sample(float[] plane, int offset, int sw, int sh, float fx, float fy)
    {
        fx = Math.Clamp(fx, 0, sw - 1);
        fy = Math.Clamp(fy, 0, sh - 1);
        var x0 = (int)fx;
        var y0 = (int)fy;
        var x1 = Math.Min(x0 + 1, sw - 1);
        var y1 = Math.Min(y0 + 1, sh - 1);
        var wx = fx - x0;
        var wy = fy - y0;
        var top = (plane[offset + (y0 * sw) + x0] * (1 - wx)) + (plane[offset + (y0 * sw) + x1] * wx);
        var bottom = (plane[offset + (y1 * sw) + x0] * (1 - wx)) + (plane[offset + (y1 * sw) + x1] * wx);
        return (top * (1 - wy)) + (bottom * wy);
    }

    /// <summary>
    /// The finished picture, at the size of <paramref name="full"/>: the painting (enlarged) plus the photo's own fine detail (<paramref name="detailKeep"/>), mixed with
    /// the photo by <paramref name="amount"/>. <paramref name="reduced"/> is the photo at the working size (what the network saw), <paramref name="painted"/> its painting.
    /// </summary>
    public static RgbImage Compose(RgbImage full, float[] reduced, float[] painted, int workWidth, int workHeight, double amount, float detailKeep = DetailKeep)
    {
        amount = Math.Clamp(amount, 0, 1);
        var width = full.Width;
        var height = full.Height;
        var data = new byte[3 * width * height];
        var sx = (float)workWidth / width;
        var sy = (float)workHeight / height;
        var mix = (float)amount;
        var plane = workWidth * workHeight;
        Parallel.For(0, height, y =>
        {
            var fy = ((y + 0.5f) * sy) - 0.5f;
            for (var x = 0; x < width; x++)
            {
                var fx = ((x + 0.5f) * sx) - 0.5f;
                var o = ((y * width) + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    var original = full.Data[o + c];
                    var p = Sample(painted, c * plane, workWidth, workHeight, fx, fy);
                    var r = Sample(reduced, c * plane, workWidth, workHeight, fx, fy);
                    var styled = p + ((original - r) * detailKeep);
                    data[o + c] = ToByte((original * (1 - mix)) + (styled * mix));
                }
            }
        });
        return new RgbImage(width, height, data) { OriginalWidth = full.OriginalWidth, OriginalHeight = full.OriginalHeight };
    }
}
