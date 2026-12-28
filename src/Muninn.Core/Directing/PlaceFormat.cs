using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>
/// How a place is written for a person: «Oviedo (Asturias)», regions in Spanish («Cataluña», not «Catalonia»), and the country only
/// when it is not the one most of the film is in («Lyon (Auvergne-Ródano-Alpes), Francia»). The geocoder gives English region names.
/// </summary>
public static class PlaceFormat
{
    private static readonly Dictionary<string, string> Regions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Catalonia"] = "Cataluña", ["Basque Country"] = "País Vasco", ["Balearic Islands"] = "Islas Baleares", ["Canary Islands"] = "Canarias",
        ["Andalusia"] = "Andalucía", ["Aragon"] = "Aragón", ["Castille and León"] = "Castilla y León", ["Castile and León"] = "Castilla y León",
        ["Castilla-La Mancha"] = "Castilla-La Mancha", ["Valencia"] = "Comunidad Valenciana", ["Valencian Community"] = "Comunidad Valenciana",
        ["Principality of Asturias"] = "Asturias", ["Navarre"] = "Navarra", ["Region of Murcia"] = "Murcia", ["Community of Madrid"] = "Madrid",
        ["Galicia"] = "Galicia", ["Cantabria"] = "Cantabria", ["La Rioja"] = "La Rioja", ["Extremadura"] = "Extremadura",
        ["Lombardy"] = "Lombardía", ["Tuscany"] = "Toscana", ["Piedmont"] = "Piamonte", ["Sicily"] = "Sicilia", ["Sardinia"] = "Cerdeña",
        ["Apulia"] = "Apulia", ["Lazio"] = "Lacio", ["Venice"] = "Véneto", ["Veneto"] = "Véneto", ["Tyrol"] = "Tirol", ["Bavaria"] = "Baviera",
        ["Saxony"] = "Sajonia", ["Lower Saxony"] = "Baja Sajonia", ["North Rhine-Westphalia"] = "Renania del Norte-Westfalia",
        ["Hesse"] = "Hesse", ["Brittany"] = "Bretaña", ["Normandy"] = "Normandía", ["Burgundy"] = "Borgoña", ["Provence-Alpes-Côte d'Azur"] = "Provenza-Alpes-Costa Azul",
        ["Auvergne-Rhône-Alpes"] = "Auvernia-Ródano-Alpes", ["Île-de-France"] = "Isla de Francia", ["Occitania"] = "Occitania", ["Brussels Capital"] = "Bruselas",
        ["England"] = "Inglaterra", ["Scotland"] = "Escocia", ["Wales"] = "Gales", ["Northern Ireland"] = "Irlanda del Norte",
        ["Central Macedonia"] = "Macedonia Central", ["Attica"] = "Ática", ["South Holland"] = "Holanda Meridional", ["North Holland"] = "Holanda Septentrional",
        ["Lisbon"] = "Lisboa", ["Algarve"] = "Algarve", ["Bohemia"] = "Bohemia", ["Mexico City"] = "Ciudad de México", ["Federal District"] = "Distrito Federal",
        ["State of New York"] = "Nueva York", ["New York"] = "Nueva York", ["California"] = "California", ["Florida"] = "Florida", ["Texas"] = "Texas",
        ["Zulia"] = "Zulia", ["Andalucia"] = "Andalucía", ["Catalunya"] = "Cataluña", ["Euskadi"] = "País Vasco", ["Illes Balears"] = "Balearic Islands",
    };

    /// <summary>The English form of region names the geocoder (or a person) gives in another spelling.</summary>
    private static readonly Dictionary<string, string> EnglishRegions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Catalunya"] = "Catalonia", ["Cataluña"] = "Catalonia", ["Euskadi"] = "Basque Country", ["País Vasco"] = "Basque Country", ["Illes Balears"] = "Balearic Islands",
        ["Andalucia"] = "Andalusia", ["Andalucía"] = "Andalusia", ["Principality of Asturias"] = "Asturias", ["State of New York"] = "New York",
        ["Community of Madrid"] = "Madrid", ["Region of Murcia"] = "Murcia", ["Castille and León"] = "Castile and León", ["Valencian Community"] = "Valencia",
        ["Federal District"] = "Federal District", ["Île-de-France"] = "Île-de-France",
    };

    /// <summary>Region in the current language: Spanish names for Spanish, the geocoder's English name for English (the given name when there is no translation).</summary>
    public static string Region(string region)
    {
        var name = region.Trim();
        if (Loc.IsEnglish)
        {
            return EnglishRegions.TryGetValue(name, out var english) ? english : name;
        }

        return Regions.TryGetValue(name, out var spanish) ? spanish : name;
    }

    /// <summary>
    /// «Town (Region)». The region goes away when it is the town's own name («Madrid») and the country is added after a comma when it
    /// differs from <paramref name="usualCountry"/> (code or empty = never add it).
    /// </summary>
    public static string Display(string name, string? region, string? countryCode, string? usualCountry = null)
    {
        var text = name.Trim();
        if (!string.IsNullOrWhiteSpace(region))
        {
            var shown = Region(region!);
            if (!string.Equals(shown, text, StringComparison.OrdinalIgnoreCase) && !string.Equals(region!.Trim(), text, StringComparison.OrdinalIgnoreCase))
            {
                text += $" ({shown})";
            }
        }

        if (!string.IsNullOrWhiteSpace(countryCode) && !string.IsNullOrWhiteSpace(usualCountry) && !string.Equals(countryCode, usualCountry, StringComparison.OrdinalIgnoreCase))
        {
            text += ", " + (IntroText.CountryName(countryCode!) ?? countryCode!.ToUpperInvariant());
        }

        return text;
    }

    /// <summary>Every name a place can be written with, in any of the languages of Muninn: the town, its region and its country.</summary>
    public static IEnumerable<string> Names(string name, string? region, string? country)
    {
        var regions = region?.Trim() is { Length: > 0 } r ? new[] { r, Regions.GetValueOrDefault(r), EnglishRegions.GetValueOrDefault(r) } : Array.Empty<string?>();
        // a code is not a name: «es» is also a word
        var countries = country?.Trim() is { Length: > 0 } c ? IntroText.CountryNames(c).Append(c.Length > 2 ? c : null) : Array.Empty<string?>();
        return regions.Concat(countries).Prepend(name.Trim()).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The country code that most of the given places are in (null when there are none).</summary>
    public static string? UsualCountry(IEnumerable<string?> countryCodes)
    {
        return countryCodes.Where(c => !string.IsNullOrWhiteSpace(c)).GroupBy(c => c!.ToUpperInvariant()).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
    }
}
