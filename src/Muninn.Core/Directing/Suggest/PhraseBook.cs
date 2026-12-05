using System.Text.RegularExpressions;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing.Suggest;

/// <summary>
/// Every phrase the suggester can say, in one place, one hand-written set per language (the English set is not a translation of the Spanish one:
/// it is what a person would write on a title card). <see cref="Current"/> picks the set by <c>Loc.Current</c>.
/// Tokens: {P} town, {in} " en Gijón" / " entre A y B" / empty, {ys} " · 2019" or empty, {Part}/{part} morning-afternoon-night, {Wd}/{wd} weekday,
/// {Mes}/{mes} month, {year}, {N} number of days in words, {d} day of the month, {Season}/{season}, {end} end of a route.
/// A template whose tokens cannot be filled is dropped. Written the way people say it: no adverts, no "unforgettable moments".
/// </summary>
internal static class PhraseBook
{
    /// <summary>A phrase with its weight and the family it belongs to; <c>Topic</c> ties it to a detected topic; <c>MinDays</c> and <c>MaxDays</c> bound the span of the set.</summary>
    internal sealed record Phrase(string Text, double Weight, string Topic = "", int MinDays = 0, int MaxDays = 999);

    /// <summary>A thing named in the English description, with what to say about it (with and without a place).</summary>
    internal sealed record ObjectPhrase(Regex Pattern, string[] With, string[] Without);

    /// <summary>Everything language-bound the suggester says.</summary>
    internal sealed class PhraseSet
    {
        public required string[] Months { get; init; }
        public required string[] Weekdays { get; init; }
        public required string[] Numbers { get; init; }
        public required string Morning { get; init; }
        public required string Afternoon { get; init; }
        public required string Night { get; init; }

        /// <summary>Season id (Spanish: primavera, verano, otoño, invierno) to its name.</summary>
        public required IReadOnlyDictionary<string, string> Seasons { get; init; }

        /// <summary>Holiday id (Spanish: Semana Santa, Fin de año, Navidad) to its name.</summary>
        public required IReadOnlyDictionary<string, string> Holidays { get; init; }

        public required IReadOnlyDictionary<string, string> Templates { get; init; }
        public required Phrase[] FilmTopic { get; init; }
        public required Phrase[] ChapterTopic { get; init; }
        public required Phrase[] ChapterPlain { get; init; }
        public required ObjectPhrase[] Objects { get; init; }
        public required Dictionary<string, (string[] With, string[] Without)> TopicPhoto { get; init; }
    }

    /// <summary>The set for the language in use.</summary>
    public static PhraseSet Current => Muninn.Core.Localization.Loc.IsEnglish ? English : Spanish;

    /// <summary>The set for a given language code ("en" or "es").</summary>
    public static PhraseSet For(string language) => Muninn.Core.Localization.Loc.Normalize(language) == Muninn.Core.Localization.Loc.English ? English : Spanish;

    public static string[] Months => Current.Months;

    public static string[] Weekdays => Current.Weekdays;

    public static string[] Numbers => Current.Numbers;

    public static Phrase[] FilmTopic => Current.FilmTopic;

    public static Phrase[] ChapterTopic => Current.ChapterTopic;

    public static Phrase[] ChapterPlain => Current.ChapterPlain;

    public static ObjectPhrase[] Objects => Current.Objects;

    public static Dictionary<string, (string[] With, string[] Without)> TopicPhoto => Current.TopicPhoto;

    /// <summary>A template of the current language (see the keys in the sets).</summary>
    public static string Tpl(string key) => Current.Templates[key];

    public static string Season(string id) => Current.Seasons.TryGetValue(id, out var name) ? name : id;

    public static string Holiday(string id) => Current.Holidays.TryGetValue(id, out var name) ? name : id;

    /// <summary>Spanish CLIP tag name to topics.</summary>
    public static readonly Dictionary<string, string[]> TagTopics = new(StringComparer.Ordinal)
    {
        ["playa"] = new[] { "beach" }, ["montaña"] = new[] { "mountain" }, ["ciudad"] = new[] { "city" }, ["comida"] = new[] { "food" },
        ["fiesta"] = new[] { "party" }, ["nieve"] = new[] { "snow" }, ["niños"] = new[] { "kids" }, ["mascota"] = new[] { "pet" },
        ["atardecer"] = new[] { "sunset" }, ["naturaleza"] = new[] { "nature" }, ["paisaje"] = new[] { "landscape" }, ["grupo de personas"] = new[] { "group" },
        ["familia"] = new[] { "family" }, ["boda"] = new[] { "wedding" }, ["arquitectura"] = new[] { "monument" }, ["museo"] = new[] { "museum" },
        ["vehículo"] = new[] { "vehicle" }, ["deporte"] = new[] { "sport" }, ["noche"] = new[] { "night" }, ["agua"] = new[] { "water" },
        ["flores"] = new[] { "flowers" }, ["selfi"] = new[] { "selfie" }, ["retrato"] = new[] { "portrait" }, ["interior"] = new[] { "indoor" },
    };

