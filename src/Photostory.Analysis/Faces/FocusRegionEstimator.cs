using Photostory.Analysis.Imaging;

namespace Photostory.Analysis.Faces;

public sealed record FocusRegion(double X, double Y, double W, double H, string Source);

/// <summary>Where a Ken Burns move should aim: faces first, otherwise a saliency estimate.</summary>
public static class FocusRegionEstimator
{
    public static FocusRegion Estimate(RgbImage image, IReadOnlyList<DetectedFace> faces)
    {
        var good = faces.Where(f => f.Score >= 0.75f).ToList();
        if (good.Count > 0)
        {
            // Largest faces dominate; tiny background faces are ignored when a big one exists.
            var maxArea = good.Max(f => f.W * f.H);
            var main = good.Where(f => f.W * f.H >= maxArea * 0.2).ToList();
            double x0 = main.Min(f => f.X);
            double y0 = main.Min(f => f.Y);
            double x1 = main.Max(f => f.X + f.W);
            double y1 = main.Max(f => f.Y + f.H);
            // add room for hair, chin and shoulders so no head is ever clipped
            var w = x1 - x0;
            var h = y1 - y0;
            x0 -= w * 0.35;
            x1 += w * 0.35;
            y0 -= h * 0.45;
            y1 += h * 0.75;
            return Clamp(x0, y0, x1 - x0, y1 - y0, "faces");
        }

        var sal = Saliency(image, out var sw, out var sh);
        double sum = 0, cx = 0, cy = 0;
        for (var y = 0; y < sh; y++)
        {
            for (var x = 0; x < sw; x++)
            {
                var v = sal[y * sw + x];
                sum += v;
                cx += v * x;
                cy += v * y;
            }
        }

        if (sum <= 1e-9)
        {
            return new FocusRegion(0.2, 0.2, 0.6, 0.6, "center");
        }

        cx /= sum;
        cy /= sum;
        double vx = 0, vy = 0;
        for (var y = 0; y < sh; y++)
        {
            for (var x = 0; x < sw; x++)
            {
                var v = sal[y * sw + x];
                vx += v * (x - cx) * (x - cx);
                vy += v * (y - cy) * (y - cy);
            }
        }

        var sx = Math.Sqrt(vx / sum) / sw;
        var sy = Math.Sqrt(vy / sum) / sh;
        var ncx = (cx + 0.5) / sw;
        var ncy = (cy + 0.5) / sh;
        var rw = Math.Clamp(sx * 3.6, 0.3, 1);
        var rh = Math.Clamp(sy * 3.6, 0.3, 1);
        return Clamp(ncx - rw / 2, ncy - rh / 2, rw, rh, "saliency");
    }

    private static FocusRegion Clamp(double x, double y, double w, double h, string source)
    {
        w = Math.Clamp(w, 0.05, 1);
        h = Math.Clamp(h, 0.05, 1);
        x = Math.Clamp(x, 0, 1 - w);
        y = Math.Clamp(y, 0, 1 - h);
        return new FocusRegion(Math.Round(x, 4), Math.Round(y, 4), Math.Round(w, 4), Math.Round(h, 4), source);
    }

    /// <summary>Frequency-tuned saliency (Achanta 2009) in Lab space with a mild centre prior. Returns values 0..1.</summary>
    public static float[] Saliency(RgbImage image, out int w, out int h)
    {
        var k = 96.0 / Math.Max(image.Width, image.Height);
        w = Math.Max(8, (int)(image.Width * k));
        h = Math.Max(8, (int)(image.Height * k));
        var small = image.ResizeArea(w, h);
        var lab = new float[w * h * 3];
        for (var i = 0; i < w * h; i++)
        {
            var (l, a, b) = ToLab(small.Data[i * 3], small.Data[i * 3 + 1], small.Data[i * 3 + 2]);
            lab[i * 3] = l;
            lab[i * 3 + 1] = a;
            lab[i * 3 + 2] = b;
        }

        var blurred = Blur(Blur(lab, w, h), w, h);
        var mean = new double[3];
        for (var i = 0; i < w * h; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                mean[c] += lab[i * 3 + c];
            }
        }

        for (var c = 0; c < 3; c++)
        {
            mean[c] /= w * h;
        }

        var sal = new float[w * h];
        float max = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var d = Math.Sqrt(Math.Pow(blurred[i * 3] - mean[0], 2) + Math.Pow(blurred[i * 3 + 1] - mean[1], 2) + Math.Pow(blurred[i * 3 + 2] - mean[2], 2));
                var nx = (x + 0.5) / w - 0.5;
                var ny = (y + 0.5) / h - 0.5;
                var centre = Math.Exp(-(nx * nx + ny * ny) / (2 * 0.3 * 0.3));
                sal[i] = (float)(d * (0.6 + 0.4 * centre));
                max = Math.Max(max, sal[i]);
            }
        }

        if (max > 0)
        {
            for (var i = 0; i < sal.Length; i++)
            {
                // sharpen so the region is dominated by the strongest areas
                sal[i] = MathF.Pow(sal[i] / max, 2f);
            }
        }

        return sal;
    }

    private static float[] Blur(float[] src, int w, int h)
    {
        var dst = new float[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    float s = 0;
                    var n = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var xx = x + dx;
                            var yy = y + dy;
                            if (xx >= 0 && xx < w && yy >= 0 && yy < h)
                            {
                                s += src[(yy * w + xx) * 3 + c];
                                n++;
                            }
                        }
                    }

                    dst[(y * w + x) * 3 + c] = s / n;
                }
            }
        }

        return dst;
    }

    private static (float, float, float) ToLab(byte r8, byte g8, byte b8)
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        var r = Lin(r8 / 255.0);
        var g = Lin(g8 / 255.0);
        var b = Lin(b8 / 255.0);
        var x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);
        return ((float)(116 * fy - 16), (float)(500 * (fx - fy)), (float)(200 * (fy - fz)));
    }
}
