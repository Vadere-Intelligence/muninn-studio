using Muninn.Core.Model;

namespace Muninn.Core.Tracking;

/// <summary>A small RGB frame (3 bytes per pixel, row after row) the tracker looks at.</summary>
public sealed record TrackFrame(int Width, int Height, byte[] Rgb);

/// <summary>What the tracker made of a clip: one point per frame, from the first to the last one that was looked at.</summary>
public sealed record TrackResult(List<TrackKeyframe> Keyframes, double? LostAt, double BoxW, double BoxH);

/// <summary>
/// Follows one object through a short sequence of frames with normalised cross-correlation of its colour patch. No models and no native libraries
/// (it runs on any machine, offline): the patch is searched around where the object was a moment ago (moving at the speed it had), the best place is
/// refined to a fraction of a pixel and the patch is renewed slowly so the object can turn or change in the light. When the match gets poor the
/// object is declared lost (the position is held and the search window widens a few frames, in case it comes back).
/// </summary>
public static class ObjectTracker
{
    /// <summary>Below this correlation the object counts as lost.</summary>
    public const double LostScore = 0.5;

    private const int GiveUpAfter = 12;

    /// <summary>A template ready to be correlated: the samples at a stride with their mean removed, and their length.</summary>
    private sealed class Template
    {
        public required float[][] Samples { get; init; }
        public required double[] Norm { get; init; }
        public required int Stride { get; init; }
    }

    /// <summary>
    /// Tracks the object that sits in the box (fractions of the picture) of frame <paramref name="start"/>, forwards and backwards.
    /// Times are <c>index / fps</c>, counted from the first frame given.
    /// </summary>
    public static TrackResult Track(IReadOnlyList<TrackFrame> frames, int start, (double X, double Y, double W, double H) box, double fps, CancellationToken ct = default)
    {
        if (frames.Count == 0)
        {
            return new TrackResult(new List<TrackKeyframe>(), null, box.W, box.H);
        }

        start = Math.Clamp(start, 0, frames.Count - 1);
        var first = frames[start];
        var (cx, cy, bw, bh) = Box(first, box);
        var xs = new double[frames.Count];
        var ys = new double[frames.Count];
        xs[start] = cx;
        ys[start] = cy;

        var forward = new Walker(first, cx, cy, bw, bh);
        for (var i = start + 1; i < frames.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            (xs[i], ys[i]) = forward.Step(forward.GaveUp ? null : frames[i], i);
        }

        var backward = new Walker(first, cx, cy, bw, bh);
        for (var i = start - 1; i >= 0; i--)
        {
            ct.ThrowIfCancellationRequested();
            (xs[i], ys[i]) = backward.Step(backward.GaveUp ? null : frames[i], i);
        }

        return Result(xs, ys, first.Width, first.Height, fps, forward.LostAt, backward.LostAt, box);
    }

    /// <summary>
    /// <see cref="Track(IReadOnlyList{TrackFrame}, int, ValueTuple{double, double, double, double}, double, CancellationToken)"/> on a stretch of a
    /// video, read while tracking: forwards from the start frame in one stream, backwards in short windows. Only a few seconds of frames are ever in
    /// memory, however long the stretch (a five-minute vertical clip would otherwise need gigabytes).
    /// </summary>
    public static async Task<(TrackResult Result, int Frames)> TrackVideoAsync(
        string source, double from, double seconds, double fps, int sourceWidth, int sourceHeight, int start, (double X, double Y, double W, double H) box, CancellationToken ct, int frameWidth = FrameReader.TrackWidth)
    {
        var total = Math.Max(1, (int)Math.Round(seconds * fps));
        start = Math.Clamp(start, 0, total - 1);
        var xs = new List<double>();
        var ys = new List<double>();
        TrackFrame? first = null;
        Walker? forward = null;
        double cx = 0, cy = 0;
        int bw = 0, bh = 0;

        // forwards: the start frame, then every frame after it
        await FrameReader.ForEachAsync(source, from + (start / fps), seconds - (start / fps), fps, sourceWidth, sourceHeight, ct, (k, frame) =>
        {
            if (k == 0)
            {
                first = frame;
                (cx, cy, bw, bh) = Box(frame, box);
                forward = new Walker(frame, cx, cy, bw, bh);
                xs.Add(cx);
                ys.Add(cy);
                return;
            }

            var (x, y) = forward!.Step(forward.GaveUp ? null : frame, start + k);
            xs.Add(x);
            ys.Add(y);
        }, frameWidth).ConfigureAwait(false);

        // backwards: windows of a few seconds read whole and walked from their end
        var before = new double[start];
        var beforeY = new double[start];
        var backward = new Walker(first!, cx, cy, bw, bh);
        var window = Math.Max(1, (int)Math.Round(BackwardWindowSeconds * fps));
        for (var end = start; end > 0; end -= window)
        {
            var begin = Math.Max(0, end - window);
            IReadOnlyList<TrackFrame> frames = backward.GaveUp
                ? Array.Empty<TrackFrame>()
                : await FrameReader.ReadAsync(source, from + (begin / fps), (end - begin) / fps, fps, sourceWidth, sourceHeight, ct, frameWidth).ConfigureAwait(false);
            for (var i = end - 1; i >= begin; i--)
            {
                ct.ThrowIfCancellationRequested();
                var j = i - begin;
                var frame = backward.GaveUp || frames.Count == 0 ? null : frames[Math.Min(j, frames.Count - 1)];
                (before[i], beforeY[i]) = backward.Step(frame, i);
            }
        }

        var allX = before.Concat(xs).ToArray();
        var allY = beforeY.Concat(ys).ToArray();
        return (Result(allX, allY, first!.Width, first.Height, fps, forward!.LostAt, backward.LostAt, box), allX.Length);
    }

