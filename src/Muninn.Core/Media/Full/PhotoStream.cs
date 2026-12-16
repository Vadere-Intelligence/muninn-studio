using SkiaSharp;

namespace Muninn.Core.Media.Full;

/// <summary>A rectangle of whole pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int W, int H)
{
    public int Right => X + W;

    public int Bottom => Y + H;

    public bool Empty => W <= 0 || H <= 0;

    public PixelRect Intersect(PixelRect o)
    {
        var x = Math.Max(X, o.X);
        var y = Math.Max(Y, o.Y);
        return new PixelRect(x, y, Math.Max(0, Math.Min(Right, o.Right) - x), Math.Max(0, Math.Min(Bottom, o.Bottom) - y));
    }

    public PixelRect Grow(int by, int width, int height) => new PixelRect(X - by, Y - by, W + (2 * by), H + (2 * by)).Intersect(new PixelRect(0, 0, width, height));
}

/// <summary>Pixels in memory: RGBA, 4 bytes each, rows one after the other, upright.</summary>
public sealed record PhotoPixels(int Width, int Height, byte[] Rgba);

/// <summary>How the rows of a file sit in the upright picture: <c>upright x = Ax * column + Bx * row + Cx</c>, and the same for y.</summary>
public readonly record struct StripMap(int Ax, int Bx, int Cx, int Ay, int By, int Cy)
{
    /// <summary>Columns and rows change places (a phone held upright).</summary>
    public bool Turned => Ax == 0;

    public (int X, int Y) Upright(int column, int row) => ((Ax * column) + (Bx * row) + Cx, (Ay * column) + (By * row) + Cy);

    /// <summary>The columns (X, W) and rows (Y, H) of the file that hold an upright rectangle.</summary>
    public PixelRect ToFile(PixelRect upright)
    {
        var (a, b) = (Back(upright.X, upright.Y), Back(upright.Right - 1, upright.Bottom - 1));
        var x = Math.Min(a.Column, b.Column);
        var y = Math.Min(a.Row, b.Row);
        return new PixelRect(x, y, Math.Abs(a.Column - b.Column) + 1, Math.Abs(a.Row - b.Row) + 1);
    }

    private (int Column, int Row) Back(int x, int y) => Turned ? ((y - Cy) * Ay, (x - Cx) * Bx) : ((x - Cx) * Ax, (y - Cy) * By);

    public static StripMap For(SKEncodedOrigin origin, int fileWidth, int fileHeight) => origin switch
    {
        SKEncodedOrigin.TopRight => new StripMap(-1, 0, fileWidth - 1, 0, 1, 0),
        SKEncodedOrigin.BottomRight => new StripMap(-1, 0, fileWidth - 1, 0, -1, fileHeight - 1),
        SKEncodedOrigin.BottomLeft => new StripMap(1, 0, 0, 0, -1, fileHeight - 1),
        SKEncodedOrigin.LeftTop => new StripMap(0, 1, 0, 1, 0, 0),
        SKEncodedOrigin.RightTop => new StripMap(0, -1, fileHeight - 1, 1, 0, 0),
        SKEncodedOrigin.RightBottom => new StripMap(0, -1, fileHeight - 1, -1, 0, fileWidth - 1),
        SKEncodedOrigin.LeftBottom => new StripMap(0, 1, 0, -1, 0, fileWidth - 1),
        _ => new StripMap(1, 0, 0, 0, 1, 0),
    };
}

/// <summary>A few rows of a photo as they are in the file (RGBA, whole rows).</summary>
public readonly record struct PhotoStrip(byte[] Rgba, int FileWidth, int FirstRow, int Rows, StripMap Map);

/// <summary>Changes the pixels of a strip in place, at the photo's own size, before anything is made from them.</summary>
public interface IStripEdit
{
    void Apply(PhotoStrip strip, CancellationToken ct);
}

/// <summary>Takes what it needs of each strip, in the order of the file.</summary>
public interface IStripSink
{
    /// <summary>The columns and rows of the file it needs.</summary>
    PixelRect Wants(StripMap map, int fileWidth, int fileHeight);

    void Take(PhotoStrip strip, CancellationToken ct);
}

/// <summary>
/// Reads a photo of any size a few rows at a time. A 200 MP photo takes 800 MB once it is decoded; here only a strip of it is in memory, whatever is made
/// of it (a part at its own size, the whole photo reduced, both at once), so two of them do not add up either. Progressive JPEG and the formats that cannot be
/// read by rows are decoded whole, one at a time in the whole program (see <see cref="WholeGate"/>).
/// The colours are converted to sRGB and the EXIF orientation is applied, as <see cref="SkiaPhotoResizer"/> does.
/// </summary>
public static class PhotoStream
{
    private const int StripRows = 64;

