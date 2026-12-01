using Muninn.Core.Model;
using System.Globalization;

namespace Muninn.Core.Directing;

/// <summary>Spanish text of the opening slide: the town (most frequent place of the film) and the date (real capture dates only).</summary>
public static class IntroText
{
    private static readonly string[] Months =
    {
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    };

    /// <summary>
    /// Place line from the places of the selected media, in film order. The most frequent town wins when it has half or more
    /// (ties go to the earliest). Without a majority: exactly two towns "A · B", else the region when it has a majority, else the two
    /// main towns when together they cover 60 %, else the most frequent town. Null when no media has a place.
    /// </summary>
    public static string? Place(IReadOnlyList<PlaceInfo> places)
    {
        if (places.Count == 0)
        {
            return null;
        }

        var towns = Group(places, p => $"{p.Name}|{p.Region}|{p.Country}", p => p.Name);
        var total = places.Count;
        var top = towns[0];
        if (top.Count * 2 >= total && !(towns.Count == 2 && towns[0].Count == towns[1].Count))
        {
            return top.Label;
        }

        if (towns.Count == 2)
        {
            return $"{towns[0].Label} · {towns[1].Label}";
        }

        var regions = Group(places.Where(p => !string.IsNullOrEmpty(p.Region)).ToList(), p => $"{p.Region}|{p.Country}", p => p.Region!);
        if (regions.Count > 0 && regions[0].Count * 2 > total)
        {
            return regions[0].Label;
        }

        if (towns.Count >= 2 && (towns[0].Count + towns[1].Count) * 10 >= total * 6)
        {
            var pair = new[] { towns[0], towns[1] }.OrderBy(t => t.First).ToList();
            return $"{pair[0].Label} · {pair[1].Label}";
        }

        return top.Label;
    }

    /// <summary>Default name of a film, built from its opening slide ("Maracaibo · 2006–2026"). Null when the slide has no text. The one source of truth: the app builds the same string from the edited slide.</summary>
    public static string? Title(Intro? intro)
    {
        if (intro is not { Enabled: true })
        {
            return null;
        }

        var parts = new[] { intro.Place, intro.Date }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private sealed record Counted(string Label, int Count, int First);

    /// <summary>Groups by key, most frequent first, ties by first appearance.</summary>
    private static List<Counted> Group(IReadOnlyList<PlaceInfo> places, Func<PlaceInfo, string> key, Func<PlaceInfo, string> label)
    {
        var groups = new Dictionary<string, (string Label, int Count, int First)>(StringComparer.Ordinal);
        for (var i = 0; i < places.Count; i++)
        {
            var k = key(places[i]);
            groups[k] = groups.TryGetValue(k, out var g) ? (g.Label, g.Count + 1, g.First) : (label(places[i]), 1, i);
        }

        return groups.Values.Select(g => new Counted(g.Label, g.Count, g.First)).OrderByDescending(g => g.Count).ThenBy(g => g.First).ToList();
    }

    /// <summary>
    /// "1 de diciembre de 2026", "12–15 de agosto de 2025", "28 de julio – 3 de agosto de 2025". Across years: both days when
    /// they are at most 45 days apart, month and year up to two years, plain years beyond ("2006–2020"). Null without dates.
    /// </summary>
    public static string? Date(IReadOnlyList<DateTime> days)
    {
        if (days.Count == 0)
        {
            return null;
        }

        var first = days.Min().Date;
        var last = days.Max().Date;
        var inv = CultureInfo.InvariantCulture;
        if (first == last)
        {
            return Full(first);
        }

        if (first.Year == last.Year && first.Month == last.Month)
        {
            return $"{first.Day.ToString(inv)}–{last.Day.ToString(inv)} de {Months[first.Month - 1]} de {first.Year.ToString(inv)}";
        }

        if (first.Year == last.Year)
        {
            return $"{first.Day.ToString(inv)} de {Months[first.Month - 1]} – {Full(last)}";
        }

        if ((last - first).TotalDays <= 45)
        {
            return $"{Full(first)} – {Full(last)}";
        }

        var months = ((last.Year - first.Year) * 12) + last.Month - first.Month;
        if (months <= 24)
        {
            return $"{Months[first.Month - 1]} de {first.Year.ToString(inv)} – {Months[last.Month - 1]} de {last.Year.ToString(inv)}";
        }

        return $"{first.Year.ToString(inv)}–{last.Year.ToString(inv)}";
    }

    private static string Full(DateTime d)
    {
        return $"{d.Day.ToString(CultureInfo.InvariantCulture)} de {Months[d.Month - 1]} de {d.Year.ToString(CultureInfo.InvariantCulture)}";
    }
}
