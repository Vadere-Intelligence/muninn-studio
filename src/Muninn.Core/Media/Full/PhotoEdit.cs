using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Muninn.Core.Media.Full;

/// <summary>A place of the photo that was painted anew (a removal, a healed spot): its finished pixels, at the photo's own size, in a lossless file.</summary>
public sealed record PhotoPatch(string Path, PixelRect Area);

/// <summary>
/// What the steps that look at the whole photo (cleaning, faces, portrait, colour, style) did, seen on the reduced photo they worked on: the picture before and after them.
/// </summary>
/// <param name="Keep">How much of the photo's own fine detail the steps leave (1 = all; a painted style keeps less).</param>
/// <param name="Grey">The steps put the colour: the photo only brings light and dark.</param>
/// <param name="Wiped">Pixels of the reduced photo that were replaced (dust, scratches), where the photo's own detail must not come back. Null: none.</param>
public sealed record PhotoTone(PhotoPixels Before, PhotoPixels After, float Keep, bool Grey, byte[]? Wiped);

/// <summary>
/// Puts on the photo, at its own size, what the steps made on the reduced one. The finished photo is the reduced result enlarged plus the fine detail that the photo has
/// and its reduced copy does not, so it looks like the preview and keeps the photo's resolution; where the steps changed nothing the pixels are the photo's own, untouched.
/// Every pixel depends only on its place in the whole photo: parts made one by one meet without a seam.
/// </summary>
public sealed class PhotoEdit : IStripEdit
{
    private const int Block = 16;

    private readonly int _width;
    private readonly int _height;
    private readonly IReadOnlyList<PhotoPatch> _patches;
    private readonly PhotoTone? _tone;
    private readonly bool[] _touched = [];
    private readonly int _blocks;

