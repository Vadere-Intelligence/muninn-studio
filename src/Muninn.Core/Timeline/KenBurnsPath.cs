using Muninn.Core.Model;

namespace Muninn.Core.Timeline;

/// <summary>
/// Camera path through the points of a <see cref="KenBurns"/> that has <see cref="KenBurns.Timing"/>.
/// The window moves on a monotone cubic through its centre and log(size), so the zoom feels uniform and the speed never jumps;
/// it eases into and out of every pause and the ends. The same maths lives in renderer/src/kenburns.ts: keep them identical.
/// </summary>
public static class KenBurnsPath
{
    /// <summary>Seconds a stretch of unit visual distance takes at normal speed.</summary>
    public const double SecondsPerUnit = 6;

    /// <summary>Distance every stretch counts at least, so a tiny move still takes some time.</summary>
    public const double MinDistance = 0.15;

    private const double MaxHoldShare = 0.8;
    private const double MinSize = 1e-4;

    private sealed class Path
    {
        public required double[][] Channels { get; init; } // per point: cx, cy, ln w, ln h
        public required double[] Weights { get; init; } // per stretch (index i = arriving at point i + 1)
        public required double[] Holds { get; init; } // per point
    }

    /// <summary>Seconds the path takes when it is left to its own speeds: the pauses plus every stretch at its speed.</summary>
    public static double NaturalSeconds(KenBurns kb)
    {
        var path = Build(kb);
        var total = 0.0;
        foreach (var hold in path.Holds)
        {
            total += hold;
        }

        foreach (var weight in path.Weights)
        {
            total += SecondsPerUnit * weight;
        }

        return total;
    }

    /// <summary>The window at a local frame of a clip of <paramref name="frames"/> frames.</summary>
    public static Rect At(KenBurns kb, int localFrame, int frames, double fps)
    {
        var path = Build(kb);
        var n = path.Weights.Length;
        var total = frames <= 1 ? 0 : (frames - 1) / fps;
        var u = frames <= 1 ? total : Math.Clamp(localFrame / fps, 0, total);

        var holdSum = 0.0;
        foreach (var hold in path.Holds)
        {
            holdSum += hold;
        }

        var holdScale = holdSum > total * MaxHoldShare && holdSum > 0 ? total * MaxHoldShare / holdSum : 1;
        var moving = total - (holdSum * holdScale);
        var weightSum = 0.0;
        foreach (var weight in path.Weights)
        {
            weightSum += weight;
        }

        var seg = new double[n];
        var arrive = new double[n + 1];
        var leave = new double[n + 1];
        leave[0] = path.Holds[0] * holdScale;
        for (var i = 1; i <= n; i++)
        {
            seg[i - 1] = Math.Max(1e-9, moving * path.Weights[i - 1] / weightSum);
            arrive[i] = leave[i - 1] + seg[i - 1];
            leave[i] = arrive[i] + (path.Holds[i] * holdScale);
        }

        var linearEnds = kb.Easing == Easing.Linear;
        var tangents = new double[4][];
        for (var c = 0; c < 4; c++)
        {
            tangents[c] = Tangents(path, c, seg, linearEnds);
        }

        var values = new double[4];
        if (u <= leave[0])
        {
            for (var c = 0; c < 4; c++)
            {
                values[c] = path.Channels[0][c];
            }
        }
        else
        {
            var found = false;
            for (var i = 1; i <= n && !found; i++)
            {
                if (u < arrive[i])
                {
                    var s = (u - leave[i - 1]) / seg[i - 1];
                    for (var c = 0; c < 4; c++)
                    {
                        values[c] = Hermite(path.Channels[i - 1][c], path.Channels[i][c], tangents[c][i - 1] * seg[i - 1], tangents[c][i] * seg[i - 1], s);
                    }

                    found = true;
                }
                else if (u <= leave[i])
                {
                    for (var c = 0; c < 4; c++)
                    {
                        values[c] = path.Channels[i][c];
                    }

                    found = true;
                }
            }

            if (!found)
            {
                for (var c = 0; c < 4; c++)
                {
                    values[c] = path.Channels[n][c];
                }
            }
        }

        var w = Math.Clamp(Math.Exp(values[2]), MinSize, 1);
        var h = Math.Clamp(Math.Exp(values[3]), MinSize, 1);
        var x = Math.Clamp(values[0] - (w / 2), 0, 1 - w);
        var y = Math.Clamp(values[1] - (h / 2), 0, 1 - h);
        return new Rect(x, y, w, h);
    }

    private static Path Build(KenBurns kb)
    {
        var rects = new List<Rect>(2 + (kb.Via?.Count ?? 0)) { kb.From };
        if (kb.Via is not null)
        {
            rects.AddRange(kb.Via);
        }

        rects.Add(kb.To);
        var channels = new double[rects.Count][];
        var holds = new double[rects.Count];
        for (var i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            var w = Math.Max(r.W, MinSize);
            var h = Math.Max(r.H, MinSize);
            channels[i] = new[] { r.X + (r.W / 2), r.Y + (r.H / 2), Math.Log(w), Math.Log(h) };
            holds[i] = kb.Timing is not null && i < kb.Timing.Count ? Math.Max(0, kb.Timing[i].Hold) : 0;
        }

        var weights = new double[rects.Count - 1];
        for (var i = 1; i < rects.Count; i++)
        {
            var speed = kb.Timing is not null && i < kb.Timing.Count && kb.Timing[i].Speed > 0 ? Math.Clamp(kb.Timing[i].Speed, 0.1, 10) : 1;
            var a = channels[i - 1];
            var b = channels[i];
            var dist = Math.Sqrt(((b[0] - a[0]) * (b[0] - a[0])) + ((b[1] - a[1]) * (b[1] - a[1]))) + (0.5 * Math.Abs(b[2] - a[2]));
            weights[i - 1] = (MinDistance + dist) / speed;
        }

        return new Path { Channels = channels, Weights = weights, Holds = holds };
    }

    /// <summary>Slope (per second) of a channel at every point: zero on pauses and eased ends, a harmonic mean of the neighbouring slopes elsewhere (never overshoots).</summary>
    private static double[] Tangents(Path path, int channel, double[] seg, bool linearEnds)
    {
        var n = seg.Length;
        var slopes = new double[n];
        for (var i = 0; i < n; i++)
        {
            slopes[i] = (path.Channels[i + 1][channel] - path.Channels[i][channel]) / seg[i];
        }

        var m = new double[n + 1];
        for (var i = 0; i <= n; i++)
        {
            if (path.Holds[i] > 0)
            {
                m[i] = 0;
            }
            else if (i == 0)
            {
                m[i] = linearEnds ? slopes[0] : 0;
            }
            else if (i == n)
            {
                m[i] = linearEnds ? slopes[n - 1] : 0;
            }
            else
            {
                var (left, right) = (slopes[i - 1], slopes[i]);
                m[i] = left * right <= 0 ? 0 : 2 * left * right / (left + right);
            }
        }

        return m;
    }

    private static double Hermite(double p0, double p1, double m0, double m1, double s)
    {
        var s2 = s * s;
        var s3 = s2 * s;
        return (((2 * s3) - (3 * s2) + 1) * p0) + ((s3 - (2 * s2) + s) * m0) + (((-2 * s3) + (3 * s2)) * p1) + ((s3 - s2) * m1);
    }
}
