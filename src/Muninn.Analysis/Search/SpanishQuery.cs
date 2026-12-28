using System.Globalization;
using System.Text;

namespace Muninn.Analysis.Search;

/// <summary>What a search sentence means: the words that describe the picture, plus the filters (dates, places, people) found in it.</summary>
public sealed record ParsedQuery
{
    /// <summary>Spanish words left for the content search, in order.</summary>
    public List<string> Words { get; init; } = new();

    public List<int> Years { get; init; } = new();

    /// <summary>1..12.</summary>
    public List<int> Months { get; init; } = new();

    /// <summary>Days of the month, 1 to 31: only those written beside a month («10 de junio», «june 10», «2026-06-10»).</summary>
    public List<int> Days { get; init; } = new();

    /// <summary>Normalised place names found in the sentence.</summary>
    public List<string> Places { get; init; } = new();

    /// <summary>1-based numbers of the "Persona N" the sentence asks for.</summary>
    public List<int> People { get; init; } = new();

    public bool HasFilters => Years.Count > 0 || Months.Count > 0 || Days.Count > 0 || Places.Count > 0 || People.Count > 0;
}

/// <summary>
/// Free-text Spanish queries for the photo search. CLIP only reads English, so the content words go through a small built-in lexicon (the
/// everyday things people photograph); words it does not know (names, brands, cognates such as «hotel» or «pizza») pass through unchanged.
/// Dates, places and "persona N" are taken out first and become filters.
/// </summary>
public static class SpanishQuery
{
    private static readonly string[] Stop =
    {
        "un", "una", "unos", "unas", "el", "la", "los", "las", "lo", "de", "del", "al", "en", "con", "sin", "y", "e", "o", "u", "a", "que", "por", "para", "mi", "mis", "tu", "su", "sus",
        "fotos", "foto", "imagen", "imagenes", "donde", "hay", "salen", "sale", "aparece", "aparecen", "muestra", "ver", "busca", "buscar", "quiero", "todas", "todos", "algo", "como", "es", "son", "se", "ese", "esa", "este", "esta",
        "cuando", "estoy", "estamos", "estan", "esta", "estaba", "durante", "sobre", "entre", "hacia", "desde",
    };

    private static readonly string[] MonthNames = { "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre" };

    /// <summary>Spanish name of a month (1..12).</summary>
    public static string MonthName(int month)
    {
        return MonthNames[Math.Clamp(month, 1, 12) - 1];
    }

    // The search also understands the English words for dates, as the app can be used in English (the content words already pass through to CLIP unchanged).
    private static readonly string[] EnglishMonthNames = { "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december" };

    private static readonly Dictionary<string, int[]> EnglishSeasons = new(StringComparer.Ordinal)
    {
        ["summer"] = new[] { 6, 7, 8 },
        ["winter"] = new[] { 12, 1, 2 },
        ["spring"] = new[] { 3, 4, 5 },
        ["autumn"] = new[] { 9, 10, 11 },
    };

    private static readonly Dictionary<string, int[]> Seasons = new(StringComparer.Ordinal)
    {
        ["verano"] = new[] { 6, 7, 8 },
        ["invierno"] = new[] { 12, 1, 2 },
        ["primavera"] = new[] { 3, 4, 5 },
        ["otono"] = new[] { 9, 10, 11 },
    };

    private static readonly Dictionary<string, string> Lexicon = BuildLexicon();

    private const string Accented = "áàâäãåéèêëíìîïóòôöõúùûüñçý";
    private const string Plain = "aaaaaaeeeeiiiiooooouuuuncy";

