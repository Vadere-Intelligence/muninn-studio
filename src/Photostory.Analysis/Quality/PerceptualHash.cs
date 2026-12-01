using Photostory.Analysis.Imaging;

namespace Photostory.Analysis.Quality;

/// <summary>64-bit perceptual hashes (pHash via DCT, dHash via gradients).</summary>
public static class PerceptualHash
{
    public static ulong PHash(RgbImage image)
    {
        const int n = 32;
        var small = Gray(image, n, n);
        var dct = new double[n * n];
        var cos = CosTable(n);
        // Separable 2D DCT-II, only the 8x8 low-frequency block is needed.
        var tmp = new double[n * n];
        for (var y = 0; y < n; y++)
        {
            for (var u = 0; u < 8; u++)
            {
                double s = 0;
                for (var x = 0; x < n; x++)
                {
                    s += small[y * n + x] * cos[u * n + x];
                }

                tmp[y * n + u] = s;
            }
        }

        for (var u = 0; u < 8; u++)
        {
            for (var v = 0; v < 8; v++)
            {
                double s = 0;
                for (var y = 0; y < n; y++)
                {
                    s += tmp[y * n + u] * cos[v * n + y];
                }

                dct[v * 8 + u] = s;
            }
        }

        var coeffs = new double[63];
        for (var i = 1; i < 64; i++)
        {
            coeffs[i - 1] = dct[i];
        }

        var sorted = coeffs.OrderBy(c => c).ToArray();
        var median = (sorted[30] + sorted[31]) / 2;
        ulong hash = 0;
        for (var i = 0; i < 64; i++)
        {
            if (dct[i] > median)
            {
                hash |= 1UL << i;
            }
        }

        return hash;
    }

    public static ulong DHash(RgbImage image)
    {
        var g = Gray(image, 9, 8);
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                if (g[y * 9 + x] < g[y * 9 + x + 1])
                {
                    hash |= 1UL << bit;
                }

                bit++;
            }
        }

        return hash;
    }

    public static int Hamming(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);

    private static double[] Gray(RgbImage image, int w, int h)
    {
        // Box-average resize for stability on large reductions.
        var res = new double[w * h];
        for (var y = 0; y < h; y++)
        {
            var y0 = y * image.Height / h;
            var y1 = Math.Max(y0 + 1, (y + 1) * image.Height / h);
            for (var x = 0; x < w; x++)
            {
                var x0 = x * image.Width / w;
                var x1 = Math.Max(x0 + 1, (x + 1) * image.Width / w);
                double s = 0;
                var c = 0;
                for (var yy = y0; yy < y1; yy++)
                {
                    for (var xx = x0; xx < x1; xx++)
                    {
                        s += image.Luma(xx, yy);
                        c++;
                    }
                }

                res[y * w + x] = s / c;
            }
        }

        return res;
    }

    private static double[] CosTable(int n)
    {
        var t = new double[n * n];
        for (var u = 0; u < n; u++)
        {
            for (var x = 0; x < n; x++)
            {
                t[u * n + x] = Math.Cos((2 * x + 1) * u * Math.PI / (2.0 * n));
            }
        }

        return t;
    }
}
