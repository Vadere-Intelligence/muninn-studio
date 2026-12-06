using System.Reflection;
using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>The fonts of the book, embedded in this assembly (OFL, see Fonts/README.txt) and embedded in turn in every PDF made with them.</summary>
public static class BookFonts
{
    private static readonly Dictionary<string, SKTypeface> Cache = new();

    public static SKTypeface Get(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var assembly = typeof(BookFonts).Assembly;
            var resource = $"photobook/fonts/{name}.ttf";
            using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException($"Font {name} is missing from the assembly.");
            using var data = SKData.Create(stream);
            var face = SKTypeface.FromData(data) ?? throw new InvalidOperationException($"Font {name} cannot be read.");
            Cache[name] = face;
            return face;
        }
    }
}
