namespace Muninn.Analysis.Retouch;

/// <summary>
/// Gradient-domain (Poisson) seam correction for a patch pasted over a hole of a window. The patch keeps all of its own gradients (its texture and
/// structure) and is lifted by a correction that equals, along the rim of the hole, the difference between the photo and the patch, and spreads over the
/// hole as the smoothest possible membrane (a harmonic function). It is what Photoshop calls seamless cloning, and it is why a healed spot takes the
/// light and the colour of its surroundings but the grain of the source.
/// </summary>
public static class Membrane
{
    /// <summary>
    /// Solves the correction for the pixels where <paramref name="hole"/> is 1. <paramref name="rim"/> (interleaved RGB, window sized) holds the wanted
    /// correction at every pixel outside the hole (only the ones touching it are read). Returns the correction (zero outside the hole).
    /// </summary>
    public static float[] Solve(byte[] hole, float[] rim, int w, int h, int maxIterations = 2500, float tolerance = 0.02f)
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

        const float omega = 1.85f;
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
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
                        Neighbour(x - 1, y, c);
                        Neighbour(x + 1, y, c);
                        Neighbour(x, y - 1, c);
                        Neighbour(x, y + 1, c);
                        if (n == 0)
                        {
                            continue;
                        }

                        var target = sum / n;
                        var index = (i * 3) + c;
                        var next = correction[index] + (omega * (target - correction[index]));
                        change = Math.Max(change, Math.Abs(next - correction[index]));
                        correction[index] = next;

                        void Neighbour(int nx, int ny, int channel)
                        {
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                            {
                                return;
                            }

                            var j = (ny * w) + nx;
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
                }
            }

            if (change < tolerance)
            {
                break;
            }
        }

        return correction;
    }

    public static bool TouchesHole(byte[] hole, int w, int h, int x, int y)
    {
        return (x > 0 && hole[(y * w) + x - 1] != 0)
            || (x < w - 1 && hole[(y * w) + x + 1] != 0)
            || (y > 0 && hole[((y - 1) * w) + x] != 0)
            || (y < h - 1 && hole[((y + 1) * w) + x] != 0);
    }
}
