namespace Muninn.Core.Looks;

/// <summary>A straight line segment found in a photo, in pixels of the picture it was found in (y down).</summary>
public readonly record struct LineSegment(double X1, double Y1, double X2, double Y2, double Width)
{
    public double Length => Math.Sqrt(((X2 - X1) * (X2 - X1)) + ((Y2 - Y1) * (Y2 - Y1)));

    /// <summary>Degrees the segment is turned from straight up, clockwise, in (-90, 90]: 0 = vertical, 90 = horizontal.</summary>
    public double AngleFromVertical
    {
        get
        {
            var a = Math.Atan2(X2 - X1, Y2 - Y1) * 180 / Math.PI;
            while (a > 90)
            {
                a -= 180;
            }

            while (a <= -90)
            {
                a += 180;
            }

            return a;
        }
    }
}

/// <summary>
/// Finds straight edges in a small grey copy of a photo, in the manner of the Line Segment Detector (von Gioi et al. 2010): the gradient of every pixel gives the
/// direction of the edge through it, the pixels are visited from the strongest gradient down and grown into regions of alike direction, and each region that is long,
/// thin and straight becomes a segment. Written from the paper's description (no code or licence to carry); simplified: a fixed tolerance instead of the a-contrario
/// validation, and shape checks instead of the rectangle refinement.
/// </summary>
public static class LineDetector
{
    /// <summary>Angle, in radians, two neighbouring pixels may differ in direction and still belong to one region.</summary>
    private const double Tolerance = Math.PI / 8;

    private const double MinGradient = 5.5;

    /// <summary>The segments of a grey picture (0..255, row major), longest first, at most <paramref name="max"/>.</summary>
    public static List<LineSegment> Detect(float[] gray, int w, int h, int max = 300)
    {
        if (gray.Length != w * h)
        {
            throw new ArgumentException("The plane does not match its size.", nameof(gray));
        }

        if (w < 16 || h < 16)
        {
            return [];
        }

        var smooth = Blur(gray, w, h);
        var mag = new float[w * h];
        var ang = new float[w * h];
        var seeds = new List<int>();
        for (var y = 0; y < h - 1; y++)
        {
            for (var x = 0; x < w - 1; x++)
            {
                var i = (y * w) + x;
                var a = smooth[i];
                var b = smooth[i + 1];
                var c = smooth[i + w];
                var d = smooth[i + w + 1];
                var gx = (b + d - a - c) / 2;
                var gy = (c + d - a - b) / 2;
                var m = MathF.Sqrt((gx * gx) + (gy * gy));
                mag[i] = m;
                // The direction of the edge itself: perpendicular to the gradient.
                ang[i] = MathF.Atan2(gx, -gy);
                if (m > MinGradient)
                {
                    seeds.Add(i);
                }
            }
        }

        seeds.Sort((p, q) => mag[q].CompareTo(mag[p]));
        var used = new bool[w * h];
        var minLength = Math.Max(14, 0.07 * Math.Min(w, h));
        var found = new List<LineSegment>();
        var stack = new Stack<int>();
        var region = new List<int>();
        foreach (var seed in seeds)
        {
            if (used[seed])
            {
                continue;
            }

            region.Clear();
            stack.Push(seed);
            used[seed] = true;
            double sx = Math.Cos(ang[seed]);
            double sy = Math.Sin(ang[seed]);
            var dir = (double)ang[seed];
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                region.Add(p);
                var px = p % w;
                var py = p / w;
                for (var dy = -1; dy <= 1; dy++)
                {
                    var ny = py + dy;
                    if (ny < 0 || ny >= h - 1)
                    {
                        continue;
                    }

                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = px + dx;
                        if ((dx == 0 && dy == 0) || nx < 0 || nx >= w - 1)
                        {
                            continue;
                        }

                        var n = (ny * w) + nx;
                        if (used[n] || mag[n] <= MinGradient || AngleDiff(ang[n], dir) >= Tolerance)
                        {
                            continue;
                        }

                        used[n] = true;
                        stack.Push(n);
                        sx += Math.Cos(ang[n]);
                        sy += Math.Sin(ang[n]);
                        dir = Math.Atan2(sy, sx);
                    }
                }
            }

