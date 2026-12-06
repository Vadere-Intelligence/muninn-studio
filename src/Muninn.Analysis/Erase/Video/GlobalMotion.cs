namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// Estimates how the picture as a whole moves from frame to frame (the camera): a translation per frame, found on small grey copies by comparing the
/// pixels that are not under the removed object in either frame. Good for a tripod and for slow pans or hand-held drift; it is not a full homography,
/// so a strong parallax or rotation leaves the nearest frames as the only reliable samples (which is how <see cref="CleanPlate"/> weighs them anyway).
/// </summary>
public static class GlobalMotion
{
    /// <summary>Displacements below this (in working pixels, per frame, accumulated) are treated as a locked-off camera and zeroed.</summary>
    private const double StaticLimit = 0.35;

    /// <summary>
    /// For each frame the displacement of the picture content relative to the first frame, in pixels of the grey images passed in: a point at <c>p</c>
    /// on frame 0 is at <c>p + shift[i]</c> on frame <c>i</c>. <paramref name="masks"/> (1 = ignore) have the same size as the grey frames.
    /// </summary>
    public static (double X, double Y)[] Estimate(IReadOnlyList<byte[]> grey, IReadOnlyList<byte[]> masks, int width, int height)
    {
        var n = grey.Count;
        var shift = new (double X, double Y)[n];
        var pyramid = new List<(byte[] G, byte[] M, int W, int H)[]>();
        for (var i = 0; i < n; i++)
        {
            pyramid.Add(BuildPyramid(grey[i], masks[i], width, height));
        }

        var vx = 0.0;
        var vy = 0.0;
        for (var i = 1; i < n; i++)
        {
            var (dx, dy) = Pair(pyramid[i - 1], pyramid[i], vx, vy);
            vx = dx;
            vy = dy;
            shift[i] = (shift[i - 1].X + dx, shift[i - 1].Y + dy);
        }

        // Chaining pair by pair adds the small error of every step up, so far-apart frames end up misaligned by pixels. Each frame is measured again directly against
        // frame 0, starting from the chained value, and the direct measurement wins when it agrees with it to within a few pixels.
        for (var i = 1; i < n; i++)
        {
            var (rx, ry) = Pair(pyramid[0], pyramid[i], shift[i].X, shift[i].Y);
            if (Math.Abs(rx - shift[i].X) <= 4 && Math.Abs(ry - shift[i].Y) <= 4)
            {
                shift[i] = (rx, ry);
            }
        }

        var biggest = shift.Max(s => Math.Max(Math.Abs(s.X), Math.Abs(s.Y)));
        if (biggest < StaticLimit * Math.Max(1, Math.Sqrt(n) / 4))
        {
            return new (double, double)[n];
        }

        return shift;
    }

    private static (byte[] G, byte[] M, int W, int H)[] BuildPyramid(byte[] grey, byte[] mask, int w, int h)
    {
        var levels = new (byte[] G, byte[] M, int W, int H)[3];
        levels[0] = (grey, mask, w, h);
        for (var l = 1; l < 3; l++)
        {
            var (pg, pm, pw, ph) = levels[l - 1];
            var nw = pw / 2;
            var nh = ph / 2;
            var g = new byte[nw * nh];
            var m = new byte[nw * nh];
            for (var y = 0; y < nh; y++)
            {
                for (var x = 0; x < nw; x++)
                {
                    var a = (2 * y * pw) + (2 * x);
                    g[(y * nw) + x] = (byte)((pg[a] + pg[a + 1] + pg[a + pw] + pg[a + pw + 1] + 2) >> 2);
                    m[(y * nw) + x] = (byte)((pm[a] | pm[a + 1] | pm[a + pw] | pm[a + pw + 1]) != 0 ? 1 : 0);
                }
            }

            levels[l] = (g, m, nw, nh);
        }

        return levels;
    }

    /// <summary>Displacement of the content from frame <c>a</c> to frame <c>b</c> (a point at p on a is at p + d on b), coarse to fine with a sub-pixel refinement.</summary>
    private static (double X, double Y) Pair((byte[] G, byte[] M, int W, int H)[] a, (byte[] G, byte[] M, int W, int H)[] b, double guessX, double guessY)
    {
        var cx = (int)Math.Round(guessX / 4);
        var cy = (int)Math.Round(guessY / 4);
        var radius = 6;
        for (var level = 2; level >= 0; level--)
        {
            var (bx, by) = Best(a[level], b[level], cx, cy, radius, out _);
            if (level == 0)
            {
                return Refine(a[0], b[0], bx, by);
            }

            cx = bx * 2;
            cy = by * 2;
            radius = 2;
        }

        return (0, 0);
    }

    private static (int X, int Y) Best((byte[] G, byte[] M, int W, int H) a, (byte[] G, byte[] M, int W, int H) b, int cx, int cy, int radius, out double cost)
    {
        var best = double.MaxValue;
        var bx = cx;
        var by = cy;
        for (var dy = cy - radius; dy <= cy + radius; dy++)
        {
            for (var dx = cx - radius; dx <= cx + radius; dx++)
            {
                var c = Cost(a, b, dx, dy);
                if (c < best)
                {
                    best = c;
                    bx = dx;
                    by = dy;
                }
            }
        }

        cost = best;
        return (bx, by);
    }

    private static double Cost((byte[] G, byte[] M, int W, int H) a, (byte[] G, byte[] M, int W, int H) b, int dx, int dy)
    {
        var w = a.W;
        var h = a.H;
        var x0 = Math.Max(0, -dx);
        var x1 = Math.Min(w, w - dx);
        var y0 = Math.Max(0, -dy);
        var y1 = Math.Min(h, h - dy);
        if (x1 - x0 < w / 2 || y1 - y0 < h / 2)
        {
            return double.MaxValue;
        }

        long sum = 0;
        var count = 0;
        for (var y = y0; y < y1; y += 2)
        {
            var ra = y * w;
            var rb = (y + dy) * w;
            for (var x = x0; x < x1; x += 2)
            {
                if ((a.M[ra + x] | b.M[rb + x + dx]) != 0)
                {
                    continue;
                }

                sum += Math.Abs(a.G[ra + x] - b.G[rb + x + dx]);
                count++;
            }
        }

        return count < 64 ? double.MaxValue : sum / (double)count;
    }

    private static (double X, double Y) Refine((byte[] G, byte[] M, int W, int H) a, (byte[] G, byte[] M, int W, int H) b, int bx, int by)
    {
        double Para(double l, double c, double r)
        {
            if (l > 1e9 || c > 1e9 || r > 1e9)
            {
                return 0;
            }

            var d = l - (2 * c) + r;
            return d <= 1e-9 ? 0 : Math.Clamp(0.5 * (l - r) / d, -0.5, 0.5);
        }

        var c0 = Cost(a, b, bx, by);
        var fx = Para(Cost(a, b, bx - 1, by), c0, Cost(a, b, bx + 1, by));
        var fy = Para(Cost(a, b, bx, by - 1), c0, Cost(a, b, bx, by + 1));
        return (bx + fx, by + fy);
    }
}
