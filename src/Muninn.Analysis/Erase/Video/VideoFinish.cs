namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// The last step of the video removal: puts the rebuilt background into the real frame so that it does not look pasted. The lighting of the frames it was
/// taken from can differ a little from the frame it goes into, so the mean difference measured on the ring around the hole is taken out; an averaged fill is
/// cleaner than the camera's picture, so film grain of the level measured around the hole is added to what is missing; the edge is feathered.
/// </summary>
public static class VideoFinish
{
    /// <summary>The largest lighting correction applied, per channel.</summary>
    private const double MaxOffset = 14;

    /// <summary>Robust standard deviation of the noise of the pixels selected by <paramref name="include"/> (luma, difference to the mean of the four neighbours).</summary>
    public static double NoiseSigma(byte[] rgb, int w, int h, Func<int, bool> include)
    {
        var histogram = new int[512];
        var total = 0;
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var i = (y * w) + x;
                if (!include(i) || !include(i - 1) || !include(i + 1) || !include(i - w) || !include(i + w))
                {
                    continue;
                }

                var l = Luma(rgb, i);
                var mean = (Luma(rgb, i - 1) + Luma(rgb, i + 1) + Luma(rgb, i - w) + Luma(rgb, i + w)) / 4;
                var r = Math.Abs(l - mean);
                histogram[Math.Min(511, (int)(r * 2))]++;
                total++;
            }
        }

        if (total < 400)
        {
            return 0;
        }

        var half = total / 2;
        var seen = 0;
        for (var b = 0; b < histogram.Length; b++)
        {
            seen += histogram[b];
            if (seen >= half)
            {
                // median of |residual| = 0.6745 * sd * sqrt(1 + 1/4)
                return ((b + 0.5) / 2) / 0.6745 / 1.118;
            }
        }

        return 0;
    }

    private static double Luma(byte[] rgb, int i)
    {
        return (0.299 * rgb[i * 3]) + (0.587 * rgb[(i * 3) + 1]) + (0.114 * rgb[(i * 3) + 2]);
    }

    /// <summary>
    /// Blends the fill (<paramref name="region"/>, whose <c>Rgb</c> holds the final fill where <c>Status</c> is not 3) into <paramref name="frame"/> using the soft
    /// edge <paramref name="alpha"/> (working-size weights). Returns the grain added (standard deviation, 0 when none).
    /// </summary>
    public static double Compose(byte[] frame, int fullWidth, int fullHeight, PlateRegion region, VideoPasteBack.Prepared alpha, int seed, bool correctLighting = true, bool addGrain = true, bool matchSeam = true, byte[]? people = null)
    {
        var rw = region.Width;
        var rh = region.Height;
        var sx = fullWidth / (double)alpha.Width;
        var sy = fullHeight / (double)alpha.Height;
        var weight = new float[rw * rh];
        for (var y = 0; y < rh; y++)
        {
            var fy = Math.Clamp((((region.Y0 + y) + 0.5) / sy) - 0.5, 0, alpha.Height - 1);
            var iy = (int)fy;
            var ty = (float)(fy - iy);
            var iy2 = Math.Min(alpha.Height - 1, iy + 1);
            for (var x = 0; x < rw; x++)
            {
                var fx = Math.Clamp((((region.X0 + x) + 0.5) / sx) - 0.5, 0, alpha.Width - 1);
                var ix = (int)fx;
                var tx = (float)(fx - ix);
                var ix2 = Math.Min(alpha.Width - 1, ix + 1);
                var top = (alpha.Alpha[(iy * alpha.Width) + ix] * (1 - tx)) + (alpha.Alpha[(iy * alpha.Width) + ix2] * tx);
                var bottom = (alpha.Alpha[(iy2 * alpha.Width) + ix] * (1 - tx)) + (alpha.Alpha[(iy2 * alpha.Width) + ix2] * tx);
                weight[(y * rw) + x] = (top * (1 - ty)) + (bottom * ty);
            }
        }

        // The real frame inside the box, for measuring the grain around the hole.
        var real = new byte[rw * rh * 3];
        for (var y = 0; y < rh; y++)
        {
            Buffer.BlockCopy(frame, ((((region.Y0 + y) * fullWidth) + region.X0) * 3), real, y * rw * 3, rw * 3);
        }

        var outside = new bool[rw * rh];
        for (var i = 0; i < outside.Length; i++)
        {
            outside[i] = weight[i] <= 0.003f && region.Status[i] == 3;
        }

        if (matchSeam)
        {
            MatchSeam(region, weight, real, rw, rh, region.Offset.Select(o => correctLighting ? Math.Clamp(o, -MaxOffset, MaxOffset) : 0).ToArray(), people, fullWidth);
        }

        var sigmaRing = addGrain ? NoiseSigma(real, rw, rh, i => outside[i]) : 0;
        var sigmaFill = addGrain ? NoiseSigma(region.Rgb, rw, rh, i => region.Status[i] != 3 && weight[i] > 0.99f) : 0;
        var deficit = sigmaRing > 0 ? Math.Sqrt(Math.Max(0, (sigmaRing * sigmaRing) - (sigmaFill * sigmaFill))) : 0;
        var rng = new Random(seed);
        var offset = region.Offset.Select(o => correctLighting ? Math.Clamp(o, -MaxOffset, MaxOffset) : 0).ToArray();
        for (var y = 0; y < rh; y++)
        {
            for (var x = 0; x < rw; x++)
            {
                var i = (y * rw) + x;
                var a = weight[i];
                if (a <= 0.003f || region.Status[i] == 3)
                {
                    continue;
                }

                var shared = deficit > 0 ? Gauss(rng) * deficit * 0.85 : 0;
                var o = ((((region.Y0 + y) * fullWidth) + region.X0 + x) * 3);
                for (var c = 0; c < 3; c++)
                {
                    var v = region.Rgb[(i * 3) + c] + offset[c] + shared + (deficit > 0 ? Gauss(rng) * deficit * 0.5 : 0);
                    frame[o + c] = (byte)Math.Clamp((int)Math.Round((frame[o + c] * (1 - a)) + (v * a)), 0, 255);
                }
            }
        }

        return deficit;
    }

    /// <summary>Radius of the neighbourhood the colour step along the seam is measured in, in pixels.</summary>
    private const int SeamRadius = 14;

    /// <summary>The largest colour step taken out along the seam, per channel.</summary>
    private const double SeamLimit = 24;

    /// <summary>How far into the fill the correction reaches (decay length), in pixels.</summary>
    private const double SeamReach = 22;

    /// <summary>The same for the pixels the engine invented (status 0 or 2): further and a little stronger.</summary>
    private const double EngineReach = 60;

    private const double EngineLimit = 32;

    /// <summary>
    /// Takes out the colour step between the fill and the real picture along the edge of the hole (the pale ring a generative fill leaves: it is made at a
    /// smaller size and does not know the exact tone of the surroundings). The step is measured on two thin bands, the fill just inside the edge and the real
    /// picture just outside it, smoothed over <see cref="SeamRadius"/>, and spread into the fill with a decay, so the texture of the fill stays and the far
    /// part of the hole is untouched. People next to the hole (<paramref name="people"/>, full size) are not part of the real picture it is matched to: a dark coat beside the hole must not tint the fill.
    /// </summary>
    public static void MatchSeam(PlateRegion region, float[] weight, byte[] real, int rw, int rh, double[] offset, byte[]? people = null, int fullW = 0)
    {
        var fill = new byte[rw * rh];
        var any = false;
        for (var i = 0; i < fill.Length; i++)
        {
            if (weight[i] > 0.003f && region.Status[i] != 3)
            {
                fill[i] = 1;
                any = true;
            }
        }

        if (!any)
        {
            return;
        }

        var depth = MaskOps.Distance(fill, rw, rh, false);
        var outside = MaskOps.Distance(fill, rw, rh, true);
        // Sums of colour and counts on the two bands, as integral images of 4 planes each.
        var inner = new double[rw * rh * 4];
        var outer = new double[rw * rh * 4];
        for (var i = 0; i < fill.Length; i++)
        {
            if (fill[i] != 0 && depth[i] <= 3)
            {
                inner[i * 4] = region.Rgb[i * 3] + offset[0];
                inner[(i * 4) + 1] = region.Rgb[(i * 3) + 1] + offset[1];
                inner[(i * 4) + 2] = region.Rgb[(i * 3) + 2] + offset[2];
                inner[(i * 4) + 3] = 1;
            }
            else if (fill[i] == 0 && outside[i] <= 3 && outside[i] > 0 && (people is null || Toggles.Off("seam") || people[((region.Y0 + (i / rw)) * fullW) + region.X0 + (i % rw)] == 0))
            {
                outer[i * 4] = real[i * 3];
                outer[(i * 4) + 1] = real[(i * 3) + 1];
                outer[(i * 4) + 2] = real[(i * 3) + 2];
                outer[(i * 4) + 3] = 1;
            }
        }

        var innerSum = BoxSum(inner, rw, rh, SeamRadius);
        var outerSum = BoxSum(outer, rw, rh, SeamRadius);
        for (var i = 0; i < fill.Length; i++)
        {
            if (fill[i] == 0)
            {
                continue;
            }

            var ni = innerSum[(i * 4) + 3];
            var no = outerSum[(i * 4) + 3];
            if (ni < 6 || no < 6)
            {
                continue;
            }

            // What the engine invented has no evidence of its own tone, so the correction reaches further into it than into what the plate rebuilt from real frames.
            var engine = region.Status[i] is 0 or 2 && !Toggles.Off("seam");
            var decay = Math.Exp(-depth[i] / (engine ? EngineReach : SeamReach));
            var limit = engine ? EngineLimit : SeamLimit;
            for (var c = 0; c < 3; c++)
            {
                var step = (outerSum[(i * 4) + c] / no) - (innerSum[(i * 4) + c] / ni);
                step = Math.Clamp(step, -limit, limit) * decay;
                region.Rgb[(i * 3) + c] = (byte)Math.Clamp((int)Math.Round(region.Rgb[(i * 3) + c] + step), 0, 255);
            }
        }
    }

    private static double[] BoxSum(double[] planes, int w, int h, int radius)
    {
        // Separable running sums over a (2r+1) square, 4 planes interleaved.
        var tmp = new double[planes.Length];
        var result = new double[planes.Length];
        for (var y = 0; y < h; y++)
        {
            var acc = new double[4];
            for (var x = 0; x < Math.Min(w, radius); x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    acc[c] += planes[(((y * w) + x) * 4) + c];
                }
            }

            for (var x = 0; x < w; x++)
            {
                var add = x + radius;
                if (add < w)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] += planes[(((y * w) + add) * 4) + c];
                    }
                }

                var drop = x - radius - 1;
                if (drop >= 0)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] -= planes[(((y * w) + drop) * 4) + c];
                    }
                }

                for (var c = 0; c < 4; c++)
                {
                    tmp[(((y * w) + x) * 4) + c] = acc[c];
                }
            }
        }

        for (var x = 0; x < w; x++)
        {
            var acc = new double[4];
            for (var y = 0; y < Math.Min(h, radius); y++)
            {
                for (var c = 0; c < 4; c++)
                {
                    acc[c] += tmp[(((y * w) + x) * 4) + c];
                }
            }

            for (var y = 0; y < h; y++)
            {
                var add = y + radius;
                if (add < h)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] += tmp[(((add * w) + x) * 4) + c];
                    }
                }

                var drop = y - radius - 1;
                if (drop >= 0)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] -= tmp[(((drop * w) + x) * 4) + c];
                    }
                }

                for (var c = 0; c < 4; c++)
                {
                    result[(((y * w) + x) * 4) + c] = acc[c];
                }
            }
        }

        return result;
    }

    private static double Gauss(Random rng)
    {
        // Sum of four uniforms: close enough to a bell for grain, and cheap.
        return ((rng.NextDouble() + rng.NextDouble() + rng.NextDouble() + rng.NextDouble()) - 2.0) * 1.7320508;
    }
}
