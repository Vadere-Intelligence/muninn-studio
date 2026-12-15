using System.Runtime.InteropServices;

namespace Muninn.Core.Media.Full;

/// <summary>The places of a photo that are being worked on, at its own size: only the squares asked for are in memory.</summary>
public sealed class PhotoTiles(int width, int height) : IStripSink
{
    public const int Side = 1024;

    private readonly Dictionary<(int X, int Y), uint[]> _tiles = [];
    private readonly Dictionary<(int X, int Y), (int X0, int Y0, int X1, int Y1)> _written = [];
    private HashSet<(int X, int Y)> _wanted = [];

    public int Width => width;

    public int Height => height;

    /// <summary>Squares in memory.</summary>
    public int Count => _tiles.Count;

    /// <summary>The squares a rectangle touches.</summary>
    public static IEnumerable<PixelRect> Squares(PixelRect area, int width, int height)
    {
        for (var y = area.Y / Side; y <= (area.Bottom - 1) / Side; y++)
        {
            for (var x = area.X / Side; x <= (area.Right - 1) / Side; x++)
            {
                yield return new PixelRect(x * Side, y * Side, Side, Side).Intersect(new PixelRect(0, 0, width, height));
            }
        }
    }

    /// <summary>Asks for the squares under a rectangle; <see cref="Load"/> reads them.</summary>
    public void Need(PixelRect area)
    {
        area = area.Intersect(new PixelRect(0, 0, width, height));
        if (area.Empty)
        {
            return;
        }

        for (var y = area.Y / Side; y <= (area.Bottom - 1) / Side; y++)
        {
            for (var x = area.X / Side; x <= (area.Right - 1) / Side; x++)
            {
                if (!_tiles.ContainsKey((x, y)))
                {
                    _wanted.Add((x, y));
                }
            }
        }
    }

    /// <summary>Reads every square asked for in one pass over the file.</summary>
    public void Load(string path, IStripEdit? edit, CancellationToken ct)
    {
        if (_wanted.Count == 0)
        {
            return;
        }

        foreach (var t in _wanted)
        {
            _tiles[t] = new uint[Side * Side];
        }

        PhotoStream.Run(path, [this], edit, 0, ct);
        _wanted = [];
    }

    private PixelRect Area((int X, int Y) t) => new PixelRect(t.X * Side, t.Y * Side, Side, Side).Intersect(new PixelRect(0, 0, width, height));

    PixelRect IStripSink.Wants(StripMap map, int fileWidth, int fileHeight)
    {
        var rects = _wanted.Select(t => map.ToFile(Area(t))).ToList();
        var x = rects.Min(r => r.X);
        var y = rects.Min(r => r.Y);
        return new PixelRect(x, y, rects.Max(r => r.Right) - x, rects.Max(r => r.Bottom) - y);
    }

    void IStripSink.Take(PhotoStrip strip, CancellationToken ct)
    {
        foreach (var t in _wanted)
        {
            var file = strip.Map.ToFile(Area(t)).Intersect(new PixelRect(0, strip.FirstRow, strip.FileWidth, strip.Rows));
            if (file.Empty)
            {
                continue;
            }

            var tile = _tiles[t];
            var pixels = MemoryMarshal.Cast<byte, uint>(strip.Rgba.AsSpan());
            for (var row = file.Y; row < file.Bottom; row++)
            {
                var from = (row - strip.FirstRow) * strip.FileWidth;
                for (var column = file.X; column < file.Right; column++)
                {
                    var (x, y) = strip.Map.Upright(column, row);
                    tile[((y - (t.Y * Side)) * Side) + x - (t.X * Side)] = pixels[from + column];
                }
            }
        }
    }

    /// <summary>The pixel (R in the low byte, then G and B), or null when it is outside the photo or its square was not asked for.</summary>
    public uint? Get(int x, int y)
    {
        return x >= 0 && y >= 0 && x < width && y < height && _tiles.TryGetValue((x / Side, y / Side), out var tile) ? tile[((y % Side) * Side) + (x % Side)] : null;
    }

    /// <summary>Copies pixels back over <paramref name="area"/>: those whose <paramref name="changed"/> is true. One writer at a time.</summary>
    public void Put(PixelRect area, uint[] pixels, bool[] changed)
    {
        for (var y = Math.Max(0, area.Y); y < Math.Min(height, area.Bottom); y++)
        {
            for (var x = Math.Max(0, area.X); x < Math.Min(width, area.Right); x++)
            {
                var i = ((y - area.Y) * area.W) + x - area.X;
                var key = (x / Side, y / Side);
                if (!changed[i] || !_tiles.TryGetValue(key, out var tile))
                {
                    continue;
                }

                tile[((y % Side) * Side) + (x % Side)] = pixels[i];
                _written[key] = _written.TryGetValue(key, out var w) ? (Math.Min(w.X0, x), Math.Min(w.Y0, y), Math.Max(w.X1, x), Math.Max(w.Y1, y)) : (x, y, x, y);
            }
        }
    }

    /// <summary>Counts a whole rectangle as changed (one square, loaded with its changes already made).</summary>
    public void Mark(PixelRect area) => _written[(area.X / Side, area.Y / Side)] = (area.X, area.Y, area.Right - 1, area.Bottom - 1);

    /// <summary>The changed places, at most one per square, with their finished pixels.</summary>
    public IEnumerable<(PixelRect Area, PhotoPixels Pixels)> Written()
    {
        foreach (var (key, w) in _written.OrderBy(e => e.Key.Y).ThenBy(e => e.Key.X))
        {
            var area = new PixelRect(w.X0, w.Y0, w.X1 - w.X0 + 1, w.Y1 - w.Y0 + 1);
            var rgba = new byte[area.W * area.H * 4];
            var to = MemoryMarshal.Cast<byte, uint>(rgba.AsSpan());
            for (var y = 0; y < area.H; y++)
            {
                _tiles[key].AsSpan((((area.Y + y) % Side) * Side) + (area.X % Side), area.W).CopyTo(to[(y * area.W)..]);
            }

            yield return (area, new PhotoPixels(area.W, area.H, rgba));
        }
    }
}
