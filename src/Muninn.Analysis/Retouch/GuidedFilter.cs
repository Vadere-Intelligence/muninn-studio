namespace Muninn.Analysis.Retouch;

/// <summary>
/// Edge-preserving smoothing (He, Sun and Tang, "Guided image filtering", 2010) with box filters of any radius in constant time per pixel. A flat
/// area of the guide is smoothed as much as the radius allows while an edge of the guide (an eyelid, a nostril, a jaw line) is left alone.
/// </summary>
public static class GuidedFilter
{
    /// <summary>Mean of each (2r+1) square window (clipped at the border, so it is the mean of the pixels that exist).</summary>
    public static float[] Box(float[] src, int w, int h, int r)
    {
        var tmp = new float[src.Length];
        for (var y = 0; y < h; y++)
        {
            double sum = 0;
            var row = y * w;
            for (var x = 0; x <= Math.Min(r, w - 1); x++)
            {
                sum += src[row + x];
            }

            for (var x = 0; x < w; x++)
            {
                var lo = Math.Max(0, x - r);
                var hi = Math.Min(w - 1, x + r);
                tmp[row + x] = (float)(sum / (hi - lo + 1));
                if (x + r + 1 < w)
                {
                    sum += src[row + x + r + 1];
                }

                if (x - r >= 0)
                {
                    sum -= src[row + x - r];
                }
            }
        }

        var dst = new float[src.Length];
        for (var x = 0; x < w; x++)
        {
            double sum = 0;
            for (var y = 0; y <= Math.Min(r, h - 1); y++)
            {
                sum += tmp[(y * w) + x];
            }

            for (var y = 0; y < h; y++)
            {
                var lo = Math.Max(0, y - r);
                var hi = Math.Min(h - 1, y + r);
                dst[(y * w) + x] = (float)(sum / (hi - lo + 1));
                if (y + r + 1 < h)
                {
                    sum += tmp[((y + r + 1) * w) + x];
                }

                if (y - r >= 0)
                {
                    sum -= tmp[((y - r) * w) + x];
                }
            }
        }

        return dst;
    }

    /// <summary>Statistics of a guide that every channel filtered with it can share.</summary>
    public sealed class Guide
    {
        public Guide(float[] values, int w, int h, int radius, float eps)
        {
            Values = values;
            Width = w;
            Height = h;
            Radius = radius;
            Eps = eps;
            Mean = Box(values, w, h, radius);
            var square = new float[values.Length];
            for (var i = 0; i < square.Length; i++)
            {
                square[i] = values[i] * values[i];
            }

            var meanSquare = Box(square, w, h, radius);
            Variance = new float[values.Length];
            for (var i = 0; i < Variance.Length; i++)
            {
                Variance[i] = Math.Max(0, meanSquare[i] - (Mean[i] * Mean[i]));
            }
        }

        public float[] Values { get; }
        public int Width { get; }
        public int Height { get; }
        public int Radius { get; }
        public float Eps { get; }
        public float[] Mean { get; }
        public float[] Variance { get; }

        /// <summary>The input smoothed with this guide.</summary>
        public float[] Filter(float[] p)
        {
            var n = p.Length;
            var meanP = Box(p, Width, Height, Radius);
            var ip = new float[n];
            for (var i = 0; i < n; i++)
            {
                ip[i] = Values[i] * p[i];
            }

            var meanIp = Box(ip, Width, Height, Radius);
            var a = new float[n];
            var b = new float[n];
            for (var i = 0; i < n; i++)
            {
                var cov = meanIp[i] - (Mean[i] * meanP[i]);
                a[i] = cov / (Variance[i] + Eps);
                b[i] = meanP[i] - (a[i] * Mean[i]);
            }

            var meanA = Box(a, Width, Height, Radius);
            var meanB = Box(b, Width, Height, Radius);
            var q = new float[n];
            for (var i = 0; i < n; i++)
            {
                q[i] = (meanA[i] * Values[i]) + meanB[i];
            }

            return q;
        }
    }
}
