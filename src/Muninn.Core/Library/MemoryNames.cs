using Muninn.Core.Localization;

namespace Muninn.Core.Library;

/// <summary>
/// Place names as the offline geocoder writes them (GeoNames, in English) in the language of the person: «Lisbon» is «Lisboa» in Spanish.
/// Only the well-known ones are translated; any other name is shown as it is.
/// </summary>
public static class MemoryNames
{
    private static readonly Dictionary<string, string> Cities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lisbon"] = "Lisboa", ["Rome"] = "Roma", ["Florence"] = "Florencia", ["Venice"] = "Venecia", ["Milan"] = "Milán", ["Naples"] = "Nápoles",
        ["Turin"] = "Turín", ["Genoa"] = "Génova", ["Seville"] = "Sevilla", ["Saragossa"] = "Zaragoza", ["London"] = "Londres", ["Brussels"] = "Bruselas",
        ["Prague"] = "Praga", ["Vienna"] = "Viena", ["Warsaw"] = "Varsovia", ["Cologne"] = "Colonia", ["Munich"] = "Múnich", ["Nuremberg"] = "Núremberg",
        ["Athens"] = "Atenas", ["Copenhagen"] = "Copenhague", ["Geneva"] = "Ginebra", ["Zurich"] = "Zúrich", ["Moscow"] = "Moscú", ["Edinburgh"] = "Edimburgo",
        ["New York City"] = "Nueva York", ["New York"] = "Nueva York", ["Mexico City"] = "Ciudad de México", ["Cairo"] = "El Cairo", ["Tokyo"] = "Tokio",
        ["Beijing"] = "Pekín", ["Istanbul"] = "Estambul", ["Bucharest"] = "Bucarest", ["Marrakesh"] = "Marrakech", ["Havana"] = "La Habana", ["Seoul"] = "Seúl",
        ["Dublin"] = "Dublín", ["Berlin"] = "Berlín", ["Amsterdam"] = "Ámsterdam", ["Bruges"] = "Brujas", ["Antwerp"] = "Amberes", ["Pisa"] = "Pisa",
        ["Syracuse"] = "Siracusa", ["Padua"] = "Padua", ["Lyon"] = "Lyon", ["Marseille"] = "Marsella", ["Nice"] = "Niza", ["Kraków"] = "Cracovia", ["Krakow"] = "Cracovia",
        ["Gdańsk"] = "Gdansk", ["Saint Petersburg"] = "San Petersburgo", ["Thessaloniki"] = "Salónica", ["Valletta"] = "La Valeta", ["Nicosia"] = "Nicosia",
        ["Reykjavik"] = "Reikiavik", ["Oslo"] = "Oslo", ["Stockholm"] = "Estocolmo", ["Helsinki"] = "Helsinki", ["Rio de Janeiro"] = "Río de Janeiro",
        ["Tunis"] = "Túnez", ["Fez"] = "Fez", ["Algiers"] = "Argel", ["Jerusalem"] = "Jerusalén", ["Bangkok"] = "Bangkok", ["Hanoi"] = "Hanói",
    };

    private static readonly Dictionary<string, string> Countries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Spain"] = "España", ["France"] = "Francia", ["Italy"] = "Italia", ["Germany"] = "Alemania", ["United Kingdom"] = "Reino Unido", ["United States"] = "Estados Unidos",
        ["Netherlands"] = "Países Bajos", ["Belgium"] = "Bélgica", ["Switzerland"] = "Suiza", ["Austria"] = "Austria", ["Ireland"] = "Irlanda", ["Greece"] = "Grecia",
        ["Morocco"] = "Marruecos", ["Japan"] = "Japón", ["Czechia"] = "Chequia", ["Czech Republic"] = "Chequia", ["Poland"] = "Polonia", ["Hungary"] = "Hungría",
        ["Denmark"] = "Dinamarca", ["Sweden"] = "Suecia", ["Norway"] = "Noruega", ["Finland"] = "Finlandia", ["Croatia"] = "Croacia", ["Turkey"] = "Turquía",
        ["Egypt"] = "Egipto", ["Mexico"] = "México", ["Brazil"] = "Brasil", ["Peru"] = "Perú", ["Dominican Republic"] = "República Dominicana", ["Thailand"] = "Tailandia",
        ["Iceland"] = "Islandia", ["Cyprus"] = "Chipre", ["Tunisia"] = "Túnez", ["Canada"] = "Canadá", ["Russia"] = "Rusia", ["Romania"] = "Rumanía",
        ["Slovenia"] = "Eslovenia", ["Luxembourg"] = "Luxemburgo", ["Slovakia"] = "Eslovaquia", ["Lithuania"] = "Lituania", ["Latvia"] = "Letonia", ["Estonia"] = "Estonia",
        ["Albania"] = "Albania", ["Montenegro"] = "Montenegro", ["Serbia"] = "Serbia", ["Bulgaria"] = "Bulgaria", ["Jordan"] = "Jordania", ["Israel"] = "Israel",
        ["Indonesia"] = "Indonesia", ["Vietnam"] = "Vietnam", ["South Korea"] = "Corea del Sur", ["Australia"] = "Australia", ["New Zealand"] = "Nueva Zelanda",
        ["South Africa"] = "Sudáfrica", ["Cuba"] = "Cuba", ["Colombia"] = "Colombia", ["Chile"] = "Chile", ["Argentina"] = "Argentina", ["Portugal"] = "Portugal",
    };

    public static string City(string name) => Loc.IsEnglish ? name : Cities.GetValueOrDefault(name, name);

    public static string Country(string name) => Loc.IsEnglish ? name : Countries.GetValueOrDefault(name, name);
}
