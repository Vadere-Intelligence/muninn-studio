namespace Muninn.Analysis.Erase.Video;

/// <summary>What the quality gate decided for one frame: how much of each cell comes from the other fills, and whether it is still bad.</summary>
public sealed class FrameSelection
{
    /// <summary>Per cell, the share (0..1) taken from the second engine's fill.</summary>
    public float[] Alternate { get; init; } = Array.Empty<float>();

    /// <summary>Per cell, the share (0..1) taken from the soft fill made of the surroundings.</summary>
    public float[] Soft { get; init; } = Array.Empty<float>();

    /// <summary>Share of the engine-filled cells that are still bad after the gate.</summary>
    public double BadShare { get; init; }

    public bool Flagged { get; init; }

    public bool Changed { get; init; }

    /// <summary>Specks (small isolated high-contrast blobs) found in the fill, in the pixels of the frame's region; they are painted over from their surroundings.</summary>
    public byte[]? SpeckPixels { get; init; }
}

/// <summary>Inputs the gate needs from the run: the fills of every frame, the people to leave out of the palette, the camera model, and the second engine.</summary>
public sealed class GateSource
{
    public required int Frames { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required IFrameWarp Warp { get; init; }

    /// <summary>The fill the run made for the frame (plate + engine, not yet pasted), or null when the frame has nothing filled.</summary>
    public required Func<int, PlateRegion?> Current { get; init; }

    /// <summary>The same with the second engine's answer in place of the first, null when it has not been run for that frame.</summary>
    public required Func<int, PlateRegion?> Alternate { get; init; }

    /// <summary>Pixels of people (full size, 1 = a person), or null.</summary>
    public Func<int, byte[]?>? Persons { get; init; }

    /// <summary>Runs the second engine for the chunks that cover these frames; false when there is none or it failed.</summary>
    public required Func<IReadOnlyList<int>, Task<bool>> RunAlternate { get; init; }

    /// <summary>Whether specks are looked for and painted over (off in the pipeline, see <see cref="FillQuality.Stats"/>).</summary>
    public bool FindSpecks { get; init; }
}

/// <summary>
/// The quality gate of the video removal. After the fill is made it scores every frame cell by cell (colours that do not occur around the hole, flicker against the
/// neighbouring frames); where the fill is bad it tries the second engine, and keeps for each cell whichever fill scores best, with the soft fill made of the surroundings as
/// the last resort (a soft plausible patch is better than a torn coloured one). Frames that are still bad are reported so the interface can say so.
/// </summary>
public static class FillGateRunner
{
    /// <summary>Share of bad cells in a frame that makes it a candidate for the second engine.</summary>
    private const double TriggerShare = 0.03;

    /// <summary>Share of bad cells left after the gate above which a frame is reported.</summary>
    private const double FlagShare = 0.08;

    /// <summary>Share of cells that had to be replaced by the soft fill (nothing better was left there) above which a frame is reported: a smooth patch over most of the hole is not a natural picture.</summary>
    private const double SoftFlagShare = 0.6;

