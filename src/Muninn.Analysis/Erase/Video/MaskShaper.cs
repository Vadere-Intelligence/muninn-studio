namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// Turns the followed masks into the masks that are filled. A cut-out hugs the sharp part of the object, but a person who moves leaves a blur of limb,
/// shadow and motion trail around it, and the follower lags a little; so each frame's mask is joined with its neighbours' (two frames each way), grown,
/// and stretched along the object's own motion, so what trails behind (or leads ahead) falls inside the hole.
/// </summary>
public static class MaskShaper
{
    /// <summary>How many frames each way are joined.</summary>
    public const int TemporalReach = 2;

    /// <summary>The motion trail is covered up to this share of the speed (pixels per frame) in each direction.</summary>
    public const double TrailShare = 0.9;

    /// <summary>The centre of the mask (x, y), or null when empty.</summary>
    public static (double X, double Y)? Centre(byte[] mask, int w, int h)
    {
        double sx = 0;
        double sy = 0;
        long n = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (mask[(y * w) + x] != 0)
                {
                    sx += x;
                    sy += y;
                    n++;
                }
            }
        }

        return n == 0 ? null : (sx / n, sy / n);
    }

    /// <summary>The object's velocity at each frame in pixels per frame (central difference of the mask centre); zero where the mask is empty.</summary>
    public static (double X, double Y)[] Velocities(IReadOnlyList<byte[]> masks, int w, int h)
    {
        var centres = masks.Select(m => Centre(m, w, h)).ToArray();
        var result = new (double X, double Y)[masks.Count];
        for (var i = 0; i < masks.Count; i++)
        {
            if (centres[i] is not { } c)
            {
                continue;
            }

            var a = i > 0 && centres[i - 1] is { } p ? p : c;
            var b = i < masks.Count - 1 && centres[i + 1] is { } q ? q : c;
            var span = (i > 0 && centres[i - 1] is not null ? 1 : 0) + (i < masks.Count - 1 && centres[i + 1] is not null ? 1 : 0);
            result[i] = span == 0 ? (0, 0) : ((b.X - a.X) / span, (b.Y - a.Y) / span);
        }

        return result;
    }

    /// <summary>Copy of <paramref name="mask"/> moved by (<paramref name="dx"/>, <paramref name="dy"/>) pixels, joined into <paramref name="target"/>.</summary>
    public static void UnionShifted(byte[] target, byte[] mask, int w, int h, int dx, int dy)
    {
        for (var y = 0; y < h; y++)
        {
            var ty = y + dy;
            if (ty < 0 || ty >= h)
            {
                continue;
            }

            for (var x = 0; x < w; x++)
            {
                if (mask[(y * w) + x] == 0)
                {
                    continue;
                }

                var tx = x + dx;
                if (tx >= 0 && tx < w)
                {
                    target[(ty * w) + tx] = 1;
                }
            }
        }
    }

    /// <summary>
    /// A mask stretched along <paramref name="vx"/>, <paramref name="vy"/>: the union of copies moved from minus to plus <paramref name="trail"/> pixels along the
    /// direction of the motion, in steps of about two pixels so no gap opens up.
    /// </summary>
    public static byte[] Stretch(byte[] mask, int w, int h, double vx, double vy, double trail)
    {
        var speed = Math.Sqrt((vx * vx) + (vy * vy));
        if (trail < 1 || speed < 0.3)
        {
            return mask;
        }

        var result = (byte[])mask.Clone();
        var ux = vx / speed;
        var uy = vy / speed;
        var steps = Math.Max(1, (int)Math.Ceiling(trail / 2));
        for (var s = -steps; s <= steps; s++)
        {
            if (s == 0)
            {
                continue;
            }

            var d = trail * s / steps;
            UnionShifted(result, mask, w, h, (int)Math.Round(ux * d), (int)Math.Round(uy * d));
        }

        return result;
    }

    /// <summary>The masks the fill uses (see the class summary). Frames without an object stay empty.</summary>
    public static byte[][] Grown(IReadOnlyList<byte[]> masks, int w, int h, double grow)
    {
        var velocity = Velocities(masks, w, h);
        var result = new byte[masks.Count][];
        for (var i = 0; i < masks.Count; i++)
        {
            if (MaskOps.Count(masks[i]) == 0)
            {
                result[i] = masks[i];
                continue;
            }

            var joined = (byte[])masks[i].Clone();
            for (var d = 1; d <= TemporalReach; d++)
            {
                foreach (var j in new[] { i - d, i + d })
                {
                    if (j < 0 || j >= masks.Count)
                    {
                        continue;
                    }

                    var m = masks[j];
                    for (var p = 0; p < joined.Length; p++)
                    {
                        joined[p] |= m[p];
                    }
                }
            }

            var grown = MaskOps.Dilate(joined, w, h, grow);
            var (vx, vy) = velocity[i];
            var speed = Math.Sqrt((vx * vx) + (vy * vy));
            result[i] = Stretch(grown, w, h, vx, vy, Math.Min(0.4 * grow + (TrailShare * speed), 3 * grow));
        }

        return result;
    }
}
