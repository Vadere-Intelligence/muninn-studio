namespace Muninn.Analysis.Erase.Video;

/// <summary>What a fill looks like, cell by cell over the whole frame (cells of <see cref="FillQuality.Cell"/> pixels): the mean colour, how many filled pixels, how many of them have a colour that does not occur around the hole.</summary>
public sealed class GridStats
{
    public GridStats(int cellsX, int cellsY)
    {
        CellsX = cellsX;
        CellsY = cellsY;
        Mean = new float[cellsX * cellsY * 3];
        Count = new int[cellsX * cellsY];
        Outliers = new int[cellsX * cellsY];
        Local = new float[cellsX * cellsY];
        Specks = new int[cellsX * cellsY];
        Residue = new bool[cellsX * cellsY];
    }

    public int CellsX { get; }

    public int CellsY { get; }

    public float[] Mean { get; }

    public int[] Count { get; }

    public int[] Outliers { get; }

    /// <summary>Per cell, how far its mean colour is from the nearest real-picture cell around it (channel distance; 0 when unknown).</summary>
    public float[] Local { get; }

    /// <summary>Per cell, how many pixels belong to small isolated high-contrast blobs (specks) of the engine's fill.</summary>
    public int[] Specks { get; }

    /// <summary>The speck pixels themselves, in the region's own pixels (null when there are none).</summary>
    public byte[]? SpeckPixels { get; set; }

    /// <summary>Per cell, true when the fill looks like the dark residue of a person next to it.</summary>
    public bool[] Residue { get; }
}

/// <summary>The pure pieces of the quality gate of the video removal (the colour and flicker scores of a fill, the choice between fills), kept apart so they can be tested on their own.</summary>
public static class FillQuality
{
    public const int Cell = 16;

    /// <summary>Cells with fewer filled pixels than this are not scored (a corner of the hole, a stray pixel).</summary>
    public const int MinCellPixels = 64;

    /// <summary>Share of the filled pixels of a cell whose colour does not occur around the hole above which the cell is an outlier.</summary>
    public const double OutlierShare = 0.45;

    /// <summary>Distance (RGB) of a cell's mean colour from the nearest real cell around the hole at which the colour is 1 on the scale of <see cref="Score"/>.</summary>
    public const double LocalLimit = 90;

    /// <summary>A cell whose mean colour is this far from every real cell within 96 px is bad whatever the palette says (a dark ghost where the picture around is white).</summary>
    public const double LocalStrong = 130;

    /// <summary>Change of the mean colour of a cell from the average of its neighbours in time (channel levels) beyond which the fill flickers.</summary>
    public const double FlickerTolerance = 22;

    /// <summary>Score above which a cell counts as bad.</summary>
    public const double BadScore = 1.0;

    /// <summary>A different fill replaces the preferred one in a cell only when it scores at least this much better.</summary>
    public const double SwitchMargin = 0.35;

    public static (int X, int Y) Grid(int fullW, int fullH)
    {
        return ((fullW + Cell - 1) / Cell, (fullH + Cell - 1) / Cell);
    }

    private static int Bin(int r, int g, int b)
    {
        return ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
    }

    /// <summary>
    /// The colours that belong around the hole: a 16 x 16 x 16 table of the colours seen in the real picture and in the rebuilt background of the frame's box (the
    /// colours of the people are left out when <paramref name="exclude"/> says so), widened by two bins so that shades and blends of them count too.
    /// </summary>
    public static bool[] Palette(PlateRegion region, int fullW, byte[]? exclude)
    {
        var count = new int[4096];
        var total = 0;
        for (var y = 0; y < region.Height; y += 2)
        {
            for (var x = 0; x < region.Width; x += 2)
            {
                var i = (y * region.Width) + x;
                if (region.Status[i] is not (3 or 1))
                {
                    continue;
                }

                if (exclude is not null && exclude[((region.Y0 + y) * fullW) + region.X0 + x] != 0)
                {
                    continue;
                }

                count[Bin(region.Rgb[i * 3], region.Rgb[(i * 3) + 1], region.Rgb[(i * 3) + 2])]++;
                total++;
            }
        }

        var seen = new bool[4096];
        var minimum = Math.Max(3, total / 1500);
        for (var b = 0; b < 4096; b++)
        {
            seen[b] = count[b] >= minimum;
        }

        var ok = new bool[4096];
        for (var b = 0; b < 4096; b++)
        {
            if (!seen[b])
            {
                continue;
            }

            int br = b >> 8, bg = (b >> 4) & 15, bb = b & 15;
            for (var dr = -2; dr <= 2; dr++)
            {
                for (var dg = -2; dg <= 2; dg++)
                {
                    for (var db = -2; db <= 2; db++)
                    {
                        int r = br + dr, g = bg + dg, bl = bb + db;
                        if (r is >= 0 and < 16 && g is >= 0 and < 16 && bl is >= 0 and < 16)
                        {
                            ok[(r << 8) | (g << 4) | bl] = true;
                        }
                    }
                }
            }
        }

        return ok;
    }