    public static async Task<FrameSelection?[]> RunAsync(GateSource source, CancellationToken ct)
    {
        var frames = source.Frames;
        var (cx, cy) = FillQuality.Grid(source.Width, source.Height);
        var cells = cx * cy;
        var palette = new bool[frames][];
        var current = new GridStats?[frames];
        var peopleOf = new byte[frames][];
        for (var f = 0; f < frames; f++)
        {
            ct.ThrowIfCancellationRequested();
            if (source.Current(f) is { } region)
            {
                peopleOf[f] = source.Persons?.Invoke(f)!;
                palette[f] = FillQuality.Palette(region, source.Width, peopleOf[f]);
                current[f] = FillQuality.Stats(region, palette[f], source.Width, source.Height, peopleOf[f], source.FindSpecks);
            }
        }

        var scoreCurrent = Score(source, current, cx, cy);
        if (Environment.GetEnvironmentVariable("MUNINN_GATE_DEBUG") == "1")
        {
            for (var f = 0; f < frames; f += 10)
            {
                if (current[f] is { } st && source.Current(f) is { } rg)
                {
                    var hist = new int[4];
                    foreach (var v in rg.Status)
                    {
                        hist[v]++;
                    }

                    Console.Error.WriteLine($"gate f{f}: status0={hist[0]} s1={hist[1]} s2={hist[2]} s3={hist[3]} specks={st.Specks.Sum()} bad={scoreCurrent[f]!.Count(x => x > FillQuality.BadScore)} cells={st.Count.Count(x => x >= FillQuality.MinCellPixels)} local>60={st.Local.Where((v, c) => st.Count[c] >= FillQuality.MinCellPixels).Count(v => v > 60)} >90={st.Local.Where((v, c) => st.Count[c] >= FillQuality.MinCellPixels).Count(v => v > 90)} >120={st.Local.Where((v, c) => st.Count[c] >= FillQuality.MinCellPixels).Count(v => v > 120)} out>0.3={Enumerable.Range(0, st.Count.Length).Count(c => st.Count[c] >= FillQuality.MinCellPixels && st.Outliers[c] > 0.3 * st.Count[c])}");
                }
            }
        }

        var trigger = Enumerable.Range(0, frames).Where(f => current[f] is not null && BadShare(scoreCurrent[f]!, current[f]!) > TriggerShare).ToList();
        GridStats?[] alternate = new GridStats?[frames];
        double[]?[] scoreAlternate = new double[]?[frames];
        if (trigger.Count > 0 && await source.RunAlternate(trigger).ConfigureAwait(false))
        {
            for (var f = 0; f < frames; f++)
            {
                ct.ThrowIfCancellationRequested();
                if (source.Alternate(f) is { } region)
                {
                    alternate[f] = FillQuality.Stats(region, palette[f] ?? FillQuality.Palette(region, source.Width, peopleOf[f]), source.Width, source.Height, peopleOf[f], source.FindSpecks);
                }
            }

            scoreAlternate = Score(source, alternate, cx, cy);
        }

        var result = new FrameSelection?[frames];
        for (var f = 0; f < frames; f++)
        {
            if (current[f] is not { } stats || scoreCurrent[f] is not { } scores)
            {
                continue;
            }

            if (BadShare(scores, stats) <= 0)
            {
                if (stats.SpeckPixels is not null)
                {
                    result[f] = new FrameSelection { Alternate = new float[cells], Soft = new float[cells], Changed = true, SpeckPixels = stats.SpeckPixels };
                }

                continue;
            }

            var wAlt = new float[cells];
            var wSoft = new float[cells];
            var bad = 0;
            var soft = 0;
            var scored = 0;
            var changed = false;
            var altScores = scoreAlternate[f];
            for (var c = 0; c < cells; c++)
            {
                if (stats.Count[c] < FillQuality.MinCellPixels)
                {
                    continue;
                }

                scored++;
                var candidates = new List<double> { scores[c] };
                var hasAlt = altScores is not null && alternate[f] is { } a && a.Count[c] >= FillQuality.MinCellPixels && altScores[c] < 0.5;
                if (hasAlt)
                {
                    candidates.Add(altScores![c]);
                }

                // The soft fill is plausible by construction: it is only used where nothing better is left.
                candidates.Add(scores[c] > FillQuality.BadScore || (hasAlt && altScores![c] > FillQuality.BadScore) ? 0.55 : double.MaxValue);
                var pick = FillQuality.Choose(candidates);
                var chosen = candidates[pick];
                if (pick == candidates.Count - 1 && candidates[pick] < double.MaxValue)
                {
                    wSoft[c] = 1;
                    changed = true;
                    chosen = 0.55;
                    soft++;
                }
                else if (hasAlt && pick == 1)
                {
                    wAlt[c] = 1;
                    changed = true;
                }

                if (chosen > FillQuality.BadScore)
                {
                    bad++;
                }
            }

            if (changed)
            {
                if (Toggles.Off("spread"))
                {
                    Spread(wAlt, cx, cy, 0.6f);
                    Spread(wSoft, cx, cy, 0.6f);
                    Spread(wSoft, cx, cy, 0.6f);
                }
                else
                {
                    Spread(wAlt, cx, cy, 1f);
                    Spread(wSoft, cx, cy, 1f);
                    Spread(wSoft, cx, cy, 0.5f);
                }
            }

            var share = scored == 0 ? 0 : bad / (double)scored;
            var softShare = scored == 0 ? 0 : soft / (double)scored;
            result[f] = new FrameSelection { Alternate = wAlt, Soft = wSoft, BadShare = share + softShare, Flagged = share > FlagShare || softShare > SoftFlagShare, Changed = changed || stats.SpeckPixels is not null, SpeckPixels = stats.SpeckPixels };
        }

        return result;
    }

