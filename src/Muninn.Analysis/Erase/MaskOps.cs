using System.Globalization;
using System.Text;

namespace Muninn.Analysis.Erase;

/// <summary>Binary masks (one byte per pixel, 1 = inside) and the small image operations the eraser needs on them.</summary>
public static class MaskOps
{
    /// <summary>Run lengths ("outside, inside, outside, ...", starting with outside) separated by commas: a stored mask stays tiny in the project file.</summary>
    public static string Encode(byte[] mask)
    {
        var text = new StringBuilder();
        byte current = 0;
        var run = 0;
        foreach (var v in mask)
        {
            var bit = (byte)(v != 0 ? 1 : 0);
            if (bit == current)
            {
                run++;
                continue;
            }

            text.Append(run.ToString(CultureInfo.InvariantCulture)).Append(',');
            current = bit;
            run = 1;
        }

        text.Append(run.ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    /// <summary>Inverse of <see cref="Encode"/>; runs past the end of the grid are ignored.</summary>
    public static byte[] Decode(string rle, int width, int height)
    {
        var mask = new byte[width * height];
        var pos = 0;
        byte bit = 0;
        foreach (var part in rle.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var run) || run < 0)
            {
                break;
            }

            var end = (int)Math.Min(mask.Length, (long)pos + run);
            if (bit == 1)
            {
                Array.Fill(mask, (byte)1, pos, end - pos);
            }

            pos = end;
            bit ^= 1;
        }

        return mask;
    }

    public static int Count(byte[] mask)
    {
        var n = 0;
        foreach (var v in mask)
        {
            if (v != 0)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>Resizes a mask by smooth interpolation of its 0/1 values and a 0.5 threshold, so edges do not turn into blocks when the grid grows.</summary>
    public static byte[] Resize(byte[] mask, int width, int height, int newWidth, int newHeight)
    {
        if (width == newWidth && height == newHeight)
        {
            return (byte[])mask.Clone();
        }

        var result = new byte[newWidth * newHeight];
        var sx = (float)width / newWidth;
        var sy = (float)height / newHeight;
        if (sx >= 1 || sy >= 1)
        {
            // Shrinking: a pixel is inside when at least half of the source pixels under it are.
            for (var y = 0; y < newHeight; y++)
            {
                var y0 = (int)(y * sy);
                var y1 = Math.Max(y0 + 1, Math.Min(height, (int)MathF.Ceiling((y + 1) * sy)));
                for (var x = 0; x < newWidth; x++)
                {
                    var x0 = (int)(x * sx);
                    var x1 = Math.Max(x0 + 1, Math.Min(width, (int)MathF.Ceiling((x + 1) * sx)));
                    var hits = 0;
                    for (var yy = y0; yy < y1; yy++)
                    {
                        for (var xx = x0; xx < x1; xx++)
                        {
                            hits += mask[(yy * width) + xx] != 0 ? 1 : 0;
                        }
                    }

                    result[(y * newWidth) + x] = hits * 2 >= (y1 - y0) * (x1 - x0) ? (byte)1 : (byte)0;
                }
            }

            return result;
        }

        for (var y = 0; y < newHeight; y++)
        {
            var fy = Math.Clamp(((y + 0.5f) * sy) - 0.5f, 0, height - 1);
            var ya = (int)fy;
            var yb = Math.Min(ya + 1, height - 1);
            var wy = fy - ya;
            for (var x = 0; x < newWidth; x++)
            {
                var fx = Math.Clamp(((x + 0.5f) * sx) - 0.5f, 0, width - 1);
                var xa = (int)fx;
                var xb = Math.Min(xa + 1, width - 1);
                var wx = fx - xa;
                var top = (mask[(ya * width) + xa] * (1 - wx)) + (mask[(ya * width) + xb] * wx);
                var bottom = (mask[(yb * width) + xa] * (1 - wx)) + (mask[(yb * width) + xb] * wx);
                result[(y * newWidth) + x] = ((top * (1 - wy)) + (bottom * wy)) >= 0.5f ? (byte)1 : (byte)0;
            }
        }

        return result;
    }

    /// <summary>
    /// Euclidean distance (pixels) of every pixel to the nearest pixel whose mask value equals <paramref name="target"/> (0 for those pixels themselves).
    /// Exact, linear time (Felzenszwalb and Huttenlocher).
    /// </summary>
    public static float[] Distance(byte[] mask, int width, int height, bool target)
    {
        const float Far = 1e12f;
        var d = new float[width * height];
        for (var i = 0; i < d.Length; i++)
        {
            d[i] = (mask[i] != 0) == target ? 0 : Far;
        }

        var size = Math.Max(width, height);
        var f = new float[size];
        var g = new float[size];
        var v = new int[size];
        var z = new float[size + 1];
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                f[y] = d[(y * width) + x];
            }

            Transform1D(f, g, v, z, height);
            for (var y = 0; y < height; y++)
            {
                d[(y * width) + x] = g[y];
            }
        }

        for (var y = 0; y < height; y++)
        {
            Array.Copy(d, y * width, f, 0, width);
            Transform1D(f, g, v, z, width);
            for (var x = 0; x < width; x++)
            {
                d[(y * width) + x] = MathF.Sqrt(g[x]);
            }
        }

        return d;
    }

