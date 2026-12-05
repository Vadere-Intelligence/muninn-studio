namespace Muninn.Core.Model;

/// <summary>
/// The baked selection of an AI mask: a coverage map (0 = outside, 255 = inside) of the upright source picture, <see cref="Width"/> x <see cref="Height"/>
/// (long side 768), kept in the project so the preview, the thumbnails and the export draw exactly the same selection without needing the model.
/// <see cref="Data"/> is base64 of run-length pairs <c>(level, count)</c>: <c>level</c> 0..31 is the coverage quantised to 5 bits (value = round(level * 255 / 31)),
/// <c>count</c> 1..255 the length of the run, in row order.
/// </summary>
public sealed record MaskRaster(int Width, int Height, string Data)
{
    /// <summary>Long side of a baked selection.</summary>
    public const int LongSide = 768;

    public static MaskRaster Encode(byte[] plane, int width, int height)
    {
        if (plane.Length != width * height)
        {
            throw new ArgumentException("The plane does not match its size.", nameof(plane));
        }

        var bytes = new List<byte>();
        var i = 0;
        while (i < plane.Length)
        {
            var level = Level(plane[i]);
            var run = 1;
            while (i + run < plane.Length && run < 255 && Level(plane[i + run]) == level)
            {
                run++;
            }

            bytes.Add(level);
            bytes.Add((byte)run);
            i += run;
        }

        return new MaskRaster(width, height, Convert.ToBase64String(bytes.ToArray()));
    }

    /// <summary>The coverage map, or null when the data does not describe exactly <c>Width x Height</c> pixels.</summary>
    public byte[]? Decode()
    {
        if (Width <= 0 || Height <= 0 || Width * (long)Height > 4_000_000)
        {
            return null;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(Data);
        }
        catch (FormatException)
        {
            return null;
        }

        var plane = new byte[Width * Height];
        var at = 0;
        for (var i = 0; i + 1 < raw.Length; i += 2)
        {
            var value = (byte)Math.Round(Math.Min(31, (int)raw[i]) * 255.0 / 31.0);
            var count = raw[i + 1];
            if (count == 0 || at + count > plane.Length)
            {
                return null;
            }

            Array.Fill(plane, value, at, count);
            at += count;
        }

        return at == plane.Length ? plane : null;
    }

    /// <summary>Share of the picture the selection covers (0..1).</summary>
    public static double Coverage(byte[] plane)
    {
        long sum = 0;
        foreach (var v in plane)
        {
            sum += v;
        }

        return sum / (255.0 * Math.Max(1, plane.Length));
    }

    /// <summary>The size of a baked selection for a picture of <paramref name="aspect"/> (width / height): the long side is <see cref="LongSide"/>.</summary>
    public static (int Width, int Height) SizeFor(double aspect)
    {
        var a = aspect > 0 && double.IsFinite(aspect) ? aspect : 1;
        return a >= 1 ? (LongSide, Math.Max(1, (int)Math.Round(LongSide / a))) : (Math.Max(1, (int)Math.Round(LongSide * a)), LongSide);
    }

    private static byte Level(byte v) => (byte)Math.Round(v * 31.0 / 255.0);
}