    private static Regex Words(string alternatives)
    {
        return new Regex($@"\b({alternatives})\b", RegexOptions.Compiled);
    }

    /// <summary>Topics a CLIP tag often gets wrong; they only count when the photo description confirms them.</summary>
    public static readonly HashSet<string> RiskyTopics = new(StringComparer.Ordinal) { "party", "wedding", "group", "family", "pet", "night", "kids", "sport", "beach" };

    /// <summary>English words in a description that point to a topic.</summary>
    public static readonly (string Topic, Regex Pattern)[] CaptionTopics =
    {
        ("beach", Words("beach|shore|seashore|surfboard|surfing|waves?|coast|ocean|sea")),
        ("mountain", Words("mountains?|hills?|peaks?|cliffs?|valley|hiking|trail")),
        ("snow", Words("snow|snowy|ski|skiing|snowboard|ice")),
        ("forest", Words("forest|woods|jungle|trees")),
        ("water", Words("lake|river|pond|waterfall|stream|canal|fountain")),
        ("city", Words("streets?|city|buildings?|skyline|downtown|square|alley")),
        ("monument", Words("church|cathedral|castle|tower|temple|palace|statue|monument|bridge|ruins|arch")),
        ("food", Words("food|plates?|meals?|pizza|sandwich|burger|dish|restaurant|dinner|lunch|breakfast|soup|salad|dessert|beer|wine|coffee|cocktail|drinks?|table")),
        ("party", Words("party|crowd|concert|dancing|dance|stage|festival|fireworks")),
        ("birthday", Words("cake|cupcakes?|candles?|birthday|balloons?")),
        ("wedding", Words("wedding|bride|groom|bouquet")),
        ("kids", Words("child|children|baby|boy|girl|kids?|toddler|playground")),
        ("dog", Words("dogs?|puppy")),
        ("cat", Words("cats?|kitten")),
        ("sunset", Words("sunset|sunrise|dusk|dawn")),
        ("countryside", Words("field|fields|meadow|grass|farm|vineyard|countryside|cows?|sheep|horses?")),
        ("flowers", Words("flowers?|blossoms?|bloom|wildflowers")),
        ("sport", Words("soccer|football|tennis|running|swimming|golf|race|stadium|skate|skateboard|bicycle|bike")),
        ("vehicle", Words("car|bus|train|plane|airplane|truck|motorcycle|road|highway")),
        ("port", Words("boats?|ships?|harbou?r|port|pier|marina|sailboat|ferry|yacht")),
        ("night", Words("night|dark")),
        ("group", Words("people|group|friends|persons|crowd|tourists|men|women|couple")),
        ("family", Words("family|families")),
        ("museum", Words("museum|painting|gallery")),
    };

