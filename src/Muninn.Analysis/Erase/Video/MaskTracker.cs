using Muninn.Core.Model;

namespace Muninn.Analysis.Erase.Video;

/// <summary>Cuts out the object on one frame from prompts (a point inside it and a box around it): the mask at the frame's own size.</summary>
public delegate (byte[] Mask, int Width, int Height) FrameSegmenter(string framePath, IReadOnlyList<ErasePoint> points, Rect? box);

/// <summary>
/// Follows the object the user marked through the frames. Each frame is cut out by SAM 2 with a box (the previous mask's box, moved by the object's
/// speed) and a point inside the object (its thickest part), so the cut-out finds the object again by itself; a result that jumps (a very different
/// size or place) is not trusted and the previous mask is kept. Between two marked frames each one is followed up to the middle; every marked frame
/// keeps the user's mask exactly.
/// </summary>
public static class MaskTracker
{
    private const double BoxMargin = 0.14;
    private const double MinAreaRatio = 0.5;
    private const double MaxAreaRatio = 1.9;
    private const double MinOverlap = 0.35;

    /// <summary>
    /// One mask per frame (<c>width x height</c>, 1 = object). <paramref name="keys"/> are the marked frames (index and mask at working size); at least one.
    /// </summary>
    public static byte[][] Track(IReadOnlyList<string> framePaths, int width, int height, IReadOnlyList<(int Frame, byte[] Mask)> keys, FrameSegmenter segment, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var total = framePaths.Count;
        var masks = new byte[total][];
        var ordered = keys.OrderBy(k => k.Frame).GroupBy(k => Math.Clamp(k.Frame, 0, total - 1)).Select(g => (Frame: g.Key, g.Last().Mask)).ToList();
        foreach (var k in ordered)
        {
            masks[k.Frame] = k.Mask;
        }

        var todo = 0;
        for (var i = 0; i < total; i++)
        {
            if (masks[i] is null)
            {
                todo++;
            }
        }

        var done = 0;
        void Step()
        {
            progress?.Invoke(++done, todo);
        }

        for (var k = 0; k < ordered.Count; k++)
        {
            var key = ordered[k];
            var from = k == 0 ? -1 : (ordered[k - 1].Frame + key.Frame) / 2;
            var to = k == ordered.Count - 1 ? total : ((key.Frame + ordered[k + 1].Frame) / 2) + 1;
            // Forward to the middle between this key and the next, backward to the middle between this key and the previous one.
            Run(key.Frame + 1, to, 1, key.Mask);
            Run(key.Frame - 1, from, -1, key.Mask);
        }

        void Run(int first, int limit, int dir, byte[] start)
        {
            var previous = start;
            double vx = 0;
            double vy = 0;
            for (var i = first; dir > 0 ? i < limit : i > limit; i += dir)
            {
                ct.ThrowIfCancellationRequested();
                if (masks[i] is not null)
                {
                    break;
                }

                var next = Follow(framePaths[i], previous, width, height, ref vx, ref vy, segment);
                masks[i] = next;
                previous = next;
                Step();
            }
        }

        for (var i = 0; i < total; i++)
        {
            masks[i] ??= new byte[width * height];
        }

        return masks;
    }

    /// <summary>The mask of the object on <paramref name="framePath"/>, given its mask on the previous frame and its recent speed (pixels per frame).</summary>
    public static byte[] Follow(string framePath, byte[] previous, int width, int height, ref double vx, ref double vy, FrameSegmenter segment)
    {
        var area = MaskOps.Count(previous);
        if (area == 0 || MaskOps.Bounds(previous, width, height) is not { } box)
        {
            return previous;
        }

        var cx = (box.X0 + box.X1) / 2.0;
        var cy = (box.Y0 + box.Y1) / 2.0;
        var bw = box.X1 - box.X0 + 1;
        var bh = box.Y1 - box.Y0 + 1;
        var x0 = box.X0 + vx - (bw * BoxMargin);
        var x1 = box.X1 + 1 + vx + (bw * BoxMargin);
        var y0 = box.Y0 + vy - (bh * BoxMargin);
        var y1 = box.Y1 + 1 + vy + (bh * BoxMargin);
        var (px, py) = Thickest(previous, width, height);
        var point = new ErasePoint(Math.Clamp((px + vx) / width, 0.0, 1.0), Math.Clamp((py + vy) / height, 0.0, 1.0));
        var rect = new Rect(Math.Clamp(x0 / width, 0.0, 1.0), Math.Clamp(y0 / height, 0.0, 1.0), Math.Clamp((x1 - x0) / width, 0.01, 1.0), Math.Clamp((y1 - y0) / height, 0.01, 1.0));
        var (mask, w, h) = segment(framePath, new[] { point }, rect);
        if (w != width || h != height)
        {
            mask = MaskOps.Resize(mask, w, h, width, height);
        }

        Sam2Segmenter.DropIslands(mask, width, height);
        var count = MaskOps.Count(mask);
        var ratio = count / (double)area;
        if (count == 0 || ratio < MinAreaRatio || ratio > MaxAreaRatio || Overlap(previous, mask, width, height, vx, vy) < MinOverlap)
        {
            // Not trusted: keep what was there (the object has not gone anywhere that makes sense) and let the speed decay.
            vx *= 0.5;
            vy *= 0.5;
            return previous;
        }

        if (MaskOps.Bounds(mask, width, height) is { } nb)
        {
            var ncx = (nb.X0 + nb.X1) / 2.0;
            var ncy = (nb.Y0 + nb.Y1) / 2.0;
            vx = (0.6 * vx) + (0.4 * (ncx - cx));
            vy = (0.6 * vy) + (0.4 * (ncy - cy));
        }

        return mask;
    }

    /// <summary>The inside point farthest from the edge: a click there lands on the object even when it is thin elsewhere.</summary>
    public static (double X, double Y) Thickest(byte[] mask, int width, int height)
    {
        var inside = MaskOps.Distance(mask, width, height, false);
        var best = -1f;
        var bx = 0;
        var by = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var d = inside[(y * width) + x];
                if (mask[(y * width) + x] != 0 && d > best)
                {
                    best = d;
                    bx = x;
                    by = y;
                }
            }
        }

        return (bx, by);
    }

    private static double Overlap(byte[] previous, byte[] now, int width, int height, double vx, double vy)
    {
        var both = 0;
        var smaller = Math.Min(MaskOps.Count(previous), MaskOps.Count(now));
        if (smaller == 0)
        {
            return 0;
        }

        var dx = (int)Math.Round(vx);
        var dy = (int)Math.Round(vy);
        for (var y = 0; y < height; y++)
        {
            var py = y - dy;
            if (py < 0 || py >= height)
            {
                continue;
            }

            for (var x = 0; x < width; x++)
            {
                var px = x - dx;
                if (px >= 0 && px < width && now[(y * width) + x] != 0 && previous[(py * width) + px] != 0)
                {
                    both++;
                }
            }
        }

        return both / (double)smaller;
    }
}
