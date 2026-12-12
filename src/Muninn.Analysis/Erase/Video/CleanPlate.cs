namespace Muninn.Analysis.Erase.Video;

/// <summary>The clean-plate fill of one frame, limited to the box around the hole.</summary>
/// <param name="Status">Per pixel of the box: 3 outside the hole or kept as it is (the real picture), 0 nothing behind it was ever visible, 1 rebuilt from other frames, 2 rebuilt but unreliable or next to moving background (a fill that follows the motion does better).</param>
/// <param name="Share">Per pixel of the box, the percentage of the frames that show the spot which agree on the rebuilt colour (null when unknown): real things are seen the same in nearly every frame, scraps of somebody who walked past are not.</param>
/// <param name="Offset">Mean difference (actual minus prediction) per channel on the ring just outside the hole: how much the lighting changed against the frames the fill was taken from.</param>
public sealed record PlateRegion(int X0, int Y0, int Width, int Height, byte[] Rgb, byte[] Status, double[] Offset, byte[]? Share = null);

public sealed record PlateOptions
{
    /// <summary>The most samples of the background (from different frames) that are combined per pixel.</summary>
    public int Samples { get; init; } = 96;

    /// <summary>Frames on each side of the target that may be used.</summary>
    public int Window { get; init; } = 400;

    /// <summary>Width of the ring outside the hole that is used to check the fill against the real picture, in pixels.</summary>
    public int Ring { get; init; } = 24;

    /// <summary>Largest channel difference from the background colour for a sample to count as agreeing with it.</summary>
    public int InlierTolerance { get; init; } = 22;

    /// <summary>Difference from the background estimate above which a sample is another moving thing (a passer-by, not the removed object), in channel levels.</summary>
    public int ForegroundTolerance { get; init; } = 30;

    /// <summary>How far the foreground of another moving thing is grown before its pixels are left out of the samples (fringes, soft edges), in pixels.</summary>
    public int ForegroundGrow { get; init; } = 3;

    /// <summary>Difference between the real picture and the prediction on the ring above which the background there is moving.</summary>
    public int MovingTolerance { get; init; } = 32;

    /// <summary>How far from a moving ring pixel the hole is handed to the motion-following fill, in pixels.</summary>
    public int MovingRadius { get; init; } = 20;

    /// <summary>Side of the patches that pick which frames they take their background from (the choice is per patch, never per pixel, so no speckles).</summary>
    public int PatchSize { get; init; } = 16;

    /// <summary>Share of its valid pixels a frame must agree with the background on, in a patch, to be a source of that patch.</summary>
    public double PatchAgreement { get; init; } = 0.6;

    /// <summary>Share of all the frames that show a pixel that must agree on its colour: a colour only a few frames show (somebody who stood there) is not the background.</summary>
    public double MinSupportShare { get; init; } = 0.5;

    /// <summary>Fewest frames that must show a pixel at all (outside the removed object) for what they show to be trusted.</summary>
    public int MinValid { get; init; } = 4;

    /// <summary>Fewest frames that must agree on a pixel for it to count as seen.</summary>
    public int MinSupport { get; init; } = 3;

    /// <summary>
    /// Pixels of the hole that are further than this from the removed object's own cut-out (in pixels) and still differ from the background in the real frame
    /// belong to somebody else and are kept (0 keeps nothing). It needs the cut-outs (the <c>core</c> argument of <see cref="CleanPlate"/>).
    /// </summary>
    public int KeepDistance { get; init; } = 24;

    /// <summary>Whether every source frame is aligned again, tile by tile, against the reference frame (sub-pixel local shifts the camera model cannot give: parallax, rolling shutter, zoom error). Needs the reference frame of the camera model.</summary>
    public bool RefineAlignment { get; init; } = true;

    /// <summary>Most memory the aligned samples of one frame may take, in bytes.</summary>
    public long MemoryBudget { get; init; } = 600_000_000;

    /// <summary>
    /// Most memory the caches of decoded frames and masks may hold together, in bytes: the number of cached frames follows the size of the video
    /// (about 36 frames of 4K, the full 128 of 1080p) instead of being fixed, so a 4K clip does not need gigabytes.
    /// </summary>
    public long CacheBudget { get; init; } = 1_500_000_000;
}

/// <summary>The pure pieces of the clean plate, kept apart so they can be tested on their own.</summary>
public static class PlateMath
{
    /// <summary>
    /// The dominant colour of a set of samples: the biggest group of samples within <paramref name="tol"/> (largest channel difference) of one another, found by
    /// trying seeds spread over the brightness order, refined once. Returns how many samples are in that group and writes its mean. A passer-by or a dark coat
    /// seen in a minority of the samples never wins.
    /// </summary>
    public static int Mode(ReadOnlySpan<int> r, ReadOnlySpan<int> g, ReadOnlySpan<int> b, int n, int tol, Span<int> order, out double mr, out double mg, out double mb)
    {
        mr = mg = mb = 0;
        if (n == 0)
        {
            return 0;
        }

        for (var i = 0; i < n; i++)
        {
            order[i] = i;
        }

        for (var i = 1; i < n; i++)
        {
            var v = order[i];
            var lv = (r[v] * 3) + (g[v] * 6) + b[v];
            var j = i - 1;
            while (j >= 0 && ((r[order[j]] * 3) + (g[order[j]] * 6) + b[order[j]]) > lv)
            {
                order[j + 1] = order[j];
                j--;
            }

            order[j + 1] = v;
        }

        var best = -1;
        var bestSeed = 0;
        Span<int> seeds = stackalloc int[5];
        seeds[0] = n / 2;
        seeds[1] = n / 5;
        seeds[2] = (n * 4) / 5;
        seeds[3] = (n * 7) / 20;
        seeds[4] = (n * 13) / 20;
        for (var s = 0; s < seeds.Length; s++)
        {
            var c = order[Math.Min(n - 1, seeds[s])];
            var count = 0;
            for (var i = 0; i < n; i++)
            {
                if (Math.Max(Math.Abs(r[i] - r[c]), Math.Max(Math.Abs(g[i] - g[c]), Math.Abs(b[i] - b[c]))) <= tol)
                {
                    count++;
                }
            }

            if (count > best)
            {
                best = count;
                bestSeed = c;
            }
        }

        double cr = r[bestSeed];
        double cg = g[bestSeed];
        double cb = b[bestSeed];
        for (var round = 0; round < 2; round++)
        {
            double sr = 0;
            double sg = 0;
            double sb = 0;
            var count = 0;
            for (var i = 0; i < n; i++)
            {
                if (Math.Max(Math.Abs(r[i] - cr), Math.Max(Math.Abs(g[i] - cg), Math.Abs(b[i] - cb))) <= tol)
                {
                    sr += r[i];
                    sg += g[i];
                    sb += b[i];
                    count++;
                }
            }

            if (count == 0)
            {
                break;
            }

            cr = sr / count;
            cg = sg / count;
            cb = sb / count;
            best = count;
        }

        mr = cr;
        mg = cg;
        mb = cb;
        return best;
    }