    public PhotoEdit(int width, int height, IReadOnlyList<PhotoPatch> patches, PhotoTone? tone)
    {
        (_width, _height, _patches, _tone) = (width, height, patches, tone);
        if (tone is null)
        {
            return;
        }

        var (gw, gh) = (tone.Before.Width, tone.Before.Height);
        if (tone.After.Width != gw || tone.After.Height != gh)
        {
            throw new ArgumentException("The two pictures of a step have different sizes.", nameof(tone));
        }

        _blocks = (gw + Block - 1) / Block;
        var rows = (gh + Block - 1) / Block;
        var changed = new bool[_blocks * rows];
        var before = MemoryMarshal.Cast<byte, uint>(tone.Before.Rgba.AsSpan());
        var after = MemoryMarshal.Cast<byte, uint>(tone.After.Rgba.AsSpan());
        for (var i = 0; i < before.Length; i++)
        {
            if (before[i] != after[i])
            {
                changed[(i / gw / Block * _blocks) + (i % gw / Block)] = true;
            }
        }

        // a block also feels its neighbours: the enlarged picture is interpolated
        _touched = new bool[changed.Length];
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < _blocks; x++)
            {
                for (var j = Math.Max(0, y - 1); j <= Math.Min(rows - 1, y + 1); j++)
                {
                    for (var i = Math.Max(0, x - 1); i <= Math.Min(_blocks - 1, x + 1); i++)
                    {
                        _touched[(y * _blocks) + x] |= tone.Keep != 1 || tone.Grey || changed[(j * _blocks) + i];
                    }
                }
            }
        }
    }

    /// <summary>The places the steps over the whole photo changed, in pixels of the photo: squares of the size of <see cref="PhotoTiles"/>.</summary>
    public IEnumerable<PixelRect> Tinted()
    {
        if (_tone is not { } tone)
        {
            yield break;
        }

        for (var y = 0; y < _height; y += PhotoTiles.Side)
        {
            for (var x = 0; x < _width; x += PhotoTiles.Side)
            {
                var x0 = Math.Max(0, (int)((long)x * tone.Before.Width / _width / Block));
                var y0 = Math.Max(0, (int)((long)y * tone.Before.Height / _height / Block));
                var x1 = Math.Min(_blocks - 1, (int)((long)(x + PhotoTiles.Side) * tone.Before.Width / _width / Block));
                var y1 = Math.Min((_touched.Length / _blocks) - 1, (int)((long)(y + PhotoTiles.Side) * tone.Before.Height / _height / Block));
                var any = false;
                for (var j = y0; j <= y1 && !any; j++)
                {
                    any = _touched.AsSpan((j * _blocks) + x0, x1 - x0 + 1).Contains(true);
                }

                if (any)
                {
                    yield return new PixelRect(x, y, PhotoTiles.Side, PhotoTiles.Side).Intersect(new PixelRect(0, 0, _width, _height));
                }
            }
        }
    }

    /// <summary>One pass over a photo: the patches it has open belong to that pass, so several passes can use the same edit at once.</summary>
    public IStripEdit Pass() => new Open(this);

    public void Apply(PhotoStrip strip, CancellationToken ct) => Pass().Apply(strip, ct);

    private sealed class Open(PhotoEdit edit) : IStripEdit
    {
        private readonly Dictionary<PhotoPatch, PhotoPixels> _read = [];

        public void Apply(PhotoStrip strip, CancellationToken ct)
        {
            edit.Paint(strip, _read);
            ct.ThrowIfCancellationRequested();
            edit.Tint(strip, ct);
        }
    }

    private void Paint(PhotoStrip strip, Dictionary<PhotoPatch, PhotoPixels> read)
    {
        var here = new PixelRect(0, strip.FirstRow, strip.FileWidth, strip.Rows);
        foreach (var patch in _patches)
        {
            var place = strip.Map.ToFile(patch.Area);
            var file = place.Intersect(here);
            if (file.Empty)
            {
                read.Remove(patch);
                continue;
            }

            if (!read.TryGetValue(patch, out var pixels))
            {
                read[patch] = pixels = PhotoStream.Read(patch.Path, new PixelRect(0, 0, patch.Area.W, patch.Area.H), patch.Area.W, patch.Area.H);
            }

            var from = MemoryMarshal.Cast<byte, uint>(pixels.Rgba.AsSpan());
            var to = MemoryMarshal.Cast<byte, uint>(strip.Rgba.AsSpan());
            for (var row = file.Y; row < file.Bottom; row++)
            {
                for (var column = file.X; column < file.Right; column++)
                {
                    var (x, y) = strip.Map.Upright(column, row);
                    to[((row - strip.FirstRow) * strip.FileWidth) + column] = from[((y - patch.Area.Y) * patch.Area.W) + x - patch.Area.X];
                }
            }
        }
    }

    private void Tint(PhotoStrip strip, CancellationToken ct)
    {
        if (_tone is not { } tone)
        {
            return;
        }

        var (gw, gh) = (tone.Before.Width, tone.Before.Height);
        var kx = (float)gw / _width;
        var ky = (float)gh / _height;
        var map = strip.Map;
        Parallel.For(0, strip.Rows, new ParallelOptions { MaxDegreeOfParallelism = PhotoStream.Threads, CancellationToken = ct }, r =>
        {
            var row = strip.FirstRow + r;
            Span<float> b = stackalloc float[3];
            Span<float> a = stackalloc float[3];
            var pixels = strip.Rgba.AsSpan(r * strip.FileWidth * 4, strip.FileWidth * 4);
            for (var column = 0; column < strip.FileWidth; column++)
            {
                var (x, y) = map.Upright(column, row);
                var fx = Math.Clamp(((x + 0.5f) * kx) - 0.5f, 0, gw - 1);
                var fy = Math.Clamp(((y + 0.5f) * ky) - 0.5f, 0, gh - 1);
                var x0 = (int)fx;
                var y0 = (int)fy;
                if (!_touched[(y0 / Block * _blocks) + (x0 / Block)])
                {
                    continue;
                }

                var wx = fx - x0;
                var wy = fy - y0;
                var right = x0 + 1 < gw ? 4 : 0;
                var down = y0 + 1 < gh ? gw * 4 : 0;
                var i = ((y0 * gw) + x0) * 4;
                Enlarge(tone.Before.Rgba, i, right, down, wx, wy, b);
                Enlarge(tone.After.Rgba, i, right, down, wx, wy, a);
                var keep = tone.Keep;
                if (tone.Wiped is { } wiped)
                {
                    var j = (y0 * gw) + x0;
                    var top = (wiped[j] * (1 - wx)) + (wiped[j + (right / 4)] * wx);
                    var bottom = (wiped[j + (down / 4)] * (1 - wx)) + (wiped[j + (down / 4) + (right / 4)] * wx);
                    keep *= 1 - Math.Min(1, (top * (1 - wy)) + (bottom * wy));
                }

                var at = column * 4;
                if (tone.Grey)
                {
                    var light = Luma(pixels[at], pixels[at + 1], pixels[at + 2]) - Luma(b[0], b[1], b[2]);
                    for (var c = 0; c < 3; c++)
                    {
                        pixels[at + c] = Byte(a[c] + (keep * light));
                    }
                }
                else
                {
                    for (var c = 0; c < 3; c++)
                    {
                        pixels[at + c] = Byte(a[c] + (keep * (pixels[at + c] - b[c])));
                    }
                }
            }
        });
    }

    private static float Luma(float r, float g, float b) => (0.299f * r) + (0.587f * g) + (0.114f * b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Byte(float v) => (byte)Math.Clamp(v + 0.5f, 0f, 255f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Enlarge(byte[] rgba, int i, int right, int down, float wx, float wy, Span<float> into)
    {
        for (var c = 0; c < 3; c++)
        {
            var top = (rgba[i + c] * (1 - wx)) + (rgba[i + right + c] * wx);
            var bottom = (rgba[i + down + c] * (1 - wx)) + (rgba[i + down + right + c] * wx);
            into[c] = (top * (1 - wy)) + (bottom * wy);
        }
    }
}