    private static void Transform1D(float[] f, float[] d, int[] v, float[] z, int n)
    {
        var k = 0;
        v[0] = 0;
        z[0] = float.NegativeInfinity;
        z[1] = float.PositiveInfinity;
        for (var q = 1; q < n; q++)
        {
            float s;
            while (true)
            {
                var p = v[k];
                s = ((f[q] + (q * (float)q)) - (f[p] + (p * (float)p))) / (2f * (q - p));
                if (s <= z[k] && k > 0)
                {
                    k--;
                    continue;
                }

                break;
            }

            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = float.PositiveInfinity;
        }

        k = 0;
        for (var q = 0; q < n; q++)
        {
            while (z[k + 1] < q)
            {
                k++;
            }

            var p = v[k];
            d[q] = ((q - p) * (float)(q - p)) + f[p];
        }
    }

    /// <summary>Grows the mask by <paramref name="radius"/> pixels (round structuring element). A radius of 0 returns a copy.</summary>
    public static byte[] Dilate(byte[] mask, int width, int height, double radius)
    {
        if (radius <= 0)
        {
            return (byte[])mask.Clone();
        }

        var distance = Distance(mask, width, height, true);
        var result = new byte[mask.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = distance[i] <= radius ? (byte)1 : (byte)0;
        }

        return result;
    }

    /// <summary>
    /// Weight 0..1 of the filled picture over the original: 0 outside the mask (so nothing outside is ever touched), rising smoothly to 1 over
    /// <paramref name="feather"/> pixels inside the mask edge.
    /// </summary>
    public static float[] FeatherAlpha(byte[] mask, int width, int height, double feather)
    {
        var alpha = new float[mask.Length];
        var inside = Distance(mask, width, height, false);
        for (var i = 0; i < alpha.Length; i++)
        {
            if (mask[i] == 0)
            {
                continue;
            }

            var t = feather <= 0 ? 1f : Math.Clamp((inside[i] - 0.5f) / (float)feather, 0f, 1f);
            alpha[i] = t * t * (3f - (2f * t));
        }

        return alpha;
    }

    /// <summary>Bounding box of the inside pixels (inclusive), or null for an empty mask.</summary>
    public static (int X0, int Y0, int X1, int Y1)? Bounds(byte[] mask, int width, int height)
    {
        int x0 = width, y0 = height, x1 = -1, y1 = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (mask[(y * width) + x] == 0)
                {
                    continue;
                }

                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
            }
        }

        return x1 < 0 ? null : (x0, y0, x1, y1);
    }

    /// <summary>Connected components (8 neighbours) of the mask, as one mask per component, biggest first. Components under <paramref name="minPixels"/> are dropped.</summary>
    public static List<byte[]> Components(byte[] mask, int width, int height, int minPixels = 1)
    {
        var label = new int[mask.Length];
        var sizes = new List<int> { 0 };
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (mask[start] == 0 || label[start] != 0)
            {
                continue;
            }

            var id = sizes.Count;
            sizes.Add(0);
            label[start] = id;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                sizes[id]++;
                var px = p % width;
                var py = p / width;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = px + dx;
                        var ny = py + dy;
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                        {
                            continue;
                        }

                        var n = (ny * width) + nx;
                        if (mask[n] != 0 && label[n] == 0)
                        {
                            label[n] = id;
                            stack.Push(n);
                        }
                    }
                }
            }
        }

        var parts = new List<(int Id, int Size)>();
        for (var id = 1; id < sizes.Count; id++)
        {
            if (sizes[id] >= minPixels)
            {
                parts.Add((id, sizes[id]));
            }
        }

        var result = new List<byte[]>();
        foreach (var (id, _) in parts.OrderByDescending(p => p.Size))
        {
            var m = new byte[mask.Length];
            for (var i = 0; i < m.Length; i++)
            {
                if (label[i] == id)
                {
                    m[i] = 1;
                }
            }

            result.Add(m);
        }

        return result;
    }

    /// <summary>Paints a round brush along a polyline (points in pixels) into the mask: <paramref name="value"/> 1 adds, 0 erases.</summary>
    public static void Stroke(byte[] mask, int width, int height, IReadOnlyList<(double X, double Y)> points, double radius, byte value)
    {
        if (points.Count == 0)
        {
            return;
        }

        radius = Math.Max(0.5, radius);
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = i + 1 < points.Count ? points[i + 1] : a;
            var length = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            var steps = Math.Max(1, (int)Math.Ceiling(length / Math.Max(1, radius * 0.5)));
            for (var s = 0; s <= steps; s++)
            {
                var t = (double)s / steps;
                Disc(mask, width, height, a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), radius, value);
            }
        }
    }

    private static void Disc(byte[] mask, int width, int height, double cx, double cy, double radius, byte value)
    {
        var x0 = Math.Max(0, (int)Math.Floor(cx - radius));
        var x1 = Math.Min(width - 1, (int)Math.Ceiling(cx + radius));
        var y0 = Math.Max(0, (int)Math.Floor(cy - radius));
        var y1 = Math.Min(height - 1, (int)Math.Ceiling(cy + radius));
        var r2 = radius * radius;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var dx = x + 0.5 - cx;
                var dy = y + 0.5 - cy;
                if ((dx * dx) + (dy * dy) <= r2)
                {
                    mask[(y * width) + x] = value;
                }
            }
        }
    }
}