    /// <summary>The cell statistics of the pixels the engine filled (status 0 or 2) of a region.</summary>
    public static GridStats Stats(PlateRegion region, bool[] palette, int fullW, int fullH, byte[]? exclude = null, bool findSpecks = false)
    {
        var (cx, cy) = Grid(fullW, fullH);
        var stats = new GridStats(cx, cy);
        var sum = new double[cx * cy * 3];
        for (var y = 0; y < region.Height; y++)
        {
            var cellRow = (region.Y0 + y) / Cell;
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                // Only what the engine invented is scored: what the plate rebuilt (status 1) is confirmed by many frames, and the real picture (status 3) is real.
                if (region.Status[i] is not (0 or 2))
                {
                    continue;
                }

                var cell = (cellRow * cx) + ((region.X0 + x) / Cell);
                int r = region.Rgb[i * 3], g = region.Rgb[(i * 3) + 1], b = region.Rgb[(i * 3) + 2];
                sum[cell * 3] += r;
                sum[(cell * 3) + 1] += g;
                sum[(cell * 3) + 2] += b;
                stats.Count[cell]++;
                if (!palette[Bin(r, g, b)])
                {
                    stats.Outliers[cell]++;
                }
            }
        }

        for (var c = 0; c < cx * cy; c++)
        {
            if (stats.Count[c] > 0)
            {
                for (var k = 0; k < 3; k++)
                {
                    stats.Mean[(c * 3) + k] = (float)(sum[(c * 3) + k] / stats.Count[c]);
                }
            }
        }