    /// <summary>
    /// Lower case without accents or ñ: «Atardecer», «atardécer» and «ATARDECER» are the same word. Done letter by letter: the server runs with
    /// invariant globalization, where <c>string.Normalize</c> does nothing for non-ASCII text.
    /// </summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            var at = Accented.IndexOf(c, StringComparison.Ordinal);
            if (at >= 0)
            {
                sb.Append(Plain[at]);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <param name="knownPlaces">Names of the places of the library (towns, regions, countries), as they are written there.</param>
    public static ParsedQuery Parse(string text, IEnumerable<string> knownPlaces)
    {
        var normalized = " " + string.Join(' ', Tokenize(text)) + " ";
        var years = new List<int>();
        var months = new List<int>();
        var places = new List<string>();
        var people = new List<int>();

        // places first (they may be several words: «Nueva York», «Costa Rica»)
        foreach (var place in knownPlaces.Select(Normalize).Where(p => p.Length >= 3).Distinct().OrderByDescending(p => p.Length))
        {
            var needle = " " + place + " ";
            if (normalized.Contains(needle, StringComparison.Ordinal))
            {
                places.Add(place);
                normalized = normalized.Replace(needle, " ", StringComparison.Ordinal);
            }
        }

        var words = new List<string>();
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var day = DayIn(tokens);
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t is "persona" or "personas" or "person" && i + 1 < tokens.Length && int.TryParse(tokens[i + 1], out var n) && n is > 0 and < 1000)
            {
                people.Add(n);
                i++;
                continue;
            }

            if (t.Length == 4 && int.TryParse(t, out var year) && year is >= 1990 and <= 2100)
            {
                years.Add(year);
                if (IsWholeDate(tokens, i))
                {
                    months.Add(int.Parse(tokens[++i], CultureInfo.InvariantCulture));
                }

                continue;
            }

            // with the words of «the 10th of june»
            if (i == day || (i == day - 1 && t == "the") || (i == day + 1 && t == "of"))
            {
                continue;
            }

            if (MonthOf(t) is { } month)
            {
                months.Add(month);
                continue;
            }

            if (Seasons.TryGetValue(t, out var seasonMonths) || EnglishSeasons.TryGetValue(t, out seasonMonths))
            {
                months.AddRange(seasonMonths);
                continue;
            }

            if (Array.IndexOf(Stop, t) >= 0)
            {
                continue;
            }

            words.Add(t);
        }

