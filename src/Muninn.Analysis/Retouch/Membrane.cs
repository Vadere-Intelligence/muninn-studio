namespace Muninn.Analysis.Retouch;

/// <summary>
/// Gradient-domain (Poisson) seam correction for a patch pasted over a hole of a window. The patch keeps all of its own gradients (its texture and
/// structure) and is lifted by a correction that equals, along the rim of the hole, the difference between the photo and the patch, and spreads over the
/// hole as the smoothest possible membrane (a harmonic function). It is what Photoshop calls seamless cloning, and it is why a healed spot takes the
/// light and the colour of its surroundings but the grain of the source.
/// </summary>
public static class Membrane
{
    /// <summary>Windows with a shorter side than this are solved directly; bigger ones start from the solution of a half-size problem (a multigrid start).</summary>
    public const int CoarseMinSide = 48;

    /// <summary>
    /// Solves the correction for the pixels where <paramref name="hole"/> is 1. <paramref name="rim"/> (interleaved RGB, window sized) holds the wanted
    /// correction at every pixel outside the hole (only the ones touching it are read). Returns the correction (zero outside the hole).
    /// The membrane is smooth, so a big window is first solved at half the size (recursively) and that solution, enlarged, is the start of the
    /// full-size relaxation: it then only has to settle the last details instead of spreading the rim across the whole hole.
    /// </summary>
    public static float[] Solve(byte[] hole, float[] rim, int w, int h, int maxIterations = 2500, float tolerance = 0.02f, CancellationToken ct = default)
    {
        var correction = new float[w * h * 3];
        var known = new bool[w * h];
        var any = false;
        double s0 = 0, s1 = 0, s2 = 0;
        var count = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                if (hole[i] != 0 || !TouchesHole(hole, w, h, x, y))
                {
                    continue;
                }

                known[i] = true;
                any = true;
                s0 += rim[i * 3];
                s1 += rim[(i * 3) + 1];
                s2 += rim[(i * 3) + 2];
                count++;
            }
        }

        if (!any)
        {
            return correction;
        }

        var mean = new[] { (float)(s0 / count), (float)(s1 / count), (float)(s2 / count) };
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0)
            {
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                correction[(i * 3) + c] = mean[c];
            }
        }

        if (Math.Min(w, h) >= CoarseMinSide)
        {
            ct.ThrowIfCancellationRequested();
            var coarse = Coarsen(hole, rim, known, mean, w, h, out var cw, out var ch, out var chole);
            var solved = Solve(chole, coarse, cw, ch, maxIterations, tolerance, ct);
            Enlarge(solved, chole, cw, ch, hole, w, h, correction);
        }

        Relax(hole, rim, known, correction, w, h, maxIterations, tolerance, ct);
        return correction;
    }

    /// <summary>Successive over-relaxation of the harmonic membrane over the hole, from the values already in <paramref name="correction"/>.</summary>
    private static void Relax(byte[] hole, float[] rim, bool[] known, float[] correction, int w, int h, int maxIterations, float tolerance, CancellationToken ct)
    {
        const float omega = 1.85f;
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            ct.ThrowIfCancellationRequested();
            float change = 0;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = (y * w) + x;
                    if (hole[i] == 0)
                    {
                        continue;
                    }

                    for (var c = 0; c < 3; c++)
                    {
                        float sum = 0;
                        var n = 0;
                        if (x > 0)
                        {
                            Add(i - 1, c, ref sum, ref n);
                        }

                        if (x < w - 1)
                        {
                            Add(i + 1, c, ref sum, ref n);
                        }

                        if (y > 0)
                        {
                            Add(i - w, c, ref sum, ref n);
                        }

                        if (y < h - 1)
                        {
                            Add(i + w, c, ref sum, ref n);
                        }

                        if (n == 0)
                        {
                            continue;
                        }

                        var index = (i * 3) + c;
                        var next = correction[index] + (omega * ((sum / n) - correction[index]));
                        change = Math.Max(change, Math.Abs(next - correction[index]));
                        correction[index] = next;
                    }
                }
            }

            if (change < tolerance)
            {
                break;
            }
        }

        void Add(int j, int channel, ref float sum, ref int n)
        {
            if (hole[j] != 0)
            {
                sum += correction[(j * 3) + channel];
                n++;
            }
            else if (known[j])
            {
                sum += rim[(j * 3) + channel];
                n++;
            }
        }
    }

    /// <summary>The same problem at half the size: a coarse cell is hole when at least two of its four pixels are, and a rim cell carries the mean rim of its known pixels.</summary>
    private static float[] Coarsen(byte[] hole, float[] rim, bool[] known, float[] mean, int w, int h, out int cw, out int ch, out byte[] chole)
    {
        cw = (w + 1) / 2;
        ch = (h + 1) / 2;
        chole = new byte[cw * ch];
        var crim = new float[cw * ch * 3];
        for (var cy = 0; cy < ch; cy++)
        {
            for (var cx = 0; cx < cw; cx++)
            {
                var holes = 0;
                var knowns = 0;
                float r0 = 0, r1 = 0, r2 = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var x = (cx * 2) + dx;
                        var y = (cy * 2) + dy;
                        if (x >= w || y >= h)
                        {
                            continue;
                        }

                        var i = (y * w) + x;
                        if (hole[i] != 0)
                        {
                            holes++;
                        }
                        else if (known[i])
                        {
                            knowns++;
                            r0 += rim[i * 3];
                            r1 += rim[(i * 3) + 1];
                            r2 += rim[(i * 3) + 2];
                        }
                    }
                }

                var ci = (cy * cw) + cx;
                chole[ci] = holes >= 2 ? (byte)1 : (byte)0;
                if (knowns > 0)
                {
                    crim[ci * 3] = r0 / knowns;
                    crim[(ci * 3) + 1] = r1 / knowns;
                    crim[(ci * 3) + 2] = r2 / knowns;
                }
                else
                {
                    crim[ci * 3] = mean[0];
                    crim[(ci * 3) + 1] = mean[1];
                    crim[(ci * 3) + 2] = mean[2];
                }
            }
        }

        return crim;
    }

    /// <summary>Bilinear enlargement of the coarse solution into the hole pixels of the full-size window (coarse cells outside the coarse hole read the nearest hole cell).</summary>
    private static void Enlarge(float[] coarse, byte[] chole, int cw, int ch, byte[] hole, int w, int h, float[] into)
    {
        for (var y = 0; y < h; y++)
        {
            var fy = Math.Clamp((y + 0.5f) / 2f - 0.5f, 0f, ch - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(ch - 1, y0 + 1);
            var ty = fy - y0;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                if (hole[i] == 0)
                {
                    continue;
                }

                var fx = Math.Clamp((x + 0.5f) / 2f - 0.5f, 0f, cw - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(cw - 1, x0 + 1);
                var tx = fx - x0;
                for (var c = 0; c < 3; c++)
                {
                    // Only the four neighbours that are coarse hole carry a solved value; the rest would pull in the rim values.
                    float sum = 0, wsum = 0;
                    Tap(x0, y0, (1 - tx) * (1 - ty));
                    Tap(x1, y0, tx * (1 - ty));
                    Tap(x0, y1, (1 - tx) * ty);
                    Tap(x1, y1, tx * ty);
                    if (wsum > 1e-4f)
                    {
                        into[(i * 3) + c] = sum / wsum;
                    }

                    void Tap(int cx, int cy, float weight)
                    {
                        var ci = (cy * cw) + cx;
                        if (chole[ci] != 0 && weight > 0)
                        {
                            sum += coarse[(ci * 3) + c] * weight;
                            wsum += weight;
                        }
                    }
                }
            }
        }
    }

    public static bool TouchesHole(byte[] hole, int w, int h, int x, int y)
    {
        return (x > 0 && hole[(y * w) + x - 1] != 0)
            || (x < w - 1 && hole[(y * w) + x + 1] != 0)
            || (y > 0 && hole[((y - 1) * w) + x] != 0)
            || (y < h - 1 && hole[((y + 1) * w) + x] != 0);
    }
}
