using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Colorize;

/// <summary>
/// Carries the colour (Lab a and b) the model made at its own small size onto the full-size photo, keeping the full-size lightness untouched,
/// so every bit of detail of the original stays. The colour is smooth, so it is simply interpolated up.
/// </summary>
public static class ChromaTransfer
{
    /// <summary>The lightness plane (L, 0..100) of an image.</summary>
    public static float[] Lightness(RgbImage image)
    {
        var l = new float[image.Width * image.Height];
        Parallel.For(0, image.Height, y =>
        {
            var o = y * image.Width;
            for (var x = 0; x < image.Width; x++)
            {
                var p = (o + x) * 3;
                l[o + x] = ColorSpace.Lightness(image.Data[p], image.Data[p + 1], image.Data[p + 2]);
            }
        });
        return l;
    }

    /// <summary>A plane shrunk (area average) or stretched (bilinear) to <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static float[] Resample(float[] plane, int srcWidth, int srcHeight, int width, int height)
    {
        var result = new float[width * height];
        var sx = (double)srcWidth / width;
        var sy = (double)srcHeight / height;
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                if (sx > 1 || sy > 1)
                {
                    var x0 = (int)Math.Floor(x * sx);
                    var x1 = Math.Max(x0 + 1, Math.Min(srcWidth, (int)Math.Ceiling((x + 1) * sx)));
                    var y0 = (int)Math.Floor(y * sy);
                    var y1 = Math.Max(y0 + 1, Math.Min(srcHeight, (int)Math.Ceiling((y + 1) * sy)));
                    double sum = 0;
                    for (var yy = y0; yy < y1; yy++)
                    {
                        for (var xx = x0; xx < x1; xx++)
                        {
                            sum += plane[(yy * srcWidth) + xx];
                        }
                    }

                    result[(y * width) + x] = (float)(sum / ((x1 - x0) * (y1 - y0)));
                }
                else
                {
                    result[(y * width) + x] = Bilinear(plane, srcWidth, srcHeight, ((x + 0.5) * sx) - 0.5, ((y + 0.5) * sy) - 0.5);
                }
            }
        });
        return result;
    }

    /// <summary>The picture the model takes as input: planar float RGB 0..1, the lightness with no colour (a = b = 0), size <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static float[] ModelInput(float[] lightness, int srcWidth, int srcHeight, int width, int height)
    {
        var small = Resample(lightness, srcWidth, srcHeight, width, height);
        var plane = width * height;
        var input = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            var g = ColorSpace.GrayOfLightness(small[i]);
            input[i] = g;
            input[plane + i] = g;
            input[(2 * plane) + i] = g;
        }

        return input;
    }

    /// <summary>
    /// The colourised picture: the lightness of <paramref name="lightness"/> (at the size of the photo) with the planar <paramref name="ab"/> (a plane then b plane,
    /// <paramref name="abWidth"/> x <paramref name="abHeight"/>) interpolated up and scaled by <paramref name="amount"/> (0 = the grey photo, 1 = the colour the model made).
    /// </summary>
    public static RgbImage Apply(float[] lightness, int width, int height, float[] ab, int abWidth, int abHeight, double amount)
    {
        var data = new byte[width * height * 3];
        var plane = abWidth * abHeight;
        var aPlane = ab.AsSpan(0, plane).ToArray();
        var bPlane = ab.AsSpan(plane, plane).ToArray();
        var sx = (double)abWidth / width;
        var sy = (double)abHeight / height;
        Parallel.For(0, height, y =>
        {
            Span<byte> rgb = stackalloc byte[3];
            var fy = ((y + 0.5) * sy) - 0.5;
            for (var x = 0; x < width; x++)
            {
                var fx = ((x + 0.5) * sx) - 0.5;
                var a = Bilinear(aPlane, abWidth, abHeight, fx, fy) * amount;
                var b = Bilinear(bPlane, abWidth, abHeight, fx, fy) * amount;
                var tame = SoftLimit(a, b);
                a *= tame;
                b *= tame;
                ColorSpace.ToRgb(lightness[(y * width) + x], a, b, rgb);
                var o = ((y * width) + x) * 3;
                data[o] = rgb[0];
                data[o + 1] = rgb[1];
                data[o + 2] = rgb[2];
            }
        });
        return new RgbImage(width, height, data);
    }

    /// <summary>Chroma (Lab) from which the colour is held back: the model sometimes overdoes greens and cyans, which reads as a garish "tinted" photo.</summary>
    public const double ChromaKnee = 42;

    /// <summary>How much of the chroma above <see cref="ChromaKnee"/> is kept.</summary>
    public const double ChromaSlope = 0.5;

    /// <summary>Factor (1 up to the knee, then falling) that brings the chroma of (<paramref name="a"/>, <paramref name="b"/>) down softly above the knee.</summary>
    public static double SoftLimit(double a, double b)
    {
        var chroma = Math.Sqrt((a * a) + (b * b));
        return chroma <= ChromaKnee ? 1 : (ChromaKnee + ((chroma - ChromaKnee) * ChromaSlope)) / chroma;
    }

    public static float Bilinear(float[] plane, int width, int height, double x, double y)
    {
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var wx = (float)(x - x0);
        var wy = (float)(y - y0);
        var top = (plane[(y0 * width) + x0] * (1 - wx)) + (plane[(y0 * width) + x1] * wx);
        var bottom = (plane[(y1 * width) + x0] * (1 - wx)) + (plane[(y1 * width) + x1] * wx);
        return (top * (1 - wy)) + (bottom * wy);
    }
}
