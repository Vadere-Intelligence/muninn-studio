using System.Collections.Concurrent;
using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Looks;

/// <summary>Reader of Adobe/Resolve <c>.cube</c> 3D LUTs, turned into the plan's 16-bit cube.</summary>
public static class CubeLut
{
    public const int MaxSize = 65;

    public sealed record Parsed(string? Title, int Size, float[] Rgb);

    /// <summary>Parses the text of a .cube file. Throws <see cref="FormatException"/> with a message that says what is wrong.</summary>
    public static Parsed Parse(string text)
    {
        string? title = null;
        var size = 0;
        float[] min = { 0, 0, 0 };
        float[] max = { 1, 1, 1 };
        var values = new List<float>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var hash = line.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0)
            {
                line = line[..hash].Trim();
            }

            if (line.Length == 0)
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var key = parts[0].ToUpperInvariant();
            switch (key)
            {
                case "TITLE":
                    title = line[5..].Trim().Trim('"');
                    continue;
                case "LUT_3D_SIZE":
                    if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size) || size < 2 || size > MaxSize)
                    {
                        throw new FormatException($"LUT_3D_SIZE must be a number between 2 and {MaxSize}.");
                    }

                    continue;
                case "LUT_1D_SIZE":
                    throw new FormatException("Only 3D LUTs are supported (this file is a 1D LUT).");
                case "DOMAIN_MIN":
                    min = ReadTriple(parts, "DOMAIN_MIN");
                    continue;
                case "DOMAIN_MAX":
                    max = ReadTriple(parts, "DOMAIN_MAX");
                    continue;
                case "LUT_3D_INPUT_RANGE" or "LUT_1D_INPUT_RANGE":
                    continue;
            }

            if (parts.Length != 3 || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                throw new FormatException($"Unexpected line in the LUT: '{line}'.");
            }

            var t = ReadTriple(parts, "data");
            values.AddRange(t);
        }

        if (size == 0)
        {
            throw new FormatException("The file has no LUT_3D_SIZE line.");
        }

        var expected = size * size * size * 3;
        if (values.Count != expected)
        {
            throw new FormatException($"The LUT should have {size * size * size} rows but has {values.Count / 3}.");
        }

        var rgb = new float[expected];
        for (var i = 0; i < expected; i++)
        {
            var c = i % 3;
            var span = Math.Max(1e-6f, max[c] - min[c]);
            rgb[i] = Math.Clamp((values[i] - min[c]) / span, 0f, 1f);
        }

        return new Parsed(title, size, rgb);
    }

    private static float[] ReadTriple(string[] parts, string what)
    {
        var start = parts.Length == 3 ? 0 : 1;
        if (parts.Length - start != 3)
        {
            throw new FormatException($"{what} needs three numbers.");
        }

        var t = new float[3];
        for (var i = 0; i < 3; i++)
        {
            if (!float.TryParse(parts[start + i], NumberStyles.Float, CultureInfo.InvariantCulture, out t[i]))
            {
                throw new FormatException($"{what}: '{parts[start + i]}' is not a number.");
            }
        }

        return t;
    }

    public static PlanLut ToPlanLut(Parsed lut)
    {
        var bytes = new byte[lut.Rgb.Length * 2];
        for (var i = 0; i < lut.Rgb.Length; i++)
        {
            var v = (ushort)Math.Round(Math.Clamp(lut.Rgb[i], 0f, 1f) * 65535f);
            bytes[i * 2] = (byte)(v & 0xFF);
            bytes[(i * 2) + 1] = (byte)(v >> 8);
        }

        return new PlanLut(lut.Size, Convert.ToBase64String(bytes));
    }

    public static PlanLut Load(string path)
    {
        return ToPlanLut(Parse(File.ReadAllText(path)));
    }
}

/// <summary>Adds the 3D LUTs a film's looks name to its render plan (parsed once per file version).</summary>
public static class LutLibrary
{
    private static readonly ConcurrentDictionary<string, PlanLut> Cache = new(StringComparer.Ordinal);

    public static IEnumerable<string> LutPaths(Film film)
    {
        var paths = new List<string?> { film.Look?.Lut };
        paths.AddRange(film.Tracks.Visual.Select(c => c.Look?.Lut));
        return paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).Distinct(StringComparer.Ordinal);
    }

    /// <summary>The plan with the LUTs of the film's looks. Missing or broken files are left out (the look then shows without that LUT).</summary>
    public static RenderPlan Attach(RenderPlan plan, Film film)
    {
        Dictionary<string, PlanLut>? luts = null;
        foreach (var path in LutPaths(film))
        {
            if (TryLoad(path, out var lut))
            {
                luts ??= new Dictionary<string, PlanLut>(StringComparer.Ordinal);
                luts[path] = lut;
            }
        }

        return luts is null ? plan : plan with { Luts = luts };
    }

    public static bool TryLoad(string path, out PlanLut lut)
    {
        lut = null!;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return false;
            }

            var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            lut = Cache.GetOrAdd(key, _ => CubeLut.Load(path));
            return true;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
