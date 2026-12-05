namespace Muninn.Analysis.Erase.Video;

/// <summary>The clean-plate fill of one frame, limited to the box around the hole.</summary>
/// <param name="Status">Per pixel of the box: 3 outside the hole (the real picture), 0 nothing behind it was ever visible, 1 rebuilt from other frames, 2 rebuilt but the background around it moves (a fill that follows the motion does better).</param>
/// <param name="Offset">Mean difference (actual minus prediction) per channel on the ring just outside the hole: how much the lighting changed against the frames the fill was taken from.</param>
public sealed record PlateRegion(int X0, int Y0, int Width, int Height, byte[] Rgb, byte[] Status, double[] Offset);

public sealed record PlateOptions
{
    /// <summary>How many samples of the background (from different frames) are combined per pixel.</summary>
    public int Samples { get; init; } = 9;

    /// <summary>Frames on each side of the target that may be used.</summary>
    public int Window { get; init; } = 40;

    /// <summary>Width of the ring outside the hole that is used to check the fill against the real picture, in pixels.</summary>
    public int Ring { get; init; } = 24;

    /// <summary>Largest channel difference from the median for a sample to count as agreeing with it.</summary>
    public int InlierTolerance { get; init; } = 22;

    /// <summary>Difference between the real picture and the prediction on the ring above which the background there is moving.</summary>
    public int MovingTolerance { get; init; } = 32;

    /// <summary>How far from a moving ring pixel the hole is handed to the motion-following fill, in pixels.</summary>
    public int MovingRadius { get; init; } = 64;
}

/// <summary>
/// Fills the hole of a frame with what the other frames show behind the object ("clean plate"), at the full size of the source: every masked pixel takes the
/// background from the nearest frames where that pixel is not under the object, after moving them by the camera motion, and the samples are combined
/// robustly (those that agree with the median are averaged, so a passer-by seen in one or two of them is rejected and noise drops). Pixels that no frame ever
/// shows stay at status 0, and pixels next to moving background (checked by predicting the ring around the hole from the same frames) at status 2, for
/// the fill that follows motion (ProPainter) or, without it, keep the best guess.
/// </summary>
public sealed class CleanPlate
{
    private readonly IFrameStore _frames;
    private readonly Func<int, byte[]> _mask;
    private readonly (double X, double Y)[] _shift;
    private readonly PlateOptions _options;
    private readonly int _w;
    private readonly int _h;
    private readonly Dictionary<int, byte[]> _frameCache = new();
    private readonly Dictionary<int, byte[]> _maskCache = new();
    private readonly object _gate = new();

    /// <param name="mask">Per frame, the full-size mask (1 = hole), already grown.</param>
    /// <param name="shift">Per frame, the camera displacement in full-size pixels (a point at p on frame 0 is at p + shift[i] on frame i).</param>
    public CleanPlate(IFrameStore frames, Func<int, byte[]> mask, (double X, double Y)[] shift, PlateOptions? options = null)
    {
        _frames = frames;
        _mask = mask;
        _shift = shift;
        _options = options ?? new PlateOptions();
        _w = frames.Width;
        _h = frames.Height;
    }

    private byte[] Frame(int i)
    {
        lock (_gate)
        {
            if (_frameCache.TryGetValue(i, out var known))
            {
                return known;
            }
        }

        var data = _frames.Read(i);
        lock (_gate)
        {
            Trim(_frameCache, i);
            _frameCache[i] = data;
        }

        return data;
    }

    private byte[] Mask(int i)
    {
        lock (_gate)
        {
            if (_maskCache.TryGetValue(i, out var known))
            {
                return known;
            }
        }

        var data = _mask(i);
        lock (_gate)
        {
            Trim(_maskCache, i);
            _maskCache[i] = data;
        }

        return data;
    }

    private void Trim(Dictionary<int, byte[]> cache, int keep)
    {
        var limit = (2 * _options.Window) + 4;
        if (cache.Count <= limit)
        {
            return;
        }

        foreach (var k in cache.Keys.OrderByDescending(k => Math.Abs(k - keep)).Take(cache.Count - limit).ToList())
        {
            cache.Remove(k);
        }
    }