        return new ParsedQuery { Words = words, Years = years, Months = months.Distinct().ToList(), Days = day is { } at ? new List<int> { DayOf(tokens[at])!.Value } : new List<int>(), Places = places, People = people };
    }

    /// <summary>January is 1.</summary>
    private static int? MonthOf(string token)
    {
        var month = Math.Max(Array.IndexOf(MonthNames, token), Array.IndexOf(EnglishMonthNames, token));
        return month >= 0 ? month + 1 : null;
    }

    private static bool IsYear(string token)
    {
        return token.Length == 4 && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1990 and <= 2100;
    }

    /// <summary>2026-06-10, from its year.</summary>
    private static bool IsWholeDate(string[] tokens, int year)
    {
        return year + 2 < tokens.Length && IsYear(tokens[year]) && tokens[year + 1].Length == 2 && DayOf(tokens[year + 1]) is <= 12 && tokens[year + 2].Length == 2 && DayOf(tokens[year + 2]) is not null;
    }

    /// <summary>
    /// Where the day of the sentence is: beside its month («10 de junio») or, after it, only when nothing or a year follows («june 10, 2026»), for a number there may count
    /// something else («junio 2 perros»). With another day beside it («del 10 al 11 de junio») there is none: one of the two would hide the photos of the others, and the
    /// month has them all.
    /// </summary>
    private static int? DayIn(string[] tokens)
    {
        int? found = null;
        for (var i = 0; i < tokens.Length; i++)
        {
            int at;
            var from = i;
            if (IsWholeDate(tokens, i))
            {
                at = i + 2;
            }
            else if (MonthOf(tokens[i]) is null)
            {
                continue;
            }
            else
            {
                var before = i > 0 && tokens[i - 1] is "de" or "of" ? i - 2 : i - 1;
                at = IsDay(tokens, before) ? before : i + 1;
                if (!IsDay(tokens, at))
                {
                    continue;
                }

                from = at;
                var next = at + 1;
                while (at > i && next < tokens.Length && tokens[next] is "de" or "del" or "of")
                {
                    next++;
                }

                if (at > i && next < tokens.Length && !IsYear(tokens[next]))
                {
                    if (OtherDayBeside(tokens, from, at))
                    {
                        return null;
                    }

                    continue;
                }
            }

            if (OtherDayBeside(tokens, from, at) || (found is { } first && DayOf(tokens[first]) != DayOf(tokens[at])))
            {
                return null;
            }

            found = at;
            i = Math.Max(i, at);
        }

        return found;
    }

    /// <summary>Whether another day goes with this one, past the words that join them, the month and the year.</summary>
    /// <param name="from">Where the date begins: before the day in 2026-06-10.</param>
    private static bool OtherDayBeside(string[] tokens, int from, int day)
    {
        foreach (var step in new[] { -1, 1 })
        {
            var i = step < 0 ? from - 1 : day + 1;
            while (i >= 0 && i < tokens.Length && (Array.IndexOf(Joins, tokens[i]) >= 0 || MonthOf(tokens[i]) is not null || IsYear(tokens[i])))
            {
                i += step;
            }

            if (IsDay(tokens, i) && DayOf(tokens[i]) != DayOf(tokens[day]))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] Joins = { "a", "al", "y", "e", "o", "u", "de", "del", "el", "hasta", "dia", "to", "and", "or", "of", "the", "until", "till", "through", "day" };

    /// <summary>The number of a person («persona 2») is no day.</summary>
    private static bool IsDay(string[] tokens, int at)
    {
        return at >= 0 && at < tokens.Length && DayOf(tokens[at]) is not null && !(at > 0 && tokens[at - 1] is "persona" or "personas" or "person");
    }

    /// <summary>10, or 10th.</summary>
    private static int? DayOf(string token)
    {
        var digits = token.Length > 2 && token[^2..] is "st" or "nd" or "rd" or "th" ? token[..^2] : token;
        return digits.Length <= 2 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 1 and <= 31 ? day : null;
    }

    /// <summary>The English sentence CLIP reads for the content words, or null when there are none.</summary>
    public static string? ToEnglish(IReadOnlyList<string> words)
    {
        if (words.Count == 0)
        {
            return null;
        }

        var english = new List<string>();
        foreach (var w in words)
        {
            english.Add(Translate(w));
        }

        return "a photo of " + string.Join(' ', english);
    }

    private static string Translate(string word)
    {
        if (Lexicon.TryGetValue(word, out var found))
        {
            return found;
        }

        // plurals and feminine forms of words the lexicon has in the singular masculine
        foreach (var stem in Stems(word))
        {
            if (Lexicon.TryGetValue(stem, out found))
            {
                return found;
            }
        }

        return word;
    }

    private static IEnumerable<string> Stems(string word)
    {
        if (word.EndsWith("es", StringComparison.Ordinal) && word.Length > 4)
        {
            yield return word[..^2];
        }

        if (word.EndsWith('s') && word.Length > 3)
        {
            yield return word[..^1];
        }

        if (word.EndsWith('a') && word.Length > 3)
        {
            yield return word[..^1] + "o";
        }
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in Normalize(text))
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0)
            {
                yield return sb.ToString();
                sb.Clear();
            }
        }

        if (sb.Length > 0)
        {
            yield return sb.ToString();
        }
    }

    private static Dictionary<string, string> BuildLexicon()
    {
        // word=english; groups separated by ';'. Keys are written without accents.
        const string data =
            "playa=beach;mar=sea;oceano=ocean;costa=coast;orilla=shore;arena=sand;ola=wave;olas=waves;isla=island;puerto=harbour;barco=boat;barcos=boats;velero=sailing boat;nadar=swimming;piscina=swimming pool;buceo=diving;" +
            "atardecer=sunset;puesta=sunset;amanecer=sunrise;ocaso=sunset;noche=night;nocturna=night;dia=daytime;cielo=sky;nube=cloud;nubes=clouds;sol=sun;luna=moon;estrellas=stars;lluvia=rain;tormenta=storm;niebla=fog;arcoiris=rainbow;" +
            "montana=mountain;montanas=mountains;monte=mountain;cumbre=summit;valle=valley;rio=river;lago=lake;cascada=waterfall;bosque=forest;arbol=tree;arboles=trees;hojas=leaves;campo=countryside;prado=meadow;desierto=desert;volcan=volcano;cueva=cave;acantilado=cliff;" +
            "nieve=snow;nevado=snowy;hielo=ice;esqui=skiing;invierno=winter;otono=autumn;primavera=spring;verano=summer;" +
            "ciudad=city;calle=street;plaza=square;edificio=building;edificios=buildings;puente=bridge;torre=tower;catedral=cathedral;iglesia=church;castillo=castle;palacio=palace;mezquita=mosque;templo=temple;monumento=monument;museo=museum;ruinas=ruins;estatua=statue;fuente=fountain;mercado=market;tienda=shop;" +
            "casa=house;hogar=home;salon=living room;cocina=kitchen;dormitorio=bedroom;habitacion=room;bano=bathroom;jardin=garden;terraza=terrace;balcon=balcony;ventana=window;puerta=door;escaleras=stairs;" +
            "perro=dog;perros=dogs;cachorro=puppy;gato=cat;gatos=cats;gatito=kitten;caballo=horse;vaca=cow;oveja=sheep;cerdo=pig;pollo=chicken;pajaro=bird;pajaros=birds;ave=bird;pato=duck;aguila=eagle;loro=parrot;pez=fish;peces=fish;delfin=dolphin;ballena=whale;tortuga=turtle;mariposa=butterfly;abeja=bee;insecto=insect;serpiente=snake;lagarto=lizard;rana=frog;" +
            "leon=lion;tigre=tiger;elefante=elephant;jirafa=giraffe;mono=monkey;oso=bear;lobo=wolf;zorro=fox;ciervo=deer;conejo=rabbit;ardilla=squirrel;mascota=pet;animal=animal;animales=animals;zoo=zoo;" +
            "flor=flower;flores=flowers;rosa=rose;girasol=sunflower;planta=plant;plantas=plants;cesped=grass;hierba=grass;seta=mushroom;" +
            "comida=food;cena=dinner;almuerzo=lunch;desayuno=breakfast;plato=dish;mesa=table;restaurante=restaurant;bar=bar;cafe=coffee;te=tea;vino=wine;cerveza=beer;cocktail=cocktail;copa=glass of wine;tarta=cake;pastel=cake;pan=bread;queso=cheese;jamon=ham;carne=meat;pescado=fish dish;marisco=seafood;paella=paella;ensalada=salad;fruta=fruit;frutas=fruits;verdura=vegetables;helado=ice cream;chocolate=chocolate;postre=dessert;barbacoa=barbecue;" +
            "persona=person;personas=people;gente=people;hombre=man;mujer=woman;nino=child;nina=girl;ninos=children;bebe=baby;chico=boy;chica=girl;amigos=friends;amigas=friends;familia=family;pareja=couple;abuelo=grandfather;abuela=grandmother;abuelos=grandparents;padres=parents;madre=mother;padre=father;hermanos=siblings;novios=newlyweds;" +
            "retrato=portrait;selfi=selfie;selfie=selfie;grupo=group of people;multitud=crowd;" +
            "boda=wedding;novia=bride;novio=groom;fiesta=party;cumpleanos=birthday;navidad=christmas;pascua=easter;carnaval=carnival;desfile=parade;concierto=concert;baile=dancing;bailando=dancing;musica=music;festival=festival;fuegos=fireworks;fuegosartificiales=fireworks;graduacion=graduation;bautizo=baptism;" +
            "deporte=sport;futbol=football;baloncesto=basketball;tenis=tennis;correr=running;carrera=race;bicicleta=bicycle;ciclismo=cycling;senderismo=hiking;excursion=hike;camping=camping;pesca=fishing;surf=surfing;natacion=swimming;gimnasio=gym;yoga=yoga;escalada=climbing;golf=golf;" +
            "coche=car;coches=cars;moto=motorcycle;tren=train;autobus=bus;avion=aeroplane;aeropuerto=airport;estacion=station;barca=boat;carretera=road;camino=path;viaje=trip;vacaciones=holiday;playero=beach;" +
            "atardecer=sunset;paisaje=landscape;panoramica=panorama;vistas=view;vista=view;naturaleza=nature;horizonte=horizon;" +
            "juguete=toy;juguetes=toys;regalo=gift;regalos=gifts;libro=book;libros=books;pantalla=screen;ordenador=computer;movil=phone;documento=document;recibo=receipt;" +
            "arte=art;cuadro=painting;pintura=painting;escultura=sculpture;graffiti=graffiti;" +
            "rojo=red;roja=red;azul=blue;verde=green;amarillo=yellow;amarilla=yellow;naranja=orange;morado=purple;rosado=pink;negro=black;blanco=white;blanca=white;gris=grey;dorado=golden;" +
            "grande=large;pequeno=small;antiguo=old;antigua=old;viejo=old;nuevo=new;bonito=beautiful;bonita=beautiful;hermoso=beautiful;oscuro=dark;luminoso=bright;" +
            "interior=indoors;exterior=outdoors;vacia=empty;lleno=crowded;" +
            "escuela=school;colegio=school;universidad=university;oficina=office;trabajo=work;hospital=hospital;iglesias=churches;cementerio=cemetery;" +
            "tapas=tapas;pizza=pizza;hamburguesa=burger;sushi=sushi;pasta=pasta;tortilla=omelette;churros=churros;" +
            "espana=spain;francia=france;italia=italy;portugal=portugal;alemania=germany;inglaterra=england;grecia=greece;marruecos=morocco;mexico=mexico;japon=japan;china=china;" +
            "cielo_nublado=cloudy sky;ocaso_rojo=red sunset";
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in data.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = pair.IndexOf('=');
            if (i > 0)
            {
                map[pair[..i]] = pair[(i + 1)..];
            }
        }

        return map;
    }
}
