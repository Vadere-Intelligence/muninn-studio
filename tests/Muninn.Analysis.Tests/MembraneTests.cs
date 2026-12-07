using System.Diagnostics;
using Muninn.Analysis.Retouch;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class MembraneTests
{
    /// <summary>The solver as it was before the multigrid start: plain relaxation from the mean of the rim.</summary>
    private static class Reference
    {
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
                if (hole[i] != 0 || !Muninn.Analysis.Retouch.Membrane.TouchesHole(hole, w, h, x, y))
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

    }

    /// <summary>A rim that varies smoothly around a hole shaped as a stadium (a thick stroke), in window coordinates.</summary>
    private static (byte[] Hole, float[] Rim) Stroke(int w, int h, double x0, double x1, double cy, double radius)
    {
        var hole = new byte[w * h];
        var rim = new float[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var px = Math.Clamp(x, x0, x1);
                var d = Math.Sqrt(((x - px) * (x - px)) + ((y - cy) * (y - cy)));
                var i = (y * w) + x;
                hole[i] = d <= radius ? (byte)1 : (byte)0;
                rim[i * 3] = (float)(20 * Math.Sin(x * 0.011) + (y * 0.05));
                rim[(i * 3) + 1] = (float)(-15 * Math.Cos(y * 0.013) + (x * 0.03));
                rim[(i * 3) + 2] = (float)(8 * Math.Sin((x + y) * 0.007));
            }
        }

        return (hole, rim);
    }

    [Fact]
    public void TheMultigridStartGivesTheSameMembraneAsThePlainSolver()
    {
        const int w = 150;
        const int h = 110;
        var (hole, rim) = Stroke(w, h, 40, 110, 55, 28);
        var plain = Reference.Solve(hole, rim, w, h);
        var fast = Membrane.Solve(hole, rim, w, h);
        double sum = 0;
        double worst = 0;
        var n = 0;
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0)
            {
                Assert.Equal(0f, fast[i * 3]);
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                var d = Math.Abs(plain[(i * 3) + c] - fast[(i * 3) + c]);
                sum += d;
                worst = Math.Max(worst, d);
                n++;
            }
        }

        Assert.True(sum / n < 0.5, $"mean difference {sum / n:F3} levels");
        Assert.True(worst < 2.5, $"largest difference {worst:F3} levels");
    }

    [Fact]
    public void ALargeStrokeIsSolvedInSeconds()
    {
        // About a maximum-size heal piece on a 4K photo: a 2300 x 460 px stroke in a window of 2800 x 800.
        const int w = 2800;
        const int h = 800;
        var (hole, rim) = Stroke(w, h, 500, 2300, 400, 230);
        var watch = Stopwatch.StartNew();
        var result = Membrane.Solve(hole, rim, w, h);
        watch.Stop();
        // 25 s on a desktop; shared CI runners (two to four cores, other test classes running in parallel) took 41-44 s, so CI only catches a
        // gross regression there.
        var limit = Environment.GetEnvironmentVariable("CI") == "true" ? 120 : 25;
        Assert.True(watch.Elapsed.TotalSeconds < limit, $"took {watch.Elapsed.TotalSeconds:F1} s (limit {limit} s)");
        Assert.True(float.IsFinite(result[((400 * w) + 1400) * 3]));
    }

    [Fact]
    public void ARunningSolveStopsWhenCancelled()
    {
        const int w = 1600;
        const int h = 700;
        var (hole, rim) = Stroke(w, h, 300, 1300, 350, 200);
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Membrane.Solve(hole, rim, w, h, ct: cts.Token));
        Assert.True(watch.Elapsed.TotalSeconds < 10, $"stopped after {watch.Elapsed.TotalSeconds:F1} s");
    }
}