    /// <summary>The fill of frame <paramref name="t"/>, or null when it has no hole.</summary>
    public PlateRegion? Fill(int t, bool useSamples = true)
    {
        var maskT = Mask(t);
        if (MaskOps.Bounds(maskT, _w, _h) is not { } box)
        {
            return null;
        }

        var ringPx = _options.Ring;
        var x0 = Math.Max(0, box.X0 - ringPx);
        var y0 = Math.Max(0, box.Y0 - ringPx);
        var x1 = Math.Min(_w - 1, box.X1 + ringPx);
        var y1 = Math.Min(_h - 1, box.Y1 + ringPx);
        var rw = x1 - x0 + 1;
        var rh = y1 - y0 + 1;
        var near = MaskOps.Dilate(maskT, _w, _h, ringPx);
        var frameT = Frame(t);

        var candidates = new List<(int Index, double Dx, double Dy, byte[] Frame, byte[] Mask)>();
        for (var d = 1; useSamples && d <= _options.Window; d++)
        {
            foreach (var s in new[] { t - d, t + d })
            {
                if (s >= 0 && s < _frames.Count && MaskOps.Count(Mask(s)) < maskT.Length)
                {
                    candidates.Add((s, _shift[s].X - _shift[t].X, _shift[s].Y - _shift[t].Y, Frame(s), Mask(s)));
                }
            }
        }

        var rgb = new byte[rw * rh * 3];
        var status = new byte[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            Buffer.BlockCopy(frameT, ((((y0 + ry) * _w) + x0) * 3), rgb, ry * rw * 3, rw * 3);
            Array.Fill(status, (byte)3, ry * rw, rw);
        }

        var moving = new bool[rw * rh];
        var k = _options.Samples;
        var tol = _options.InlierTolerance;
        var ringSum = new double[3];
        var ringCount = 0L;
        var sync = new object();
        Parallel.For(0, rh, () => (new double[3], 0L), (ry, _, local) =>
        {
            var y = y0 + ry;
            Span<int> sr = stackalloc int[k];
            Span<int> sg = stackalloc int[k];
            Span<int> sb = stackalloc int[k];
            Span<int> order = stackalloc int[k];
            for (var rx = 0; rx < rw; rx++)
            {
                var x = x0 + rx;
                var p = (y * _w) + x;
                var inHole = maskT[p] != 0;
                if (!inHole && near[p] == 0)
                {
                    continue;
                }

                var n = 0;
                foreach (var c in candidates)
                {
                    if (Sample(c.Frame, c.Mask, x + c.Dx, y + c.Dy, out var r, out var g, out var b))
                    {
                        sr[n] = r;
                        sg[n] = g;
                        sb[n] = b;
                        if (++n == k)
                        {
                            break;
                        }
                    }
                }

                var o = ((ry * rw) + rx) * 3;
                if (n == 0)
                {
                    if (inHole)
                    {
                        status[(ry * rw) + rx] = 0;
                    }

                    continue;
                }

                var mr = Median(sr, n, order);
                var mg = Median(sg, n, order);
                var mb = Median(sb, n, order);
                int ar = 0;
                int ag = 0;
                int ab = 0;
                var inliers = 0;
                for (var i = 0; i < n; i++)
                {
                    if (Math.Max(Math.Abs(sr[i] - mr), Math.Max(Math.Abs(sg[i] - mg), Math.Abs(sb[i] - mb))) <= tol)
                    {
                        ar += sr[i];
                        ag += sg[i];
                        ab += sb[i];
                        inliers++;
                    }
                }

                byte vr;
                byte vg;
                byte vb;
                if (inliers > 0)
                {
                    vr = (byte)((ar + (inliers / 2)) / inliers);
                    vg = (byte)((ag + (inliers / 2)) / inliers);
                    vb = (byte)((ab + (inliers / 2)) / inliers);
                }
                else
                {
                    vr = (byte)mr;
                    vg = (byte)mg;
                    vb = (byte)mb;
                }

                if (inHole)
                {
                    rgb[o] = vr;
                    rgb[o + 1] = vg;
                    rgb[o + 2] = vb;
                    status[(ry * rw) + rx] = (byte)(n < 3 || (n >= 4 && inliers * 5 < n * 4) ? 2 : 1);
                }
                else
                {
                    // Ring: compare the prediction with the real picture.
                    var er = frameT[p * 3];
                    var eg = frameT[(p * 3) + 1];
                    var eb = frameT[(p * 3) + 2];
                    if (n >= 3 && inliers * 2 >= n)
                    {
                        var diff = Math.Max(Math.Abs(er - vr), Math.Max(Math.Abs(eg - vg), Math.Abs(eb - vb)));
                        if (diff > _options.MovingTolerance)
                        {
                            moving[(ry * rw) + rx] = true;
                        }
                        else
                        {
                            local.Item1[0] += er - vr;
                            local.Item1[1] += eg - vg;
                            local.Item1[2] += eb - vb;
                            local = (local.Item1, local.Item2 + 1);
                        }
                    }
                }
            }

            return local;
        }, local =>
        {
            lock (sync)
            {
                for (var c = 0; c < 3; c++)
                {
                    ringSum[c] += local.Item1[c];
                }

                ringCount += local.Item2;
            }
        });

        FlagMoving(status, moving, rw, rh);
        var offset = ringCount > 200 ? new[] { ringSum[0] / ringCount, ringSum[1] / ringCount, ringSum[2] / ringCount } : new double[3];
        return new PlateRegion(x0, y0, rw, rh, rgb, status, offset);
    }