    /// <summary>Length of the windows read when tracking backwards through a video.</summary>
    public const double BackwardWindowSeconds = 3;

    private static (double Cx, double Cy, int Bw, int Bh) Box(TrackFrame frame, (double X, double Y, double W, double H) box)
    {
        var cx = (box.X + box.W / 2) * frame.Width;
        var cy = (box.Y + box.H / 2) * frame.Height;
        var bw = Math.Clamp((int)Math.Round(box.W * frame.Width), 8, frame.Width - 2);
        var bh = Math.Clamp((int)Math.Round(box.H * frame.Height), 8, frame.Height - 2);
        return (cx, cy, bw, bh);
    }

    private static TrackResult Result(double[] xs, double[] ys, int width, int height, double fps, int? lostForward, int? lostBackward, (double X, double Y, double W, double H) box)
    {
        var keyframes = new List<TrackKeyframe>(xs.Length);
        for (var i = 0; i < xs.Length; i++)
        {
            keyframes.Add(new TrackKeyframe { T = Math.Round(i / fps, 4), X = Math.Round(xs[i] / width, 5), Y = Math.Round(ys[i] / height, 5) });
        }

        // Report the earliest moment (in time order) where the object was lost.
        double? lostAt = null;
        if (lostBackward is { } b)
        {
            lostAt = b / fps;
        }

        if (lostForward is { } f && lostAt is null)
        {
            lostAt = f / fps;
        }

        return new TrackResult(keyframes, lostAt, box.W, box.H);
    }

    /// <summary>Walks from the start frame in one direction, one frame at a time.</summary>
    private sealed class Walker
    {
        private readonly int _bw;
        private readonly int _bh;
        private float[] _model;
        private double _x;
        private double _y;
        private double _vx;
        private double _vy;
        private int _lostRun;

        public Walker(TrackFrame start, double cx, double cy, int bw, int bh)
        {
            _bw = bw;
            _bh = bh;
            _model = Patch(start, cx, cy, bw, bh);
            _x = cx;
            _y = cy;
        }

        /// <summary>The index where the object was lost (null = it never was, or it came back).</summary>
        public int? LostAt { get; private set; }

        /// <summary>Lost for too long: the position is held from here on and the frames are no longer needed.</summary>
        public bool GaveUp { get; private set; }

        /// <summary>The position in frame <paramref name="index"/>; a null frame (after giving up) holds the last position.</summary>
        public (double X, double Y) Step(TrackFrame? frame, int index)
        {
            if (GaveUp || frame is null)
            {
                return (_x, _y);
            }

            var radius = Math.Max(10, (int)Math.Round(Math.Max(_bw, _bh) * 0.7)) + _lostRun * 4;
            var (fx, fy, score) = Search(frame, Prepare(_model, _bw, _bh, 2), Prepare(_model, _bw, _bh, 1), _x + _vx, _y + _vy, _bw, _bh, radius);
            if (score >= LostScore)
            {
                _vx = 0.6 * _vx + 0.4 * (fx - _x);
                _vy = 0.6 * _vy + 0.4 * (fy - _y);
                _x = fx;
                _y = fy;
                _lostRun = 0;
                LostAt = null;
                if (score > 0.8)
                {
                    _model = Blend(_model, Patch(frame, _x, _y, _bw, _bh), 0.12f);
                }

                return (_x, _y);
            }

            LostAt ??= index;
            _lostRun++;
            _vx *= 0.5;
            _vy *= 0.5;
            GaveUp = _lostRun >= GiveUpAfter;
            return (_x, _y);
        }
    }

    /// <summary>The colour patch of a frame centred on (cx, cy): bw by bh samples, three channels interleaved (edges repeat).</summary>
    internal static float[] Patch(TrackFrame f, double cx, double cy, int bw, int bh)
    {
        var data = new float[bw * bh * 3];
        var left = (int)Math.Round(cx - bw / 2.0);
        var top = (int)Math.Round(cy - bh / 2.0);
        var k = 0;
        for (var y = 0; y < bh; y++)
        {
            var py = Math.Clamp(top + y, 0, f.Height - 1);
            for (var x = 0; x < bw; x++)
            {
                var px = Math.Clamp(left + x, 0, f.Width - 1);
                var o = (py * f.Width + px) * 3;
                data[k++] = f.Rgb[o];
                data[k++] = f.Rgb[o + 1];
                data[k++] = f.Rgb[o + 2];
            }
        }

        return data;
    }

