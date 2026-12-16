using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Muninn.Core.Media.Full;

/// <summary>
/// A part of the photo at a size of its own, made while the rows go by: a Lanczos filter as wide as the reduction (no jagged edges, no moiré), or a plain copy at
/// the photo's own size. Only the output and a few of its rows are in memory.
/// </summary>
public sealed class PartSink : IStripSink
{
    private const double Lobes = 3;

    private readonly PixelRect _area;
    private readonly int _photoWidth;
    private readonly int _photoHeight;
    private readonly int _width;
    private readonly int _height;

    private StripMap _map;
    private int _outW;
    private int _outH;
    private byte[] _out = [];
    private bool _copy;
    private PixelRect _rect;
    private (int Start, float[] Weights)[] _columns = [];
    private (int Start, float[] Weights)[] _rows = [];
    private readonly SortedDictionary<int, float[]> _open = [];
    private readonly Stack<float[]> _free = new();

    // reused by every strip: an array for each row would be hundreds of megabytes for the collector to clear while the photo goes by
    private float[][] _narrow = [];
    private readonly ConcurrentBag<Vector128<float>[]> _wide = [];
    private int _next;

    /// <param name="area">The part, in pixels of the upright photo.</param>
    public PartSink(PixelRect area, int photoWidth, int photoHeight, int width, int height)
    {
        (_area, _photoWidth, _photoHeight, _width, _height) = (area, photoWidth, photoHeight, width, height);
    }

    public PixelRect Wants(StripMap map, int fileWidth, int fileHeight)
    {
        _map = map;
        (_outW, _outH) = map.Turned ? (_height, _width) : (_width, _height);
        _out = new byte[checked(_outW * _outH * 4)];
        // Where the part is in the file: whole pixels when the file is the photo itself, fractions when the decoder has halved it.
        var upright = map.Turned ? (W: fileHeight, H: fileWidth) : (W: fileWidth, H: fileHeight);
        var kx = (double)upright.W / _photoWidth;
        var ky = (double)upright.H / _photoHeight;
        var (x, y, w, h) = (_area.X * kx, _area.Y * ky, _area.W * kx, _area.H * ky);
        // Continuous edges follow the same turn as the pixels: an edge e of a mirrored axis is at size - e.
        (double X, double Y, double W, double H) r = map.Turned
            ? (map.Ay > 0 ? y : upright.H - y - h, map.Bx > 0 ? x : upright.W - x - w, h, w)
            : (map.Ax > 0 ? x : upright.W - x - w, map.By > 0 ? y : upright.H - y - h, w, h);
        _copy = kx == 1 && ky == 1 && _area.W == _width && _area.H == _height;
        if (_copy)
        {
            _rect = new PixelRect((int)Math.Round(r.X), (int)Math.Round(r.Y), _outW, _outH);
            return _rect;
        }

        _columns = Filter(r.X, r.W, _outW, fileWidth);
        _rows = Filter(r.Y, r.H, _outH, fileHeight);
        var x0 = _columns.Min(c => c.Start);
        var y0 = _rows.Min(c => c.Start);
        _rect = new PixelRect(x0, y0, _columns.Max(c => c.Start + c.Weights.Length) - x0, _rows.Max(c => c.Start + c.Weights.Length) - y0);
        return _rect;
    }

    /// <summary>For each output pixel, the input pixels under its filter and how much each one counts (they add up to 1).</summary>
    internal static (int Start, float[] Weights)[] Filter(double from, double length, int count, int limit)
    {
        var ratio = length / count;
        var stretch = Math.Max(1, ratio);
        var result = new (int, float[])[count];
        for (var i = 0; i < count; i++)
        {
            var centre = from + ((i + 0.5) * ratio);
            var a = Math.Clamp((int)Math.Floor(centre - (Lobes * stretch)), 0, limit - 1);
            var b = Math.Clamp((int)Math.Ceiling(centre + (Lobes * stretch)), a + 1, limit);
            var weights = new double[b - a];
            double sum = 0;
            for (var k = a; k < b; k++)
            {
                sum += weights[k - a] = Lanczos((k + 0.5 - centre) / stretch);
            }

            result[i] = (a, Array.ConvertAll(weights, v => (float)(v / sum)));
        }

        return result;
    }

    private static double Lanczos(double t)
    {
        t = Math.Abs(t);
        if (t < 1e-9)
        {
            return 1;
        }

        if (t >= Lobes)
        {
            return 0;
        }

        var p = Math.PI * t;
        return Lobes * Math.Sin(p) * Math.Sin(p / Lobes) / (p * p);
    }

