using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;

namespace Muninn.Analysis.Select;

/// <summary>
/// The sky of a photo («Cielo») with a classical method, so it needs no model. A pixel can be sky when it is blue, or a bright and nearly colourless
/// haze or cloud, or a smooth warm sunset sky, and its neighbourhood is smooth. Regions grow from such pixels along the top of the picture, never
/// across a real edge (the horizon, a roof, branches), and only when they cover enough of the picture. The edge is then snapped to the picture with a guided filter.
/// </summary>
public static class SkySegmenter
{
    /// <summary>Smallest share of the picture a sky must cover to count.</summary>
    public const double MinCoverage = 0.02;

    /// <summary>The sky as a coverage map the size of <paramref name="picture"/> (0 = not sky, 255 = sky); all zeros when the photo has none.</summary>
    public static byte[] Segment(RgbImage picture)
    {
        var w = picture.Width;
        var h = picture.Height;
        var data = picture.Data;
        var luma = picture.ToGray();
        var meanLuma = GuidedFilter.Box(luma, w, h, 2);
        var square = new float[luma.Length];
        for (var i = 0; i < square.Length; i++)
        {
            square[i] = luma[i] * luma[i];
        }

        var meanSquare = GuidedFilter.Box(square, w, h, 2);
        var sigma = new float[luma.Length];
        for (var i = 0; i < sigma.Length; i++)
        {
            sigma[i] = MathF.Sqrt(Math.Max(0, meanSquare[i] - (meanLuma[i] * meanLuma[i])));
        }

        var candidate = new bool[w * h];
        var loose = new bool[w * h];
        for (var i = 0; i < candidate.Length; i++)
        {
            int r = data[i * 3], g = data[(i * 3) + 1], b = data[(i * 3) + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var v = max / 255.0;
            var s = max == 0 ? 0 : (max - min) / (double)max;
            var blue = b >= r + 6 && b >= g - 4 && s > 0.08 && v > 0.25;
            var haze = v > 0.6 && s < 0.2;
            var warm = v > 0.55 && r >= b + 20 && sigma[i] < 3;
            candidate[i] = (blue && sigma[i] < 7) || (haze && sigma[i] < 15) || warm;
            loose[i] = s < 0.3 && sigma[i] < 9;
        }

        var sky = new bool[w * h];
        var queue = new Queue<int>();
        var seedRows = Math.Max(1, (int)(h * 0.07));
        for (var y = 0; y < seedRows; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                if (candidate[i] && !sky[i])
                {
                    sky[i] = true;
                    queue.Enqueue(i);
                }
            }
        }

        int[] dx = [1, -1, 0, 0];
        int[] dy = [0, 0, 1, -1];
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            var px = p % w;
            var py = p / w;
            for (var k = 0; k < 4; k++)
            {
                var qx = px + dx[k];
                var qy = py + dy[k];
                if (qx < 0 || qy < 0 || qx >= w || qy >= h)
                {
                    continue;
                }

                var q = (qy * w) + qx;
                if (sky[q] || !(candidate[q] || loose[q]))
                {
                    continue;
                }

                // Never across a real edge (the horizon, a roof line, branches): the step between neighbours must be small.
                var step = Math.Abs(data[p * 3] - data[q * 3]) + Math.Abs(data[(p * 3) + 1] - data[(q * 3) + 1]) + Math.Abs(data[(p * 3) + 2] - data[(q * 3) + 2]);
                if (step > 22 || Math.Abs(luma[p] - luma[q]) > 12)
                {
                    continue;
                }

                sky[q] = true;
                queue.Enqueue(q);
            }
        }

        var count = sky.Count(v => v);
        if (count < MinCoverage * w * h)
        {
            return new byte[w * h];
        }

        FillSmallHoles(sky, w, h, Math.Max(8, (int)(0.004 * w * h)));
        var coverage = new float[w * h];
        for (var i = 0; i < coverage.Length; i++)
        {
            coverage[i] = sky[i] ? 1f : 0f;
        }

        return SelectionTools.Refine(coverage, picture, Math.Max(2, w / 150), 60f, 0.25, 0.75);
    }

    /// <summary>Fills the not-sky areas that are enclosed by sky and smaller than <paramref name="maxArea"/> pixels (a bird, a lamp post's top).</summary>
    private static void FillSmallHoles(bool[] sky, int w, int h, int maxArea)
    {
        var seen = new bool[sky.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < sky.Length; start++)
        {
            if (sky[start] || seen[start])
            {
                continue;
            }

            var area = new List<int>();
            var touchesBorder = false;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                area.Add(p);
                var px = p % w;
                var py = p / w;
                if (px == 0 || py == 0 || px == w - 1 || py == h - 1)
                {
                    touchesBorder = true;
                }

                foreach (var (nx, ny) in new[] { (px + 1, py), (px - 1, py), (px, py + 1), (px, py - 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                    {
                        continue;
                    }

                    var q = (ny * w) + nx;
                    if (!sky[q] && !seen[q])
                    {
                        seen[q] = true;
                        stack.Push(q);
                    }
                }
            }

            if (!touchesBorder && area.Count <= maxArea)
            {
                foreach (var p in area)
                {
                    sky[p] = true;
                }
            }
        }
    }
}