    private static readonly PhraseSet Spanish = new()
    {
        Months = new[] { "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre" },
        Weekdays = new[] { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" },
        Numbers = new[] { "cero", "un", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez" },
        Morning = "mañana",
        Afternoon = "tarde",
        Night = "noche",
        Seasons = new Dictionary<string, string> { ["primavera"] = "primavera", ["verano"] = "verano", ["otoño"] = "otoño", ["invierno"] = "invierno" },
        Holidays = new Dictionary<string, string> { ["Semana Santa"] = "Semana Santa", ["Fin de año"] = "Fin de año", ["Navidad"] = "Navidad" },
        Templates = new Dictionary<string, string>
        {
            ["route.end"] = "Rumbo a {end}",
            ["route.trip"] = "Viaje a {end}",
            ["route.season"] = "Un {season} {route_}",
            ["route.days"] = "{N} días {route_}",
            ["route.week"] = "Una semana {route_}",
            ["route.weeks"] = "Dos semanas {route_}",
            ["route.month"] = "{Mes} {route_}",
            ["holiday.family"] = "{holiday} en familia",
            ["season.year"] = "{Season} de {year}",
            ["day.weekday"] = "Un {wd}{in}",
            ["day.one"] = "Un día{in}",
            ["weekend"] = "Fin de semana{in}",
            ["fewDays"] = "Unos días{in}",
            ["days"] = "{N} días{in}",
            ["week"] = "Una semana{in}",
            ["weeks"] = "Dos semanas{in}",
            ["month.place"] = "{P} · {mes} de {year}",
            ["photos.year"] = "Fotos de {year}",
            ["group.place"] = "Todos juntos en {P}",
            ["group.alone"] = "Todos juntos",
            ["group.photo"] = "Foto de grupo",
            ["selfie.place"] = "Un selfi en {P}",
            ["selfie.alone"] = "Un selfi",
            ["in"] = " en ",
            ["between"] = " entre {a} y {b}",
            ["and"] = " y ",
        },
        FilmTopic = new Phrase[]
        {
        new("Días de playa{in}", 0.95, "beach", 2), new("Un día de playa{in}", 0.95, "beach", 0, 1), new("Playa y sol{in}", 0.7, "beach", 2),
        new("Montaña{in}", 0.85, "mountain"), new("Escapada a la montaña", 0.8, "mountain", 2, 5), new("Por los montes de {P}", 0.7, "mountain"),
        new("Nieve{in}", 0.9, "snow"), new("Un día de nieve{in}", 0.85, "snow", 0, 1),
        new("Una vuelta por {P}", 0.8, "city"), new("Por las calles de {P}", 0.8, "city"),
        new("Por el bosque{in}", 0.7, "forest"),
        new("Mesa y mantel{in}", 0.6, "food"),
        new("Noche de fiesta{in}", 0.8, "party"), new("De fiesta{in}", 0.75, "party"),
        new("Cumpleaños{ys}", 1.0, "birthday"), new("Cumpleaños{in}", 0.9, "birthday"), new("Tarta y velas", 0.7, "birthday"),
        new("La boda{ys}", 1.0, "wedding"), new("Boda{in}", 1.0, "wedding"),
        new("Los peques{in}", 0.8, "kids"),
        new("En familia{in}", 0.75, "family"), new("En familia{ys}", 0.7, "family"),
        new("Entre amigos{in}", 0.75, "group"),
        new("Con el perro{in}", 0.8, "dog"),
        new("Atardeceres{in}", 0.7, "sunset"),
        new("Carretera y manta", 0.85, "vehicle", 2), new("En ruta{in}", 0.7, "vehicle", 2),
        new("De puerto en puerto", 0.7, "port", 3), new("Mar y barcos{in}", 0.7, "port"),
        new("Días de campo{in}", 0.7, "countryside", 2), new("Campo{in}", 0.6, "countryside"),
        new("Día de deporte{in}", 0.6, "sport", 0, 2),
        new("Entre flores{in}", 0.6, "flowers"),
        new("De museos{in}", 0.8, "museum"),
        new("Al aire libre{in}", 0.5, "nature"),
        new("Junto al agua{in}", 0.5, "water"),
        },
        ChapterTopic = new Phrase[]
        {
        new("{Part} de playa{in}", 0.95, "beach"), new("Playa{in}", 0.8, "beach"), new("Un día de playa{in}", 0.85, "beach", 0, 1),
        new("Por la montaña", 0.8, "mountain"), new("Ruta por {P}", 0.85, "mountain"), new("Montaña{in}", 0.7, "mountain"),
        new("Nieve{in}", 0.9, "snow"), new("{Part} de nieve", 0.8, "snow"),
        new("Por las calles de {P}", 0.9, "city"), new("Una vuelta por {P}", 0.8, "city"), new("Callejeando por {P}", 0.75, "city"),
        new("Por el bosque", 0.8, "forest"), new("Paseo por el bosque", 0.75, "forest"),
        new("A la mesa{in}", 0.85, "food"), new("Comida{in}", 0.7, "food"),
        new("{Part} de fiesta", 0.95, "party"), new("De fiesta{in}", 0.8, "party"),
        new("Tarta y velas", 0.9, "birthday"), new("Cumpleaños", 0.85, "birthday"),
        new("La ceremonia", 0.8, "wedding"), new("El día de la boda", 0.9, "wedding"), new("Boda{in}", 0.7, "wedding"),
        new("Los peques", 0.8, "kids"), new("Con los niños{in}", 0.75, "kids"), new("{Part} de juegos", 0.7, "kids"),
        new("Con el perro{in}", 0.85, "dog"), new("Con el gato", 0.7, "cat"),
        new("Atardecer{in}", 0.9, "sunset"), new("Cae la tarde{in}", 0.75, "sunset"),
        new("Por el campo{in}", 0.75, "countryside"), new("Días de campo", 0.6, "countryside"),
        new("Entre flores", 0.75, "flowers"),
        new("Día de deporte", 0.7, "sport"), new("A moverse{in}", 0.5, "sport"),
        new("Carretera y manta", 0.9, "vehicle"), new("De ruta{in}", 0.7, "vehicle"),
        new("En el puerto{in}", 0.85, "port"), new("Entre barcos", 0.7, "port"),
        new("Junto al agua", 0.6, "water"),
        new("Visita por {P}", 0.7, "monument"), new("Rincones de {P}", 0.7, "monument"),
        new("De museo{in}", 0.85, "museum"),
        new("{Part} en casa", 0.6, "indoor"),
        new("Entre amigos", 0.7, "group"), new("En familia", 0.75, "family"),
        new("De noche{in}", 0.7, "night"),
        new("Vistas de {P}", 0.6, "landscape"), new("Al aire libre{in}", 0.5, "nature"),
        },
        ChapterPlain = new Phrase[]
        {
        new("{Wd}{in}", 0.78, string.Empty, 0, 1), new("{Part} de {wd}{in}", 0.8, string.Empty, 0, 1), new("Un día{in}", 0.5, string.Empty, 0, 1),
        new("{Wd}, {d} de {mes}", 0.55, string.Empty, 0, 1),
        new("{N} días{in}", 0.6, string.Empty, 2), new("{Mes}{in}", 0.55), new("{P}", 0.4),
        },
        Objects = new ObjectPhrase[]
        {
        new(Words("dogs?|puppy"), new[] { "Con el perro en {P}", "El perro, a lo suyo" }, new[] { "Con el perro", "El perro, a lo suyo" }),
        new(Words("cats?|kitten"), new[] { "Un gato en {P}" }, new[] { "Un gato", "Gato a la vista" }),
        new(Words("cake|cupcakes?|candles?"), new[] { "Hora de la tarta" }, new[] { "Hora de la tarta", "La tarta" }),
        new(Words("ice cream"), new[] { "Un helado en {P}" }, new[] { "Un helado" }),
        new(Words("beers?"), new[] { "Unas cañas en {P}" }, new[] { "Unas cañas" }),
        new(Words("wine"), new[] { "Una copa de vino en {P}" }, new[] { "Una copa de vino" }),
        new(Words("coffee|cappuccino|latte"), new[] { "Un café en {P}" }, new[] { "Un café" }),
        new(Words("pizza"), new[] { "Pizza en {P}" }, new[] { "Pizza" }),
        new(Words("boats?|ships?|sailboat|yacht|ferry|kayak|canoe"), new[] { "Un paseo en barco por {P}", "Barcos en {P}" }, new[] { "Un paseo en barco", "Barcos" }),
        new(Words("bridge"), new[] { "Un puente en {P}" }, new[] { "Un puente" }),
        new(Words("cathedral"), new[] { "Catedral en {P}" }, new[] { "La catedral" }),
        new(Words("church|chapel"), new[] { "Una iglesia en {P}" }, new[] { "Una iglesia" }),
        new(Words("castle"), new[] { "Castillo en {P}" }, new[] { "Un castillo" }),
        new(Words("lighthouse"), new[] { "Faro en {P}" }, new[] { "El faro" }),
        new(Words("waterfall"), new[] { "Una cascada en {P}" }, new[] { "Una cascada" }),
        new(Words("lake"), new[] { "Lago en {P}" }, new[] { "Junto al lago" }),
        new(Words("river"), new[] { "A orillas del río" }, new[] { "A orillas del río" }),
        new(Words("horses?"), new[] { "Caballos en {P}" }, new[] { "A caballo" }),
        new(Words("cows?"), new[] { "Vacas en {P}" }, new[] { "Vacas a lo suyo" }),
        new(Words("sheep"), new[] { "Ovejas en {P}" }, new[] { "Ovejas" }),
        new(Words("bicycles?|bikes?"), new[] { "En bici por {P}" }, new[] { "En bici" }),
        new(Words("train"), new[] { "En tren" }, new[] { "En tren" }),
        new(Words("market"), new[] { "El mercado de {P}" }, new[] { "Día de mercado" }),
        new(Words("fireworks"), new[] { "Fuegos artificiales en {P}" }, new[] { "Fuegos artificiales" }),
        new(Words("concert|stage"), new[] { "De concierto en {P}" }, new[] { "De concierto" }),
        new(Words("fountain"), new[] { "Una fuente en {P}" }, new[] { "Una fuente" }),
        new(Words("statue"), new[] { "Una estatua en {P}" }, new[] { "Una estatua" }),
        new(Words("sunrise"), new[] { "Amanece en {P}" }, new[] { "Amanecer" }),
        new(Words("sunset|dusk"), new[] { "Atardecer en {P}" }, new[] { "Atardecer" }),
        new(Words("snow|snowy|ski|skiing"), new[] { "Nieve en {P}" }, new[] { "Nieve" }),
        new(Words("flowers?|wildflowers|blossoms?"), new[] { "Flores en {P}" }, new[] { "Entre flores" }),
        new(Words("swimming pool|pool"), new[] { "Piscina en {P}" }, new[] { "A la piscina" }),
        new(Words("beach|shore|seashore|surfboard|waves?|coast|ocean|sea"), new[] { "Playa en {P}" }, new[] { "Un día de playa", "Playa" }),
        new(Words("mountains?|peaks?|valley|cliffs?"), new[] { "Montaña en {P}" }, new[] { "Entre montañas" }),
        new(Words("forest|woods|trees"), new[] { "Bosque en {P}" }, new[] { "Por el bosque" }),
        new(Words("field|fields|meadow|farm|vineyard"), new[] { "Campo en {P}" }, new[] { "Por el campo" }),
        new(Words("wedding|bride|groom"), new[] { "Boda en {P}" }, new[] { "La boda" }),
        new(Words("babies|baby|toddler|children|child|kids?|boy|girl"), new[] { "Los peques en {P}" }, new[] { "Con los peques" }),
        new(Words("museum|painting"), new[] { "En el museo de {P}" }, new[] { "En el museo" }),
        new(Words("streets?|alley"), new[] { "Por las calles de {P}" }, new[] { "Callejeando" }),
        new(Words("food|plates?|meals?|dish|restaurant|dinner|lunch|breakfast|table"), new[] { "A la mesa en {P}" }, new[] { "A la mesa", "Buen provecho" }),
        new(Words("car"), new[] { "De ruta por {P}" }, new[] { "Carretera y manta" }),
        },
        TopicPhoto = new Dictionary<string, (string[] With, string[] Without)>(StringComparer.Ordinal)
        {
        ["beach"] = (new[] { "Playa en {P}" }, new[] { "Un día de playa" }),
        ["mountain"] = (new[] { "Montaña en {P}" }, new[] { "Entre montañas" }),
        ["snow"] = (new[] { "Nieve en {P}" }, new[] { "Nieve" }),
        ["city"] = (new[] { "Una vuelta por {P}" }, Array.Empty<string>()),
        ["food"] = (new[] { "A la mesa en {P}" }, new[] { "A la mesa" }),
        ["party"] = (new[] { "De fiesta en {P}" }, new[] { "De fiesta" }),
        ["sunset"] = (new[] { "Atardecer en {P}" }, new[] { "Atardecer" }),
        ["kids"] = (new[] { "Los peques en {P}" }, new[] { "Con los peques" }),
        ["pet"] = (new[] { "Con la mascota en {P}" }, new[] { "Con la mascota" }),
        ["flowers"] = (new[] { "Flores en {P}" }, new[] { "Entre flores" }),
        ["night"] = (new[] { "De noche en {P}" }, new[] { "De noche" }),
        ["wedding"] = (new[] { "Boda en {P}" }, new[] { "La boda" }),
        ["museum"] = (new[] { "En el museo de {P}" }, new[] { "En el museo" }),
        ["monument"] = (new[] { "Rincones de {P}" }, Array.Empty<string>()),
        ["landscape"] = (new[] { "Vistas de {P}" }, Array.Empty<string>()),
        ["nature"] = (Array.Empty<string>(), new[] { "Al aire libre" }),
        },
    };

    private static readonly PhraseSet English = new()
    {
        Months = new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" },
        Weekdays = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" },
        Numbers = new[] { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" },
        Morning = "morning",
        Afternoon = "afternoon",
        Night = "night",
        Seasons = new Dictionary<string, string> { ["primavera"] = "spring", ["verano"] = "summer", ["otoño"] = "autumn", ["invierno"] = "winter" },
        Holidays = new Dictionary<string, string> { ["Semana Santa"] = "Easter", ["Fin de año"] = "New Year", ["Navidad"] = "Christmas" },
        Templates = new Dictionary<string, string>
        {
            ["route.end"] = "Heading for {end}",
            ["route.trip"] = "A trip to {end}",
            ["route.season"] = "{Season}, {route_}",
            ["route.days"] = "{N} days {route_}",
            ["route.week"] = "A week {route_}",
            ["route.weeks"] = "Two weeks {route_}",
            ["route.month"] = "{Mes}, {route_}",
            ["holiday.family"] = "{holiday} with the family",
            ["season.year"] = "{Season} {year}",
            ["day.weekday"] = "A {wd}{in}",
            ["day.one"] = "A day{in}",
            ["weekend"] = "A weekend{in}",
            ["fewDays"] = "A few days{in}",
            ["days"] = "{N} days{in}",
            ["week"] = "A week{in}",
            ["weeks"] = "Two weeks{in}",
            ["month.place"] = "{P} · {mes} {year}",
            ["photos.year"] = "Photos from {year}",
            ["group.place"] = "All together in {P}",
            ["group.alone"] = "All together",
            ["group.photo"] = "Group photo",
            ["selfie.place"] = "A selfie in {P}",
            ["selfie.alone"] = "A selfie",
            ["in"] = " in ",
            ["between"] = " between {a} and {b}",
            ["and"] = " and ",
        },
        FilmTopic = new Phrase[]
        {
        new("Beach days{in}", 0.95, "beach", 2), new("A day at the beach{in}", 0.95, "beach", 0, 1), new("Sun and sea{in}", 0.7, "beach", 2),
        new("Mountains{in}", 0.85, "mountain"), new("A mountain getaway", 0.8, "mountain", 2, 5), new("Into the hills around {P}", 0.7, "mountain"),
        new("Snow{in}", 0.9, "snow"), new("A day in the snow{in}", 0.85, "snow", 0, 1),
        new("A wander round {P}", 0.8, "city"), new("Through the streets of {P}", 0.8, "city"),
        new("Into the woods{in}", 0.7, "forest"),
        new("Around the table{in}", 0.6, "food"),
        new("A night out{in}", 0.8, "party"), new("Party time{in}", 0.75, "party"),
        new("Birthday{ys}", 1.0, "birthday"), new("Birthday{in}", 0.9, "birthday"), new("Cake and candles", 0.7, "birthday"),
        new("The wedding{ys}", 1.0, "wedding"), new("Wedding{in}", 1.0, "wedding"),
        new("The little ones{in}", 0.8, "kids"),
        new("Family time{in}", 0.75, "family"), new("Family time{ys}", 0.7, "family"),
        new("Among friends{in}", 0.75, "group"),
        new("With the dog{in}", 0.8, "dog"),
        new("Sunsets{in}", 0.7, "sunset"),
        new("Open road", 0.85, "vehicle", 2), new("On the road{in}", 0.7, "vehicle", 2),
        new("From port to port", 0.7, "port", 3), new("Boats and sea{in}", 0.7, "port"),
        new("Days in the country{in}", 0.7, "countryside", 2), new("Countryside{in}", 0.6, "countryside"),
        new("Sports day{in}", 0.6, "sport", 0, 2),
        new("Among the flowers{in}", 0.6, "flowers"),
        new("A day at the museum{in}", 0.8, "museum"),
        new("Outdoors{in}", 0.5, "nature"),
        new("By the water{in}", 0.5, "water"),
        },
        ChapterTopic = new Phrase[]
        {
        new("{Part} at the beach{in}", 0.95, "beach"), new("The beach{in}", 0.8, "beach"), new("A day at the beach{in}", 0.85, "beach", 0, 1),
        new("Up the mountain", 0.8, "mountain"), new("A hike around {P}", 0.85, "mountain"), new("Mountains{in}", 0.7, "mountain"),
        new("Snow{in}", 0.9, "snow"), new("{Part} in the snow", 0.8, "snow"),
        new("Through the streets of {P}", 0.9, "city"), new("A wander round {P}", 0.8, "city"), new("Exploring {P}", 0.75, "city"),
        new("Into the woods", 0.8, "forest"), new("A walk in the woods", 0.75, "forest"),
        new("At the table{in}", 0.85, "food"), new("Good food{in}", 0.7, "food"),
        new("{Part} party", 0.95, "party"), new("Party time{in}", 0.8, "party"),
        new("Cake and candles", 0.9, "birthday"), new("Birthday", 0.85, "birthday"),
        new("The ceremony", 0.8, "wedding"), new("The big day", 0.9, "wedding"), new("Wedding{in}", 0.7, "wedding"),
        new("The little ones", 0.8, "kids"), new("With the kids{in}", 0.75, "kids"), new("{Part} of play", 0.7, "kids"),
        new("With the dog{in}", 0.85, "dog"), new("With the cat", 0.7, "cat"),
        new("Sunset{in}", 0.9, "sunset"), new("Evening falls{in}", 0.75, "sunset"),
        new("Out in the country{in}", 0.75, "countryside"), new("Days in the country", 0.6, "countryside"),
        new("Among the flowers", 0.75, "flowers"),
        new("Sports day", 0.7, "sport"), new("On the move{in}", 0.5, "sport"),
        new("Open road", 0.9, "vehicle"), new("On the way{in}", 0.7, "vehicle"),
        new("At the harbour{in}", 0.85, "port"), new("Among the boats", 0.7, "port"),
        new("By the water", 0.6, "water"),
        new("Sightseeing in {P}", 0.7, "monument"), new("Corners of {P}", 0.7, "monument"),
        new("At the museum{in}", 0.85, "museum"),
        new("{Part} at home", 0.6, "indoor"),
        new("Among friends", 0.7, "group"), new("Family time", 0.75, "family"),
        new("After dark{in}", 0.7, "night"),
        new("Views of {P}", 0.6, "landscape"), new("Outdoors{in}", 0.5, "nature"),
        },
        ChapterPlain = new Phrase[]
        {
        new("{Wd}{in}", 0.78, string.Empty, 0, 1), new("{Wd} {part}{in}", 0.8, string.Empty, 0, 1), new("A day{in}", 0.5, string.Empty, 0, 1),
        new("{Wd} {d} {Mes}", 0.55, string.Empty, 0, 1),
        new("{N} days{in}", 0.6, string.Empty, 2), new("{Mes}{in}", 0.55), new("{P}", 0.4),
        },
        Objects = new ObjectPhrase[]
        {
        new(Words("dogs?|puppy"), new[] { "With the dog in {P}", "The dog, doing its own thing" }, new[] { "With the dog", "The dog, doing its own thing" }),
        new(Words("cats?|kitten"), new[] { "A cat in {P}" }, new[] { "A cat", "Cat spotted" }),
        new(Words("cake|cupcakes?|candles?"), new[] { "Cake time" }, new[] { "Cake time", "The cake" }),
        new(Words("ice cream"), new[] { "Ice cream in {P}" }, new[] { "Ice cream" }),
        new(Words("beers?"), new[] { "A pint in {P}" }, new[] { "A pint" }),
        new(Words("wine"), new[] { "A glass of wine in {P}" }, new[] { "A glass of wine" }),
        new(Words("coffee|cappuccino|latte"), new[] { "Coffee in {P}" }, new[] { "Coffee break" }),
        new(Words("pizza"), new[] { "Pizza in {P}" }, new[] { "Pizza" }),
        new(Words("boats?|ships?|sailboat|yacht|ferry|kayak|canoe"), new[] { "A boat trip around {P}", "Boats in {P}" }, new[] { "A boat trip", "Boats" }),
        new(Words("bridge"), new[] { "A bridge in {P}" }, new[] { "A bridge" }),
        new(Words("cathedral"), new[] { "Cathedral in {P}" }, new[] { "The cathedral" }),
        new(Words("church|chapel"), new[] { "A church in {P}" }, new[] { "A church" }),
        new(Words("castle"), new[] { "Castle in {P}" }, new[] { "A castle" }),
        new(Words("lighthouse"), new[] { "Lighthouse in {P}" }, new[] { "The lighthouse" }),
        new(Words("waterfall"), new[] { "A waterfall in {P}" }, new[] { "A waterfall" }),
        new(Words("lake"), new[] { "Lake in {P}" }, new[] { "By the lake" }),
        new(Words("river"), new[] { "By the river" }, new[] { "By the river" }),
        new(Words("horses?"), new[] { "Horses in {P}" }, new[] { "On horseback" }),
        new(Words("cows?"), new[] { "Cows in {P}" }, new[] { "Cows doing their thing" }),
        new(Words("sheep"), new[] { "Sheep in {P}" }, new[] { "Sheep" }),
        new(Words("bicycles?|bikes?"), new[] { "Cycling around {P}" }, new[] { "On the bike" }),
        new(Words("train"), new[] { "By train" }, new[] { "By train" }),
        new(Words("market"), new[] { "The market in {P}" }, new[] { "Market day" }),
        new(Words("fireworks"), new[] { "Fireworks in {P}" }, new[] { "Fireworks" }),
        new(Words("concert|stage"), new[] { "At a concert in {P}" }, new[] { "At a concert" }),
        new(Words("fountain"), new[] { "A fountain in {P}" }, new[] { "A fountain" }),
        new(Words("statue"), new[] { "A statue in {P}" }, new[] { "A statue" }),
        new(Words("sunrise"), new[] { "Sunrise in {P}" }, new[] { "Sunrise" }),
        new(Words("sunset|dusk"), new[] { "Sunset in {P}" }, new[] { "Sunset" }),
        new(Words("snow|snowy|ski|skiing"), new[] { "Snow in {P}" }, new[] { "Snow" }),
        new(Words("flowers?|wildflowers|blossoms?"), new[] { "Flowers in {P}" }, new[] { "Among the flowers" }),
        new(Words("swimming pool|pool"), new[] { "Pool in {P}" }, new[] { "By the pool" }),
        new(Words("beach|shore|seashore|surfboard|waves?|coast|ocean|sea"), new[] { "Beach in {P}" }, new[] { "A day at the beach", "The beach" }),
        new(Words("mountains?|peaks?|valley|cliffs?"), new[] { "Mountains in {P}" }, new[] { "Among the mountains" }),
        new(Words("forest|woods|trees"), new[] { "Forest in {P}" }, new[] { "Into the woods" }),
        new(Words("field|fields|meadow|farm|vineyard"), new[] { "Countryside in {P}" }, new[] { "Out in the country" }),
        new(Words("wedding|bride|groom"), new[] { "Wedding in {P}" }, new[] { "The wedding" }),
        new(Words("babies|baby|toddler|children|child|kids?|boy|girl"), new[] { "The little ones in {P}" }, new[] { "With the little ones" }),
        new(Words("museum|painting"), new[] { "At the museum in {P}" }, new[] { "At the museum" }),
        new(Words("streets?|alley"), new[] { "Through the streets of {P}" }, new[] { "Wandering the streets" }),
        new(Words("food|plates?|meals?|dish|restaurant|dinner|lunch|breakfast|table"), new[] { "At the table in {P}" }, new[] { "At the table", "Dig in" }),
        new(Words("car"), new[] { "On the road through {P}" }, new[] { "Open road" }),
        },
        TopicPhoto = new Dictionary<string, (string[] With, string[] Without)>(StringComparer.Ordinal)
        {
        ["beach"] = (new[] { "Beach in {P}" }, new[] { "A day at the beach" }),
        ["mountain"] = (new[] { "Mountains in {P}" }, new[] { "Among the mountains" }),
        ["snow"] = (new[] { "Snow in {P}" }, new[] { "Snow" }),
        ["city"] = (new[] { "A wander round {P}" }, Array.Empty<string>()),
        ["food"] = (new[] { "At the table in {P}" }, new[] { "At the table" }),
        ["party"] = (new[] { "Party time in {P}" }, new[] { "Party time" }),
        ["sunset"] = (new[] { "Sunset in {P}" }, new[] { "Sunset" }),
        ["kids"] = (new[] { "The little ones in {P}" }, new[] { "With the little ones" }),
        ["pet"] = (new[] { "With the pet in {P}" }, new[] { "With the pet" }),
        ["flowers"] = (new[] { "Flowers in {P}" }, new[] { "Among the flowers" }),
        ["night"] = (new[] { "After dark in {P}" }, new[] { "After dark" }),
        ["wedding"] = (new[] { "Wedding in {P}" }, new[] { "The wedding" }),
        ["museum"] = (new[] { "At the museum in {P}" }, new[] { "At the museum" }),
        ["monument"] = (new[] { "Corners of {P}" }, Array.Empty<string>()),
        ["landscape"] = (new[] { "Views of {P}" }, Array.Empty<string>()),
        ["nature"] = (Array.Empty<string>(), new[] { "Outdoors" }),
        },
    };
}
