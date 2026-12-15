using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Model;

namespace Muninn.Analysis.Retouch;

/// <summary>
/// Spot healing and clone brush. Every <see cref="SpotOp"/> is one brushed stroke and is applied in order on top of the previous result.
/// <list type="bullet">
/// <item><b>Clone</b> copies the pixels from the source point (same shift for the whole stroke) through a feathered brush at the given opacity.</item>
/// <item><b>Heal</b> takes a patch of texture (from the point the user picked, or from the best match found around the stroke) and blends it in the gradient
/// domain (<see cref="Membrane"/>): the patch keeps its grain and pores, the light and colour come from the surroundings. A big area with no chosen source
/// goes to the inpainter (LaMa) when one is given, like «Borrar objetos».</item>
/// </list>
/// Long strokes are split into pieces, each healed from its own best source, so a wire or a scratch is followed along its length.
/// </summary>
public static class SpotEngine
{
    /// <summary>A heal stroke whose box is longer than this share of the photo's long side is filled by the inpainter (when there is one).</summary>
    public const double LargeFraction = 0.09;

    /// <summary>Longest piece of a stroke healed in one go, in brush radii.</summary>
    public const double PieceLength = 10;

    public static RgbImage Apply(RgbImage image, IReadOnlyList<SpotOp> ops, IInpainter? inpainter = null, CancellationToken ct = default)
    {
        var work = (byte[])image.Data.Clone();
        foreach (var op in ops)
        {
            ct.ThrowIfCancellationRequested();
            ApplyOne(work, image.Width, image.Height, op, inpainter, ct);
        }

        return new RgbImage(image.Width, image.Height, work);
    }

    /// <summary>One piece of a stroke as it was painted.</summary>
    /// <param name="Before">The whole picture before it (only to be read during the call).</param>
    /// <param name="After">The whole picture after it (only to be read during the call).</param>
    /// <param name="Alpha">How strong it is at each pixel of <paramref name="Box"/>, opacity included.</param>
    /// <param name="Shift">Where its pixels came from; null when there was nothing to take them from, or it was filled by the model.</param>
    public sealed record TracedPiece(Muninn.Core.Media.Full.PixelRect Box, byte[] Hole, float[] Alpha, double Feather, double Opacity, (double Dx, double Dy)? Shift, bool IsClone, bool Filled, byte[] Before, byte[] After);

    /// <summary>
    /// Paints the strokes over <paramref name="image"/> again as <see cref="Apply"/> did, telling each piece as it goes. The model is not run: what it filled is taken from
    /// <paramref name="result"/>, the picture <see cref="Apply"/> made.
    /// </summary>
    public static void Trace(RgbImage image, RgbImage result, IReadOnlyList<SpotOp> ops, bool withModel, Action<TracedPiece> onPiece, CancellationToken ct = default)
    {
        var tracer = new Tracer((byte[])image.Data.Clone(), result.Data, withModel, onPiece);
        var work = (byte[])image.Data.Clone();
        foreach (var op in ops)
        {
            ct.ThrowIfCancellationRequested();
            ApplyOne(work, image.Width, image.Height, op, null, ct, tracer);
        }
    }

    private sealed record Tracer(byte[] Before, byte[] Result, bool WithModel, Action<TracedPiece> OnPiece);

    /// <summary>The brushed polyline in pixels, split into pieces no longer than <see cref="PieceLength"/> radii (consecutive pieces share their joint).</summary>
    public static List<List<(double X, double Y)>> Pieces(IReadOnlyList<(double X, double Y)> points, double radius)
    {
        var limit = Math.Max(1, PieceLength * radius);
        var result = new List<List<(double X, double Y)>>();
        var current = new List<(double X, double Y)>();
        double length = 0;
        for (var i = 0; i < points.Count; i++)
        {
            if (current.Count > 0)
            {
                var a = current[^1];
                var d = Math.Sqrt(Math.Pow(points[i].X - a.X, 2) + Math.Pow(points[i].Y - a.Y, 2));
                if (length + d > limit && current.Count > 1)
                {
                    result.Add(current);
                    current = new List<(double X, double Y)> { a };
                    length = 0;
                }

                length += Math.Sqrt(Math.Pow(points[i].X - current[^1].X, 2) + Math.Pow(points[i].Y - current[^1].Y, 2));
            }

            current.Add(points[i]);
        }

        if (current.Count > 0)
        {
            result.Add(current);
        }

        return result;
    }