    private static readonly SKColorSpace Srgb = SKColorSpace.CreateSrgb();

    /// <summary>Above this many pixels, a photo that has to be decoded whole waits for the other one that is.</summary>
    internal const long WholeLimit = 40_000_000;

    private static readonly SemaphoreSlim WholeGate = new(1, 1);

    /// <summary>Half of the processor at most: the rest answers the person who goes on editing.</summary>
    public static int Threads { get; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>The file that Skia reads for a photo: RAW developed, HEIC decoded (both cached), anything else unusual as a PNG made by ffmpeg.</summary>
    public static async Task<string> ReadableAsync(string source, string cacheDir, CancellationToken ct)
    {
        var path = RawDeveloper.IsRaw(source) ? await Task.Run(() => RawDeveloper.Develop(source), ct).ConfigureAwait(false) : source;
        if (HeifDecoder.IsHeif(path))
        {
            path = await HeifDecoder.GetProxyAsync(path, ct).ConfigureAwait(false);
        }

        return SkiaPhotoResizer.CanHandle(path) ? path : (await PhotoNormalizer.NormalizeAsync(path, 1 << 16, cacheDir, ct).ConfigureAwait(false)).Path;
    }

    /// <summary>Size of the upright photo, from the header.</summary>
    public static (int Width, int Height) UprightSize(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException($"Cannot read the photo: {path}");
        return Turned(codec.EncodedOrigin) ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
    }

    private static bool Turned(SKEncodedOrigin o) => o is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>The rectangle of the upright photo, at <paramref name="width"/> x <paramref name="height"/> (never more than its own pixels).</summary>
    public static PhotoPixels Read(string path, PixelRect area, int width, int height, IStripEdit? edit = null, CancellationToken ct = default)
    {
        var (w, h) = UprightSize(path);
        area = area.Intersect(new PixelRect(0, 0, w, h));
        if (area.Empty)
        {
            throw new ArgumentException("The part asked for is outside the photo.", nameof(area));
        }

        width = Math.Clamp(width, 1, area.W);
        height = Math.Clamp(height, 1, area.H);
        // A JPEG decoder halves the photo while it decodes: used when that still leaves twice the pixels asked for, so the filter decides how it looks.
        var halvings = 0;
        while (edit is null && halvings < 3 && area.W >> (halvings + 1) >= 2 * width && area.H >> (halvings + 1) >= 2 * height)
        {
            halvings++;
        }

        var sink = new PartSink(area, w, h, width, height);
        Run(path, [sink], edit, halvings, ct);
        return sink.Result();
    }

    /// <summary>One pass over the file for all of <paramref name="sinks"/>.</summary>
    /// <param name="halvings">How many times the decoder may halve a JPEG (the sinks then see a smaller file).</param>
    public static void Run(string path, IReadOnlyList<IStripSink> sinks, IStripEdit? edit, int halvings, CancellationToken ct)
    {
        // Read up front: a codec over the path can keep the file open on Windows.
        using var bytes = SKData.CreateCopy(File.ReadAllBytes(path));
        using var codec = SKCodec.Create(bytes) ?? throw new InvalidDataException($"Cannot read the photo: {path}");
        var info = codec.Info;
        var jpeg = codec.EncodedFormat == SKEncodedImageFormat.Jpeg;
        var size = jpeg && halvings > 0 ? codec.GetScaledDimensions(1f / (1 << halvings)) : new SKSizeI(info.Width, info.Height);
        var target = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb);
        var map = StripMap.For(codec.EncodedOrigin, size.Width, size.Height);
        var file = new PixelRect(0, 0, size.Width, size.Height);
        var wanted = sinks.Select(s => s.Wants(map, size.Width, size.Height).Intersect(file)).Where(r => !r.Empty).ToList();
        if (wanted.Count == 0)
        {
            return;
        }

        var first = wanted.Min(r => r.Y);
        var last = wanted.Max(r => r.Bottom);
        var large = (long)info.Width * info.Height > WholeLimit;
        var byRows = jpeg && !(large && IsProgressive(bytes.AsSpan()));
        var gated = large && !byRows;
        if (gated)
        {
            WholeGate.Wait(ct);
        }

        try
        {
            if (jpeg && codec.StartScanlineDecode(target) == SKCodecResult.Success)
            {
                Rows(codec, target, map, first, last, sinks, edit, ct);
                return;
            }

            Whole(codec, target, map, first, last, sinks, edit, ct);
        }
        finally
        {
            if (gated)
            {
                WholeGate.Release();
            }
        }
    }

