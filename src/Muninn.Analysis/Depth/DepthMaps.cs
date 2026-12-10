using Muninn.Core.Looks;

namespace Muninn.Analysis.Depth;

/// <summary>
/// The arithmetic around a depth map, all on plain float planes so it can be tested without a model: stretching, edge-aware refinement with the photo (a guided
/// filter, so the depth edges follow the edges of the picture), the split of near and far (Otsu), the facts the director uses and the pull-push fill.
/// Depth is 0 (far) to 1 (near) everywhere in here.
/// </summary>
public static class DepthMaps
{
    /// <summary>Percentiles that become 0 and 1 when the model's output is stretched (so one specular speck or one far peak does not squash the rest).</summary>
    private const double LowPercentile = 0.02;

    private const double HighPercentile = 0.98;

    /// <summary>
    /// Stretches the raw output of the model (larger = nearer) to 0..1 and reports how much range there was relative to the nearest thing: a flat wall, a document or a
    /// screenshot has almost none.
    /// </summary>
    public static (float[] Depth, double Contrast) Normalise(float[] raw)
    {
        var low = Percentile(raw, LowPercentile);
        var high = Percentile(raw, HighPercentile);
        var range = Math.Max(1e-6f, high - low);
        var depth = new float[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            depth[i] = Math.Clamp((raw[i] - low) / range, 0f, 1f);
        }

        return (depth, Math.Clamp(range / Math.Max(1e-6, Math.Abs(high)), 0, 1));
    }

    public static float Percentile(float[] values, double fraction)
    {
        var copy = (float[])values.Clone();
        Array.Sort(copy);
        return copy[Math.Clamp((int)(fraction * (copy.Length - 1)), 0, copy.Length - 1)];
    }

    public static float[] Resize(float[] src, int sw, int sh, int dw, int dh)
    {
        if (sw == dw && sh == dh)
        {
            return (float[])src.Clone();
        }

        var dst = new float[dw * dh];
        var sx = (float)sw / dw;
        var sy = (float)sh / dh;
        for (var y = 0; y < dh; y++)
        {
            var fy = Math.Clamp((y + 0.5f) * sy - 0.5f, 0, sh - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, sh - 1);
            var wy = fy - y0;
            for (var x = 0; x < dw; x++)
            {
                var fx = Math.Clamp((x + 0.5f) * sx - 0.5f, 0, sw - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, sw - 1);
                var wx = fx - x0;
                dst[(y * dw) + x] = ((src[(y0 * sw) + x0] * (1 - wx)) + (src[(y0 * sw) + x1] * wx)) * (1 - wy) + ((src[(y1 * sw) + x0] * (1 - wx)) + (src[(y1 * sw) + x1] * wx)) * wy;
            }
        }

        return dst;
    }

    /// <summary>Mean over a square window of radius <paramref name="radius"/> (the edges repeat), by running sums: the cost does not depend on the radius.</summary>
    public static float[] BoxBlur(float[] src, int w, int h, int radius)
    {
        if (radius <= 0)
        {
            return (float[])src.Clone();
        }

        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        var span = (2 * radius) + 1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            double sum = 0;
            for (var k = -radius; k <= radius; k++)
            {
                sum += src[row + Math.Clamp(k, 0, w - 1)];
            }

            for (var x = 0; x < w; x++)
            {
                tmp[row + x] = (float)(sum / span);
                sum += src[row + Math.Min(x + radius + 1, w - 1)] - src[row + Math.Max(x - radius, 0)];
            }
        }

        for (var x = 0; x < w; x++)
        {
            double sum = 0;
            for (var k = -radius; k <= radius; k++)
            {
                sum += tmp[(Math.Clamp(k, 0, h - 1) * w) + x];
            }

            for (var y = 0; y < h; y++)
            {
                dst[(y * w) + x] = (float)(sum / span);
                sum += tmp[(Math.Min(y + radius + 1, h - 1) * w) + x] - tmp[(Math.Max(y - radius, 0) * w) + x];
            }
        }

