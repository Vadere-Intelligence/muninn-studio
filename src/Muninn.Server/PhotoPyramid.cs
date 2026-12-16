using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Server;

/// <summary>A photo as the editor zooms into it: its size upright, the side of its tiles and how many levels there are (each half of the one before, 0 = every pixel).</summary>
public sealed record PhotoPyramidInfo(int Width, int Height, int Tile, int Levels);

/// <summary>
/// A photo cut into small JPEG tiles at several sizes, so the editor draws at full detail only what is being looked at. A 200-megapixel photo takes
/// 800 MB once decoded; here it is read in strips of one row of tiles, which are cut, halved for the next levels and written while the next strip is
/// being read, so the memory depends on the width of the photo and not on its size. The whole photo has to be read once (a JPEG has no way into the
/// middle); after that every tile is a small file. Tiles are handed over as soon as they are written, and only one photo is read at a time.
/// </summary>
public sealed class PhotoPyramid
{
    /// <summary>Side of a tile in pixels: small enough to decode and upload between two frames of the window.</summary>
    public const int Tile = 512;

    /// <summary>A level whose long side is this or less is not made: the picture of the whole photo is at least that big.</summary>
    internal const int SmallestLevel = 2048;

    /// <summary>Folder of the cache, bounded by <see cref="CacheJanitor"/> with the rest and by <see cref="MaxBytes"/> on its own.</summary>
    public const string Folder = "photo-tiles";

    internal const long MaxBytes = 3L * 1024 * 1024 * 1024;
    private const int MaxPhotos = 60;
    private const int Quality = 92;
    private const string Version = "pt1";
    private static readonly SKColorSpace Srgb = SKColorSpace.CreateSrgb();

    private readonly string _dir;
    private readonly ConcurrentDictionary<string, PhotoPyramidInfo> _infos = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _reading = new(1, 1);

    public PhotoPyramid(string cacheDir)
    {
        _dir = Path.Combine(cacheDir, Folder);
        CacheDir = cacheDir;
    }

    private string CacheDir { get; }

    /// <summary>One photo being cut. <c>Changed</c> is completed (and replaced) every time more tiles are on disk, and at the end.</summary>
    private sealed class Job
    {
        public readonly CancellationTokenSource Cts = new();
        public TaskCompletionSource Changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Work = Task.CompletedTask;
        public int Waiting;
    }

    public static int LevelsFor(int width, int height)
    {
        var levels = 1;
        for (var side = Math.Max(width, height); (side + 1) / 2 > SmallestLevel; side = (side + 1) / 2)
        {
            levels++;
        }

        return levels;
    }

    /// <summary>Size of a level: each one halves the one before, rounding up so no pixel of the edge is lost.</summary>
    public static (int Width, int Height) LevelSize(int width, int height, int level)
    {
        for (var i = 0; i < level; i++)
        {
            width = (width + 1) / 2;
            height = (height + 1) / 2;
        }

        return (width, height);
    }

    /// <summary>The size of the photo and its levels, read from its header (a HEIC or RAW file is developed first, as everywhere else).</summary>
    public async Task<PhotoPyramidInfo> InfoAsync(string source, CancellationToken ct)
    {
        var key = Key(source);
        if (_infos.TryGetValue(key, out var known))
        {
            return known;
        }

        var file = await ReadableAsync(source, ct).ConfigureAwait(false);
        using var codec = SKCodec.Create(Open(file)) ?? throw new InvalidDataException("Cannot read " + Path.GetFileName(source));
        var (w, h) = Swaps(codec.EncodedOrigin) ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
        return _infos[key] = new PhotoPyramidInfo(w, h, Tile, LevelsFor(w, h));
    }

    /// <summary>The files of some tiles of a level, in the order asked. Returns when all of them are there; the rest of the photo goes on being cut behind.</summary>
    public async Task<(PhotoPyramidInfo Info, IReadOnlyList<string> Files)> TilesAsync(string source, int level, IReadOnlyList<(int Col, int Row)> tiles, CancellationToken ct)
    {
        var info = await InfoAsync(source, ct).ConfigureAwait(false);
        if (level < 0 || level >= info.Levels)
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }

        var (w, h) = LevelSize(info.Width, info.Height, level);
        if (tiles.Any(t => t.Col < 0 || t.Row < 0 || t.Col * Tile >= w || t.Row * Tile >= h))
        {
            throw new ArgumentOutOfRangeException(nameof(tiles));
        }