    private static void Rows(SKCodec codec, SKImageInfo target, StripMap map, int first, int last, IReadOnlyList<IStripSink> sinks, IStripEdit? edit, CancellationToken ct)
    {
        for (var skipped = 0; skipped < first;)
        {
            ct.ThrowIfCancellationRequested();
            var step = Math.Min(256, first - skipped);
            codec.SkipScanlines(step);
            skipped += step;
        }

        // One strip is worked on while the next one is decoded: the decoder uses a single thread and is most of the time.
        var buffer = new byte[target.RowBytes * StripRows];
        var other = last - first > StripRows ? new byte[buffer.Length] : buffer;
        var work = Task.CompletedTask;
        try
        {
            for (var row = first; row < last; row += StripRows)
            {
                ct.ThrowIfCancellationRequested();
                var rows = Math.Min(StripRows, last - row);
                unsafe
                {
                    fixed (byte* p = buffer)
                    {
                        // a damaged file ends early: what is missing keeps the colour the decoder gives it, as a whole decode does
                        codec.GetScanlines((nint)p, rows, target.RowBytes);
                    }
                }

                work.GetAwaiter().GetResult();
                var strip = new PhotoStrip(buffer, target.Width, row, rows, map);
                work = Task.Run(() => Hand(strip, sinks, edit, ct), CancellationToken.None);
                (buffer, other) = (other, buffer);
            }
        }
        finally
        {
            // nobody may go on using the strip or the sinks after this returns, whatever ended it
            work.GetAwaiter().GetResult();
        }
    }

    private static void Whole(SKCodec codec, SKImageInfo target, StripMap map, int first, int last, IReadOnlyList<IStripSink> sinks, IStripEdit? edit, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(target);
        if (codec.GetPixels(target, bitmap.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException("The photo cannot be decoded.");
        }

        var buffer = new byte[target.RowBytes * StripRows];
        for (var row = first; row < last; row += StripRows)
        {
            ct.ThrowIfCancellationRequested();
            var rows = Math.Min(StripRows, last - row);
            System.Runtime.InteropServices.Marshal.Copy(bitmap.GetPixels() + (nint)((long)row * bitmap.RowBytes), buffer, 0, rows * target.RowBytes);
            Hand(new PhotoStrip(buffer, target.Width, row, rows, map), sinks, edit, ct);
        }
    }

    private static void Hand(PhotoStrip strip, IReadOnlyList<IStripSink> sinks, IStripEdit? edit, CancellationToken ct)
    {
        edit?.Apply(strip, ct);
        foreach (var sink in sinks)
        {
            sink.Take(strip, ct);
        }
    }

    /// <summary>True for a progressive JPEG: its coefficients are kept in memory until the last pass, however few rows are asked for.</summary>
    internal static bool IsProgressive(ReadOnlySpan<byte> jpeg)
    {
        var i = 2;
        while (i + 4 < jpeg.Length)
        {
            if (jpeg[i] != 0xFF)
            {
                i++;
                continue;
            }

            var marker = jpeg[i + 1];
            if (marker is 0xFF)
            {
                i++;
                continue;
            }

            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                return marker is 0xC2 or 0xC6 or 0xCA or 0xCE;
            }

            if (marker is 0xDA)
            {
                return false;
            }

            i += marker is 0x01 or (>= 0xD0 and <= 0xD8) ? 2 : 2 + ((jpeg[i + 2] << 8) | jpeg[i + 3]);
        }

        return false;
    }

    /// <summary>
    /// Writes pixels as a lossless PNG (no alpha), under a temporary name first. Lightly packed: a part of 4800 x 2700 takes 24 MB instead of 39 and a quarter of a second more,
    /// and a 4K film has one for each scene whose camera moves.
    /// </summary>
    public static void SavePng(PhotoPixels pixels, string path)
    {
        // the command line writes where it is told, also to a name without a folder
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = Processing.CacheFile.TempPath(path);
        try
        {
            var info = new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, Srgb);
            unsafe
            {
                fixed (byte* p = pixels.Rgba)
                {
                    using var map = new SKPixmap(info, (nint)p, info.RowBytes);
                    // not a file opened by Skia: on Windows it cannot write in a folder whose name has accents
                    using var disk = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
                    using var file = new SKManagedWStream(disk);
                    if (!map.Encode(file, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1)))
                    {
                        throw new IOException($"The picture could not be written: {path}");
                    }
                }
            }

            Processing.CacheFile.Commit(partial, path);
        }
        finally
        {
            Processing.CacheFile.DeleteQuietly(partial);
        }
    }
}
