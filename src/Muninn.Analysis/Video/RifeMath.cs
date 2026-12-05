namespace Muninn.Analysis.Video;

/// <summary>A piece of a frame the network runs on: the part that is kept (core) and the larger part that is read (input, with the overlap).</summary>
public readonly record struct RifeTile(int CoreX, int CoreY, int CoreWidth, int CoreHeight, int InX, int InY, int InWidth, int InHeight);

/// <summary>The arithmetic around the RIFE network that does not need the network: padding, tiles and scene-cut detection.</summary>
public static class RifeMath
{
    /// <summary>RIFE 4.x halves the picture five times, so both sides must be multiples of this.</summary>
    public const int Multiple = 64;

    /// <summary>Largest padded input (pixels) run in one piece on an 8 GB card; bigger frames are cut into tiles.</summary>
    public const long MaxPixels = 2112L * 1216;

    /// <summary>Border read around each tile so the flow near its edges still sees what moves in from the next tile.</summary>
    public const int Overlap = 64;

    /// <summary>Mean absolute difference (0..1, sampled) from which two consecutive frames are a cut, not movement.</summary>
    public const double CutThreshold = 0.16;

    public static int PadTo(int value)
    {
        return ((value + Multiple - 1) / Multiple) * Multiple;
    }

    /// <summary>One tile when the padded frame fits, otherwise a grid of tiles with <see cref="Overlap"/> pixels around each.</summary>
    public static IReadOnlyList<RifeTile> Tiles(int width, int height)
    {
        if ((long)PadTo(width) * PadTo(height) <= MaxPixels)
        {
            return new[] { new RifeTile(0, 0, width, height, 0, 0, width, height) };
        }

        var nx = 1;
        var ny = 1;
        while ((long)PadTo((int)Math.Ceiling(width / (double)nx) + (2 * Overlap)) * PadTo((int)Math.Ceiling(height / (double)ny) + (2 * Overlap)) > MaxPixels)
        {
            if (width / (double)nx >= height / (double)ny)
            {
                nx++;
            }
            else
            {
                ny++;
            }
        }

        var tiles = new List<RifeTile>();
        var tw = (int)Math.Ceiling(width / (double)nx);
        var th = (int)Math.Ceiling(height / (double)ny);
        for (var y = 0; y < height; y += th)
        {
            for (var x = 0; x < width; x += tw)
            {
                var cw = Math.Min(tw, width - x);
                var ch = Math.Min(th, height - y);
                var ix = Math.Max(0, x - Overlap);
                var iy = Math.Max(0, y - Overlap);
                var iw = Math.Min(width, x + cw + Overlap) - ix;
                var ih = Math.Min(height, y + ch + Overlap) - iy;
                tiles.Add(new RifeTile(x, y, cw, ch, ix, iy, iw, ih));
            }
        }

        return tiles;
    }

    /// <summary>Mean absolute difference between two RGB24 frames, sampled on a grid (0 = equal, 1 = black against white).</summary>
    public static double Difference(byte[] a, byte[] b, int width, int height)
    {
        var stepX = Math.Max(1, width / 96);
        var stepY = Math.Max(1, height / 54);
        long sum = 0;
        long count = 0;
        for (var y = 0; y < height; y += stepY)
        {
            for (var x = 0; x < width; x += stepX)
            {
                var o = ((y * width) + x) * 3;
                sum += Math.Abs(a[o] - b[o]) + Math.Abs(a[o + 1] - b[o + 1]) + Math.Abs(a[o + 2] - b[o + 2]);
                count += 3;
            }
        }

        return count == 0 ? 0 : sum / (255.0 * count);
    }

    public static bool IsCut(double difference)
    {
        return difference >= CutThreshold;
    }

    /// <summary>RGB24 region to planar float 0..1 padded (edge replicated) to the size the network needs.</summary>
    public static float[] ToPlanar(byte[] rgb, int width, int height, int x0, int y0, int w, int h, int paddedW, int paddedH)
    {
        var plane = paddedW * paddedH;
        var data = new float[3 * plane];
        for (var y = 0; y < paddedH; y++)
        {
            var sy = y0 + Math.Min(y, h - 1);
            for (var x = 0; x < paddedW; x++)
            {
                var sx = x0 + Math.Min(x, w - 1);
                var s = ((sy * width) + sx) * 3;
                var o = (y * paddedW) + x;
                data[o] = rgb[s] / 255f;
                data[plane + o] = rgb[s + 1] / 255f;
                data[(2 * plane) + o] = rgb[s + 2] / 255f;
            }
        }

        return data;
    }

    public static byte ToByte(float v)
    {
        var scaled = (v * 255f) + 0.5f;
        return scaled <= 0 ? (byte)0 : scaled >= 255 ? (byte)255 : (byte)scaled;
    }
}