    public void Take(PhotoStrip strip, CancellationToken ct)
    {
        var from = Math.Max(strip.FirstRow, _rect.Y);
        var to = Math.Min(strip.FirstRow + strip.Rows, _rect.Bottom);
        if (from >= to)
        {
            return;
        }

        var stride = strip.FileWidth * 4;
        if (_copy)
        {
            for (var y = from; y < to; y++)
            {
                Buffer.BlockCopy(strip.Rgba, ((y - strip.FirstRow) * stride) + (_rect.X * 4), _out, (y - _rect.Y) * _outW * 4, _outW * 4);
            }

            return;
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = PhotoStream.Threads, CancellationToken = ct };
        if (_narrow.Length < to - from)
        {
            _narrow = Enumerable.Range(0, to - from).Select(_ => new float[_outW * 4]).ToArray();
        }

        var narrow = _narrow;
        Parallel.For(from, to, options, () => _wide.TryTake(out var kept) ? kept : new Vector128<float>[_rect.W], (y, _, wide) =>
        {
            Across(strip.Rgba.AsSpan((y - strip.FirstRow) * stride, stride), wide, narrow[y - from]);
            return wide;
        }, _wide.Add);

        while (_next < _outH && _rows[_next].Start < to)
        {
            var fresh = _free.Count > 0 ? _free.Pop() : new float[_outW * 4];
            Array.Clear(fresh);
            _open[_next++] = fresh;
        }

        Parallel.ForEach(_open, options, entry =>
        {
            var (start, weights) = _rows[entry.Key];
            for (var y = Math.Max(from, start); y < Math.Min(to, start + weights.Length); y++)
            {
                Add(narrow[y - from], weights[y - start], entry.Value);
            }
        });

        foreach (var (j, sum) in _open.Where(e => _rows[e.Key].Start + _rows[e.Key].Weights.Length <= to).ToList())
        {
            Finish(j, sum);
            _open.Remove(j);
            _free.Push(sum);
        }
    }

    // compiled at its best from the first call: the first photo of a session would otherwise be reduced with slow code
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Across(ReadOnlySpan<byte> row, Vector128<float>[] pixels, float[] result)
    {
        var first = _rect.X;
        var packed = MemoryMarshal.Cast<byte, uint>(row).Slice(first, pixels.Length);
        for (var i = 0; i < packed.Length; i++)
        {
            pixels[i] = Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(packed[i]).AsByte())).AsInt32());
        }

        var target = MemoryMarshal.Cast<float, Vector128<float>>(result.AsSpan());
        for (var x = 0; x < _columns.Length; x++)
        {
            var (start, weights) = _columns[x];
            var sum = Vector128<float>.Zero;
            var under = pixels.AsSpan(start - first, weights.Length);
            for (var k = 0; k < weights.Length; k++)
            {
                sum += under[k] * weights[k];
            }

            target[x] = sum;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Add(float[] row, float weight, float[] sum)
    {
        var a = MemoryMarshal.Cast<float, Vector<float>>(row);
        var b = MemoryMarshal.Cast<float, Vector<float>>(sum.AsSpan());
        for (var i = 0; i < a.Length; i++)
        {
            b[i] += a[i] * weight;
        }

        for (var i = a.Length * Vector<float>.Count; i < row.Length; i++)
        {
            sum[i] += row[i] * weight;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Finish(int j, float[] sum)
    {
        var at = j * _outW * 4;
        for (var i = 0; i < sum.Length; i += 4)
        {
            _out[at + i] = Byte(sum[i]);
            _out[at + i + 1] = Byte(sum[i + 1]);
            _out[at + i + 2] = Byte(sum[i + 2]);
            _out[at + i + 3] = 255;
        }
    }

    private static byte Byte(float v) => (byte)Math.Clamp(v + 0.5f, 0f, 255f);

    /// <summary>The part, upright. The buffer is handed over: call it once.</summary>
    public PhotoPixels Result()
    {
        foreach (var (j, sum) in _open)
        {
            Finish(j, sum);
        }

        _open.Clear();
        var made = _out;
        _out = [];
        // the photo's own turn, on the finished part
        var turn = _map with { Cx = _map.Ax + _map.Bx > 0 ? 0 : _width - 1, Cy = _map.Ay + _map.By > 0 ? 0 : _height - 1 };
        if (turn == new StripMap(1, 0, 0, 0, 1, 0))
        {
            return new PhotoPixels(_width, _height, made);
        }

        var upright = new byte[made.Length];
        Parallel.For(0, _outH, new ParallelOptions { MaxDegreeOfParallelism = PhotoStream.Threads }, row =>
        {
            var from = MemoryMarshal.Cast<byte, uint>(made.AsSpan());
            var to = MemoryMarshal.Cast<byte, uint>(upright.AsSpan());
            for (var column = 0; column < _outW; column++)
            {
                var (x, y) = turn.Upright(column, row);
                to[(y * _width) + x] = from[(row * _outW) + column];
            }
        });
        return new PhotoPixels(_width, _height, upright);
    }
}