    private static double BadShare(double[] scores, GridStats stats)
    {
        var scored = 0;
        var bad = 0;
        for (var c = 0; c < scores.Length; c++)
        {
            if (stats.Count[c] >= FillQuality.MinCellPixels)
            {
                scored++;
                if (scores[c] > FillQuality.BadScore)
                {
                    bad++;
                }
            }
        }

        return scored == 0 ? 0 : bad / (double)scored;
    }

    /// <summary>The score of every cell of every frame, with the flicker measured against the same spot (found through the camera model) in the frames before and after.</summary>
    private static double[]?[] Score(GateSource source, GridStats?[] stats, int cx, int cy)
    {
        var frames = source.Frames;
        var result = new double[]?[frames];
        for (var f = 0; f < frames; f++)
        {
            if (stats[f] is not { } now)
            {
                continue;
            }

            var scores = new double[cx * cy];
            for (var y = 0; y < cy; y++)
            {
                for (var x = 0; x < cx; x++)
                {
                    var c = (y * cx) + x;
                    if (now.Count[c] < FillQuality.MinCellPixels)
                    {
                        continue;
                    }

                    var flicker = 0.0;
                    if (f > 0 && f < frames - 1 && stats[f - 1] is { } before && stats[f + 1] is { } after)
                    {
                        var (px, py) = (((x + 0.5) * FillQuality.Cell), ((y + 0.5) * FillQuality.Cell));
                        var (rx, ry) = source.Warp.ToReference(f, px, py);
                        var (bx, by) = source.Warp.ToFrame(f - 1, rx, ry);
                        var (ax, ay) = source.Warp.ToFrame(f + 1, rx, ry);
                        var bc = CellAt(bx, by, cx, cy);
                        var ac = CellAt(ax, ay, cx, cy);
                        if (bc >= 0 && ac >= 0 && before.Count[bc] >= FillQuality.MinCellPixels && after.Count[ac] >= FillQuality.MinCellPixels)
                        {
                            flicker = FillQuality.Flicker(now.Mean.AsSpan(c * 3, 3), before.Mean.AsSpan(bc * 3, 3), after.Mean.AsSpan(ac * 3, 3), true);
                        }
                    }

                    scores[c] = FillQuality.Score(now.Count[c], now.Outliers[c], flicker, now.Local[c], now.Specks[c], now.Residue[c]);
                }
            }

            result[f] = scores;
        }

        return result;
    }

    private static int CellAt(double x, double y, int cx, int cy)
    {
        var ix = (int)Math.Floor(x / FillQuality.Cell);
        var iy = (int)Math.Floor(y / FillQuality.Cell);
        return ix < 0 || iy < 0 || ix >= cx || iy >= cy ? -1 : (iy * cx) + ix;
    }