        var key = Key(source);
        var folder = Path.Combine(_dir, key);
        var files = tiles.Select(t => TilePath(folder, level, t.Col, t.Row)).ToList();
        var done = Path.Combine(folder, "done");
        if (File.Exists(done))
        {
            CacheFile.Touch(done);
        }

        if (files.All(File.Exists))
        {
            return (info, files);
        }

        Job job;
        lock (_jobs)
        {
            GiveWay(key);
            if (!_jobs.TryGetValue(key, out job!) || job.Cts.IsCancellationRequested)
            {
                job = new Job();
                _jobs[key] = job;
                var mine = job;
                job.Work = Task.Run(() => RunAsync(mine, key, source, folder, info));
            }

            job.Waiting++;
        }

        try
        {
            while (true)
            {
                var changed = Volatile.Read(ref job.Changed).Task;
                if (files.All(File.Exists))
                {
                    return (info, files);
                }

                if (job.Work.IsCompleted)
                {
                    await job.Work.ConfigureAwait(false);
                    if (files.All(File.Exists))
                    {
                        return (info, files);
                    }

                    throw new IOException("The tiles of " + Path.GetFileName(source) + " could not be written");
                }

                await Task.WhenAny(changed, job.Work).WaitAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_jobs)
            {
                job.Waiting--;
            }
        }
    }

    /// <summary>
    /// The same for a photo that Muninn changes (objects removed, retouching, colour...): its pixels are not in any file, <paramref name="read"/> makes the part asked
    /// for. Only that part is made, and kept like the rest; <paramref name="key"/> names the photo with its changes.
    /// </summary>
    public async Task<(PhotoPyramidInfo Info, IReadOnlyList<string> Files)> EditedAsync(string key, Func<Rect, int, int, CancellationToken, Task<FullRegion>> read, int level, IReadOnlyList<(int Col, int Row)> tiles, CancellationToken ct)
    {
        if (!_infos.TryGetValue(key, out var info))
        {
            var corner = await read(new Rect(0, 0, 1e-6, 1e-6), 1, 1, ct).ConfigureAwait(false);
            info = _infos[key] = new PhotoPyramidInfo(corner.PhotoWidth, corner.PhotoHeight, Tile, LevelsFor(corner.PhotoWidth, corner.PhotoHeight));
        }

        if (tiles.Count == 0)
        {
            return (info, []);
        }

        var (w, h) = LevelSize(info.Width, info.Height, Math.Clamp(level, 0, info.Levels - 1));
        if (level < 0 || level >= info.Levels || tiles.Any(t => t.Col < 0 || t.Row < 0 || t.Col * Tile >= w || t.Row * Tile >= h))
        {
            throw new ArgumentOutOfRangeException(nameof(tiles));
        }

        var folder = Path.Combine(_dir, "e-" + key);
        var files = tiles.Select(t => TilePath(folder, level, t.Col, t.Row)).ToList();
        if (files.All(File.Exists))
        {
            files.ForEach(CacheFile.Touch);
            return (info, files);
        }

        lock (_jobs)
        {
            GiveWay(null);
        }

        await _reading.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var missing = tiles.Where((_, i) => !File.Exists(files[i])).ToList();
            if (missing.Count > 0)
            {
                // one reading of the photo for all of them: the block they are in
                var (c0, r0) = (missing.Min(t => t.Col), missing.Min(t => t.Row));
                var (x, y) = (c0 * Tile, r0 * Tile);
                var (bw, bh) = (Math.Min(w, (missing.Max(t => t.Col) + 1) * Tile) - x, Math.Min(h, (missing.Max(t => t.Row) + 1) * Tile) - y);
                var k = 1 << level;
                var region = new Rect((double)(x * k) / info.Width, (double)(y * k) / info.Height, (double)Math.Min(bw * k, info.Width - (x * k)) / info.Width, (double)Math.Min(bh * k, info.Height - (y * k)) / info.Height);
                var part = (await read(region, bw, bh, ct).ConfigureAwait(false)).Pixels;
                if (part.Width != bw || part.Height != bh)
                {
                    throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The part is {part.Width}x{part.Height} and not {bw}x{bh}"));
                }

                Directory.CreateDirectory(folder);
                await Task.Run(
                    () => Parallel.ForEach(
                        missing,
                        new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct },
                        t =>
                        {
                            var (left, top) = ((t.Col * Tile) - x, (t.Row * Tile) - y);
                            var (tw, th) = (Math.Min(Tile, bw - left), Math.Min(Tile, bh - top));
                            var tile = new uint[tw * th];
                            var from = MemoryMarshal.Cast<byte, uint>(part.Rgba.AsSpan());
                            for (var row = 0; row < th; row++)
                            {
                                from.Slice(((top + row) * bw) + left, tw).CopyTo(tile.AsSpan(row * tw));
                            }

                            Save(TilePath(folder, level, t.Col, t.Row), tw, th, tile);
                        }),
                    ct).ConfigureAwait(false);
                CacheFile.Prune(_dir, MaxBytes, MaxPhotos);
            }
        }
        finally
        {
            _reading.Release();
        }

        return (info, files);
    }

    /// <summary>What nobody waits for any more gives way to the photo being looked at now (<paramref name="key"/>; null when it is one with changes). Inside the lock of <c>_jobs</c>.</summary>
    private void GiveWay(string? key)
    {
        foreach (var (other, stale) in _jobs)
        {
            if (other != key && stale.Waiting == 0)
            {
                stale.Cts.Cancel();
            }
        }
    }

    private async Task RunAsync(Job job, string key, string source, string folder, PhotoPyramidInfo info)
    {
        try
        {
            await _reading.WaitAsync(job.Cts.Token).ConfigureAwait(false);
            try
            {
                var file = await ReadableAsync(source, job.Cts.Token).ConfigureAwait(false);
                Cut(file, folder, info, job.Cts.Token, () => Interlocked.Exchange(ref job.Changed, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult());
                await File.WriteAllTextAsync(Path.Combine(folder, "done"), string.Create(CultureInfo.InvariantCulture, $"{info.Width}x{info.Height}"), job.Cts.Token).ConfigureAwait(false);
                CacheFile.Prune(_dir, MaxBytes, MaxPhotos);
            }
            finally
            {
                _reading.Release();
            }
        }
        finally
        {
            lock (_jobs)
            {
                if (_jobs.TryGetValue(key, out var current) && current == job)
                {
                    _jobs.Remove(key);
                }
            }
        }
    }

    private static string TilePath(string folder, int level, int col, int row)
    {
        return Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{level}-{col}-{row}.jpg"));
    }

    private static string Key(string source)
    {
        var info = new FileInfo(source);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{Version}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
    }

    /// <summary>A file Skia reads with the same pixels: HEIC and RAW go through the full-size JPEG the rest of Muninn uses; anything else Skia does not know, through ffmpeg.</summary>
    private async Task<string> ReadableAsync(string source, CancellationToken ct)
    {
        if (RawDeveloper.IsRaw(source))
        {
            return await Task.Run(() => RawDeveloper.Develop(source), ct).ConfigureAwait(false);
        }

        if (HeifDecoder.IsHeif(source))
        {
            return await HeifDecoder.GetProxyAsync(source, ct).ConfigureAwait(false);
        }

        return SkiaPhotoResizer.CanHandle(source) ? source : (await PhotoNormalizer.NormalizeAsync(source, 65535, CacheDir, ct).ConfigureAwait(false)).Path;
    }

    /// <summary>The file is read as it is needed (not into memory first), and it can be moved or deleted meanwhile on Windows too.</summary>
    private static FileStream Open(string file)
    {
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
    }

    private static bool Swaps(SKEncodedOrigin origin)
    {
        return origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
    }

    /// <summary>Where the upright pixel (x, y) is in the file, for an upright picture of <paramref name="w"/> x <paramref name="h"/>: the position of (0, 0) and the steps of x and y.</summary>
    internal static (int X0, int Y0, int XdX, int XdY, int YdX, int YdY) Turn(SKEncodedOrigin origin, int w, int h)
    {
        return origin switch
        {
            SKEncodedOrigin.TopRight => (w - 1, 0, -1, 0, 0, 1),
            SKEncodedOrigin.BottomRight => (w - 1, h - 1, -1, 0, 0, -1),
            SKEncodedOrigin.BottomLeft => (0, h - 1, 1, 0, 0, -1),
            SKEncodedOrigin.LeftTop => (0, 0, 0, 1, 1, 0),
            SKEncodedOrigin.RightTop => (0, w - 1, 0, -1, 1, 0),
            SKEncodedOrigin.RightBottom => (h - 1, w - 1, 0, -1, -1, 0),
            SKEncodedOrigin.LeftBottom => (h - 1, 0, 0, 1, -1, 0),
            _ => (0, 0, 1, 0, 0, 1),
        };
    }

    /// <summary>The picture of one tile while its four quarters (the tiles of the level below, halved) arrive.</summary>
    private sealed class Growing(int width, int height, int parts)
    {
        public readonly int Width = width;
        public readonly int Height = height;
        public readonly uint[] Pixels = ArrayPool<uint>.Shared.Rent(width * height);
        public int Left = parts;
    }

    private static void Cut(string file, string folder, PhotoPyramidInfo info, CancellationToken ct, Action changed)
    {
        Directory.CreateDirectory(folder);
        using var codec = SKCodec.Create(Open(file)) ?? throw new InvalidDataException("Cannot read " + Path.GetFileName(file));
        var origin = codec.EncodedOrigin;
        var encoded = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb);
        var turn = Turn(origin, info.Width, info.Height);
        // a row of tiles of the file is a row or a column of tiles of the upright photo; seen from the far end, the short tile comes first
        var along = Swaps(origin) ? info.Width : info.Height;
        var backwards = Swaps(origin) ? turn.XdY < 0 : turn.YdY < 0;
        var strips = (along + Tile - 1) / Tile;
        var across = Swaps(origin) ? info.Height : info.Width;
        var growing = new ConcurrentDictionary<(int Level, int Col, int Row), Growing>();
        // the window and the sound go first: half the processors, at low priority
        var workers = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct };

        var byRows = codec.StartScanlineDecode(encoded) == SKCodecResult.Success && codec.ScanlineOrder == SKCodecScanlineOrder.TopDown;
        using var whole = byRows ? null : new SKBitmap(encoded);
        if (whole is not null && codec.GetPixels(encoded, whole.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException("Cannot decode " + Path.GetFileName(file));
        }

        // two strips: one is cut while the next is read
        var rowBytes = encoded.RowBytes;
        var buffers = byRows ? new[] { Marshal.AllocHGlobal((nint)rowBytes * Tile), Marshal.AllocHGlobal((nint)rowBytes * Tile) } : Array.Empty<IntPtr>();
        var cutting = Task.CompletedTask;
        try
        {
            var top = 0;
            for (var s = 0; s < strips; s++)
            {
                ct.ThrowIfCancellationRequested();
                var index = backwards ? strips - 1 - s : s;
                var rows = Math.Min(Tile, along - (index * Tile));
                nint pixels;
                if (byRows)
                {
                    pixels = buffers[s % 2];
                    var got = codec.GetScanlines(pixels, rows, rowBytes);
                    if (got < rows && s == 0 && got == 0)
                    {
                        throw new InvalidDataException("Cannot decode " + Path.GetFileName(file));
                    }
                }
                else
                {
                    pixels = whole!.GetPixels() + ((nint)top * rowBytes);
                }

                cutting.GetAwaiter().GetResult();
                var stripTop = top;
                cutting = Task.Run(
                    () =>
                    {
                        Parallel.For(0, (across + Tile - 1) / Tile, workers, t =>
                        {
                            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                            try
                            {
                                var (col, row) = Swaps(origin) ? (index, t) : (t, index);
                                var w = Math.Min(Tile, info.Width - (col * Tile));
                                var h = Math.Min(Tile, info.Height - (row * Tile));
                                // a thousand tiles of a megabyte each would leave the engine holding a lot of memory afterwards
                                var tile = ArrayPool<uint>.Shared.Rent(w * h);
                                Copy(pixels, rowBytes, stripTop, turn, col * Tile, row * Tile, w, h, tile);
                                Write(folder, info, growing, 0, col, row, w, h, tile);
                                ArrayPool<uint>.Shared.Return(tile);
                            }
                            finally
                            {
                                Thread.CurrentThread.Priority = ThreadPriority.Normal;
                            }
                        });
                        changed();
                    },
                    ct);
                top += rows;
            }

            cutting.GetAwaiter().GetResult();
        }
        finally
        {
            // nothing may still be reading the strips when they go
            try
            {
                cutting.GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is OperationCanceledException or AggregateException or IOException)
            {
                // told by the call above
            }

            foreach (var b in buffers)
            {
                Marshal.FreeHGlobal(b);
            }
        }
    }

    private static unsafe void Copy(nint strip, int rowBytes, int stripTop, (int X0, int Y0, int XdX, int XdY, int YdX, int YdY) turn, int left, int top, int w, int h, uint[] tile)
    {
        var line = rowBytes / 4;
        var step = turn.XdX + ((long)turn.XdY * line);
        for (var y = 0; y < h; y++)
        {
            long ex = turn.X0 + ((long)left * turn.XdX) + ((long)(top + y) * turn.YdX);
            long ey = turn.Y0 + ((long)left * turn.XdY) + ((long)(top + y) * turn.YdY) - stripTop;
            var from = (uint*)strip + (ey * line) + ex;
            if (step == 1)
            {
                new ReadOnlySpan<uint>(from, w).CopyTo(tile.AsSpan(y * w, w));
                continue;
            }

            for (var x = 0; x < w; x++, from += step)
            {
                tile[(y * w) + x] = *from;
            }
        }
    }

    /// <summary>Writes a tile and gives its half size to the tile above it, which is written in turn when its last quarter arrives.</summary>
    private static void Write(string folder, PhotoPyramidInfo info, ConcurrentDictionary<(int Level, int Col, int Row), Growing> growing, int level, int col, int row, int w, int h, uint[] pixels)
    {
        var output = TilePath(folder, level, col, row);
        if (!File.Exists(output))
        {
            Save(output, w, h, pixels);
        }

        if (level + 1 >= info.Levels)
        {
            return;
        }

        var (lw, lh) = LevelSize(info.Width, info.Height, level);
        var (uw, uh) = LevelSize(info.Width, info.Height, level + 1);
        var (uc, ur) = (col / 2, row / 2);
        var parent = growing.GetOrAdd((level + 1, uc, ur), _ =>
        {
            var across = Math.Min(2, ((lw + Tile - 1) / Tile) - (uc * 2));
            var down = Math.Min(2, ((lh + Tile - 1) / Tile) - (ur * 2));
            return new Growing(Math.Min(Tile, uw - (uc * Tile)), Math.Min(Tile, uh - (ur * Tile)), across * down);
        });
        Halve(pixels, w, h, parent.Pixels.AsSpan(((row % 2) * (Tile / 2) * parent.Width) + ((col % 2) * (Tile / 2))), parent.Width);
        if (Interlocked.Decrement(ref parent.Left) == 0)
        {
            growing.TryRemove((level + 1, uc, ur), out _);
            Write(folder, info, growing, level + 1, uc, ur, parent.Width, parent.Height, parent.Pixels);
            ArrayPool<uint>.Shared.Return(parent.Pixels);
        }
    }

    private static unsafe void Save(string output, int w, int h, uint[] pixels)
    {
        fixed (uint* p = pixels)
        {
            using var map = new SKPixmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb), (nint)p, w * 4);
            using var data = map.Encode(new SKJpegEncoderOptions(Quality, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore)) ?? throw new IOException("Cannot encode a tile");
            var partial = CacheFile.TempPath(output);
            using (var fs = File.Create(partial))
            {
                data.SaveTo(fs);
            }

            CacheFile.Commit(partial, output);
        }
    }

    /// <summary>The mean of every 2 x 2 pixels, as the graphics card makes its own smaller copies of a picture; an odd edge counts its last pixel twice.</summary>
    internal static void Halve(ReadOnlySpan<uint> src, int w, int h, Span<uint> dst, int dstWidth)
    {
        const uint Even = 0x00ff00ff;
        for (var y = 0; y < h; y += 2)
        {
            var a = src.Slice(y * w, w);
            var b = y + 1 < h ? src.Slice((y + 1) * w, w) : a;
            var to = dst.Slice(y / 2 * dstWidth, (w + 1) / 2);
            for (var x = 0; x < w; x += 2)
            {
                var n = x + 1 < w ? x + 1 : x;
                var even = (a[x] & Even) + (a[n] & Even) + (b[x] & Even) + (b[n] & Even) + 0x00020002;
                var odd = ((a[x] >> 8) & Even) + ((a[n] >> 8) & Even) + ((b[x] >> 8) & Even) + ((b[n] >> 8) & Even) + 0x00020002;
                to[x / 2] = ((even >> 2) & Even) | (((odd >> 2) & Even) << 8);
            }
        }
    }
}
