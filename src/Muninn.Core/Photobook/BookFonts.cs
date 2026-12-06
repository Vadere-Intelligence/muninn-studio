using System.Reflection;
using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>The fonts of the book, embedded in this assembly (OFL, see Fonts/README.txt) and embedded in turn in every PDF made with them.</summary>
public static class BookFonts
{
    private static readonly Dictionary<string, SKTypeface> Cache = new();

    /// <summary>The font name of a cover title face: <c>Cover:playfair:Bold</c> (Regular, Bold or Italic), drawn with the embedded cover fonts.</summary>
    public static string Cover(string id, string weight)
    {
        return $"Cover:{id}:{weight}";
    }

    public static SKTypeface Get(string name)
    {
        if (name.StartsWith("Cover:", StringComparison.Ordinal))
        {
            var parts = name.Split(':');
            var id = parts.Length > 1 ? parts[1] : "jakarta";
            return (parts.Length > 2 ? parts[2] : "Regular") switch
            {
                "Bold" => Muninn.Core.Covers.CoverFonts.Bold(id),
                "Italic" => Muninn.Core.Covers.CoverFonts.Italic(id),
                _ => Muninn.Core.Covers.CoverFonts.Regular(id),
            };
        }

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