    /// <summary>A cell that switched fill also pulls its neighbours part of the way, so no cell edge shows.</summary>
    private static void Spread(float[] w, int cx, int cy, float factor)
    {
        var copy = (float[])w.Clone();
        for (var y = 0; y < cy; y++)
        {
            for (var x = 0; x < cx; x++)
            {
                if (copy[(y * cx) + x] <= 0)
                {
                    continue;
                }

                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx >= 0 && ny >= 0 && nx < cx && ny < cy)
                        {
                            w[(ny * cx) + nx] = Math.Max(w[(ny * cx) + nx], copy[(y * cx) + x] * factor);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Paints the specks of the fill over from what is around them (the pixels of the speck, grown by 2, take the colours of their neighbours, layer by layer).</summary>
    public static void RemoveSpecks(PlateRegion region, byte[] specks)
    {
        var grown = MaskOps.Dilate(specks, region.Width, region.Height, 5);
        var status = new byte[region.Status.Length];
        var any = false;
        for (var i = 0; i < status.Length; i++)
        {
            if (grown[i] != 0 && region.Status[i] != 3)
            {
                status[i] = 0;
                any = true;
            }
            else
            {
                status[i] = 3;
            }
        }

        if (!any)
        {
            return;
        }

        var scratch = new PlateRegion(region.X0, region.Y0, region.Width, region.Height, (byte[])region.Rgb.Clone(), status, region.Offset);
        CleanPlate.Diffuse(scratch);
        for (var i = 0; i < status.Length; i++)
        {
            if (status[i] == 0)
            {
                Buffer.BlockCopy(scratch.Rgb, i * 3, region.Rgb, i * 3, 3);
            }
        }
    }

    /// <summary>Mixes the other fills into <paramref name="region"/> (the preferred fill) where the gate chose them, smoothly between cell centres.</summary>
    public static void Apply(PlateRegion region, PlateRegion? alternate, PlateRegion? soft, FrameSelection selection, int fullW, int fullH)
    {
        var (cx, cy) = FillQuality.Grid(fullW, fullH);
        for (var y = 0; y < region.Height; y++)
        {
            var fy = Math.Clamp((((region.Y0 + y) + 0.5) / FillQuality.Cell) - 0.5, 0, cy - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(cy - 1, y0 + 1);
            var ty = (float)(fy - y0);
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                if (region.Status[i] is not (0 or 2))
                {
                    continue;
                }

                var fx = Math.Clamp((((region.X0 + x) + 0.5) / FillQuality.Cell) - 0.5, 0, cx - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(cx - 1, x0 + 1);
                var tx = (float)(fx - x0);
                var wa = alternate is null ? 0 : Bilinear(selection.Alternate, cx, x0, x1, y0, y1, tx, ty);
                var ws = soft is null ? 0 : Bilinear(selection.Soft, cx, x0, x1, y0, y1, tx, ty);
                var total = wa + ws;
                if (total <= 0.003f)
                {
                    continue;
                }

                if (total > 1)
                {
                    wa /= total;
                    ws /= total;
                }

                var keep = 1 - wa - ws;
                for (var c = 0; c < 3; c++)
                {
                    var v = (region.Rgb[(i * 3) + c] * keep) + (alternate is null ? 0 : alternate.Rgb[(i * 3) + c] * wa) + (soft is null ? 0 : soft.Rgb[(i * 3) + c] * ws);
                    region.Rgb[(i * 3) + c] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
                }
            }
        }
    }

    private static float Bilinear(float[] plane, int w, int x0, int x1, int y0, int y1, float tx, float ty)
    {
        var top = (plane[(y0 * w) + x0] * (1 - tx)) + (plane[(y0 * w) + x1] * tx);
        var bottom = (plane[(y1 * w) + x0] * (1 - tx)) + (plane[(y1 * w) + x1] * tx);
        return (top * (1 - ty)) + (bottom * ty);
    }
}