    private static float[] Blend(float[] a, float[] b, float amount)
    {
        var r = new float[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            r[i] = a[i] * (1 - amount) + b[i] * amount;
        }

        return r;
    }

    private static Template Prepare(float[] model, int bw, int bh, int stride)
    {
        var samples = new float[3][];
        var norm = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var list = new List<float>();
            for (var y = 0; y < bh; y += stride)
            {
                for (var x = 0; x < bw; x += stride)
                {
                    list.Add(model[(y * bw + x) * 3 + c]);
                }
            }

            var mean = list.Average();
            var arr = list.Select(v => v - mean).ToArray();
            samples[c] = arr;
            norm[c] = Math.Sqrt(arr.Sum(v => (double)v * v));
        }

        return new Template { Samples = samples, Norm = norm, Stride = stride };
    }

    /// <summary>Best place for the patch around the guess: a coarse search on every second pixel, then the neighbours, then a parabola for the sub-pixel part.</summary>
    private static (double X, double Y, double Score) Search(TrackFrame f, Template coarse, Template fine, double gx, double gy, int bw, int bh, int radius)
    {
        var minX = bw / 2;
        var maxX = f.Width - (bw - bw / 2);
        var minY = bh / 2;
        var maxY = f.Height - (bh - bh / 2);
        if (maxX < minX || maxY < minY)
        {
            return (gx, gy, 0);
        }

        var ox = (int)Math.Round(gx);
        var oy = (int)Math.Round(gy);
        var best = (X: Math.Clamp(ox, minX, maxX), Y: Math.Clamp(oy, minY, maxY), Score: double.NegativeInfinity);
        for (var dy = -radius; dy <= radius; dy += 2)
        {
            var y = Math.Clamp(oy + dy, minY, maxY);
            for (var dx = -radius; dx <= radius; dx += 2)
            {
                var x = Math.Clamp(ox + dx, minX, maxX);
                var s = Correlate(f, coarse, x, y, bw, bh);
                if (s > best.Score)
                {
                    best = (x, y, s);
                }
            }
        }

        var top = (best.X, best.Y, Score: double.NegativeInfinity);
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var x = Math.Clamp(best.X + dx, minX, maxX);
                var y = Math.Clamp(best.Y + dy, minY, maxY);
                var s = Correlate(f, fine, x, y, bw, bh);
                if (s > top.Score)
                {
                    top = (x, y, s);
                }
            }
        }

        var left = Correlate(f, fine, Math.Max(minX, top.X - 1), top.Y, bw, bh);
        var right = Correlate(f, fine, Math.Min(maxX, top.X + 1), top.Y, bw, bh);
        var up = Correlate(f, fine, top.X, Math.Max(minY, top.Y - 1), bw, bh);
        var down = Correlate(f, fine, top.X, Math.Min(maxY, top.Y + 1), bw, bh);
        return (top.X + Parabola(left, top.Score, right), top.Y + Parabola(up, top.Score, down), top.Score);
    }

    private static double Parabola(double a, double b, double c)
    {
        var d = a - 2 * b + c;
        return Math.Abs(d) < 1e-9 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
    }

    /// <summary>Zero-mean normalised cross-correlation of the template with the frame patch centred on (cx, cy), averaged over the colour channels (1 = identical).</summary>
    private static double Correlate(TrackFrame f, Template t, int cx, int cy, int bw, int bh)
    {
        var left = cx - bw / 2;
        var top = cy - bh / 2;
        double total = 0;
        var used = 0;
        for (var c = 0; c < 3; c++)
        {
            if (t.Norm[c] < 1e-6)
            {
                continue; // a flat channel says nothing
            }

            var samples = t.Samples[c];
            double sumI = 0;
            double sumII = 0;
            double sumIT = 0;
            var k = 0;
            for (var y = 0; y < bh; y += t.Stride)
            {
                var row = Math.Clamp(top + y, 0, f.Height - 1) * f.Width;
                for (var x = 0; x < bw; x += t.Stride)
                {
                    double i = f.Rgb[(row + Math.Clamp(left + x, 0, f.Width - 1)) * 3 + c];
                    sumI += i;
                    sumII += i * i;
                    sumIT += i * samples[k++];
                }
            }

            var varI = sumII - sumI * sumI / k;
            if (varI < 1e-3)
            {
                used++; // a flat patch where the template has structure: no match on this channel
                continue;
            }

            total += sumIT / (Math.Sqrt(varI) * t.Norm[c]);
            used++;
        }

        return used == 0 ? 0 : total / used;
    }
}
