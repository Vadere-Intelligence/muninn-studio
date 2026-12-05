namespace Muninn.Analysis.Erase;

/// <summary>
/// Gradient-domain (Poisson) seam blending of a filled hole into the photo around it. The fill keeps all its own gradients (its structure and texture)
/// and is lifted by a correction that is exactly the difference between the photo and the fill along the hole's rim and spreads over the hole as the
/// smoothest possible membrane (a harmonic function). Solving for fill + correction with the photo as boundary is the same as solving the Poisson
/// equation with the fill's gradient field as guidance, and, as the correction is the only unknown, it never loses detail.
/// </summary>
public static class SeamBlend
{
    /// <summary>Radius in pixels of the neighbourhoods whose mean colours are compared along the rim (the mean is robust to grain).</summary>
    public const int RimRadius = 3;

    /// <summary>
    /// Adds to <paramref name="fill"/> (interleaved RGB, <paramref name="side"/> square) the membrane that makes it meet <paramref name="original"/> along
    /// the rim of <paramref name="hole"/> (1 = hole). Only the hole's pixels change.
    /// </summary>
    public static void Apply(float[] original, float[] fill, byte[] hole, int side, int maxIterations = 1500)
    {
        var correction = Correction(original, fill, hole, side, maxIterations);
        if (correction is null)
        {
            return;
        }

        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0)
            {
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                fill[(i * 3) + c] = Math.Clamp(fill[(i * 3) + c] + correction[(i * 3) + c], 0f, 255f);
            }
        }
    }

    /// <summary>The membrane over the hole (zero outside it), or null when there is no hole or no rim to match.</summary>
    public static float[]? Correction(float[] original, float[] fill, byte[] hole, int side, int maxIterations = 1500)
    {
        var box = Bounds(hole, side);
        if (box is null)
        {
            return null;
        }

        // Work window: the hole's box plus the rim radius, so every rim pixel is inside it.
        var pad = RimRadius + 1;
        var x0 = Math.Max(0, box.Value.X0 - pad);
        var y0 = Math.Max(0, box.Value.Y0 - pad);
        var x1 = Math.Min(side - 1, box.Value.X1 + pad);
        var y1 = Math.Min(side - 1, box.Value.Y1 + pad);
        var w = x1 - x0 + 1;
        var h = y1 - y0 + 1;

        var domain = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                domain[(y * w) + x] = hole[((y0 + y) * side) + x0 + x];
            }
        }

        // Rim values: difference of the local means of the photo (outside the hole) and of the fill (inside it), around each pixel just outside the hole.
        var boundary = new float[w * h * 3];
        var isBoundary = new bool[w * h];
        var any = false;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                if (domain[i] != 0 || !TouchesHole(domain, w, h, x, y))
                {
                    continue;
                }

                var inside = 0;
                float b0 = 0, b1 = 0, b2 = 0;
                var photo = new List<(float R, float G, float B)>();
                var near = new List<(float R, float G, float B)>();
                for (var dy = -RimRadius; dy <= RimRadius; dy++)
                {
                    var yy = y + dy;
                    if (yy < 0 || yy >= h)
                    {
                        continue;
                    }

                    for (var dx = -RimRadius; dx <= RimRadius; dx++)
                    {
                        var xx = x + dx;
                        if (xx < 0 || xx >= w)
                        {
                            continue;
                        }

                        var s = (((y0 + yy) * side) + x0 + xx) * 3;
                        if (domain[(yy * w) + xx] != 0)
                        {
                            b0 += fill[s];
                            b1 += fill[s + 1];
                            b2 += fill[s + 2];
                            inside++;
                        }
                        else
                        {
                            photo.Add((original[s], original[s + 1], original[s + 2]));
                            if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1)
                            {
                                near.Add((original[s], original[s + 1], original[s + 2]));
                            }
                        }
                    }
                }

                if (photo.Count == 0 || inside == 0)
                {
                    continue;
                }

                // An edge in the photo right at the rim (a railing, a cable, another object touching the hole): the fill is not supposed to meet its
                // colour there, so this rim pixel does not guide the correction.
                if (EdgeAtRim(photo, near))
                {
                    continue;
                }

                // The median of the photo's pixels: a thin bright object touching the rim (a railing, a cable) does not drag the whole fill towards its colour.
                isBoundary[i] = true;
                any = true;
                boundary[i * 3] = Median(photo, 0) - (b0 / inside);
                boundary[(i * 3) + 1] = Median(photo, 1) - (b1 / inside);
                boundary[(i * 3) + 2] = Median(photo, 2) - (b2 / inside);
            }
        }

        if (!any)
        {
            return null;
        }

        var membrane = Harmonic(domain, isBoundary, boundary, w, h, maxIterations);
        var result = new float[side * side * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                if (domain[i] == 0)
                {
                    continue;
                }

                var d = (((y0 + y) * side) + x0 + x) * 3;
                result[d] = membrane[i * 3];
                result[d + 1] = membrane[(i * 3) + 1];
                result[d + 2] = membrane[(i * 3) + 2];
            }
        }

        return result;
    }

    /// <summary>
    /// Solves the Laplace equation (every unknown equals the mean of its four neighbours) on the pixels where <paramref name="domain"/> is 1, with the
    /// values of <paramref name="boundary"/> (interleaved RGB) at the neighbouring pixels flagged in <paramref name="isBoundary"/>. Red-black
    /// successive over-relaxation, started from a coarse solution so a big hole converges in a few sweeps.
    /// </summary>
    public static float[] Harmonic(byte[] domain, bool[] isBoundary, float[] boundary, int w, int h, int maxIterations = 1500, float tolerance = 0.02f)
    {
        var u = new float[w * h * 3];
        // Start: every unknown takes the mean of the boundary values (cheap, and already close for a flat mismatch).
        double s0 = 0, s1 = 0, s2 = 0;
        var n = 0;
        for (var i = 0; i < isBoundary.Length; i++)
        {
            if (isBoundary[i])
            {
                s0 += boundary[i * 3];
                s1 += boundary[(i * 3) + 1];
                s2 += boundary[(i * 3) + 2];
                n++;
            }
        }

        if (n == 0)
        {
            return u;
        }

        for (var i = 0; i < domain.Length; i++)
        {
            if (domain[i] != 0)
            {
                u[i * 3] = (float)(s0 / n);
                u[(i * 3) + 1] = (float)(s1 / n);
                u[(i * 3) + 2] = (float)(s2 / n);
            }
            else if (isBoundary[i])
            {
                u[i * 3] = boundary[i * 3];
                u[(i * 3) + 1] = boundary[(i * 3) + 1];
                u[(i * 3) + 2] = boundary[(i * 3) + 2];
            }
        }

        var omega = 2f / (1f + MathF.Sin(MathF.PI / (Math.Max(w, h) + 1)));
        omega = Math.Clamp(omega, 1f, 1.97f);
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            float change = 0;
            var lockObject = new object();
            for (var colour = 0; colour < 2; colour++)
            {
                var parity = colour;
                Parallel.For(0, h, () => 0f, (y, _, local) =>
                {
                    for (var x = (y + parity) & 1; x < w; x += 2)
                    {
                        var i = (y * w) + x;
                        if (domain[i] == 0)
                        {
                            continue;
                        }

                        for (var c = 0; c < 3; c++)
                        {
                            float sum = 0;
                            var count = 0;
                            if (x > 0 && (domain[i - 1] != 0 || isBoundary[i - 1]))
                            {
                                sum += u[((i - 1) * 3) + c];
                                count++;
                            }

                            if (x < w - 1 && (domain[i + 1] != 0 || isBoundary[i + 1]))
                            {
                                sum += u[((i + 1) * 3) + c];
                                count++;
                            }

                            if (y > 0 && (domain[i - w] != 0 || isBoundary[i - w]))
                            {
                                sum += u[((i - w) * 3) + c];
                                count++;
                            }

                            if (y < h - 1 && (domain[i + w] != 0 || isBoundary[i + w]))
                            {
                                sum += u[((i + w) * 3) + c];
                                count++;
                            }

                            if (count == 0)
                            {
                                continue;
                            }

                            var target = sum / count;
                            var old = u[(i * 3) + c];
                            var value = old + (omega * (target - old));
                            u[(i * 3) + c] = value;
                            local = Math.Max(local, MathF.Abs(value - old));
                        }
                    }

                    return local;
                }, local =>
                {
                    lock (lockObject)
                    {
                        change = Math.Max(change, local);
                    }
                });
            }

            if (change < tolerance)
            {
                break;
            }
        }

        return u;
    }

    /// <summary>True when the photo's pixels touching the rim differ from those a little further out by more than texture explains.</summary>
    private static bool EdgeAtRim(List<(float R, float G, float B)> photo, List<(float R, float G, float B)> near)
    {
        if (near.Count == 0)
        {
            return false;
        }

        for (var c = 0; c < 3; c++)
        {
            if (Math.Abs(Median(near, c) - Median(photo, c)) > EdgeLimit)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Grey levels by which the colour next to the hole may differ from the colour a few pixels further out before the rim counts as an edge.</summary>
    private const float EdgeLimit = 14f;

    private static float Median(List<(float R, float G, float B)> values, int channel)
    {
        var array = new float[values.Count];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = channel == 0 ? values[i].R : channel == 1 ? values[i].G : values[i].B;
        }

        Array.Sort(array);
        return array[array.Length / 2];
    }

    private static bool TouchesHole(byte[] domain, int w, int h, int x, int y)
    {
        return (x > 0 && domain[(y * w) + x - 1] != 0)
            || (x < w - 1 && domain[(y * w) + x + 1] != 0)
            || (y > 0 && domain[((y - 1) * w) + x] != 0)
            || (y < h - 1 && domain[((y + 1) * w) + x] != 0);
    }

    private static (int X0, int Y0, int X1, int Y1)? Bounds(byte[] hole, int side)
    {
        int x0 = side, y0 = side, x1 = -1, y1 = -1;
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                if (hole[(y * side) + x] != 0)
                {
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
            }
        }

        return x1 < 0 ? null : (x0, y0, x1, y1);
    }
}
