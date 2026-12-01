using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Enhance;

/// <summary>
/// Classic dust and scratch removal for scanned old photos (no model): a pixel that stands out from the ring of pixels two steps around it by much
/// more than the picture's own noise is a speck or part of a thin line; it is replaced by the per-channel median of the clean pixels around it.
/// </summary>
public static class DustCleaner
{
    /// <summary>Minimum luma step (0..255) between a pixel and the mean of its 5x5 ring to be a candidate.</summary>
    public const int MinThreshold = 30;

    /// <summary>Returns the cleaned image (a new instance) and how many pixels were replaced.</summary>
    public static (RgbImage Image, int Replaced) Clean(RgbImage image)
    {
        var w = image.Width;
        var h = image.Height;
        var luma = image.ToGray();
        var diff = new float[w * h];
        var histogram = new int[256];
        var gate = new object();
        Parallel.For(0, h, () => new int[256], (y, _, local) =>
        {
            for (var x = 0; x < w; x++)
            {
                var d = Math.Abs(luma[(y * w) + x] - RingMean(luma, w, h, x, y, 2));
                diff[(y * w) + x] = d;
                local[Math.Min(255, (int)d)]++;
            }

            return local;
        }, local =>
        {
            lock (gate)
            {
                for (var i = 0; i < 256; i++)
                {
                    histogram[i] += local[i];
                }
            }
        });

        var sigma = NoiseSigma(histogram, w * h);
        var threshold = Math.Max(MinThreshold - 2, sigma * 2.0);
        var mask = new bool[w * h];
        var lineThreshold = (float)Math.Max(14, sigma * 0.8);
        var lines = new[] { (1, 0), (0, 1), (1, 1), (1, -1) }.Select(o => LineResponse(luma, w, h, o.Item1, o.Item2, lineThreshold)).ToArray();
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                // Specks of any size up to about 6 px (ring of radius 4) and thin lines that keep their contrast along 5 pixels.
                // A speck stands out in every direction; an edge matches the pixels on its own side, so the smallest of the four pair differences is used.
                var speck = MinPairDifference(luma, w, h, x, y, 2) > threshold || MinPairDifference(luma, w, h, x, y, 4) > threshold;
                mask[i] = speck || lines.Any(l => l[i]);
            }
        });

        // Grow by one pixel: the soft edge of a scratch is a little weaker than its core.
        var grown = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                if (!mask[(y * w) + x])
                {
                    continue;
                }

                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var xx = x + dx;
                        var yy = y + dy;
                        if (xx >= 0 && yy >= 0 && xx < w && yy < h)
                        {
                            grown[(yy * w) + xx] = true;
                        }
                    }
                }
            }
        });

        var data = (byte[])image.Data.Clone();
        var replaced = 0;
        Parallel.For(0, h, () => 0, (y, _, count) =>
        {
            Span<byte> values = stackalloc byte[81];
            for (var x = 0; x < w; x++)
            {
                if (!grown[(y * w) + x])
                {
                    continue;
                }

                for (var c = 0; c < 3; c++)
                {
                    var n = 0;
                    for (var dy = -4; dy <= 4; dy++)
                    {
                        for (var dx = -4; dx <= 4; dx++)
                        {
                            var xx = Math.Clamp(x + dx, 0, w - 1);
                            var yy = Math.Clamp(y + dy, 0, h - 1);
                            if (!grown[(yy * w) + xx])
                            {
                                values[n++] = image.Data[(((yy * w) + xx) * 3) + c];
                            }
                        }
                    }

                    if (n == 0)
                    {
                        continue;
                    }

                    var slice = values[..n];
                    slice.Sort();
                    data[(((y * w) + x) * 3) + c] = slice[n / 2];
                }

                count++;
            }

            return count;
        }, count => Interlocked.Add(ref replaced, count));
        return (new RgbImage(w, h, data) { OriginalWidth = image.OriginalWidth, OriginalHeight = image.OriginalHeight }, replaced);
    }

    /// <summary>Noise level (sigma) from the median of the absolute ring differences: the median of |N(0, s)| is 0.6745 s.</summary>
    public static double NoiseSigma(int[] histogram, int total)
    {
        var half = total / 2;
        var seen = 0;
        for (var i = 0; i < histogram.Length; i++)
        {
            seen += histogram[i];
            if (seen >= half)
            {
                return (i + 0.5) / 0.6745;
            }
        }

        return 0;
    }

    private static float MinPairDifference(float[] luma, int w, int h, int x, int y, int distance)
    {
        var c = luma[(y * w) + x];
        var best = float.MaxValue;
        foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
        {
            var a = luma[(Math.Clamp(y + (dy * distance), 0, h - 1) * w) + Math.Clamp(x + (dx * distance), 0, w - 1)];
            var b = luma[(Math.Clamp(y - (dy * distance), 0, h - 1) * w) + Math.Clamp(x - (dx * distance), 0, w - 1)];
            best = Math.Min(best, Math.Abs(c - ((a + b) / 2)));
        }

        return best;
    }

    /// <summary>Mean luma of the square ring at Chebyshev distance <paramref name="radius"/> (thickness 1), the pixels two steps or four steps around.</summary>
    private static float RingMean(float[] luma, int w, int h, int x, int y, int radius)
    {
        float sum = 0;
        var n = 0;
        for (var dy = -radius; dy <= radius; dy++)
        {
            var yy = Math.Clamp(y + dy, 0, h - 1);
            var edgeRow = Math.Abs(dy) == radius;
            for (var dx = -radius; dx <= radius; dx++)
            {
                if (!edgeRow && Math.Abs(dx) != radius)
                {
                    continue;
                }

                sum += luma[(yy * w) + Math.Clamp(x + dx, 0, w - 1)];
                n++;
            }
        }

        return sum / n;
    }

    /// <summary>
    /// Pixels that are a thin line along (dx, dy): brighter (or darker) than both sides, 2 to 3 pixels across, by more than <paramref name="threshold"/>,
    /// and the same holds for at least 4 of the 5 pixels centred on them along the line. Continuity along the line keeps grain from matching.
    /// </summary>
    private static bool[] LineResponse(float[] luma, int w, int h, int dx, int dy, float threshold)
    {
        // The perpendicular offset: (dy, -dx) up to scale.
        var px = dy;
        var py = -dx;
        var bright = new bool[w * h];
        var dark = new bool[w * h];
        // Average along the line first: a scratch keeps its contrast, grain loses about two thirds of its amplitude.
        var smooth = new float[w * h];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                float sum = 0;
                for (var k = -2; k <= 2; k++)
                {
                    sum += luma[(Math.Clamp(y + (k * dy), 0, h - 1) * w) + Math.Clamp(x + (k * dx), 0, w - 1)];
                }

                smooth[(y * w) + x] = sum / 5;
            }
        });
        luma = smooth;
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                float At(int k, int ox, int oy) => luma[(Math.Clamp(y + oy + (k * py), 0, h - 1) * w) + Math.Clamp(x + ox + (k * px), 0, w - 1)];
                var side1 = (At(2, 0, 0) + At(3, 0, 0)) / 2;
                var side2 = (At(-2, 0, 0) + At(-3, 0, 0)) / 2;
                var c = luma[(y * w) + x];
                bright[(y * w) + x] = c - side1 > threshold && c - side2 > threshold;
                dark[(y * w) + x] = side1 - c > threshold && side2 - c > threshold;
            }
        });
        var result = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                int b = 0, d = 0;
                for (var k = -2; k <= 2; k++)
                {
                    var xx = x + (k * dx);
                    var yy = y + (k * dy);
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h)
                    {
                        continue;
                    }

                    b += bright[(yy * w) + xx] ? 1 : 0;
                    d += dark[(yy * w) + xx] ? 1 : 0;
                }

                result[(y * w) + x] = (b >= 4 && bright[(y * w) + x]) || (d >= 4 && dark[(y * w) + x]);
            }
        });
        return result;
    }
}
