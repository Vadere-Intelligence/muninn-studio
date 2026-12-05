namespace Muninn.Core.Directing.Suggest;

/// <summary>
/// What the local analysis knows about one photo, for naming things: a short English description (Florence-2, may be empty), the Spanish names of its
/// CLIP tags (most relevant first), capture time, place and number of faces. Id is whatever the caller uses to find the photo again (clip id or path).
/// </summary>
public sealed record SuggestPhoto(string Id, string? Caption, IReadOnlyList<string> Tags, DateTimeOffset? TakenAt, PlaceInfo? Place, double? Lat, double? Lon, int Faces);

/// <summary>One proposed text and the template family it came from (so "Otra sugerencia" can vary the style).</summary>
public sealed record TextSuggestion(string Text, string Template);

public enum SuggestKind
{
    Film,
    Chapter,
    Photo,
}

/// <summary>Words that make a title sound like an advert or like a machine wrote it. No suggestion contains one.</summary>
public static class BannedWords
{
    private static readonly string[] Stems =
    {
        "inolvidable", "mágic", "magia", "momentos únicos", "momento único", "especial", "increíble", "maravillos", "ensueño", "paraíso",
        "para siempre", "huella", "recuerdos", "aventura", "experiencia", "descubre", "disfruta", "rincón de ensueño", "eterno", "sueño",
        "unforgettable", "magic", "amazing", "incredible", "paradise", "special moments", "forever", "memories", "adventure", "experience", "discover", "enjoy", "dream", "eternal",
    };

    public static bool Contains(string text)
    {
        var lower = text.ToLowerInvariant();
        return Stems.Any(s => lower.Contains(s, StringComparison.Ordinal));
    }
}
