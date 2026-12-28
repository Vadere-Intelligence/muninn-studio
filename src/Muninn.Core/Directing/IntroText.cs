using Muninn.Core.Model;
using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>Spanish text of the opening slide: the town (most frequent place of the film) and the date (real capture dates only).</summary>
public static partial class IntroText
{
    private static readonly string[] MonthsEs =
    {
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    };

    private static readonly string[] MonthsEn =
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December",
    };

    private static string[] Months => Loc.IsEnglish ? MonthsEn : MonthsEs;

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

    /// <summary>A place with its GPS and capture time, to tell a trip with a route from a stay.</summary>
    public sealed record Located(PlaceInfo Place, double? Lat, double? Lon, DateTimeOffset? TakenAt = null);

    /// <summary>The places of the film are further apart than this: it is a trip with a route, not a stay.</summary>
    public const double RouteKm = 150;

    private static Dictionary<string, string> Countries => Loc.IsEnglish ? CountriesEn : CountriesEs;

    private static readonly Dictionary<string, string> CountriesEn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ES"] = "Spain", ["PT"] = "Portugal", ["FR"] = "France", ["IT"] = "Italy", ["DE"] = "Germany", ["GB"] = "United Kingdom", ["UK"] = "United Kingdom",
        ["US"] = "United States", ["MX"] = "Mexico", ["AR"] = "Argentina", ["CO"] = "Colombia", ["VE"] = "Venezuela", ["CL"] = "Chile", ["PE"] = "Peru",
        ["NL"] = "Netherlands", ["BE"] = "Belgium", ["CH"] = "Switzerland", ["AT"] = "Austria", ["GR"] = "Greece", ["MA"] = "Morocco", ["JP"] = "Japan",
        ["IE"] = "Ireland", ["CZ"] = "Czechia", ["PL"] = "Poland", ["HR"] = "Croatia", ["TR"] = "Turkey", ["BR"] = "Brazil", ["CU"] = "Cuba",
    };

    private static readonly Dictionary<string, string> CountriesEs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ES"] = "España", ["PT"] = "Portugal", ["FR"] = "Francia", ["IT"] = "Italia", ["DE"] = "Alemania", ["GB"] = "Reino Unido", ["UK"] = "Reino Unido",
        ["US"] = "Estados Unidos", ["MX"] = "México", ["AR"] = "Argentina", ["CO"] = "Colombia", ["VE"] = "Venezuela", ["CL"] = "Chile", ["PE"] = "Perú",
        ["NL"] = "Países Bajos", ["BE"] = "Bélgica", ["CH"] = "Suiza", ["AT"] = "Austria", ["GR"] = "Grecia", ["MA"] = "Marruecos", ["JP"] = "Japón",
        ["IE"] = "Irlanda", ["CZ"] = "Chequia", ["PL"] = "Polonia", ["HR"] = "Croacia", ["TR"] = "Turquía", ["BR"] = "Brasil", ["CU"] = "Cuba",
    };

    /// <summary>Name of a country (in the current language) from its ISO code, or null when it is not in the short list.</summary>
    public static string? CountryName(string code)
    {
        return Countries.TryGetValue(code, out var name) ? name : null;
    }

    /// <summary>The names of a country in all the languages of Muninn (none when it is not in the short list).</summary>
    internal static IEnumerable<string> CountryNames(string code)
    {
        return new[] { CountriesEn, CountriesEs }.Select(c => c.GetValueOrDefault(code)).OfType<string>();
    }

    /// <summary>
    /// Place line with the route in mind. When the places are far apart (more than <see cref="RouteKm"/>) and the film starts and ends in different
    /// towns: "De Gijón a Barcelona". When it starts and ends in the same area (a loop): the region or, across regions, the country. A stay (everything
    /// close) keeps the single-town logic of <see cref="Place(IReadOnlyList{PlaceInfo})"/>.
    /// </summary>
    public static string? Place(IReadOnlyList<Located> items)
    {
        var places = items.Select(i => i.Place).ToList();
        var geo = items.Where(i => i.Lat.HasValue && i.Lon.HasValue).ToList();
        if (geo.Count < 2)
        {
            return Place(places);
        }

        var spread = 0.0;
        for (var i = 0; i < geo.Count; i++)
        {
            for (var j = i + 1; j < geo.Count; j++)
            {
                spread = Math.Max(spread, MapPlanner.DistanceKm(geo[i].Lat!.Value, geo[i].Lon!.Value, geo[j].Lat!.Value, geo[j].Lon!.Value));
            }
        }

        if (spread <= RouteKm)
        {
            return Place(places);
        }

        var ordered = geo.Count(g => g.TakenAt.HasValue) * 10 >= geo.Count * 8 ? geo.Select((g, i) => (g, i)).OrderBy(x => x.g.TakenAt ?? DateTimeOffset.MaxValue).ThenBy(x => x.i).Select(x => x.g).ToList() : geo;
        var first = ordered[0];
        var last = ordered[^1];
        var apart = MapPlanner.DistanceKm(first.Lat!.Value, first.Lon!.Value, last.Lat!.Value, last.Lon!.Value);
        if (apart > spread * 0.35 && !string.Equals(first.Place.Name, last.Place.Name, StringComparison.OrdinalIgnoreCase))
        {
            return Loc.T("core.intro.route", ("from", first.Place.Name), ("to", last.Place.Name));
        }

        // A loop: say the region when most places are in it, else the country when they all share it.
        var regions = Group(places.Where(p => !string.IsNullOrEmpty(p.Region)).ToList(), p => $"{p.Region}|{p.Country}", p => p.Region!);
        if (regions.Count > 0 && regions[0].Count * 2 > places.Count)
        {
            return regions[0].Label;
        }

        var codes = places.Select(p => p.Country).Where(c => !string.IsNullOrEmpty(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 1 && Countries.TryGetValue(codes[0]!, out var country))
        {
            return country;
        }

        return Place(places);
    }

    /// <summary>Default name of a film, built from its opening slide: the place ("Maracaibo"), or the date when there is no place (never both: a year range makes a clumsy name). Null when the slide has no text. The one source of truth: the app builds the same string from the edited slide.</summary>
    /// <summary>
    /// The big line of the opening card: its place, or the film's name when no photo says where it was taken (a card with only a small date
    /// leaves the film without a title). A blank name or a default one (<see cref="Project.Name"/>, <see cref="DirectorOptions.FilmName"/>) is not
    /// a title. Null when there is neither.
    /// </summary>
    public static string? BigLine(Intro intro, string? filmName)
    {
        if (!string.IsNullOrWhiteSpace(intro.Place))
        {
            return intro.Place;
        }

        var name = filmName?.Trim();
        return string.IsNullOrEmpty(name) || name == new Project().Name || name == new DirectorOptions().FilmName ? null : name;
    }

    public static string? Title(Intro? intro)
    {
        if (intro is not { Enabled: true })
        {
            return null;
        }

        var parts = new[] { intro.Place, intro.Date }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return parts.Count == 0 ? null : parts[0];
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
            return Loc.T("core.date.sameMonth", ("from", first.Day.ToString(inv)), ("to", last.Day.ToString(inv)), ("month", Months[first.Month - 1]), ("year", first.Year.ToString(inv)));
        }

        if (first.Year == last.Year)
        {
            return Loc.T("core.date.sameYear", ("day", first.Day.ToString(inv)), ("month", Months[first.Month - 1]), ("end", Full(last)));
        }

        if ((last - first).TotalDays <= 45)
        {
            return $"{Full(first)} – {Full(last)}";
        }

        var months = ((last.Year - first.Year) * 12) + last.Month - first.Month;
        if (months <= 24)
        {
            return MonthYear(first) + " – " + MonthYear(last);
        }

        return $"{first.Year.ToString(inv)}–{last.Year.ToString(inv)}";
    }

    /// <summary>Whether a text is only a date as <see cref="Date"/> writes them, in any of the languages of Muninn («12–14 de julio de 2026»).</summary>
    public static bool IsDate(string text)
    {
        var words = DateWords().Matches(text).Select(m => m.Value).ToList();
        return words.Any(w => char.IsAsciiDigit(w[0])) && words.All(w => w.All(char.IsAsciiDigit) || w == "de" || MonthsEs.Contains(w) || MonthsEn.Contains(w));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial System.Text.RegularExpressions.Regex DateWords();

    private static string MonthYear(DateTime d)
    {
        return Loc.T("core.date.monthYear", ("month", Months[d.Month - 1]), ("year", d.Year.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The destination of a route line ("Sonoma" in "De Aveiro a Sonoma" / "From Aveiro to Sonoma"), or null when the text is not one.</summary>
    public static string? RouteEnd(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var probe = Loc.T("core.intro.route", ("from", "\u0001"), ("to", "\u0002"));
        var from = probe.IndexOf('\u0001', StringComparison.Ordinal);
        var to = probe.IndexOf('\u0002', StringComparison.Ordinal);
        var prefix = probe[..from];
        var middle = probe[(from + 1)..to];
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var at = text.LastIndexOf(middle, StringComparison.Ordinal);
        return at < prefix.Length ? null : text[(at + middle.Length)..];
    }

    private static string Full(DateTime d)
    {
        return Loc.T("core.date.full", ("day", d.Day.ToString(CultureInfo.InvariantCulture)), ("month", Months[d.Month - 1]), ("year", d.Year.ToString(CultureInfo.InvariantCulture)));
    }
}
