using System.Text.RegularExpressions;

namespace Muninn.Core.Directing.Suggest;

/// <summary>
/// Every Spanish phrase the suggester can say, in one place, so another language is a second copy of this file rather than a hunt through the code.
/// Tokens: {P} town, {in} " en Gijón" / " entre A y B" / empty, {ys} " · 2019" or empty, {Part}/{part} mañana-tarde-noche, {Wd}/{wd} weekday,
/// {Mes}/{mes} month, {year}, {N} number of days in words, {d} day of the month, {Season}/{season}, {end} end of a route.
/// A template whose tokens cannot be filled is dropped. Written the way people say it: no adverts, no "momentos únicos".
/// </summary>
internal static class PhraseBook
{
    /// <summary>A phrase with its weight and the family it belongs to; <c>Topic</c> ties it to a detected topic; <c>MinDays</c> and <c>MaxDays</c> bound the span of the set.</summary>
    internal sealed record Phrase(string Text, double Weight, string Topic = "", int MinDays = 0, int MaxDays = 999);

    public static readonly string[] Months =
    {
        "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    };

    public static readonly string[] Weekdays = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };

    public static readonly string[] Numbers = { "cero", "un", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez" };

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

    // ---- film titles ----

    /// <summary>Titles built on a topic. {in} and {ys} are filled when the place or the year is known.</summary>
    public static readonly Phrase[] FilmTopic =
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
    };

    // ---- chapter titles ----

    public static readonly Phrase[] ChapterTopic =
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
    };

    /// <summary>Chapter titles that need no topic.</summary>
    public static readonly Phrase[] ChapterPlain =
    {
        new("{Wd}{in}", 0.78, string.Empty, 0, 1), new("{Part} de {wd}{in}", 0.8, string.Empty, 0, 1), new("Un día{in}", 0.5, string.Empty, 0, 1),
        new("{Wd}, {d} de {mes}", 0.55, string.Empty, 0, 1),
        new("{N} días{in}", 0.6, string.Empty, 2), new("{Mes}{in}", 0.55), new("{P}", 0.4),
    };

    // ---- single photos ----

    /// <summary>A thing named in the English description, with what to say about it (with and without a place).</summary>
    internal sealed record ObjectPhrase(Regex Pattern, string[] With, string[] Without);

    public static readonly ObjectPhrase[] Objects =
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
    };

    /// <summary>What to say about a photo from its tags when the description gave nothing.</summary>
    public static readonly Dictionary<string, (string[] With, string[] Without)> TopicPhoto = new(StringComparer.Ordinal)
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
    };
}