            if (region.Count >= 10 && Fit(region, mag, w, dir, minLength) is { } seg)
            {
                found.Add(seg);
            }
        }

        found.Sort((p, q) => q.Length.CompareTo(p.Length));
        return found.Count > max ? found.GetRange(0, max) : found;
    }

    /// <summary>The segment a region of pixels describes, or null when it is too short, too fat or not straight.</summary>
    private static LineSegment? Fit(List<int> region, float[] mag, int w, double dir, double minLength)
    {
        double wsum = 0;
        double cx = 0;
        double cy = 0;
        foreach (var p in region)
        {
            var m = mag[p];
            wsum += m;
            cx += ((p % w) + 0.5) * m;
            cy += ((p / w) + 0.5) * m;
        }

        cx /= wsum;
        cy /= wsum;
        double sxx = 0;
        double syy = 0;
        double sxy = 0;
        foreach (var p in region)
        {
            var m = mag[p];
            var dx = ((p % w) + 0.5) - cx;
            var dy = ((p / w) + 0.5) - cy;
            sxx += m * dx * dx;
            syy += m * dy * dy;
            sxy += m * dx * dy;
        }

        sxx /= wsum;
        syy /= wsum;
        sxy /= wsum;
        var theta = 0.5 * Math.Atan2(2 * sxy, sxx - syy);
        var ux = Math.Cos(theta);
        var uy = Math.Sin(theta);
        // The axis must agree with the direction of the edges that made the region (mod 180 degrees).
        var turn = Math.Abs(AngleDiff(theta, dir));
        if (Math.Min(turn, Math.PI - turn) > Tolerance)
        {
            return null;
        }

        double tmin = double.MaxValue;
        double tmax = double.MinValue;
        double nmin = double.MaxValue;
        double nmax = double.MinValue;
        double perp = 0;
        foreach (var p in region)
        {
            var dx = ((p % w) + 0.5) - cx;
            var dy = ((p / w) + 0.5) - cy;
            var t = (dx * ux) + (dy * uy);
            var n = (-dx * uy) + (dy * ux);
            tmin = Math.Min(tmin, t);
            tmax = Math.Max(tmax, t);
            nmin = Math.Min(nmin, n);
            nmax = Math.Max(nmax, n);
            perp += n * n;
        }

        var length = tmax - tmin + 1;
        var width = nmax - nmin + 1;
        var rms = Math.Sqrt(perp / region.Count);
        if (length < minLength || length / width < 4.5 || rms > 1.6 + (length * 0.012))
        {
            return null;
        }

        return new LineSegment(cx + (tmin * ux), cy + (tmin * uy), cx + (tmax * ux), cy + (tmax * uy), width);
    }

    /// <summary>Smallest difference between two angles, in radians, 0..pi.</summary>
    private static double AngleDiff(double a, double b)
    {
        var d = Math.Abs(a - b) % (2 * Math.PI);
        return d > Math.PI ? (2 * Math.PI) - d : d;
    }

    private static float[] Blur(float[] src, int w, int h)
    {
        float[] k = [0.0625f, 0.25f, 0.375f, 0.25f, 0.0625f];
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                float acc = 0;
                for (var i = -2; i <= 2; i++)
                {
                    acc += src[(y * w) + Math.Clamp(x + i, 0, w - 1)] * k[i + 2];
                }

                tmp[(y * w) + x] = acc;
            }
        }

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                float acc = 0;
                for (var i = -2; i <= 2; i++)
                {
                    acc += tmp[(Math.Clamp(y + i, 0, h - 1) * w) + x] * k[i + 2];
                }

                dst[(y * w) + x] = acc;
            }
        }

        return dst;
    }
}