    private static void ApplyOne(byte[] work, int w, int h, SpotOp op, IInpainter? inpainter, CancellationToken ct, Tracer? tracer = null)
    {
        var longSide = Math.Max(w, h);
        var radius = Math.Max(1.0, op.Radius * longSide);
        var points = op.Points.Select(p => (X: p.X * w, Y: p.Y * h)).ToList();
        if (points.Count == 0)
        {
            return;
        }

        (double Dx, double Dy)? shift = op.Source is { } s ? (s.X * w - points[0].X, s.Y * h - points[0].Y) : null;
        var clone = op.Kind == Muninn.Core.Looks.RetouchPolicy.Clone;
        if (clone && shift is null)
        {
            return;
        }

        var opacity = Math.Clamp(op.Opacity ?? 1, 0, 1);
        var feather = Math.Clamp(op.Feather ?? 0.5, 0, 1) * radius;
        foreach (var piece in Pieces(points, radius))
        {
            ct.ThrowIfCancellationRequested();
            ApplyPiece(work, w, h, piece, radius, feather, opacity, clone, shift, inpainter, ct, tracer);
        }
    }

    private static void ApplyPiece(byte[] work, int w, int h, List<(double X, double Y)> piece, double radius, double feather, double opacity, bool clone, (double Dx, double Dy)? shift, IInpainter? inpainter, CancellationToken ct, Tracer? tracer)
    {
        var pad = (int)Math.Ceiling(Math.Max(5, 0.7 * radius)) + 3;
        var minX = piece.Min(p => p.X) - radius;
        var maxX = piece.Max(p => p.X) + radius;
        var minY = piece.Min(p => p.Y) - radius;
        var maxY = piece.Max(p => p.Y) + radius;
        var x0 = Math.Max(0, (int)Math.Floor(minX) - pad);
        var y0 = Math.Max(0, (int)Math.Floor(minY) - pad);
        var x1 = Math.Min(w - 1, (int)Math.Ceiling(maxX) + pad);
        var y1 = Math.Min(h - 1, (int)Math.Ceiling(maxY) + pad);
        var bw = x1 - x0 + 1;
        var bh = y1 - y0 + 1;
        if (bw <= 0 || bh <= 0)
        {
            return;
        }

        var hole = new byte[bw * bh];
        MaskOps.Stroke(hole, bw, bh, piece.Select(p => (p.X - x0, p.Y - y0)).ToList(), radius, 1);
        var holeCount = MaskOps.Count(hole);
        if (holeCount == 0)
        {
            return;
        }

        var alpha = MaskOps.FeatherAlpha(hole, bw, bh, feather);
        var boxLong = Math.Max(maxX - minX, maxY - minY);
        var result = new float[bw * bh * 3];
        var large = shift is null && (inpainter is not null || tracer is { WithModel: true }) && boxLong >= LargeFraction * Math.Max(w, h);
        var taken = shift;

        if (clone)
        {
            FillFromShift(work, w, h, x0, y0, bw, bh, shift!.Value.Dx, shift.Value.Dy, result);
        }
        else if (large && inpainter is not null)
        {
            FillWithInpainter(work, w, h, x0, y0, bw, bh, hole, inpainter, result, ct);
        }
        else if (large)
        {
            // what the model made is in the finished picture already, opacity and edge included
            for (var y = 0; y < bh; y++)
            {
                Buffer.BlockCopy(tracer!.Result, (((y0 + y) * w) + x0) * 3, work, (((y0 + y) * w) + x0) * 3, bw * 3);
            }
        }
        else
        {
            taken = shift ?? FindSource(work, w, h, x0, y0, bw, bh, hole, radius);
            HealFill(work, w, h, x0, y0, bw, bh, hole, taken, result, ct);
        }

        for (var y = 0; y < bh && (!large || inpainter is not null); y++)
        {
            for (var x = 0; x < bw; x++)
            {
                var i = (y * bw) + x;
                var a = alpha[i] * (float)opacity;
                if (hole[i] == 0 || a <= 0)
                {
                    continue;
                }

                var d = (((y0 + y) * w) + x0 + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    var old = work[d + c];
                    var value = old + ((result[(i * 3) + c] - old) * a);
                    work[d + c] = (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
                }
            }
        }

        if (tracer is null)
        {
            return;
        }

        var box = new Muninn.Core.Media.Full.PixelRect(x0, y0, bw, bh);
        tracer.OnPiece(new TracedPiece(box, hole, Array.ConvertAll(alpha, v => v * (float)opacity), feather, opacity, taken, clone, large, tracer.Before, work));
        for (var y = y0; y <= y1; y++)
        {
            Buffer.BlockCopy(work, ((y * w) + x0) * 3, tracer.Before, ((y * w) + x0) * 3, bw * 3);
        }
    }

    /// <summary>The window's pixels as they are read at the given shift (mirrored at the photo's border), into <paramref name="fill"/>.</summary>
    private static void FillFromShift(byte[] work, int w, int h, int x0, int y0, int bw, int bh, double dx, double dy, float[] fill)
    {
        for (var y = 0; y < bh; y++)
        {
            for (var x = 0; x < bw; x++)
            {
                SampleBilinear(work, w, h, x0 + x + dx, y0 + y + dy, fill, ((y * bw) + x) * 3);
            }
        }
    }

    public static void SampleBilinear(byte[] data, int w, int h, double fx, double fy, float[] into, int at)
    {
        var x = Reflect(fx - 0.5, w);
        var y = Reflect(fy - 0.5, h);
        var xi = (int)Math.Floor(x);
        var yi = (int)Math.Floor(y);
        var tx = (float)(x - xi);
        var ty = (float)(y - yi);
        var xj = Math.Min(w - 1, xi + 1);
        var yj = Math.Min(h - 1, yi + 1);
        xi = Math.Clamp(xi, 0, w - 1);
        yi = Math.Clamp(yi, 0, h - 1);
        for (var c = 0; c < 3; c++)
        {
            var a = data[(((yi * w) + xi) * 3) + c];
            var b = data[(((yi * w) + xj) * 3) + c];
            var cc = data[(((yj * w) + xi) * 3) + c];
            var d = data[(((yj * w) + xj) * 3) + c];
            into[at + c] = (((a * (1 - tx)) + (b * tx)) * (1 - ty)) + (((cc * (1 - tx)) + (d * tx)) * ty);
        }
    }

    /// <summary>Mirrors a coordinate back into [0, size - 1].</summary>
    public static double Reflect(double v, int size)
    {
        if (size <= 1)
        {
            return 0;
        }

        var period = 2.0 * (size - 1);
        var m = v % period;
        if (m < 0)
        {
            m += period;
        }

        return m <= size - 1 ? m : period - m;
    }

    private static void HealFill(byte[] work, int w, int h, int x0, int y0, int bw, int bh, byte[] hole, (double Dx, double Dy)? offset, float[] result, CancellationToken ct)
    {
        var patch = new float[bw * bh * 3];
        if (offset is { } o)
        {
            FillFromShift(work, w, h, x0, y0, bw, bh, o.Dx, o.Dy, patch);
        }

        // Difference between the photo and the patch everywhere outside the hole, smoothed over the neighbours that are not hole (the rim of the hole reads grain-free values).
        var diff = new float[bw * bh * 3];
        for (var y = 0; y < bh; y++)
        {
            for (var x = 0; x < bw; x++)
            {
                var i = (y * bw) + x;
                if (hole[i] != 0)
                {
                    continue;
                }

                var s = (((y0 + y) * w) + x0 + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    diff[(i * 3) + c] = work[s + c] - patch[(i * 3) + c];
                }
            }
        }

        var rim = new float[bw * bh * 3];
        for (var y = 0; y < bh; y++)
        {
            for (var x = 0; x < bw; x++)
            {
                var i = (y * bw) + x;
                if (hole[i] != 0 || !Membrane.TouchesHole(hole, bw, bh, x, y))
                {
                    continue;
                }

                float a0 = 0, a1 = 0, a2 = 0;
                var n = 0;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var xx = x + dx;
                        var yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= bw || yy >= bh || hole[(yy * bw) + xx] != 0)
                        {
                            continue;
                        }

                        var j = ((yy * bw) + xx) * 3;
                        a0 += diff[j];
                        a1 += diff[j + 1];
                        a2 += diff[j + 2];
                        n++;
                    }
                }

                rim[i * 3] = a0 / n;
                rim[(i * 3) + 1] = a1 / n;
                rim[(i * 3) + 2] = a2 / n;
            }
        }

        var correction = Membrane.Solve(hole, rim, bw, bh, ct: ct);
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0)
            {
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                result[(i * 3) + c] = Math.Clamp(patch[(i * 3) + c] + correction[(i * 3) + c], 0f, 255f);
            }
        }
    }

    private static void FillWithInpainter(byte[] work, int w, int h, int x0, int y0, int bw, int bh, byte[] hole, IInpainter inpainter, float[] result, CancellationToken ct)
    {
        // The engine works on the window with a generous margin of context around the hole.
        var margin = Math.Max(bw, bh);
        var cx0 = Math.Max(0, x0 - margin);
        var cy0 = Math.Max(0, y0 - margin);
        var cx1 = Math.Min(w - 1, x0 + bw - 1 + margin);
        var cy1 = Math.Min(h - 1, y0 + bh - 1 + margin);
        var cw = cx1 - cx0 + 1;
        var ch = cy1 - cy0 + 1;
        var crop = new byte[cw * ch * 3];
        for (var y = 0; y < ch; y++)
        {
            Buffer.BlockCopy(work, (((cy0 + y) * w) + cx0) * 3, crop, y * cw * 3, cw * 3);
        }

        var mask = new byte[cw * ch];
        for (var y = 0; y < bh; y++)
        {
            for (var x = 0; x < bw; x++)
            {
                if (hole[(y * bw) + x] != 0)
                {
                    mask[((y0 - cy0 + y) * cw) + x0 - cx0 + x] = 1;
                }
            }
        }

        var grown = MaskOps.Dilate(mask, cw, ch, 2);
        var filled = EraseEngine.Fill(new RgbImage(cw, ch, crop), grown, inpainter, new EraseSettings { GrowPixels = 2 }, ct);
        for (var y = 0; y < bh; y++)
        {
            for (var x = 0; x < bw; x++)
            {
                var s = (((y0 - cy0 + y) * cw) + x0 - cx0 + x) * 3;
                var d = ((y * bw) + x) * 3;
                result[d] = filled.Data[s];
                result[d + 1] = filled.Data[s + 1];
                result[d + 2] = filled.Data[s + 2];
            }
        }
    }

    /// <summary>
    /// Finds where to take the healing texture from: the shift that makes the ring around the hole look most like the same ring read at the shifted place
    /// (so the patch continues the surroundings), with a similar amount of fine detail inside, and not overlapping the hole. Returns null when nothing fits.
    /// </summary>
    public static (double Dx, double Dy)? FindSource(byte[] work, int w, int h, int x0, int y0, int bw, int bh, byte[] hole, double radius)
    {
        var bandWidth = Math.Max(3.0, 0.6 * radius);
        var near = MaskOps.Dilate(hole, bw, bh, bandWidth);
        var bandSamples = new List<int>();
        var holeSamples = new List<int>();
        for (var i = 0; i < near.Length; i++)
        {
            if (hole[i] != 0)
            {
                holeSamples.Add(i);
            }
            else if (near[i] != 0)
            {
                bandSamples.Add(i);
            }
        }

        if (bandSamples.Count == 0 || holeSamples.Count == 0)
        {
            return null;
        }

        bandSamples = Thin(bandSamples, 700);
        holeSamples = Thin(holeSamples, 350);
        var extent = Math.Max(bw, bh) / 2.0;
        var bandEnergy = DetailEnergy(work, w, h, x0, y0, bw, bandSamples, 0, 0);
        var best = double.MaxValue;
        (double Dx, double Dy)? chosen = null;

        double Cost(double dx, double dy)
        {
            var cost = 0.0;
            foreach (var i in bandSamples)
            {
                var px = x0 + (i % bw);
                var py = y0 + (i / bw);
                var sx = px + dx;
                var sy = py + dy;
                if (sx < 1 || sy < 1 || sx >= w - 2 || sy >= h - 2 || InNear(near, bw, bh, x0, y0, sx, sy))
                {
                    return double.MaxValue;
                }

                var a = (((py * w) + px) * 3);
                var b = ((((int)sy * w) + (int)sx) * 3);
                for (var c = 0; c < 3; c++)
                {
                    var d = work[a + c] - work[b + c];
                    cost += d * d;
                }
            }

            cost /= bandSamples.Count * 3.0;
            foreach (var i in holeSamples)
            {
                var sx = x0 + (i % bw) + dx;
                var sy = y0 + (i / bw) + dy;
                if (sx < 1 || sy < 1 || sx >= w - 2 || sy >= h - 2 || InNear(near, bw, bh, x0, y0, sx, sy))
                {
                    return double.MaxValue;
                }
            }

            var source = DetailEnergy(work, w, h, x0, y0, bw, holeSamples, dx, dy);
            var texture = Math.Sqrt(source) - Math.Sqrt(bandEnergy);
            cost += (texture > 0 ? 30 : 15) * texture * texture;
            return cost * (1 + (0.05 * Math.Sqrt((dx * dx) + (dy * dy)) / Math.Max(1, radius)));
        }

        var step = Math.Max(2, extent * 0.5);
        for (var ring = 0; ring < 9; ring++)
        {
            var distance = extent * (1.35 + (0.8 * ring)) + radius * 0.5;
            for (var k = 0; k < 28; k++)
            {
                var angle = k * 2 * Math.PI / 28;
                var dx = Math.Round(distance * Math.Cos(angle));
                var dy = Math.Round(distance * Math.Sin(angle));
                var cost = Cost(dx, dy);
                if (cost < best)
                {
                    best = cost;
                    chosen = (dx, dy);
                }
            }
        }

        if (chosen is null)
        {
            return null;
        }

        var (bx, by) = chosen.Value;
        while (step >= 1)
        {
            var improved = false;
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0)
                    {
                        continue;
                    }

                    var cost = Cost(bx + (ox * step), by + (oy * step));
                    if (cost < best)
                    {
                        best = cost;
                        bx += ox * step;
                        by += oy * step;
                        improved = true;
                    }
                }
            }

            if (!improved)
            {
                step /= 2;
            }
        }

        return (bx, by);
    }

    private static bool InNear(byte[] near, int bw, int bh, int x0, int y0, double sx, double sy)
    {
        var lx = (int)sx - x0;
        var ly = (int)sy - y0;
        return lx >= 0 && ly >= 0 && lx < bw && ly < bh && near[(ly * bw) + lx] != 0;
    }

    private static List<int> Thin(List<int> samples, int max)
    {
        if (samples.Count <= max)
        {
            return samples;
        }

        var result = new List<int>(max);
        for (var i = 0; i < max; i++)
        {
            result.Add(samples[(int)((long)i * samples.Count / max)]);
        }

        return result;
    }

    /// <summary>Mean energy of the fine detail (luma minus the mean of the four pixels two steps away) at the sampled window pixels read at a shift.</summary>
    private static double DetailEnergy(byte[] work, int w, int h, int x0, int y0, int bw, List<int> samples, double dx, double dy)
    {
        double sum = 0;
        foreach (var i in samples)
        {
            var x = (int)Math.Clamp(x0 + (i % bw) + dx, 2, w - 3);
            var y = (int)Math.Clamp(y0 + (i / bw) + dy, 2, h - 3);
            var around = (Luma(work, w, x - 2, y) + Luma(work, w, x + 2, y) + Luma(work, w, x, y - 2) + Luma(work, w, x, y + 2)) / 4.0;
            var d = Luma(work, w, x, y) - around;
            sum += d * d;
        }

        return sum / samples.Count;
    }

    private static double Luma(byte[] data, int w, int x, int y)
    {
        var i = ((y * w) + x) * 3;
        return (0.299 * data[i]) + (0.587 * data[i + 1]) + (0.114 * data[i + 2]);
    }
}