    /// <summary>Holes next to a lot of moving ring pixels are handed over (status 2): somebody walked past the same spot, so the background there is not still.</summary>
    private void FlagMoving(byte[] status, bool[] moving, int rw, int rh)
    {
        const int cell = 8;
        var cw = (rw + cell - 1) / cell;
        var ch = (rh + cell - 1) / cell;
        var count = new int[cw * ch];
        for (var y = 0; y < rh; y++)
        {
            for (var x = 0; x < rw; x++)
            {
                if (moving[(y * rw) + x])
                {
                    count[(((y / cell) * cw) + (x / cell))]++;
                }
            }
        }

        var hot = new bool[cw * ch];
        var any = false;
        for (var i = 0; i < hot.Length; i++)
        {
            hot[i] = count[i] >= 4;
            any |= hot[i];
        }

        if (!any)
        {
            return;
        }

        var reach = Math.Max(1, _options.MovingRadius / cell);
        var flagged = new bool[cw * ch];
        for (var cy = 0; cy < ch; cy++)
        {
            for (var cx = 0; cx < cw; cx++)
            {
                if (!hot[(cy * cw) + cx])
                {
                    continue;
                }

                for (var yy = Math.Max(0, cy - reach); yy <= Math.Min(ch - 1, cy + reach); yy++)
                {
                    for (var xx = Math.Max(0, cx - reach); xx <= Math.Min(cw - 1, cx + reach); xx++)
                    {
                        flagged[(yy * cw) + xx] = true;
                    }
                }
            }
        }

        for (var y = 0; y < rh; y++)
        {
            for (var x = 0; x < rw; x++)
            {
                if (status[(y * rw) + x] == 1 && flagged[((y / cell) * cw) + (x / cell)])
                {
                    status[(y * rw) + x] = 2;
                }
            }
        }
    }

    private static int Median(Span<int> values, int n, Span<int> scratch)
    {
        for (var i = 0; i < n; i++)
        {
            scratch[i] = values[i];
        }

        for (var i = 1; i < n; i++)
        {
            var v = scratch[i];
            var j = i - 1;
            while (j >= 0 && scratch[j] > v)
            {
                scratch[j + 1] = scratch[j];
                j--;
            }

            scratch[j + 1] = v;
        }

        return (scratch[(n - 1) / 2] + scratch[n / 2] + 1) / 2;
    }