        // The real picture around the hole, cell by cell (people left out): what the fill has to look like nearby.
        var ring = new double[cx * cy * 3];
        var ringCount = new int[cx * cy];
        for (var y = 0; y < region.Height; y++)
        {
            var cellRow = (region.Y0 + y) / Cell;
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                if (region.Status[i] != 3 || (exclude is not null && exclude[((region.Y0 + y) * fullW) + region.X0 + x] != 0))
                {
                    continue;
                }

                var cell = (cellRow * cx) + ((region.X0 + x) / Cell);
                ring[cell * 3] += region.Rgb[i * 3];
                ring[(cell * 3) + 1] += region.Rgb[(i * 3) + 1];
                ring[(cell * 3) + 2] += region.Rgb[(i * 3) + 2];
                ringCount[cell]++;
            }
        }

        const int Reach = 6;
        for (var y = 0; y < cy; y++)
        {
            for (var x = 0; x < cx; x++)
            {
                var c = (y * cx) + x;
                if (stats.Count[c] < MinCellPixels)
                {
                    continue;
                }

                var best = double.MaxValue;
                for (var yy = Math.Max(0, y - Reach); yy <= Math.Min(cy - 1, y + Reach); yy++)
                {
                    for (var xx = Math.Max(0, x - Reach); xx <= Math.Min(cx - 1, x + Reach); xx++)
                    {
                        var n = (yy * cx) + xx;
                        if (ringCount[n] < Cell * Cell / 2)
                        {
                            continue;
                        }

                        double d2 = 0;
                        for (var k = 0; k < 3; k++)
                        {
                            var diff = (ring[(n * 3) + k] / ringCount[n]) - stats.Mean[(c * 3) + k];
                            d2 += diff * diff;
                        }

                        best = Math.Min(best, d2);
                    }
                }

                stats.Local[c] = best == double.MaxValue ? 0 : (float)Math.Sqrt(best);
            }
        }

        // The dark-residue rule sent cells next to people to the soft fill and left beige smears on clip c: off unless asked for (MUNINN_RESIDUE=1).
        if (Environment.GetEnvironmentVariable("MUNINN_RESIDUE") == "1")
        {
            MarkDarkResidue(region, stats, ring, ringCount, fullW, exclude);
        }

        // Painting specks over from their surroundings left beige blocks on the hedge of clip c and smeared streaks in the wall of clip a: off unless asked for.
        if (findSpecks)
        {
            MarkSpecks(region, stats, fullW);
        }
        return stats;
    }

    /// <summary>How much darker than the real picture around the hole (the median of its cells within 8 cells) a cell next to a person has to be to count as residue of that person.</summary>
    public const double ResidueDrop = 55;

    /// <summary>
    /// A generative fill next to a person tends to continue the person's dark clothes into the hole (the grey ghost of somebody who was hidden behind another): cells of the fill
    /// within two cells of a person that are much darker than the median of the real cells around the hole get the largest local distance, which makes them bad.
    /// </summary>
    private static void MarkDarkResidue(PlateRegion region, GridStats stats, double[] ring, int[] ringCount, int fullW, byte[]? people)
    {
        if (people is null)
        {
            return;
        }

        var cx = stats.CellsX;
        var cy = stats.CellsY;
        var near = new bool[cx * cy];
        for (var y = 0; y < region.Height; y += 2)
        {
            for (var x = 0; x < region.Width; x += 2)
            {
                if (people[((region.Y0 + y) * fullW) + region.X0 + x] != 0)
                {
                    near[(((region.Y0 + y) / Cell) * cx) + ((region.X0 + x) / Cell)] = true;
                }
            }
        }

        var lumas = new List<double>();
        for (var y = 0; y < cy; y++)
        {
            for (var x = 0; x < cx; x++)
            {
                var c = (y * cx) + x;
                if (stats.Count[c] < MinCellPixels)
                {
                    continue;
                }

                var closeToPerson = false;
                for (var yy = Math.Max(0, y - 2); yy <= Math.Min(cy - 1, y + 2) && !closeToPerson; yy++)
                {
                    for (var xx = Math.Max(0, x - 2); xx <= Math.Min(cx - 1, x + 2); xx++)
                    {
                        if (near[(yy * cx) + xx])
                        {
                            closeToPerson = true;
                            break;
                        }
                    }
                }

                if (!closeToPerson)
                {
                    continue;
                }

                lumas.Clear();
                for (var yy = Math.Max(0, y - 8); yy <= Math.Min(cy - 1, y + 8); yy++)
                {
                    for (var xx = Math.Max(0, x - 8); xx <= Math.Min(cx - 1, x + 8); xx++)
                    {
                        var n = (yy * cx) + xx;
                        if (ringCount[n] >= Cell * Cell / 2)
                        {
                            lumas.Add((ring[n * 3] + ring[(n * 3) + 1] + ring[(n * 3) + 2]) / (3.0 * ringCount[n]));
                        }
                    }
                }

                if (lumas.Count < 6)
                {
                    continue;
                }

                lumas.Sort();
                var median = lumas[lumas.Count / 2];
                var fill = (stats.Mean[c * 3] + stats.Mean[(c * 3) + 1] + stats.Mean[(c * 3) + 2]) / 3.0;
                if (median - fill > ResidueDrop)
                {
                    stats.Residue[c] = true;
                }
            }
        }
    }

    /// <summary>Luma difference from the surroundings above which a pixel of the fill belongs to a speck.</summary>
    public const int SpeckContrast = 42;

    /// <summary>Specks are blobs of this many pixels (smaller is grain, bigger is an object) no wider or taller than <see cref="SpeckSide"/>.</summary>
    public const int SpeckMin = 12;

    public const int SpeckMax = 3500;

    public const int SpeckSide = 140;

    /// <summary>Pixels of specks in one cell at which it is bad (a few dots are grain, a blob of this size is a defect).</summary>
    public const int SpeckCell = 14;

    /// <summary>
    /// Finds the specks of the pixels the engine filled (status 0 or 2): small blobs that differ strongly in brightness from a smooth surrounding (the dark and light
    /// flecks a generative fill leaves in a hedge or on the ground). A blob counts only when the ring just outside it is calm, so texture (leaves, graffiti) is not a speck.
    /// The pixels are counted per cell in <paramref name="stats"/>.
    /// </summary>
    public static void MarkSpecks(PlateRegion region, GridStats stats, int fullW)
    {
        var w = region.Width;
        var h = region.Height;
        var luma = new float[w * h];
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] = ((region.Rgb[i * 3] * 0.299f) + (region.Rgb[(i * 3) + 1] * 0.587f) + (region.Rgb[(i * 3) + 2] * 0.114f));
        }

        // Local mean on a 17 x 17 window by integral image.
        var integral = new double[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            double row = 0;
            for (var x = 0; x < w; x++)
            {
                row += luma[(y * w) + x];
                integral[((y + 1) * (w + 1)) + x + 1] = integral[(y * (w + 1)) + x + 1] + row;
            }
        }

        const int R = 8;
        var candidate = new byte[w * h];
        var any = false;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                // What the engine invented, and what the plate rebuilt from frames that mostly disagree (scraps of somebody who walked past: a fleck seen in a few frames).
                if (region.Status[i] is not (0 or 2) && region.Status[i] != 1)
                {
                    continue;
                }

                int x0 = Math.Max(0, x - R), x1 = Math.Min(w, x + R + 1), y0 = Math.Max(0, y - R), y1 = Math.Min(h, y + R + 1);
                var sum = integral[(y1 * (w + 1)) + x1] - integral[(y0 * (w + 1)) + x1] - integral[(y1 * (w + 1)) + x0] + integral[(y0 * (w + 1)) + x0];
                var mean = sum / ((x1 - x0) * (y1 - y0));
                if (Math.Abs(luma[i] - mean) > SpeckContrast)
                {
                    candidate[i] = 1;
                    any = true;
                }
            }
        }

        if (!any)
        {
            return;
        }

        var label = new int[w * h];
        var stack = new Stack<int>();
        var members = new List<int>();
        for (var start = 0; start < candidate.Length; start++)
        {
            if (candidate[start] == 0 || label[start] != 0)
            {
                continue;
            }

            members.Clear();
            label[start] = 1;
            stack.Push(start);
            int minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
            double blob = 0;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                members.Add(p);
                var px = p % w;
                var py = p / w;
                minX = Math.Min(minX, px);
                maxX = Math.Max(maxX, px);
                minY = Math.Min(minY, py);
                maxY = Math.Max(maxY, py);
                blob += luma[p];
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = px + dx;
                        var ny = py + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        {
                            continue;
                        }

                        var q = (ny * w) + nx;
                        if (candidate[q] != 0 && label[q] == 0)
                        {
                            label[q] = 1;
                            stack.Push(q);
                        }
                    }
                }
            }

            if (members.Count < SpeckMin || members.Count > SpeckMax || maxX - minX >= SpeckSide || maxY - minY >= SpeckSide)
            {
                continue;
            }

            // The ring just outside the blob (3 to 6 px) must be calm and differ from the blob.
            double ringSum = 0, ringSq = 0;
            var ringN = 0;
            for (var y = Math.Max(0, minY - 6); y <= Math.Min(h - 1, maxY + 6); y++)
            {
                for (var x = Math.Max(0, minX - 6); x <= Math.Min(w - 1, maxX + 6); x++)
                {
                    var inside = x >= minX - 2 && x <= maxX + 2 && y >= minY - 2 && y <= maxY + 2;
                    if (inside || candidate[(y * w) + x] != 0)
                    {
                        continue;
                    }

                    ringSum += luma[(y * w) + x];
                    ringSq += luma[(y * w) + x] * luma[(y * w) + x];
                    ringN++;
                }
            }

            if (ringN < 20)
            {
                continue;
            }

            var ringMean = ringSum / ringN;
            var ringStd = Math.Sqrt(Math.Max(0, (ringSq / ringN) - (ringMean * ringMean)));
            if (ringStd > 40 || Math.Abs((blob / members.Count) - ringMean) < SpeckContrast)
            {
                continue;
            }

            // A big thing is real; a small, calm-surrounded, contrasty blob is a scrap (of the plate rebuilt from a few frames, or of the engine) whatever the plate thinks of it.
            if ((members.Count > 600 || (maxX - minX >= 28 && maxY - minY >= 28)) && Math.Abs((blob / members.Count) - ringMean) < 100)
            {
                continue;
            }

            stats.SpeckPixels ??= new byte[w * h];
            foreach (var p in members)
            {
                var cell = (((region.Y0 + (p / w)) / Cell) * stats.CellsX) + ((region.X0 + (p % w)) / Cell);
                stats.Specks[cell]++;
                stats.SpeckPixels[p] = 1;
            }
        }
    }

    /// <summary>
    /// The score of a cell: how far its colours are from the ones around the hole (the share of outlier pixels, 1 at <see cref="OutlierShare"/>) plus how far its mean colour
    /// jumps against the average of the same spot in the previous and next frames (1 at <see cref="FlickerTolerance"/>, when both are known). 0 is perfect, above
    /// <see cref="BadScore"/> is bad.
    /// </summary>
    public static double Score(int count, int outliers, double flicker, double local = 0, int specks = 0, bool residue = false)
    {
        if (count < MinCellPixels)
        {
            return 0;
        }

        var speck = specks / (double)SpeckCell;

        // Both must say so: colours that do not occur around the hole AND far from the real picture next to the cell (a dark patch in snow is plausible when something dark is near).
        var colour = Math.Min(outliers / (double)count / OutlierShare, local / LocalLimit);
        if (residue)
        {
            colour = Math.Max(colour, 1.5);
        }
        var jump = flicker <= 0 ? 0 : flicker / FlickerTolerance;
        // Specks are painted over from their surroundings (FillGateRunner.RemoveSpecks); a cell with a few of them is not replaced as a whole (leaves, grass and gravel are full of small blobs).
        _ = speck;
        return colour + (0.7 * jump);
    }

    /// <summary>Largest channel difference between a mean colour and the average of two others (the previous and the next frame's); 0 when either is unknown.</summary>
    public static double Flicker(ReadOnlySpan<float> now, ReadOnlySpan<float> before, ReadOnlySpan<float> after, bool known)
    {
        if (!known)
        {
            return 0;
        }

        var worst = 0.0;
        for (var k = 0; k < 3; k++)
        {
            worst = Math.Max(worst, Math.Abs(now[k] - ((before[k] + after[k]) / 2)));
        }

        return worst;
    }

    /// <summary>
    /// Picks the fill of a cell from the candidates, listed in order of preference: the first one stays unless another scores at least <see cref="SwitchMargin"/> better
    /// than it (or, when it is bad, simply better). Returns the index; ties go to the earlier candidate.
    /// </summary>
    public static int Choose(IReadOnlyList<double> scores)
    {
        var best = 0;
        for (var i = 1; i < scores.Count; i++)
        {
            var margin = scores[best] > BadScore ? 0.05 : SwitchMargin;
            if (scores[i] + margin < scores[best])
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>
    /// A smooth stand-in for the hole made from the real pixels around it only: their colours are averaged on a coarse grid, the empty cells take the average of their
    /// neighbours (relaxed until it settles) and the grid is scaled up smoothly. Soft by construction and made of colours that occur around the hole, so it is the
    /// fill of last resort. People (<paramref name="exclude"/>, full size) are not part of the surroundings it takes its colours from. Only the pixels that are not status 3 are changed.
    /// </summary>
    public static PlateRegion SoftFill(PlateRegion region, int fullW = 0, byte[]? exclude = null)
    {
        const int Step = 8;
        var gw = (region.Width + Step - 1) / Step;
        var gh = (region.Height + Step - 1) / Step;
        var sum = new double[gw * gh * 3];
        var count = new int[gw * gh];
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                if (region.Status[i] != 3 || (exclude is not null && exclude[((region.Y0 + y) * fullW) + region.X0 + x] != 0))
                {
                    continue;
                }

                var c = ((y / Step) * gw) + (x / Step);
                sum[c * 3] += region.Rgb[i * 3];
                sum[(c * 3) + 1] += region.Rgb[(i * 3) + 1];
                sum[(c * 3) + 2] += region.Rgb[(i * 3) + 2];
                count[c]++;
            }
        }

        var value = new double[gw * gh * 3];
        var known = new bool[gw * gh];
        var anyKnown = false;
        for (var c = 0; c < gw * gh; c++)
        {
            // A cell is known when most of it is real picture.
            if (count[c] >= Step * Step / 2)
            {
                known[c] = true;
                anyKnown = true;
                for (var k = 0; k < 3; k++)
                {
                    value[(c * 3) + k] = sum[(c * 3) + k] / count[c];
                }
            }
        }

        var result = new PlateRegion(region.X0, region.Y0, region.Width, region.Height, (byte[])region.Rgb.Clone(), (byte[])region.Status.Clone(), region.Offset, region.Share);
        if (!anyKnown)
        {
            return result;
        }

        // Onion peel first, so the relaxation does not start from black: every unknown cell next to reached ones takes their mean, layer by layer.
        var reached = (bool[])known.Clone();
        for (var layer = 0; layer < gw + gh; layer++)
        {
            var batch = new List<(int Cell, double R, double G, double B)>();
            for (var y = 0; y < gh; y++)
            {
                for (var x = 0; x < gw; x++)
                {
                    var c = (y * gw) + x;
                    if (reached[c])
                    {
                        continue;
                    }

                    double r = 0, g = 0, b = 0;
                    var n = 0;
                    foreach (var j in new[] { x > 0 ? c - 1 : -1, x < gw - 1 ? c + 1 : -1, y > 0 ? c - gw : -1, y < gh - 1 ? c + gw : -1 })
                    {
                        if (j >= 0 && reached[j])
                        {
                            r += value[j * 3];
                            g += value[(j * 3) + 1];
                            b += value[(j * 3) + 2];
                            n++;
                        }
                    }

                    if (n > 0)
                    {
                        batch.Add((c, r / n, g / n, b / n));
                    }
                }
            }

            if (batch.Count == 0)
            {
                break;
            }

            foreach (var (cell, r, g, b) in batch)
            {
                value[cell * 3] = r;
                value[(cell * 3) + 1] = g;
                value[(cell * 3) + 2] = b;
                reached[cell] = true;
            }
        }

        // Relaxation: unknown cells take the mean of their four neighbours, a few hundred sweeps (soft, smooth).
        var next = new double[value.Length];
        for (var sweep = 0; sweep < 400; sweep++)
        {
            Array.Copy(value, next, value.Length);
            for (var y = 0; y < gh; y++)
            {
                for (var x = 0; x < gw; x++)
                {
                    var c = (y * gw) + x;
                    if (known[c])
                    {
                        continue;
                    }

                    double r = 0, g = 0, b = 0;
                    var n = 0;
                    void Add(int j)
                    {
                        r += value[j * 3];
                        g += value[(j * 3) + 1];
                        b += value[(j * 3) + 2];
                        n++;
                    }

                    if (x > 0)
                    {
                        Add(c - 1);
                    }

                    if (x < gw - 1)
                    {
                        Add(c + 1);
                    }

                    if (y > 0)
                    {
                        Add(c - gw);
                    }

                    if (y < gh - 1)
                    {
                        Add(c + gw);
                    }

                    next[c * 3] = r / n;
                    next[(c * 3) + 1] = g / n;
                    next[(c * 3) + 2] = b / n;
                }
            }

            (value, next) = (next, value);
        }

        // Scale the grid up smoothly into the filled pixels.
        for (var y = 0; y < region.Height; y++)
        {
            var fy = Math.Clamp((((double)y + 0.5) / Step) - 0.5, 0, gh - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(gh - 1, y0 + 1);
            var ty = fy - y0;
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                if (region.Status[i] == 3)
                {
                    continue;
                }

                var fx = Math.Clamp((((double)x + 0.5) / Step) - 0.5, 0, gw - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(gw - 1, x0 + 1);
                var tx = fx - x0;
                for (var k = 0; k < 3; k++)
                {
                    var top = (value[(((y0 * gw) + x0) * 3) + k] * (1 - tx)) + (value[(((y0 * gw) + x1) * 3) + k] * tx);
                    var bottom = (value[(((y1 * gw) + x0) * 3) + k] * (1 - tx)) + (value[(((y1 * gw) + x1) * 3) + k] * tx);
                    result.Rgb[(i * 3) + k] = (byte)Math.Clamp((int)Math.Round((top * (1 - ty)) + (bottom * ty)), 0, 255);
                }
            }
        }

        return result;
    }
}
