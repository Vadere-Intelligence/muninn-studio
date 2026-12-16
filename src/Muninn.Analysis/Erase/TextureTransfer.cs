namespace Muninn.Analysis.Erase;

/// <summary>
/// Gives a filled hole the fine texture of its surroundings. An inpainting network works on a small, soft picture: what it paints is the right
/// colour and structure but smooth (brick, stucco and ribbed walls come out as mush). The fill is split into a smooth layer (kept) and fine detail
/// (replaced): for every pixel of the hole a patch of the surroundings that looks the same at the smooth level is found with PatchMatch, and its fine
/// detail is copied. The search runs at the model's resolution; the copy happens at the photo's own resolution.
/// </summary>
public static class TextureTransfer
{
    private const int Radius = 3;
    private const int Iterations = 6;
    private const int Bands = 8;
    private const int PatchCells = ((2 * Radius) + 1) * ((2 * Radius) + 1);

    /// <summary>Width of the blur that separates smooth from fine, in photo pixels, for a window shrunk by <paramref name="scale"/> to reach the model.</summary>
    public static float DetailSigma(double scale)
    {
        return (float)(1.8 * Math.Max(1.0, scale * 0.75));
    }

    /// <summary>
    /// Replaces the fine detail of the filled pixels in <paramref name="fill"/> (interleaved RGB, window size) by detail copied from the known pixels of
    /// <paramref name="original"/>. Returns false (and leaves <paramref name="fill"/> alone) when there is nothing to copy from.
    /// </summary>
    /// <param name="original">The window as it is in the photo (the hole's own pixels are not used).</param>
    /// <param name="fill">The window with the hole filled (pixels outside the hole equal the original).</param>
    /// <param name="hole">1 = hole.</param>
    /// <param name="side">Window side in pixels.</param>
    /// <param name="gridSide">Side of the grid the search runs at (the model's input size, or the window when it is smaller).</param>
    public static bool Apply(float[] original, float[] fill, byte[] hole, int side, int gridSide, int seed, CancellationToken ct = default)
    {
        var g = Math.Min(gridSide, side);
        if (Find(original, fill, hole, side, g, seed, ct) is not { } found)
        {
            return false;
        }

        var scale = (double)side / g;
        Copy(found.Detail, fill, hole, found.Field, found.Costs, side, g, scale, DetailSigma(scale), found.RingEnergy);
        return true;
    }

    /// <summary>
    /// Only where the detail of each part of a filled hole would come from: for every cell of a grid of <paramref name="g"/> cells a side, the cell of the surroundings that looks
    /// most like it (-1 outside the hole, and everywhere when there is nothing to copy from), and how much it can be trusted (0..1).
    /// </summary>
    public static (int[] Field, float[] Trust) Sources(float[] original, float[] fill, byte[] hole, int side, int g, int seed, CancellationToken ct)
    {
        if (Find(original, fill, hole, side, g, seed, ct) is not { } found)
        {
            return (Enumerable.Repeat(-1, g * g).ToArray(), new float[g * g]);
        }

        return (found.Field, Array.ConvertAll(found.Costs, Trust));
    }

    /// <summary>A poor look-alike would bring detail that does not belong: it counts less.</summary>
    private static float Trust(float cost) => 1f - Math.Clamp((cost - TrustedCost) / (RejectedCost - TrustedCost), 0f, 1f);

    private static (float[] Detail, int[] Field, float[] Costs, float RingEnergy)? Find(float[] original, float[] fill, byte[] hole, int side, int g, int seed, CancellationToken ct)
    {
        var scale = (double)side / g;
        var sigma = DetailSigma(scale);

        var composite = new float[original.Length];
        for (var i = 0; i < hole.Length; i++)
        {
            var src = hole[i] != 0 ? fill : original;
            composite[i * 3] = src[i * 3];
            composite[(i * 3) + 1] = src[(i * 3) + 1];
            composite[(i * 3) + 2] = src[(i * 3) + 2];
        }

        var smooth = EraseEngine.Blur(composite, side, side, 3, sigma);
        var grid = EraseEngine.Resize(smooth, side, side, g, g);

        // Known cells of the grid: no hole pixel inside. A source patch needs all its cells known.
        var holeCell = new byte[g * g];
        for (var y = 0; y < side; y++)
        {
            var gy = Math.Min(g - 1, (int)(y / scale));
            for (var x = 0; x < side; x++)
            {
                if (hole[(y * side) + x] != 0)
                {
                    holeCell[(gy * g) + Math.Min(g - 1, (int)(x / scale))] = 1;
                }
            }
        }

        var valid = ValidSources(holeCell, g);
        var detail = new float[composite.Length];
        for (var i = 0; i < detail.Length; i++)
        {
            detail[i] = composite[i] - smooth[i];
        }

        var ringEnergy = RingEnergy(detail, hole, side);
        RejectBusySources(valid, holeCell, grid, detail, side, g, scale, ringEnergy);
        var sourceCount = 0;
        var targets = 0;
        for (var i = 0; i < valid.Length; i++)
        {
            if (valid[i])
            {
                sourceCount++;
            }

            if (holeCell[i] != 0)
            {
                targets++;
            }
        }

        if (sourceCount < 64 || targets == 0)
        {
            return null;
        }

        var field = Match(grid, holeCell, valid, g, seed, ct, out var costs);
        return (detail, field, costs, ringEnergy);
    }