    /// <summary>
    /// Which frames a patch may take its background from. <paramref name="agree"/> and <paramref name="valid"/> hold, per patch and frame (patch-major), how many of
    /// the patch's pixels agree with the background estimate and how many could be sampled at all. A frame is a source of a patch when it agrees on at least
    /// <paramref name="share"/> of its valid pixels (or when it shows too little of the patch to tell). Returns 1 for a source and 0 for anything else.
    /// </summary>
    public static float[] PatchSources(int[] agree, int[] valid, int patches, int frames, double share, int minValid = 6)
    {
        var w = new float[patches * frames];
        for (var p = 0; p < patches; p++)
        {
            var any = false;
            for (var f = 0; f < frames; f++)
            {
                var i = (p * frames) + f;
                if (valid[i] == 0)
                {
                    continue;
                }

                var ok = valid[i] < minValid || agree[i] >= share * valid[i];
                w[i] = ok ? 1 : 0;
                any |= ok;
            }

            if (!any)
            {
                // No frame passes: the patch is not settled; every frame stays a source and the per-pixel agreement decides.
                for (var f = 0; f < frames; f++)
                {
                    w[(p * frames) + f] = valid[(p * frames) + f] > 0 ? 1 : 0;
                }
            }
        }

        return w;
    }
}

/// <summary>
/// Fills the hole of a frame with what the other frames show behind the object ("clean plate"), at the full size of the source. v3 builds it like this:
/// every masked pixel collects the background from up to 48 other frames (moved by the camera motion, never from under the object); the dominant colour of those
/// samples is the first estimate; every sample that differs from it is another moving thing, and that foreground (grown a little) is left out of the samples
/// altogether; then each small patch picks the frames it takes its pixels from (the frames that agree with the estimate over the patch), so no pixel switches
/// sources on its own; the pixel is the mean of the agreeing samples of its patch's frames, with the patch choice blended smoothly between neighbouring patches.
/// Pixels that fewer than three frames show stay at status 0 (the learned fill takes them); pixels whose support is thin or next to moving background (checked
/// on the ring around the hole) are status 2. Pixels of the hole that still show somebody else in the real frame (far from the removed object's cut-out) are kept.
/// </summary>
public sealed class CleanPlate
{
    private readonly IFrameStore _frames;
    private readonly Func<int, byte[]> _mask;
    private readonly Func<int, byte[]>? _core;
    private readonly IFrameWarp _warp;
    private readonly int _referenceFrame;
    private readonly Dictionary<int, Refinement> _refinement = new();
    private readonly Func<int, byte[]>? _exclude;
    private readonly Func<int, byte[]?>? _others;
    private readonly int _targets;
    private readonly Dictionary<int, byte[]> _sampleCache = new();
    private byte[]? _zero;
    private readonly PlateOptions _options;
    private readonly int _w;
    private readonly int _h;
    private readonly Dictionary<int, byte[]> _frameCache = new();
    private readonly Dictionary<int, byte[]> _maskCache = new();
    private readonly object _gate = new();

    /// <param name="mask">Per frame, the full-size mask (1 = hole), already grown.</param>
    /// <param name="shift">Per frame, the camera displacement in full-size pixels (a point at p on frame 0 is at p + shift[i] on frame i).</param>
    /// <param name="core">Per frame, the full-size cut-out of the removed object itself (not grown); needed to keep other people who overlap the hole.</param>
    public CleanPlate(IFrameStore frames, Func<int, byte[]> mask, (double X, double Y)[] shift, PlateOptions? options = null, Func<int, byte[]>? core = null)
        : this(frames, mask, new TranslationWarp(shift), options, core)
    {
    }

    /// <param name="warp">How every frame of <paramref name="frames"/> (the target frames first, then frames that are only a source of background) sits on the reference picture.</param>
    /// <param name="exclude">Per frame, pixels that are never a sample of the background (every person, still or moving; full size, 1 = leave out), or null.</param>
    /// <param name="others">Per target frame, the pixels of people other than the removed one (full size, 1 = a person to keep when she overlaps the hole), or null when unknown.</param>
    /// <param name="targets">How many of the first frames of <paramref name="frames"/> have a hole to fill (the rest only give background); default all.</param>
    public CleanPlate(IFrameStore frames, Func<int, byte[]> mask, IFrameWarp warp, PlateOptions? options = null, Func<int, byte[]>? core = null, Func<int, byte[]>? exclude = null, Func<int, byte[]?>? others = null, int? targets = null, int referenceFrame = -1)
    {
        _referenceFrame = referenceFrame;
        _frames = frames;
        _mask = mask;
        _core = core;
        _warp = warp;
        _exclude = exclude;
        _others = others;
        _targets = targets ?? frames.Count;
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
            Trim(_frameCache, i, 128, (long)_w * _h * 3, 0.6);
            _frameCache[i] = data;
        }

