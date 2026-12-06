using System.Reflection;
using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>
/// The typefaces of the covers, embedded in the assembly (static instances of the OFL fonts in <c>renderer/fonts</c>; see its LICENSES.md), so a cover looks
/// the same on every machine and the PDF carries them.
/// </summary>
public static class CoverFonts
{
    public sealed record Family(string Id, string Name, string Regular, string? Bold, string? Italic);

    public static IReadOnlyList<Family> All { get; } = new[]
    {
        new Family("jakarta", "Plus Jakarta Sans", "PlusJakartaSans-Regular", "PlusJakartaSans-Bold", null),
        new Family("playfair", "Playfair Display", "PlayfairDisplay-Regular", "PlayfairDisplay-Bold", "PlayfairDisplay-Italic"),
        new Family("bebas", "Bebas Neue", "BebasNeue-Regular", null, null),
        new Family("cinzel", "Cinzel", "Cinzel-Regular", "Cinzel-Bold", null),
        new Family("oswald", "Oswald", "Oswald-Medium", null, null),
        new Family("cormorant", "Cormorant Garamond", "CormorantGaramond-Regular", null, "CormorantGaramond-Italic"),
        new Family("caveat", "Caveat", "Caveat-Regular", null, null),
    };

    private static readonly Dictionary<string, SKTypeface> Cache = new(StringComparer.Ordinal);

    public static Family Find(string? id)
    {
        return All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }

    public static bool Exists(string? id) => All.Any(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));

    public static SKTypeface Regular(string id) => Load(Find(id).Regular);

    public static SKTypeface Bold(string id)
    {
        var f = Find(id);
        return Load(f.Bold ?? f.Regular);
    }

    public static SKTypeface Italic(string id)
    {
        var f = Find(id);
        return Load(f.Italic ?? f.Regular);
    }

    private static SKTypeface Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var assembly = typeof(CoverFonts).Assembly;
            using var stream = assembly.GetManifestResourceStream($"covers/fonts/{name}.ttf") ?? throw new FileNotFoundException($"Cover font {name} is not embedded.");
            using var data = SKData.Create(stream);
            var face = SKTypeface.FromData(data) ?? throw new InvalidDataException($"Cover font {name} cannot be read.");
            Cache[name] = face;
            return face;
        }
    }
}