    /// <summary>The colour of <paramref name="frame"/> at <c>(fx, fy)</c> (bilinear), false when the spot is off the picture or any of the pixels it reads is under the object.</summary>
    private bool Sample(byte[] frame, byte[] mask, double fx, double fy, out int r, out int g, out int b)
    {
        r = g = b = 0;
        var ix = (int)Math.Floor(fx);
        var iy = (int)Math.Floor(fy);
        var tx = fx - ix;
        var ty = fy - iy;
        if (ix < 0 || iy < 0 || ix >= _w - 1 || iy >= _h - 1)
        {
            if (tx < 0.02 && ty < 0.02 && ix >= 0 && iy >= 0 && ix < _w && iy < _h && mask[(iy * _w) + ix] == 0)
            {
                var q = ((iy * _w) + ix) * 3;
                r = frame[q];
                g = frame[q + 1];
                b = frame[q + 2];
                return true;
            }

            return false;
        }

        var p00 = (iy * _w) + ix;
        if ((mask[p00] | mask[p00 + 1] | mask[p00 + _w] | mask[p00 + _w + 1]) != 0)
        {
            return false;
        }

        if (tx < 0.02 && ty < 0.02)
        {
            var q = p00 * 3;
            r = frame[q];
            g = frame[q + 1];
            b = frame[q + 2];
            return true;
        }

        var w00 = (1 - tx) * (1 - ty);
        var w10 = tx * (1 - ty);
        var w01 = (1 - tx) * ty;
        var w11 = tx * ty;
        var a = p00 * 3;
        var c = (p00 + _w) * 3;
        r = (int)((frame[a] * w00) + (frame[a + 3] * w10) + (frame[c] * w01) + (frame[c + 3] * w11) + 0.5);
        g = (int)((frame[a + 1] * w00) + (frame[a + 4] * w10) + (frame[c + 1] * w01) + (frame[c + 4] * w11) + 0.5);
        b = (int)((frame[a + 2] * w00) + (frame[a + 5] * w10) + (frame[c + 2] * w01) + (frame[c + 5] * w11) + 0.5);
        return true;
    }

    /// <summary>
    /// Fills pixels of status 0 from their neighbours, onion-peel style (the real picture on the ring and the rebuilt pixels are the seeds). It is only the last
    /// resort for spots no frame ever shows when no other fill is available, so it stays plain.
    /// </summary>
    public static void Diffuse(PlateRegion region)
    {
        var w = region.Width;
        var h = region.Height;
        var known = new bool[w * h];
        var any = false;
        for (var i = 0; i < known.Length; i++)
        {
            known[i] = region.Status[i] != 0;
            any |= !known[i];
        }

        if (!any || !known.Contains(true))
        {
            return;
        }

        var frontier = new List<int>();
        for (var guard = 0; guard < Math.Max(w, h); guard++)
        {
            frontier.Clear();
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = (y * w) + x;
                    if (!known[i] && ((x > 0 && known[i - 1]) || (x < w - 1 && known[i + 1]) || (y > 0 && known[i - w]) || (y < h - 1 && known[i + w])))
                    {
                        frontier.Add(i);
                    }
                }
            }

            if (frontier.Count == 0)
            {
                break;
            }

            var values = new (int, int, int, int)[frontier.Count];
            for (var f = 0; f < frontier.Count; f++)
            {
                var i = frontier[f];
                var x = i % w;
                var y = i / w;
                int r = 0;
                int g = 0;
                int b = 0;
                var c = 0;
                void Add(int j)
                {
                    r += region.Rgb[j * 3];
                    g += region.Rgb[(j * 3) + 1];
                    b += region.Rgb[(j * 3) + 2];
                    c++;
                }

                if (x > 0 && known[i - 1])
                {
                    Add(i - 1);
                }

                if (x < w - 1 && known[i + 1])
                {
                    Add(i + 1);
                }

                if (y > 0 && known[i - w])
                {
                    Add(i - w);
                }

                if (y < h - 1 && known[i + w])
                {
                    Add(i + w);
                }

                values[f] = (r / c, g / c, b / c, 0);
            }

            for (var f = 0; f < frontier.Count; f++)
            {
                var i = frontier[f];
                region.Rgb[i * 3] = (byte)values[f].Item1;
                region.Rgb[(i * 3) + 1] = (byte)values[f].Item2;
                region.Rgb[(i * 3) + 2] = (byte)values[f].Item3;
                known[i] = true;
            }
        }
    }
}
