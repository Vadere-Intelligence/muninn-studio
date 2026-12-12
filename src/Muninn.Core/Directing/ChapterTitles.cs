using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>Names a chapter after where and when its photos were taken, the way the chapter captions and the intro say it; what the photos show only as a last resort.</summary>
public static class ChapterTitles
{
    /// <summary>
    /// "Gijón · 12–14 de julio de 2026", only the place, only the date («3 de diciembre de 2016»), the dominant tags when neither is known («Montaña»),
    /// or null when nothing is. An image tag never names a chapter that has a place or a date: «Noche» on a daytime canal reads as a mistake.
    /// </summary>
    public static string? Describe(IReadOnlyList<ChapterMeta> items)
    {
        var place = IntroText.Place(items.Where(i => i.Place is not null).Select(i => i.Place!).ToList());
        var date = IntroText.Date(items.Where(i => i.TakenAt.HasValue).Select(i => i.TakenAt!.Value.Date).ToList());
        if (place is not null && date is not null)
        {
            return $"{place} · {date}";
        }

        return place ?? date ?? TopTags(items);
    }

    private static string? TopTags(IReadOnlyList<ChapterMeta> items)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            for (var rank = 0; rank < Math.Min(2, item.Tags.Count); rank++)
            {
                var tag = item.Tags[rank];
                scores[tag] = scores.GetValueOrDefault(tag) + (rank == 0 ? 2.0 : 1.0);
            }
        }

        var ordered = scores.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        if (ordered.Count == 0)
        {
            return null;
        }

        var names = new List<string> { Capitalize(TagName(ordered[0].Key)) };
        if (ordered.Count > 1 && ordered[1].Value >= ordered[0].Value * 0.6)
        {
            names.Add(TagName(ordered[1].Key).ToLowerInvariant());
        }

        return names.Count == 1 ? names[0] : Loc.T("core.list.and", ("a", names[0]), ("b", names[1]));
    }

    /// <summary>The photo tags are stored with their Spanish names; an English film names its chapters with the English ones.</summary>
    private static readonly Dictionary<string, string> EnglishTags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["playa"] = "beach", ["montaña"] = "mountain", ["ciudad"] = "city", ["comida"] = "food", ["fiesta"] = "party", ["nieve"] = "snow", ["niños"] = "kids",
        ["mascota"] = "pets", ["atardecer"] = "sunset", ["naturaleza"] = "nature", ["paisaje"] = "landscape", ["retrato"] = "portrait", ["grupo de personas"] = "group",
        ["familia"] = "family", ["boda"] = "wedding", ["arquitectura"] = "architecture", ["museo"] = "museum", ["vehículo"] = "vehicle", ["deporte"] = "sport",
        ["noche"] = "night", ["agua"] = "water", ["flores"] = "flowers", ["selfi"] = "selfie", ["interior"] = "indoors", ["captura de pantalla"] = "screenshot",
        ["documento"] = "document",
    };

    internal static string TagName(string spanish)
    {
        return Loc.IsEnglish && EnglishTags.TryGetValue(spanish, out var english) ? english : spanish;
    }

    private static string Capitalize(string s)
    {
        return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }
}