        return dst;
    }

    /// <summary>
    /// Guided filter (He, Sun and Tang): smooths <paramref name="p"/> but keeps the edges that <paramref name="guide"/> (the photo's luma, 0..1) has, so the border of
    /// a near object in the depth map lands on the border of the object in the photo instead of a soft blob around it.
    /// </summary>
    public static float[] GuidedFilter(float[] p, float[] guide, int w, int h, int radius, float epsilon)
    {
        var n = p.Length;
        var meanI = BoxBlur(guide, w, h, radius);
        var meanP = BoxBlur(p, w, h, radius);
        var ii = new float[n];
        var ip = new float[n];
        for (var i = 0; i < n; i++)
        {
            ii[i] = guide[i] * guide[i];
            ip[i] = guide[i] * p[i];
        }

        var corrI = BoxBlur(ii, w, h, radius);
        var corrIp = BoxBlur(ip, w, h, radius);
        var a = new float[n];
        var b = new float[n];
        for (var i = 0; i < n; i++)
        {
            var variance = corrI[i] - (meanI[i] * meanI[i]);
            var covariance = corrIp[i] - (meanI[i] * meanP[i]);
            a[i] = covariance / (variance + epsilon);
            b[i] = meanP[i] - (a[i] * meanI[i]);
        }

        var meanA = BoxBlur(a, w, h, radius);
        var meanB = BoxBlur(b, w, h, radius);
        var q = new float[n];
        for (var i = 0; i < n; i++)
        {
            q[i] = Math.Clamp((meanA[i] * guide[i]) + meanB[i], 0f, 1f);
        }

        return q;
    }

    /// <summary>The level that best splits the depth in a far and a near group (Otsu), how clean that split is (between-class share of the variance) and the mean of each group.</summary>
    public static (float Threshold, double Separation, double FarMean, double NearMean) Otsu(float[] depth)
    {
        const int Bins = 256;
        var histogram = new double[Bins];
        foreach (var v in depth)
        {
            histogram[Math.Clamp((int)(v * (Bins - 1) + 0.5f), 0, Bins - 1)]++;
        }

        double total = depth.Length;
        double sumAll = 0;
        for (var i = 0; i < Bins; i++)
        {
            sumAll += i * histogram[i];
        }

        // Between-class variance for every possible split; when a stretch of splits is equally good (two flat levels with nothing between), the middle of the stretch is the level.
        var betweenAt = new double[Bins];
        var means = new (double Far, double Near)[Bins];
        double weightFar = 0, sumFar = 0, bestVariance = -1;
        for (var i = 0; i < Bins - 1; i++)
        {
            weightFar += histogram[i];
            sumFar += i * histogram[i];
            var weightNear = total - weightFar;
            if (weightFar < 1 || weightNear < 1)
            {
                continue;
            }

            var meanFar = sumFar / weightFar;
            var meanNear = (sumAll - sumFar) / weightNear;
            betweenAt[i] = weightFar * weightNear * (meanFar - meanNear) * (meanFar - meanNear);
            means[i] = (meanFar, meanNear);
            bestVariance = Math.Max(bestVariance, betweenAt[i]);
        }

        int first = -1, last = -1;
        for (var i = 0; i < Bins - 1; i++)
        {
            if (bestVariance > 0 && betweenAt[i] >= bestVariance * (1 - 1e-6))
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        var bestIndex = first < 0 ? Bins / 2 : (first + last) / 2;
        var bestThreshold = bestIndex + 0.5;
        var bestFarMean = first < 0 ? 0 : means[first].Far;
        var bestNearMean = first < 0 ? 1 : means[first].Near;

        double mean = sumAll / total;
        double variance = 0;
        for (var i = 0; i < Bins; i++)
        {
            variance += histogram[i] * (i - mean) * (i - mean);
        }

        var separation = variance <= 0 || bestVariance < 0 ? 0 : Math.Clamp(bestVariance / total / variance, 0, 1);
        return ((float)(bestThreshold / (Bins - 1)), separation, bestFarMean / (Bins - 1), bestNearMean / (Bins - 1));
    }

    /// <summary>Share of the foreground pixels that belong to its biggest connected piece (4-neighbours), worked out on a reduced mask.</summary>
    public static double MainShare(byte[] mask, int w, int h)
    {
        var step = Math.Max(1, Math.Max(w, h) / 160);
        var sw = Math.Max(1, w / step);
        var sh = Math.Max(1, h / step);
        var small = new byte[sw * sh];
        var count = 0;
        for (var y = 0; y < sh; y++)
        {
            for (var x = 0; x < sw; x++)
            {
                if (mask[((y * step) * w) + (x * step)] != 0)
                {
                    small[(y * sw) + x] = 1;
                    count++;
                }
            }
        }

        if (count == 0)
        {
            return 0;
        }

        var seen = new bool[small.Length];
        var stack = new Stack<int>();
        var biggest = 0;
        for (var start = 0; start < small.Length; start++)
        {
            if (small[start] == 0 || seen[start])
            {
                continue;
            }

            var size = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                size++;
                var x = i % sw;
                var y = i / sw;
                foreach (var j in new[] { x > 0 ? i - 1 : -1, x < sw - 1 ? i + 1 : -1, y > 0 ? i - sw : -1, y < sh - 1 ? i + sw : -1 })
                {
                    if (j >= 0 && small[j] != 0 && !seen[j])
                    {
                        seen[j] = true;
                        stack.Push(j);
                    }
                }
            }

            biggest = Math.Max(biggest, size);
        }

        return biggest / (double)count;
    }

    /// <summary>Share of the pixels of the outermost ring of the frame that the mask covers.</summary>
    public static double BorderShare(byte[] mask, int w, int h)
    {
        var ring = Math.Max(1, Math.Min(w, h) / 100);
        long covered = 0;
        long total = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (x >= ring && x < w - ring && y >= ring && y < h - ring)
                {
                    x = w - ring - 1;
                    continue;
                }

                total++;
                if (mask[(y * w) + x] != 0)
                {
                    covered++;
                }
            }
        }

        return total == 0 ? 0 : covered / (double)total;
    }

    /// <summary>The facts that say whether a depth map has a clear foreground: Otsu's split of near and far and what the near part looks like.</summary>
    public static Depth3dFacts Analyse(float[] depth, int w, int h, double contrast, out float threshold)
    {
        var (t, separation, farMean, nearMean) = Otsu(depth);
        threshold = t;
        var mask = new byte[depth.Length];
        var near = 0;
        for (var i = 0; i < depth.Length; i++)
        {
            if (depth[i] > t)
            {
                mask[i] = 1;
                near++;
            }
        }

        return new Depth3dFacts(near / (double)depth.Length, BorderShare(mask, w, h), separation, nearMean - farMean, MainShare(mask, w, h), contrast);
    }

    /// <summary>
    /// Fills the pixels that are not <paramref name="known"/> from the ones that are, by pull-push: the known values are averaged into a pyramid and every gap takes the
    /// value of the first level where something was known around it, smoothly interpolated. <paramref name="values"/> holds <paramref name="channels"/> interleaved values per pixel.
    /// </summary>
    public static float[] PullPush(float[] values, byte[] known, int w, int h, int channels)
    {
        var sumLevels = new List<float[]>();
        var weightLevels = new List<float[]>();
        var sizes = new List<(int W, int H)>();
        var sum0 = new float[w * h * channels];
        var weight0 = new float[w * h];
        for (var i = 0; i < weight0.Length; i++)
        {
            if (known[i] == 0)
            {
                continue;
            }

            weight0[i] = 1;
            for (var c = 0; c < channels; c++)
            {
                sum0[(i * channels) + c] = values[(i * channels) + c];
            }
        }

        sumLevels.Add(sum0);
        weightLevels.Add(weight0);
        sizes.Add((w, h));
        while (sizes[^1].W > 1 || sizes[^1].H > 1)
        {
            var (pw, ph) = sizes[^1];
            var nw = Math.Max(1, (pw + 1) / 2);
            var nh = Math.Max(1, (ph + 1) / 2);
            var sum = new float[nw * nh * channels];
            var weight = new float[nw * nh];
            for (var y = 0; y < ph; y++)
            {
                for (var x = 0; x < pw; x++)
                {
                    var from = (y * pw) + x;
                    var to = ((y / 2) * nw) + (x / 2);
                    var wt = weightLevels[^1][from];
                    if (wt <= 0)
                    {
                        continue;
                    }

                    weight[to] += wt;
                    for (var c = 0; c < channels; c++)
                    {
                        sum[(to * channels) + c] += sumLevels[^1][(from * channels) + c];
                    }
                }
            }

            sumLevels.Add(sum);
            weightLevels.Add(weight);
            sizes.Add((nw, nh));
        }

        // From the coarsest level down: the mean of what is known there, or the interpolated level above where nothing is.
        var filled = new float[sizes.Count][];
        for (var level = sizes.Count - 1; level >= 0; level--)
        {
            var (lw, lh) = sizes[level];
            var image = new float[lw * lh * channels];
            for (var y = 0; y < lh; y++)
            {
                for (var x = 0; x < lw; x++)
                {
                    var i = (y * lw) + x;
                    var wt = weightLevels[level][i];
                    for (var c = 0; c < channels; c++)
                    {
                        if (wt > 0)
                        {
                            image[(i * channels) + c] = sumLevels[level][(i * channels) + c] / wt;
                        }
                        else if (level + 1 < sizes.Count)
                        {
                            image[(i * channels) + c] = Sample(filled[level + 1], sizes[level + 1].W, sizes[level + 1].H, channels, c, (x + 0.5f) / 2f - 0.5f, (y + 0.5f) / 2f - 0.5f);
                        }
                    }
                }
            }

            filled[level] = image;
        }

        return filled[0];
    }

    private static float Sample(float[] image, int w, int h, int channels, int channel, float fx, float fy)
    {
        fx = Math.Clamp(fx, 0, w - 1);
        fy = Math.Clamp(fy, 0, h - 1);
        var x0 = (int)fx;
        var y0 = (int)fy;
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var wx = fx - x0;
        var wy = fy - y0;
        float At(int x, int y) => image[(((y * w) + x) * channels) + channel];
        return ((At(x0, y0) * (1 - wx)) + (At(x1, y0) * wx)) * (1 - wy) + ((At(x0, y1) * (1 - wx)) + (At(x1, y1) * wx)) * wy;
    }
}