    /// <summary>
    /// Takes out the source cells whose patch crosses a strong edge (a pillar's side, a window frame: copied, it would come out as a stray line or a
    /// pale or dark slab in the fill) or whose fine detail is far above what the surroundings' texture has. The limit for an edge is set by the fill's own
    /// edges: a hole that the model filled with a clean wall only borrows from places without hard edges. Leaves the sources alone when that would leave too few.
    /// </summary>
    internal static float RejectBusySources(bool[] valid, byte[] holeCell, float[] grid, float[] detail, int side, int g, double scale, float ringEnergy)
    {
        var luma = new float[g * g];
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] = (0.299f * grid[i * 3]) + (0.587f * grid[(i * 3) + 1]) + (0.114f * grid[(i * 3) + 2]);
        }

        var edge = new float[g * g];
        for (var y = 1; y < g - 1; y++)
        {
            for (var x = 1; x < g - 1; x++)
            {
                var gx = (luma[(y * g) + x + 1] - luma[(y * g) + x - 1]) * 0.5f;
                var gy = (luma[((y + 1) * g) + x] - luma[((y - 1) * g) + x]) * 0.5f;
                edge[(y * g) + x] = MathF.Sqrt((gx * gx) + (gy * gy));
            }
        }

        var holeEdges = new List<float>();
        for (var i = 0; i < edge.Length; i++)
        {
            if (holeCell[i] != 0)
            {
                holeEdges.Add(edge[i]);
            }
        }

        if (holeEdges.Count == 0)
        {
            return 0f;
        }

        holeEdges.Sort();
        var p95 = holeEdges[Math.Min(holeEdges.Count - 1, (int)(holeEdges.Count * 0.95))];
        // The texture of the surroundings sets the other bound: a brick wall's mortar lines are edges everywhere around the hole and are what has to be copied.
        var ringDistance = MaskOps.Distance(holeCell, g, g, true);
        var ringEdges = new List<float>();
        for (var i = 0; i < edge.Length; i++)
        {
            if (holeCell[i] == 0 && ringDistance[i] <= RingCells)
            {
                ringEdges.Add(edge[i]);
            }
        }

        var ringLimit = 0f;
        if (ringEdges.Count >= 32)
        {
            ringEdges.Sort();
            ringLimit = RingFactor * ringEdges[(int)(ringEdges.Count * 0.9)];
        }

        var edgeLimit = Math.Max(EdgeFloor, Math.Max(EdgeFactor * p95, ringLimit));

        // Fine-detail energy per cell (mean absolute luma detail of the photo pixels the cell stands for).
        var energy = new float[g * g];
        var count = new int[g * g];
        for (var y = 0; y < side; y++)
        {
            var gy = Math.Min(g - 1, (int)(y / scale));
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                var c = (gy * g) + Math.Min(g - 1, (int)(x / scale));
                energy[c] += MathF.Abs((0.299f * detail[i * 3]) + (0.587f * detail[(i * 3) + 1]) + (0.114f * detail[(i * 3) + 2]));
                count[c]++;
            }
        }

        for (var i = 0; i < energy.Length; i++)
        {
            energy[i] = count[i] > 0 ? energy[i] / count[i] : 0f;
        }

        var energyLimit = (EnergyFactor * ringEnergy) + EnergyFloor;
        var kept = (bool[])valid.Clone();
        var keptCount = 0;
        for (var y = Radius; y < g - Radius; y++)
        {
            for (var x = Radius; x < g - Radius; x++)
            {
                var i = (y * g) + x;
                if (!kept[i])
                {
                    continue;
                }

                float maxEdge = 0;
                float sumEnergy = 0;
                for (var dy = -Radius; dy <= Radius; dy++)
                {
                    for (var dx = -Radius; dx <= Radius; dx++)
                    {
                        var j = ((y + dy) * g) + x + dx;
                        maxEdge = Math.Max(maxEdge, edge[j]);
                        sumEnergy += energy[j];
                    }
                }

                if (maxEdge > edgeLimit || (sumEnergy / PatchCells) > energyLimit)
                {
                    kept[i] = false;
                }
                else
                {
                    keptCount++;
                }
            }
        }

        if (keptCount >= 64)
        {
            Array.Copy(kept, valid, valid.Length);
        }

        return edgeLimit;
    }

    /// <summary>Mean absolute fine detail of the known pixels in a band around the hole (what the surroundings' texture reaches), 0 when there are too few.</summary>
    private static float RingEnergy(float[] detail, byte[] hole, int side)
    {
        var distance = MaskOps.Distance(hole, side, side, true);
        double ring = 0;
        var count = 0;
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0 && distance[i] <= 40f && distance[i] >= 2f)
            {
                ring += MathF.Abs((0.299f * detail[i * 3]) + (0.587f * detail[(i * 3) + 1]) + (0.114f * detail[(i * 3) + 2]));
                count++;
            }
        }

        return count < 32 ? 0f : (float)(ring / count);
    }

    /// <summary>Smallest gradient (grey levels per grid pixel of the smooth picture) that counts as a strong edge for rejecting sources.</summary>
    private const float EdgeFloor = 6f;

    /// <summary>A source may have edges up to this many times the fill's own 95th-percentile edge strength.</summary>
    private const float EdgeFactor = 2.5f;

    /// <summary>Width in grid cells of the band around the hole whose edges describe the surroundings' texture, and the margin over its 90th percentile.</summary>
    private const float RingCells = 40f;

    private const float RingFactor = 1.5f;

    private const float EnergyFactor = 2.2f;
    private const float EnergyFloor = 2f;

    /// <summary>Cells whose whole patch (radius <see cref="Radius"/>) lies inside the picture and is known.</summary>
    public static bool[] ValidSources(byte[] holeCell, int g)
    {
        var valid = new bool[g * g];
        var distance = MaskOps.Distance(holeCell, g, g, true);
        for (var y = Radius; y < g - Radius; y++)
        {
            for (var x = Radius; x < g - Radius; x++)
            {
                var i = (y * g) + x;
                valid[i] = holeCell[i] == 0 && distance[i] > Radius + 0.5f;
            }
        }

        return valid;
    }

    /// <summary>Weight of "my neighbours copy from the matching place" against the colour difference: keeps the copy in coherent pieces instead of confetti.</summary>
    private const float Coherence = 600f;

    internal static int[] Match(float[] grid, byte[] holeCell, bool[] valid, int g, int seed, CancellationToken ct, out float[] costs)
    {
        var field = Nearest(valid, g);
        for (var i = 0; i < field.Length; i++)
        {
            if (holeCell[i] == 0)
            {
                field[i] = -1;
            }
        }

        var bandHeight = Math.Max(1, (g + Bands - 1) / Bands);
        var bandCount = (g + bandHeight - 1) / bandHeight;
        // Preference for close sources: a wall continues next to the hole, not on the other side of the picture.
        var reach = Math.Max(16f, g * 0.25f);
        Parallel.For(0, bandCount, new ParallelOptions { CancellationToken = ct }, band =>
        {
            var random = new Random(seed + (band * 7919));
            var y0 = band * bandHeight;
            var y1 = Math.Min(g, y0 + bandHeight);
            for (var iteration = 0; iteration < Iterations; iteration++)
            {
                var forward = (iteration & 1) == 0;
                for (var yy = 0; yy < y1 - y0; yy++)
                {
                    var y = forward ? y0 + yy : y1 - 1 - yy;
                    for (var xx = 0; xx < g; xx++)
                    {
                        var x = forward ? xx : g - 1 - xx;
                        var i = (y * g) + x;
                        if (holeCell[i] == 0 || field[i] < 0)
                        {
                            continue;
                        }

                        var best = field[i];
                        var bestCost = Total(grid, field, holeCell, g, y0, y1, x, y, best, reach, float.MaxValue);
                        var step = forward ? -1 : 1;
                        for (var k = 0; k < 2; k++)
                        {
                            var nx = k == 0 ? x + step : x;
                            var ny = k == 0 ? y : y + step;
                            if (nx < 0 || nx >= g || ny < y0 || ny >= y1 || holeCell[(ny * g) + nx] == 0 || field[(ny * g) + nx] < 0)
                            {
                                continue;
                            }

                            var n = field[(ny * g) + nx];
                            var sx = (n % g) + (x - nx);
                            var sy = (n / g) + (y - ny);
                            if (sx < 0 || sx >= g || sy < 0 || sy >= g || !valid[(sy * g) + sx])
                            {
                                continue;
                            }

                            var c = Total(grid, field, holeCell, g, y0, y1, x, y, (sy * g) + sx, reach, bestCost);
                            if (c < bestCost)
                            {
                                bestCost = c;
                                best = (sy * g) + sx;
                            }
                        }

                        var radius = g / 2;
                        while (radius >= 2)
                        {
                            var sx = (best % g) + random.Next(-radius, radius + 1);
                            var sy = (best / g) + random.Next(-radius, radius + 1);
                            radius /= 2;
                            if (sx < 0 || sx >= g || sy < 0 || sy >= g || !valid[(sy * g) + sx])
                            {
                                continue;
                            }

                            var c = Total(grid, field, holeCell, g, y0, y1, x, y, (sy * g) + sx, reach, bestCost);
                            if (c < bestCost)
                            {
                                bestCost = c;
                                best = (sy * g) + sx;
                            }
                        }

                        field[i] = best;
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    return;
                }
            }
        });
        ct.ThrowIfCancellationRequested();
        // Plain look-alike cost of the final choice (no coherence charge): how good the match really is.
        costs = new float[g * g];
        for (var i = 0; i < costs.Length; i++)
        {
            costs[i] = field[i] < 0 ? float.MaxValue : Cost(grid, g, i % g, i / g, field[i] % g, field[i] / g, reach, float.MaxValue);
        }

        return field;
    }

    /// <summary>For every cell, the nearest valid source cell (two-pass chamfer sweep), or -1 when there is none.</summary>
    private static int[] Nearest(bool[] valid, int g)
    {
        var nearest = new int[g * g];
        var distance = new int[g * g];
        for (var i = 0; i < nearest.Length; i++)
        {
            nearest[i] = valid[i] ? i : -1;
            distance[i] = valid[i] ? 0 : int.MaxValue;
        }

        void Relax(int i, int x, int y, int nx, int ny)
        {
            if (nx < 0 || nx >= g || ny < 0 || ny >= g)
            {
                return;
            }

            var n = (ny * g) + nx;
            if (nearest[n] < 0)
            {
                return;
            }

            var dx = (nearest[n] % g) - x;
            var dy = (nearest[n] / g) - y;
            var d = (dx * dx) + (dy * dy);
            if (d < distance[i])
            {
                distance[i] = d;
                nearest[i] = nearest[n];
            }
        }

        for (var y = 0; y < g; y++)
        {
            for (var x = 0; x < g; x++)
            {
                var i = (y * g) + x;
                Relax(i, x, y, x - 1, y);
                Relax(i, x, y, x, y - 1);
                Relax(i, x, y, x - 1, y - 1);
                Relax(i, x, y, x + 1, y - 1);
            }
        }

        for (var y = g - 1; y >= 0; y--)
        {
            for (var x = g - 1; x >= 0; x--)
            {
                var i = (y * g) + x;
                Relax(i, x, y, x + 1, y);
                Relax(i, x, y, x, y + 1);
                Relax(i, x, y, x + 1, y + 1);
                Relax(i, x, y, x - 1, y + 1);
            }
        }

        return nearest;
    }

    /// <summary>Colour cost of a candidate source plus a charge for each of the four neighbours (inside the band) that would not copy from the matching place.</summary>
    private static float Total(float[] grid, int[] field, byte[] holeCell, int g, int y0, int y1, int x, int y, int candidate, float reach, float limit)
    {
        var sx = candidate % g;
        var sy = candidate / g;
        var cost = Cost(grid, g, x, y, sx, sy, reach, limit);
        if (cost >= limit)
        {
            return cost;
        }

        for (var k = 0; k < 4; k++)
        {
            var nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0);
            var ny = y + (k == 2 ? -1 : k == 3 ? 1 : 0);
            if (nx < 0 || nx >= g || ny < y0 || ny >= y1 || holeCell[(ny * g) + nx] == 0)
            {
                continue;
            }

            var n = field[(ny * g) + nx];
            if (n >= 0 && n != candidate + ((ny - y) * g) + (nx - x))
            {
                cost += Coherence * 0.25f;
            }
        }

        return cost;
    }

    /// <summary>Mean squared colour difference of the two patches plus a small penalty growing with the distance between them.</summary>
    private static float Cost(float[] grid, int g, int tx, int ty, int sx, int sy, float reach, float limit)
    {
        float sum = 0;
        var count = 0;
        for (var dy = -Radius; dy <= Radius; dy++)
        {
            var ty2 = Math.Clamp(ty + dy, 0, g - 1);
            var sy2 = sy + dy;
            for (var dx = -Radius; dx <= Radius; dx++)
            {
                var t = ((ty2 * g) + Math.Clamp(tx + dx, 0, g - 1)) * 3;
                var s = ((sy2 * g) + sx + dx) * 3;
                var a = grid[t] - grid[s];
                var b = grid[t + 1] - grid[s + 1];
                var c = grid[t + 2] - grid[s + 2];
                sum += (a * a) + (b * b) + (c * c);
                count++;
            }

            if (sum > limit * 3 * PatchCells)
            {
                break;
            }
        }

        var distance = MathF.Sqrt(((sx - tx) * (float)(sx - tx)) + ((sy - ty) * (float)(sy - ty)));
        return (sum / (count * 3)) + (6f * distance / reach);
    }

    /// <summary>
    /// How much copied detail each hole pixel needs: the model's own detail already counts. The gain falls from 1 to 0 as the fill's local detail energy
    /// rises from 40% to 90% of the energy of the known pixels around the hole: a smooth fill gets all the texture, a fill that is as detailed as its
    /// surroundings (the model got a regular pattern right) is left alone.
    /// </summary>
    private static float[] DetailGain(float[] fill, float[] fillSmooth, byte[] hole, int side, float sigma, float ringEnergy)
    {
        var own = new float[side * side];
        for (var i = 0; i < own.Length; i++)
        {
            var o = (0.299f * (fill[i * 3] - fillSmooth[i * 3])) + (0.587f * (fill[(i * 3) + 1] - fillSmooth[(i * 3) + 1])) + (0.114f * (fill[(i * 3) + 2] - fillSmooth[(i * 3) + 2]));
            own[i] = MathF.Abs(o);
        }

        var gain = new float[side * side];
        if (ringEnergy <= 0)
        {
            return gain;
        }

        var local = EraseEngine.Blur(own, side, side, 1, Math.Max(4f, sigma * 2.5f));
        for (var i = 0; i < gain.Length; i++)
        {
            var r = local[i] / Math.Max(ringEnergy, 0.5f);
            gain[i] = Math.Clamp((0.9f - r) / 0.5f, 0f, 1f);
        }

        return gain;
    }

    /// <summary>Colour cost (mean squared grey levels of the smooth patches) up to which a match is trusted completely, and from which it is not used at all.</summary>
    private const float TrustedCost = 40f;

    private const float RejectedCost = 220f;

    private static void Copy(float[] detail, float[] fill, byte[] hole, int[] field, float[] costs, int side, int g, double scale, float sigma, float ringEnergy)
    {
        var fillSmooth = EraseEngine.Blur(fill, side, side, 3, sigma);
        var gain = DetailGain(fill, fillSmooth, hole, side, sigma, ringEnergy);
        // A strong edge in the source would come out as a stray line: the detail is capped to what the surroundings' texture can reach.
        var cap = (2f * ringEnergy) + 3f;
        var result = new float[fill.Length];
        Array.Copy(fill, result, fill.Length);
        for (var y = 0; y < side; y++)
        {
            var gy = Math.Min(g - 1, (int)(y / scale));
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                if (hole[i] == 0 || gain[i] <= 0.01f)
                {
                    continue;
                }

                var gx = Math.Min(g - 1, (int)(x / scale));
                var cell = (gy * g) + gx;
                var s = field[cell];
                if (s < 0)
                {
                    continue;
                }

                var trust = Trust(costs[cell]);
                if (trust <= 0.01f)
                {
                    continue;
                }

                var sx = x + (int)Math.Round(((s % g) - gx) * scale);
                var sy = y + (int)Math.Round(((s / g) - gy) * scale);
                if (sx < 0 || sx >= side || sy < 0 || sy >= side || hole[(sy * side) + sx] != 0)
                {
                    continue;
                }

                var d = ((sy * side) + sx) * 3;
                var amount = gain[i] * trust;
                for (var c = 0; c < 3; c++)
                {
                    result[(i * 3) + c] = Math.Clamp(fill[(i * 3) + c] + (amount * Math.Clamp(detail[d + c], -cap, cap)), 0f, 255f);
                }
            }
        }

        Array.Copy(result, fill, fill.Length);
    }
}
