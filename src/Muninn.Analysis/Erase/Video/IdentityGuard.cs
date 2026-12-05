namespace Muninn.Analysis.Erase.Video;

/// <summary>What the identity check decided: the masks to use (empty where the object cannot be told apart from somebody else) and which frames were given up.</summary>
public sealed record IdentityResult(byte[][] Masks, bool[] Flagged);

/// <summary>
/// An independent check that the followed object is still the one the user marked, whatever tracker produced the masks. Starting at each marked frame and
/// walking outwards, every frame's cut-out is compared with the previous accepted one and with the marked frame: what it is wearing (colour histograms of the
/// upper and lower half), how big it is and where it is. When the cut-out suddenly looks like somebody else (a person who crosses the marked one and takes over
/// the mask) the walk stops there, the frames it did not reach get an empty mask and are flagged, so the tool never silently erases a different person:
/// the user sees the flag and marks that moment.
/// </summary>
public static class IdentityGuard
{
    /// <summary>Largest appearance distance (0 equal, 1 nothing in common) to the previous accepted frame.</summary>
    public const double StepLimit = 0.38;

    /// <summary>Largest appearance distance to the nearest marked frame.</summary>
    public const double AnchorLimit = 0.6;

    private const int Bins = 30;

    public sealed record Descriptor(double[] Top, double[] Bottom, double Cx, double Cy, double Width, double Height, int Area);

    public static IdentityResult Check(Func<int, byte[]> rgb, IReadOnlyList<byte[]> masks, int w, int h, IReadOnlyList<int> keyFrames)
    {
        var n = masks.Count;
        var ok = new bool[n];
        var descriptors = new Descriptor?[n];
        Descriptor? DescribeFrame(int i)
        {
            if (descriptors[i] is null && MaskOps.Count(masks[i]) > 0)
            {
                descriptors[i] = Describe(rgb(i), masks[i], w, h);
            }

            return descriptors[i];
        }

        var keys = keyFrames.Distinct().Where(k => k >= 0 && k < n).OrderBy(k => k).ToList();
        foreach (var k in keys)
        {
            ok[k] = true;
        }

        foreach (var k in keys)
        {
            var anchor = DescribeFrame(k);
            if (anchor is null)
            {
                continue;
            }

            foreach (var dir in new[] { -1, 1 })
            {
                var previous = anchor;
                double vx = 0;
                double vy = 0;
                for (var i = k + dir; i >= 0 && i < n; i += dir)
                {
                    if (keys.Contains(i))
                    {
                        break;
                    }

                    if (MaskOps.Count(masks[i]) == 0)
                    {
                        ok[i] = true;
                        continue;
                    }

                    var d = DescribeFrame(i)!;
                    if (!Plausible(d, previous, anchor, vx, vy))
                    {
                        break;
                    }

                    ok[i] = true;
                    vx = (0.6 * vx) + (0.4 * (d.Cx - previous.Cx) * 1);
                    vy = (0.6 * vy) + (0.4 * (d.Cy - previous.Cy) * 1);
                    previous = d;
                }
            }
        }

        var result = new byte[n][];
        var flagged = new bool[n];
        for (var i = 0; i < n; i++)
        {
            flagged[i] = !ok[i] && MaskOps.Count(masks[i]) > 0;
            result[i] = ok[i] ? masks[i] : new byte[masks[i].Length];
        }

        return new IdentityResult(result, flagged);
    }

    /// <summary>True when <paramref name="now"/> can be the object that was <paramref name="previous"/> on the previous accepted frame.</summary>
    public static bool Plausible(Descriptor now, Descriptor previous, Descriptor anchor, double vx, double vy)
    {
        var step = Distance(now, previous);
        var toAnchor = Distance(now, anchor);
        var ratio = now.Area / (double)Math.Max(1, previous.Area);
        var size = Math.Max(previous.Width, previous.Height);
        var jump = Math.Sqrt(Math.Pow(now.Cx - previous.Cx - vx, 2) + Math.Pow(now.Cy - previous.Cy - vy, 2));
        return step <= StepLimit && toAnchor <= AnchorLimit && ratio is >= 0.3 and <= 3.2 && jump <= (0.6 * size) + 6;
    }

    public static double Distance(Descriptor a, Descriptor b)
    {
        return 0.5 * (Bhattacharyya(a.Top, b.Top) + Bhattacharyya(a.Bottom, b.Bottom));
    }

    private static double Bhattacharyya(double[] p, double[] q)
    {
        double s = 0;
        for (var i = 0; i < p.Length; i++)
        {
            s += Math.Sqrt(p[i] * q[i]);
        }

        return Math.Sqrt(Math.Max(0, 1 - s));
    }

    public static Descriptor Describe(byte[] rgb, byte[] mask, int w, int h)
    {
        var inner = MaskOps.Distance(mask, w, h, false);
        var box = MaskOps.Bounds(mask, w, h)!.Value;
        var area = MaskOps.Count(mask);
        // Keep away from the edge, where the cut-out mixes in the background (unless that leaves too little).
        var margin = area > 800 ? 2.5f : 0f;
        var midY = (box.Y0 + box.Y1) / 2;
        var top = new double[Bins];
        var bottom = new double[Bins];
        double sx = 0;
        double sy = 0;
        for (var y = box.Y0; y <= box.Y1; y++)
        {
            for (var x = box.X0; x <= box.X1; x++)
            {
                var p = (y * w) + x;
                if (mask[p] == 0)
                {
                    continue;
                }

                sx += x;
                sy += y;
                if (inner[p] < margin)
                {
                    continue;
                }

                (y <= midY ? top : bottom)[Bin(rgb[p * 3], rgb[(p * 3) + 1], rgb[(p * 3) + 2])]++;
            }
        }

        Normalise(top);
        Normalise(bottom);
        return new Descriptor(top, bottom, sx / area, sy / area, box.X1 - box.X0 + 1, box.Y1 - box.Y0 + 1, area);
    }

    private static void Normalise(double[] h)
    {
        var sum = h.Sum();
        if (sum <= 0)
        {
            Array.Fill(h, 1.0 / h.Length);
            return;
        }

        for (var i = 0; i < h.Length; i++)
        {
            h[i] /= sum;
        }
    }

    /// <summary>Bin of a colour: dull colours by brightness (6 bins), the rest by hue (12) and saturation (2).</summary>
    private static int Bin(byte r, byte g, byte b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var sat = max == 0 ? 0 : (max - min) / (double)max;
        if (sat < 0.18 || max < 40)
        {
            return Math.Min(5, max * 6 / 256);
        }

        double hue;
        var d = (double)(max - min);
        if (max == r)
        {
            hue = ((g - b) / d) % 6;
        }
        else if (max == g)
        {
            hue = ((b - r) / d) + 2;
        }
        else
        {
            hue = ((r - g) / d) + 4;
        }

        if (hue < 0)
        {
            hue += 6;
        }

        var hb = Math.Min(11, (int)(hue * 2));
        return 6 + (hb * 2) + (sat > 0.5 ? 1 : 0);
    }
}