        return data;
    }

    private byte[] Mask(int i)
    {
        if (i >= _targets)
        {
            lock (_gate)
            {
                return _zero ??= new byte[_w * _h];
            }
        }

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
            Trim(_maskCache, i, 128, (long)_w * _h, 0.2);
            _maskCache[i] = data;
        }

        return data;
    }

    /// <summary>The pixels of frame <paramref name="i"/> that must not be sampled: the hole (grown) and every person.</summary>
    private byte[] SampleMask(int i)
    {
        lock (_gate)
        {
            if (_sampleCache.TryGetValue(i, out var known))
            {
                return known;
            }
        }

        var hole = Mask(i);
        byte[] data;
        if (_exclude is null)
        {
            data = hole;
        }
        else
        {
            var persons = _exclude(i);
            data = new byte[_w * _h];
            for (var p = 0; p < data.Length; p++)
            {
                data[p] = (byte)(hole[p] | persons[p]);
            }
        }

        lock (_gate)
        {
            Trim(_sampleCache, i, 260, (long)_w * _h, 0.2);
            _sampleCache[i] = data;
        }

        return data;
    }

    private void Trim(Dictionary<int, byte[]> cache, int keep, int cap, long entryBytes, double share)
    {
        var limit = CacheLimit(_options.Window, cap, _options.CacheBudget, share, entryBytes);
        if (cache.Count <= limit)
        {
            return;
        }

        foreach (var k in cache.Keys.OrderByDescending(k => Math.Abs(k - keep)).Take(cache.Count - limit).ToList())
        {
            cache.Remove(k);
        }
    }

    /// <summary>How many entries of <paramref name="entryBytes"/> a cache may keep: the window and the fixed cap, and its <paramref name="share"/> of the byte budget (never fewer than 4).</summary>
    internal static int CacheLimit(int window, int cap, long budget, double share, long entryBytes)
    {
        var byBytes = (long)(budget * share / Math.Max(1, entryBytes));
        return (int)Math.Min(Math.Min((2L * window) + 4, cap), Math.Max(4, byBytes));
    }

    /// <summary>The plate of the whole range in reference coordinates (frame 0's), built once: the rebuilt colour, how well it is supported and its status.</summary>
    private sealed class GlobalPlate
    {
        public int X0;
        public int Y0;
        public int Width;
        public int Height;
        public byte[] Rgb = Array.Empty<byte>();
        public byte[] Status = Array.Empty<byte>();
        public byte[] Support = Array.Empty<byte>();
        public byte[] Share = Array.Empty<byte>();
        public bool Empty;
    }

    private GlobalPlate? _plate;
    private readonly object _plateGate = new();

    private GlobalPlate Plate()
    {
        lock (_plateGate)
        {
            return _plate ??= BuildPlate();
        }
    }

    /// <summary>
    /// Builds the background once for the whole range, in the coordinates of frame 0, for every pixel that is under the hole in any frame (or near it): the same
    /// background for every frame, so nothing flickers, and the work does not grow with the number of frames. Sources are up to <see cref="PlateOptions.Samples"/>
    /// frames spread over the range.
    /// </summary>
    private GlobalPlate BuildPlate()
    {
        var o = _options;
        var frames = _frames.Count;
        // Where the hole is, over the whole range, in reference coordinates.
        var union = new byte[_w * _h];
        var any = false;
        for (var f = 0; f < _targets; f++)
        {
            var m = Mask(f);
            if (MaskOps.Count(m) == 0)
            {
                continue;
            }

            any = true;
            for (var y = 0; y < _h; y++)
            {
                for (var x = 0; x < _w; x++)
                {
                    if (m[(y * _w) + x] == 0)
                    {
                        continue;
                    }

                    var (rx, ry) = _warp.ToReference(f, x, y);
                    var ix = (int)Math.Round(rx);
                    var iy = (int)Math.Round(ry);
                    if (ix >= 0 && ix < _w && iy >= 0 && iy < _h)
                    {
                        union[(iy * _w) + ix] = 1;
                    }
                }
            }
        }

        // A homography spreads the pixels of a small hole a little: close the gaps it leaves.
        if (any && !_warp.IsIdentity)
        {
            union = MaskOps.Dilate(union, _w, _h, 1);
        }

        if (!any || MaskOps.Bounds(union, _w, _h) is not { } box)
        {
            return new GlobalPlate { Empty = true };
        }

        var near = MaskOps.Dilate(union, _w, _h, o.Ring);
        var gx0 = Math.Max(0, box.X0 - o.Ring);
        var gy0 = Math.Max(0, box.Y0 - o.Ring);
        var gw = Math.Min(_w - 1, box.X1 + o.Ring) - gx0 + 1;
        var gh = Math.Min(_h - 1, box.Y1 + o.Ring) - gy0 + 1;
        var plate = new GlobalPlate { X0 = gx0, Y0 = gy0, Width = gw, Height = gh, Rgb = new byte[gw * gh * 3], Status = new byte[gw * gh], Support = new byte[gw * gh], Share = new byte[gw * gh] };
        Array.Fill(plate.Status, (byte)3);

        // Sources: every frame that is not entirely under the object or a person, chosen so that rare reveals are not lost (see ChooseSources).
        var usable = Enumerable.Range(0, frames).Where(f => _warp.Usable(f) && MaskOps.Count(SampleMask(f)) < _w * _h).ToList();
        var indices = ChooseSources(usable, near, gx0, gy0, gw, gh);
        if (_options.RefineAlignment && !Toggles.Off("tile") && _referenceFrame >= 0 && !_warp.IsIdentity)
        {
            BuildRefinement(indices, gx0, gy0, gw, gh, near);
        }

        var n = indices.Count;
        if (n == 0)
        {
            return plate;
        }

        var bandRows = 96;
        var tol = o.InlierTolerance;
        var ps = Math.Max(4, o.PatchSize);
        for (var by = 0; by < gh; by += bandRows)
        {
            var bh = Math.Min(bandRows, gh - by);
            var needed = new bool[gw * bh];
            var anyNeeded = false;
            for (var ry = 0; ry < bh; ry++)
            {
                for (var rx = 0; rx < gw; rx++)
                {
                    var v = near[((gy0 + by + ry) * _w) + gx0 + rx] != 0;
                    needed[(ry * gw) + rx] = v;
                    anyNeeded |= v;
                }
            }

            if (!anyNeeded)
            {
                continue;
            }

            // Pixel-major layout: the samples of one pixel sit side by side, which is what every later step reads.
            var sRgb = new byte[(long)gw * bh * n * 3];
            var sValid = new byte[(long)gw * bh * n];
            Parallel.For(0, bh, ry =>
            {
                for (var c = 0; c < n; c++)
                {
                    var s = indices[c];
                    var frame = Frame(s);
                    var mask = SampleMask(s);
                    for (var rx = 0; rx < gw; rx++)
                    {
                        var q = (ry * gw) + rx;
                        if (!needed[q])
                        {
                            continue;
                        }

                        var (fx, fy) = Aligned(s, gx0 + rx, gy0 + by + ry);
                        if (Sample(frame, mask, fx, fy, out var r, out var g, out var b))
                        {
                            var k = ((long)q * n) + c;
                            sRgb[k * 3] = (byte)r;
                            sRgb[(k * 3) + 1] = (byte)g;
                            sRgb[(k * 3) + 2] = (byte)b;
                            sValid[k] = 1;
                        }
                    }
                }
            });

            // 1. First estimate: the dominant colour of all the samples (a passer-by seen in a minority of the frames never wins).
            var est0 = new byte[gw * bh * 3];
            var sup0 = new byte[gw * bh];
            var valid0 = new byte[gw * bh];
            Parallel.For(0, bh, ry =>
            {
                Span<int> sr = stackalloc int[n];
                Span<int> sg = stackalloc int[n];
                Span<int> sb = stackalloc int[n];
                Span<int> order = stackalloc int[n];
                for (var rx = 0; rx < gw; rx++)
                {
                    var q = (ry * gw) + rx;
                    if (!needed[q])
                    {
                        continue;
                    }

                    var m = 0;
                    for (var c = 0; c < n; c++)
                    {
                        var k = ((long)q * n) + c;
                        if (sValid[k] != 0)
                        {
                            sr[m] = sRgb[k * 3];
                            sg[m] = sRgb[(k * 3) + 1];
                            sb[m] = sRgb[(k * 3) + 2];
                            m++;
                        }
                    }

                    var count = PlateMath.Mode(sr, sg, sb, m, tol, order, out var mr, out var mg, out var mb);
                    est0[q * 3] = (byte)Math.Round(mr);
                    est0[(q * 3) + 1] = (byte)Math.Round(mg);
                    est0[(q * 3) + 2] = (byte)Math.Round(mb);
                    sup0[q] = (byte)Math.Min(255, m == 0 ? 0 : count);
                    valid0[q] = (byte)Math.Min(255, m);
                }
            });

            // 2. Every sample that differs from that estimate is another moving thing: its pixels (grown) are left out.
            var excluded = new byte[(long)gw * bh * n];
            Parallel.For(0, n, c =>
            {
                var fg = new byte[gw * bh];
                for (var q = 0; q < fg.Length; q++)
                {
                    var k = ((long)q * n) + c;
                    if (sValid[k] != 0 && sup0[q] >= o.MinSupport)
                    {
                        var d = Math.Max(Math.Abs(sRgb[k * 3] - est0[q * 3]), Math.Max(Math.Abs(sRgb[(k * 3) + 1] - est0[(q * 3) + 1]), Math.Abs(sRgb[(k * 3) + 2] - est0[(q * 3) + 2])));
                        fg[q] = (byte)(d > o.ForegroundTolerance ? 1 : 0);
                    }
                }

                var grownFg = o.ForegroundGrow > 0 ? MaskOps.Dilate(fg, gw, bh, o.ForegroundGrow) : fg;
                for (var q = 0; q < grownFg.Length; q++)
                {
                    excluded[((long)q * n) + c] = grownFg[q];
                }
            });

            // 3. Second estimate from the samples that are left, the same dominant colour.
            var est1 = new byte[gw * bh * 3];
            var count1 = new byte[gw * bh];
            Parallel.For(0, bh, ry =>
            {
                Span<int> sr = stackalloc int[n];
                Span<int> sg = stackalloc int[n];
                Span<int> sb = stackalloc int[n];
                Span<int> order = stackalloc int[n];
                for (var rx = 0; rx < gw; rx++)
                {
                    var q = (ry * gw) + rx;
                    if (!needed[q])
                    {
                        continue;
                    }

                    var m = 0;
                    for (var c = 0; c < n; c++)
                    {
                        var k = ((long)q * n) + c;
                        if (sValid[k] != 0 && excluded[k] == 0)
                        {
                            sr[m] = sRgb[k * 3];
                            sg[m] = sRgb[(k * 3) + 1];
                            sb[m] = sRgb[(k * 3) + 2];
                            m++;
                        }
                    }

                    var count = PlateMath.Mode(sr, sg, sb, m, tol, order, out var mr, out var mg, out var mb);
                    est1[q * 3] = (byte)Math.Round(mr);
                    est1[(q * 3) + 1] = (byte)Math.Round(mg);
                    est1[(q * 3) + 2] = (byte)Math.Round(mb);
                    count1[q] = (byte)Math.Min(255, count);
                }
            });

            // 4. Patches pick their source frames: a frame is a source of a patch when it agrees with the estimate over most of the patch.
            var pw = (gw + ps - 1) / ps;
            var ph = (bh + ps - 1) / ps;
            var agree = new int[pw * ph * n];
            var valid = new int[pw * ph * n];
            Parallel.For(0, n, c =>
            {
                for (var ry = 0; ry < bh; ry++)
                {
                    for (var rx = 0; rx < gw; rx++)
                    {
                        var q = (ry * gw) + rx;
                        var k = ((long)q * n) + c;
                        if (!needed[q] || sValid[k] == 0 || count1[q] < o.MinSupport)
                        {
                            continue;
                        }

                        var cell = ((((ry / ps) * pw) + (rx / ps)) * n) + c;
                        valid[cell]++;
                        var d = Math.Max(Math.Abs(sRgb[k * 3] - est1[q * 3]), Math.Max(Math.Abs(sRgb[(k * 3) + 1] - est1[(q * 3) + 1]), Math.Abs(sRgb[(k * 3) + 2] - est1[(q * 3) + 2])));
                        if (d <= tol)
                        {
                            agree[cell]++;
                        }
                    }
                }
            });

            var source = PlateMath.PatchSources(agree, valid, pw * ph, n, o.PatchAgreement);

            // 5. The pixel: the mean of the samples that agree with the estimate, from the frames its patch trusts (the trust is blended between patch centres).
            Parallel.For(0, bh, ry =>
            {
                var fy = ((ry + 0.5) / ps) - 0.5;
                var cy0 = Math.Clamp((int)Math.Floor(fy), 0, ph - 1);
                var cy1 = Math.Min(ph - 1, cy0 + 1);
                var ty = (float)Math.Clamp(fy - cy0, 0, 1);
                for (var rx = 0; rx < gw; rx++)
                {
                    var q = (ry * gw) + rx;
                    if (!needed[q])
                    {
                        continue;
                    }

                    var fx = ((rx + 0.5) / ps) - 0.5;
                    var cx0 = Math.Clamp((int)Math.Floor(fx), 0, pw - 1);
                    var cx1 = Math.Min(pw - 1, cx0 + 1);
                    var tx = (float)Math.Clamp(fx - cx0, 0, 1);
                    double ar = 0;
                    double ag = 0;
                    double ab = 0;
                    double aw = 0;
                    var inliers = 0;
                    var seen = 0;
                    for (var c = 0; c < n; c++)
                    {
                        var k = ((long)q * n) + c;
                        if (sValid[k] == 0 || excluded[k] != 0)
                        {
                            continue;
                        }

                        seen++;
                        var d = Math.Max(Math.Abs(sRgb[k * 3] - est1[q * 3]), Math.Max(Math.Abs(sRgb[(k * 3) + 1] - est1[(q * 3) + 1]), Math.Abs(sRgb[(k * 3) + 2] - est1[(q * 3) + 2])));
                        if (d > tol)
                        {
                            continue;
                        }

                        var w00 = source[(((cy0 * pw) + cx0) * n) + c];
                        var w10 = source[(((cy0 * pw) + cx1) * n) + c];
                        var w01 = source[(((cy1 * pw) + cx0) * n) + c];
                        var w11 = source[(((cy1 * pw) + cx1) * n) + c];
                        var wt = (((w00 * (1 - tx)) + (w10 * tx)) * (1 - ty)) + (((w01 * (1 - tx)) + (w11 * tx)) * ty);
                        if (wt <= 0.02f)
                        {
                            continue;
                        }

                        ar += sRgb[k * 3] * wt;
                        ag += sRgb[(k * 3) + 1] * wt;
                        ab += sRgb[(k * 3) + 2] * wt;
                        aw += wt;
                        inliers++;
                    }

                    var g = ((by + ry) * gw) + rx;
                    if (aw > 0)
                    {
                        plate.Rgb[g * 3] = (byte)Math.Clamp((int)Math.Round(ar / aw), 0, 255);
                        plate.Rgb[(g * 3) + 1] = (byte)Math.Clamp((int)Math.Round(ag / aw), 0, 255);
                        plate.Rgb[(g * 3) + 2] = (byte)Math.Clamp((int)Math.Round(ab / aw), 0, 255);
                    }
                    else
                    {
                        Buffer.BlockCopy(est1, q * 3, plate.Rgb, g * 3, 3);
                    }

                    plate.Support[g] = (byte)Math.Min(255, inliers);
                    plate.Share[g] = (byte)(seen == 0 ? 0 : Math.Min(100, (inliers * 100) / seen));
                    // Status: 0 = not to be trusted (too few frames, or too small a share of the frames that show the spot), 1 = good, 2 = thin.
                    if (count1[q] < o.MinSupport || inliers < o.MinSupport || count1[q] < o.MinSupportShare * valid0[q] || valid0[q] < o.MinValid)
                    {
                        plate.Status[g] = 0;
                    }
                    else
                    {
                        plate.Status[g] = (byte)(plate.Share[g] >= 60 ? 1 : 2);
                    }
                }
            });
        }

        Despeckle(plate.Rgb, plate.Status, gw, gh, plate.Share);
        return plate;
    }

    /// <summary>
    /// The frames the background is sampled from: at most <see cref="PlateOptions.Samples"/>, half of them spread evenly over every usable frame and the rest picked
    /// greedily for the spots of the hole that the fewest chosen frames reveal (a chair that only a handful of frames show would be lost by an even spread).
    /// </summary>
    private List<int> ChooseSources(List<int> usable, byte[] near, int gx0, int gy0, int gw, int gh)
    {
        var limit = _options.Samples;
        if (usable.Count <= limit)
        {
            return usable;
        }

        const int cell = 24;
        var cells = new List<(double X, double Y)>();
        for (var y = cell / 2; y < gh; y += cell)
        {
            for (var x = cell / 2; x < gw; x += cell)
            {
                if (near[((gy0 + y) * _w) + gx0 + x] != 0)
                {
                    cells.Add((gx0 + x, gy0 + y));
                }
            }
        }

        var reveals = new bool[usable.Count][];
        Parallel.For(0, usable.Count, u =>
        {
            var f = usable[u];
            var mask = SampleMask(f);
            var row = new bool[cells.Count];
            for (var c = 0; c < cells.Count; c++)
            {
                var (fx, fy) = _warp.ToFrame(f, cells[c].X, cells[c].Y);
                var ix = (int)Math.Round(fx);
                var iy = (int)Math.Round(fy);
                row[c] = ix >= 0 && iy >= 0 && ix < _w && iy < _h && mask[(iy * _w) + ix] == 0;
            }

            reveals[u] = row;
        });

        var chosen = new HashSet<int>();
        var cover = new int[cells.Count];
        var even = limit / 2;
        for (var i = 0; i < even; i++)
        {
            var u = (int)((i + 0.5) * usable.Count / even);
            if (chosen.Add(u))
            {
                for (var c = 0; c < cells.Count; c++)
                {
                    if (reveals[u][c])
                    {
                        cover[c]++;
                    }
                }
            }
        }

        while (chosen.Count < limit)
        {
            var best = -1;
            var bestGain = 0.0;
            for (var u = 0; u < usable.Count; u++)
            {
                if (chosen.Contains(u))
                {
                    continue;
                }

                var gain = 0.0;
                for (var c = 0; c < cells.Count; c++)
                {
                    if (reveals[u][c] && cover[c] < 24)
                    {
                        gain += 1.0 / (1 + cover[c]);
                    }
                }

                if (gain > bestGain)
                {
                    bestGain = gain;
                    best = u;
                }
            }

            if (best < 0)
            {
                break;
            }

            chosen.Add(best);
            for (var c = 0; c < cells.Count; c++)
            {
                if (reveals[best][c])
                {
                    cover[c]++;
                }
            }
        }

        // Whatever is left of the budget is spread evenly.
        for (var i = 0; chosen.Count < limit && i < usable.Count; i++)
        {
            chosen.Add((int)(((i + 0.5) * usable.Count / limit) % usable.Count));
        }

        return chosen.OrderBy(u => u).Select(u => usable[u]).ToList();
    }

    /// <summary>Local shifts of one source frame against the reference frame, on a grid of tiles over the plate's box, in pixels.</summary>
    private sealed class Refinement
    {
        public int X0;
        public int Y0;
        public int Tile;
        public int TilesX;
        public int TilesY;
        public float[] Dx = Array.Empty<float>();
        public float[] Dy = Array.Empty<float>();

        public (double X, double Y) At(double x, double y)
        {
            var fx = Math.Clamp(((x - X0) / Tile) - 0.5, 0, TilesX - 1);
            var fy = Math.Clamp(((y - Y0) / Tile) - 0.5, 0, TilesY - 1);
            var x0 = (int)fx;
            var y0 = (int)fy;
            var x1 = Math.Min(TilesX - 1, x0 + 1);
            var y1 = Math.Min(TilesY - 1, y0 + 1);
            var tx = fx - x0;
            var ty = fy - y0;
            double L(float[] a) => (((a[(y0 * TilesX) + x0] * (1 - tx)) + (a[(y0 * TilesX) + x1] * tx)) * (1 - ty)) + (((a[(y1 * TilesX) + x0] * (1 - tx)) + (a[(y1 * TilesX) + x1] * tx)) * ty);
            return (L(Dx), L(Dy));
        }
    }

    /// <summary>The position in frame <paramref name="frame"/> of the reference point <c>(x, y)</c>: the camera model plus the local shift found for that frame.</summary>
    private (double X, double Y) Aligned(int frame, double x, double y)
    {
        var (fx, fy) = _warp.ToFrame(frame, x, y);
        if (_refinement.Count > 0 && _refinement.TryGetValue(frame, out var r))
        {
            var (dx, dy) = r.At(x, y);
            return (fx + dx, fy + dy);
        }

        return (fx, fy);
    }

    private (double X, double Y) ToReferenceAligned(int frame, double x, double y)
    {
        var (rx, ry) = _warp.ToReference(frame, x, y);
        if (_refinement.Count > 0 && _refinement.TryGetValue(frame, out var r))
        {
            // The shift is small and smooth: take it out at the first guess of the reference position.
            var (dx, dy) = r.At(rx, ry);
            return _warp.ToReference(frame, x - dx, y - dy);
        }

        return (rx, ry);
    }

    private static int LumaAt(byte[] rgb, int p)
    {
        return ((rgb[p * 3] * 77) + (rgb[(p * 3) + 1] * 150) + (rgb[(p * 3) + 2] * 29)) >> 8;
    }

    private static double LumaBilinear(byte[] rgb, int w, int h, double x, double y)
    {
        var ix = (int)Math.Floor(x);
        var iy = (int)Math.Floor(y);
        if (ix < 0 || iy < 0 || ix >= w - 1 || iy >= h - 1)
        {
            return -1;
        }

        var tx = x - ix;
        var ty = y - iy;
        var p = (iy * w) + ix;
        return (((LumaAt(rgb, p) * (1 - tx)) + (LumaAt(rgb, p + 1) * tx)) * (1 - ty)) + (((LumaAt(rgb, p + w) * (1 - tx)) + (LumaAt(rgb, p + w + 1) * tx)) * ty);
    }

    /// <summary>
    /// A homography is one model for the whole picture; a tree trunk and the ground behind it, or a leaf-covered path, are off by fractions of a pixel to a few pixels,
    /// enough to make the samples of a textured spot disagree and the plate give up. Every source frame is aligned again against the reference frame on tiles of
    /// <c>96</c> px: the shift (searched in 1 px, then 0.5 and 0.25 px steps up to 3 px) that makes the two pictures agree best on the pixels both show, kept only when it
    /// clearly beats no shift.
    /// </summary>
    private void BuildRefinement(List<int> sources, int gx0, int gy0, int gw, int gh, byte[] near)
    {
        _refineBox = (gx0, gy0, gw, gh);
        var results = new Refinement?[sources.Count];
        Parallel.For(0, sources.Count, i => results[i] = RefineOne(sources[i]));
        for (var i = 0; i < sources.Count; i++)
        {
            _refineDone.Add(sources[i]);
            if (results[i] is { } r)
            {
                _refinement[sources[i]] = r;
            }
        }
    }

    private (int X0, int Y0, int W, int H) _refineBox;
    private readonly HashSet<int> _refineDone = new();

    /// <summary>Aligns the target frame <paramref name="t"/> as well (its pixels are looked up in the plate), once.</summary>
    private void EnsureRefinement(int t)
    {
        if (!_options.RefineAlignment || Toggles.Off("tile") || _referenceFrame < 0 || _refineBox.W == 0)
        {
            return;
        }

        lock (_plateGate)
        {
            if (!_refineDone.Add(t))
            {
                return;
            }
        }

        var r = RefineOne(t);
        if (r is not null)
        {
            lock (_plateGate)
            {
                _refinement[t] = r;
            }
        }
    }

    private Refinement? RefineOne(int s)
    {
        const int tile = 96;
        var (gx0, gy0, gw, gh) = _refineBox;
        if (s == _referenceFrame)
        {
            return null;
        }

        var reference = Frame(_referenceFrame);
        var referenceMask = SampleMask(_referenceFrame);
        var tilesX = Math.Max(1, (gw + tile - 1) / tile);
        var tilesY = Math.Max(1, (gh + tile - 1) / tile);
        {
            var frame = Frame(s);
            var mask = SampleMask(s);
            var r = new Refinement { X0 = gx0, Y0 = gy0, Tile = tile, TilesX = tilesX, TilesY = tilesY, Dx = new float[tilesX * tilesY], Dy = new float[tilesX * tilesY] };
            var any = false;
            for (var ty = 0; ty < tilesY; ty++)
            {
                for (var tx = 0; tx < tilesX; tx++)
                {
                    var points = new List<(double X, double Y, int Ref)>();
                    for (var y = gy0 + (ty * tile); y < Math.Min(gy0 + gh, gy0 + ((ty + 1) * tile)); y += 3)
                    {
                        for (var x = gx0 + (tx * tile); x < Math.Min(gx0 + gw, gx0 + ((tx + 1) * tile)); x += 3)
                        {
                            var p = (y * _w) + x;
                            if (referenceMask[p] == 0)
                            {
                                points.Add((x, y, LumaAt(reference, p)));
                            }
                        }
                    }

                    if (points.Count < 200)
                    {
                        continue;
                    }

                    double Cost(double dx, double dy)
                    {
                        double sum = 0;
                        var count = 0;
                        foreach (var (px, py, rl) in points)
                        {
                            var (fx, fy) = _warp.ToFrame(s, px, py);
                            fx += dx;
                            fy += dy;
                            var ix = (int)Math.Round(fx);
                            var iy = (int)Math.Round(fy);
                            if (ix < 1 || iy < 1 || ix >= _w - 1 || iy >= _h - 1 || mask[(iy * _w) + ix] != 0)
                            {
                                continue;
                            }

                            var l = LumaBilinear(frame, _w, _h, fx, fy);
                            if (l < 0)
                            {
                                continue;
                            }

                            sum += Math.Abs(l - rl);
                            count++;
                        }

                        return count < points.Count / 3 ? double.MaxValue : sum / count;
                    }

                    var zero = Cost(0, 0);
                    if (zero == double.MaxValue)
                    {
                        continue;
                    }

                    double bx = 0, by = 0, best = zero;
                    for (var step = 1.0; step >= 0.25; step /= 2)
                    {
                        var cx = bx;
                        var cy = by;
                        var range = step == 1.0 ? 3 : 1;
                        for (var iy = -range; iy <= range; iy++)
                        {
                            for (var ix = -range; ix <= range; ix++)
                            {
                                var c = Cost(cx + (ix * step), cy + (iy * step));
                                if (c < best)
                                {
                                    best = c;
                                    bx = cx + (ix * step);
                                    by = cy + (iy * step);
                                }
                            }
                        }
                    }

                    // Only a clear gain counts: texture-less tiles agree with any shift.
                    if (best < 0.9 * zero && (Math.Abs(bx) >= 0.4 || Math.Abs(by) >= 0.4) && zero > 3)
                    {
                        r.Dx[(ty * tilesX) + tx] = (float)bx;
                        r.Dy[(ty * tilesX) + tx] = (float)by;
                        any = true;
                    }
                }
            }

            return any ? r : null;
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

        var o = _options;
        var x0 = Math.Max(0, box.X0 - o.Ring);
        var y0 = Math.Max(0, box.Y0 - o.Ring);
        var x1 = Math.Min(_w - 1, box.X1 + o.Ring);
        var y1 = Math.Min(_h - 1, box.Y1 + o.Ring);
        var rw = x1 - x0 + 1;
        var rh = y1 - y0 + 1;
        var near = MaskOps.Dilate(maskT, _w, _h, o.Ring);
        var frameT = Frame(t);

        var rgb = new byte[rw * rh * 3];
        var status = new byte[rw * rh];
        var background = new byte[rw * rh * 3];
        var support = new byte[rw * rh];
        var share = new byte[rw * rh];
        var hole = new bool[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            Buffer.BlockCopy(frameT, ((((y0 + ry) * _w) + x0) * 3), rgb, ry * rw * 3, rw * 3);
            Array.Fill(status, (byte)3, ry * rw, rw);
        }

        var plate = useSamples ? Plate() : new GlobalPlate { Empty = true };
        if (useSamples)
        {
            EnsureRefinement(t);
        }

        var moving = new bool[rw * rh];
        var ringSum = new double[3];
        var ringCount = 0L;
        var sync = new object();
        if (!plate.Empty)
        {
            Parallel.For(0, rh, () => (new double[3], 0L), (ry, _, local) =>
            {
                for (var rx = 0; rx < rw; rx++)
                {
                    var q = (ry * rw) + rx;
                    var p = ((y0 + ry) * _w) + x0 + rx;
                    var inHole = maskT[p] != 0;
                    hole[q] = inHole;
                    if (!inHole && near[p] == 0)
                    {
                        continue;
                    }

                    // The reference position of this pixel: the picture of frame t moved back by the camera motion.
                    var (refX, refY) = ToReferenceAligned(t, x0 + rx, y0 + ry);
                    var gx = refX - plate.X0;
                    var gy = refY - plate.Y0;
                    if (!PlateAt(plate, gx, gy, out var pr, out var pg, out var pb, out var st, out var sup, out var sh))
                    {
                        if (inHole)
                        {
                            status[q] = 0;
                        }

                        continue;
                    }

                    background[q * 3] = (byte)pr;
                    background[(q * 3) + 1] = (byte)pg;
                    background[(q * 3) + 2] = (byte)pb;
                    support[q] = (byte)sup;
                    share[q] = (byte)sh;
                    if (inHole)
                    {
                        status[q] = (byte)st;
                        if (st != 0)
                        {
                            rgb[q * 3] = (byte)pr;
                            rgb[(q * 3) + 1] = (byte)pg;
                            rgb[(q * 3) + 2] = (byte)pb;
                        }
                    }
                    else if (st != 0 && sh >= 50)
                    {
                        var er = frameT[p * 3];
                        var eg = frameT[(p * 3) + 1];
                        var eb = frameT[(p * 3) + 2];
                        var diff = Math.Max(Math.Abs(er - pr), Math.Max(Math.Abs(eg - pg), Math.Abs(eb - pb)));
                        if (diff > o.MovingTolerance)
                        {
                            moving[q] = true;
                        }
                        else
                        {
                            local.Item1[0] += er - pr;
                            local.Item1[1] += eg - pg;
                            local.Item1[2] += eb - pb;
                            local = (local.Item1, local.Item2 + 1);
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
        }
        else
        {
            for (var ry = 0; ry < rh; ry++)
            {
                for (var rx = 0; rx < rw; rx++)
                {
                    var q = (ry * rw) + rx;
                    hole[q] = maskT[((y0 + ry) * _w) + x0 + rx] != 0;
                    if (hole[q])
                    {
                        status[q] = 0;
                    }
                }
            }
        }

        FlagMoving(status, moving, rw, rh);
        KeepOthers(t, rgb, status, background, support, hole, x0, y0, rw, rh, frameT);
        var offset = ringCount > 200 ? new[] { ringSum[0] / ringCount, ringSum[1] / ringCount, ringSum[2] / ringCount } : new double[3];
        return new PlateRegion(x0, y0, rw, rh, rgb, status, offset, share);
    }

    /// <summary>The plate at reference position <c>(gx, gy)</c> (inside the plate's own box): the colour (bilinear where the four neighbours are usable), the status and the support of the nearest pixel.</summary>
    private static bool PlateAt(GlobalPlate plate, double gx, double gy, out int r, out int g, out int b, out int status, out int support, out int share)
    {
        r = g = b = status = support = share = 0;
        var ix = (int)Math.Floor(gx + 0.5);
        var iy = (int)Math.Floor(gy + 0.5);
        if (ix < 0 || iy < 0 || ix >= plate.Width || iy >= plate.Height)
        {
            return false;
        }

        var q = (iy * plate.Width) + ix;
        status = plate.Status[q];
        support = plate.Support[q];
        share = plate.Share[q];
        if (status == 3)
        {
            return false;
        }

        r = plate.Rgb[q * 3];
        g = plate.Rgb[(q * 3) + 1];
        b = plate.Rgb[(q * 3) + 2];
        var fx = gx - Math.Floor(gx);
        var fy = gy - Math.Floor(gy);
        var x0 = (int)Math.Floor(gx);
        var y0 = (int)Math.Floor(gy);
        if (status != 0 && x0 >= 0 && y0 >= 0 && x0 + 1 < plate.Width && y0 + 1 < plate.Height && (fx > 0.02 || fy > 0.02))
        {
            var a = (y0 * plate.Width) + x0;
            var c = a + plate.Width;
            if (plate.Status[a] is 1 or 2 && plate.Status[a + 1] is 1 or 2 && plate.Status[c] is 1 or 2 && plate.Status[c + 1] is 1 or 2)
            {
                double Lerp(int channel)
                {
                    return (((plate.Rgb[(a * 3) + channel] * (1 - fx)) + (plate.Rgb[((a + 1) * 3) + channel] * fx)) * (1 - fy)) + (((plate.Rgb[(c * 3) + channel] * (1 - fx)) + (plate.Rgb[((c + 1) * 3) + channel] * fx)) * fy);
                }

                r = (int)Math.Round(Lerp(0));
                g = (int)Math.Round(Lerp(1));
                b = (int)Math.Round(Lerp(2));
            }
        }

        return true;
    }

    /// <summary>
    /// A rebuilt pixel whose brightness is far from the median of its rebuilt neighbours is a speck (a few frames' worth of somebody's clothes that agreed by
    /// chance): it is given up (status 0) and the learned fill takes it, instead of leaving a dot in the picture.
    /// </summary>
    public static void Despeckle(byte[] rgb, byte[] status, int rw, int rh, byte[]? share = null, int radius = 3, int tolerance = 28, int minNeighbours = 12)
    {
        var luma = new byte[rw * rh];
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] = (byte)(((rgb[i * 3] * 77) + (rgb[(i * 3) + 1] * 150) + (rgb[(i * 3) + 2] * 29)) >> 8);
        }

        var specks = new List<int>();
        var hist = new int[256];
        for (var y = radius; y < rh - radius; y++)
        {
            for (var x = radius; x < rw - radius; x++)
            {
                var q = (y * rw) + x;
                // Only a pixel the frames did not all agree on can be a speck: real texture (an eye, a line) is seen the same in nearly every frame.
                if ((status[q] != 1 && status[q] != 2) || (share is not null && share[q] >= 85))
                {
                    continue;
                }

                Array.Clear(hist);
                var total = 0;
                for (var dy = -radius; dy <= radius; dy++)
                {
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        var j = ((y + dy) * rw) + x + dx;
                        if (j != q && (status[j] == 1 || status[j] == 2))
                        {
                            hist[luma[j]]++;
                            total++;
                        }
                    }
                }

                if (total < minNeighbours)
                {
                    continue;
                }

                var seen = 0;
                var median = 0;
                for (; median < 256 && seen * 2 < total; median++)
                {
                    seen += hist[median];
                }

                if (Math.Abs(luma[q] - (median - 1)) > tolerance)
                {
                    specks.Add(q);
                }
            }
        }

        foreach (var q in specks)
        {
            status[q] = 0;
        }
    }

    /// <summary>
    /// Pixels of the hole that still show another person in the real frame (they differ from the background, are not a shadow, and are far from the removed
    /// object's own cut-out) are given back as they are (status 3), so a passer-by who overlaps the hole stays whole.
    /// </summary>
    private void KeepOthers(int t, byte[] rgb, byte[] status, byte[] background, byte[] support, bool[] hole, int x0, int y0, int rw, int rh, byte[] frameT)
    {
        if (_others is not null && _others(t) is { } people && _core is not null)
        {
            KeepPeople(t, people, rgb, status, hole, x0, y0, rw, rh, frameT);
            return;
        }

        if (_core is null || _options.KeepDistance <= 0)
        {
            return;
        }

        var core = _core(t);
        if (MaskOps.Count(core) == 0)
        {
            return;
        }

        var close = MaskOps.Dilate(core, _w, _h, _options.KeepDistance);
        var keep = new byte[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            for (var rx = 0; rx < rw; rx++)
            {
                var q = (ry * rw) + rx;
                var p = ((y0 + ry) * _w) + x0 + rx;
                if (!hole[q] || close[p] != 0 || status[q] == 0 || support[q] < _options.MinSupport)
                {
                    continue;
                }

                var er = frameT[p * 3];
                var eg = frameT[(p * 3) + 1];
                var eb = frameT[(p * 3) + 2];
                var br = background[q * 3];
                var bg = background[(q * 3) + 1];
                var bb = background[(q * 3) + 2];
                if (Math.Max(Math.Abs(er - br), Math.Max(Math.Abs(eg - bg), Math.Abs(eb - bb))) <= _options.ForegroundTolerance || IsShadow(er, eg, eb, br, bg, bb))
                {
                    continue;
                }

                keep[q] = 1;
            }
        }

        // Only coherent areas count: a lone differing pixel is noise or a fringe, not a person.
        var cleaned = new byte[rw * rh];
        for (var ry = 2; ry < rh - 2; ry++)
        {
            for (var rx = 2; rx < rw - 2; rx++)
            {
                if (keep[(ry * rw) + rx] == 0)
                {
                    continue;
                }

                var c = 0;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        c += keep[((ry + dy) * rw) + rx + dx];
                    }
                }

                if (c >= 15)
                {
                    cleaned[(ry * rw) + rx] = 1;
                }
            }
        }

        var grown = MaskOps.Dilate(cleaned, rw, rh, 2);
        for (var q = 0; q < grown.Length; q++)
        {
            if (grown[q] != 0 && hole[q] && support[q] >= _options.MinSupport)
            {
                var p = ((y0 + (q / rw)) * _w) + x0 + (q % rw);
                Buffer.BlockCopy(frameT, p * 3, rgb, q * 3, 3);
                status[q] = 3;
            }
        }
    }

    /// <summary>
    /// Other people (found by the detector, not by their colour) who overlap the hole are given back as they are: every hole pixel that belongs to one of them and
    /// not to the removed object's own cut-out stays as in the real frame.
    /// </summary>
    private void KeepPeople(int t, byte[] people, byte[] rgb, byte[] status, bool[] hole, int x0, int y0, int rw, int rh, byte[] frameT)
    {
        var core = _core!(t);
        var coreNear = MaskOps.Dilate(core, _w, _h, 3);
        // The inside of another person (3 px away from his own edge) is his even when the tracker's cut-out of the removed object covers it: whoever is seen there is in front.
        var notPerson = new byte[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            for (var rx = 0; rx < rw; rx++)
            {
                notPerson[(ry * rw) + rx] = people[((y0 + ry) * _w) + x0 + rx] == 0 ? (byte)1 : (byte)0;
            }
        }

        var edge = MaskOps.Dilate(notPerson, rw, rh, 3);
        var keep = new byte[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            for (var rx = 0; rx < rw; rx++)
            {
                var q = (ry * rw) + rx;
                var p = ((y0 + ry) * _w) + x0 + rx;
                if (hole[q] && people[p] != 0 && (coreNear[p] == 0 || (edge[q] == 0 && !Toggles.Off("keep"))))
                {
                    keep[q] = 1;
                }
            }
        }

        // Tiny scraps are detector noise, not a person, and so is a piece that does not join the part of the same person that is visible outside the hole (what is kept must be
        // the continuation of somebody who is really there: an isolated dark fleck in the hole is a scrap of the removed person's companion, not a bystander).
        var outside = new byte[rw * rh];
        for (var ry = 0; ry < rh; ry++)
        {
            for (var rx = 0; rx < rw; rx++)
            {
                var q = (ry * rw) + rx;
                if (!hole[q] && people[((y0 + ry) * _w) + x0 + rx] != 0)
                {
                    outside[q] = 1;
                }
            }
        }

        var cleaned = MaskOps.Components(keep, rw, rh, Toggles.Off("keep") ? 150 : 400);
        foreach (var component in cleaned)
        {
            var near = MaskOps.Dilate(component, rw, rh, 3);
            var joins = false;
            for (var q = 0; q < near.Length && !joins; q++)
            {
                joins = near[q] != 0 && outside[q] != 0;
            }

            if (!joins && !Toggles.Off("keep"))
            {
                continue;
            }

            for (var q = 0; q < component.Length; q++)
            {
                if (component[q] == 0)
                {
                    continue;
                }

                var p = ((y0 + (q / rw)) * _w) + x0 + (q % rw);
                Buffer.BlockCopy(frameT, p * 3, rgb, q * 3, 3);
                status[q] = 3;
            }
        }
    }

    /// <summary>A shadow keeps the colour of the ground and only darkens it; that is not somebody to keep.</summary>
    private static bool IsShadow(int r, int g, int b, int br, int bg, int bb)
    {
        if (br < 20 || bg < 20 || bb < 20)
        {
            return false;
        }

        var rr = r / (double)br;
        var rg = g / (double)bg;
        var rb = b / (double)bb;
        var hi = Math.Max(rr, Math.Max(rg, rb));
        var lo = Math.Min(rr, Math.Min(rg, rb));
        return hi < 0.97 && lo > 0.3 && hi - lo < 0.2;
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
            hot[i] = count[i] >= 16;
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
