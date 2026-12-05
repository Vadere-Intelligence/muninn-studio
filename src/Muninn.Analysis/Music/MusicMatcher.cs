using Muninn.Core.Audio;
using Muninn.Core.Localization;

namespace Muninn.Analysis.Music;

/// <summary>A song placed in the mood space: from its library tags, its audio features, or both.</summary>
public sealed record SongProfile(string Id, string Title, string Source, double Duration, double[] Mood, double Energy, double Bpm, string? Category = null, string? File = null, IReadOnlyList<string>? Tags = null);

/// <summary>Where a song of the library or the person's own sits in the mood space.</summary>
public static class SongMood
{
    private static readonly (string[] Words, string Mood, double Weight)[] Keywords =
    {
        (new[] { "calma", "tranquil", "relax", "calm", "soft", "suave", "ambient", "ambiental", "sunset", "peaceful" }, "calm", 1.0),
        (new[] { "nostalgia", "recuerdo", "memories", "childhood", "infancia", "reflective", "flashback", "reflexiv" }, "nostalgic", 1.0),
        (new[] { "alegre", "upbeat", "happy", "positiv", "ligero", "light", "uplifting", "motivad", "holiday", "vacaciones", "verano", "summer", "playa", "beach", "tropical" }, "joyful", 1.0),
        (new[] { "playful", "juguet", "infantil", "kids", "family", "familia", "ukulele", "ukelele" }, "playful", 1.0),
        (new[] { "fiesta", "party", "celebr", "cumple", "birthday" }, "festive", 1.2),
        (new[] { "epic", "epico", "paisaje", "landscape", "orchestral", "orquesta", "road", "carretera", "driving", "cinematic", "sunrise", "amanecer" }, "epic", 1.0),
        (new[] { "boda", "wedding", "harp", "arpa", "romantic", "pachelbel", "emotiv", "emotional" }, "romantic", 1.0),
    };

    private static readonly Dictionary<string, (string Mood, double Weight)[]> CategoryBase = new(StringComparer.Ordinal)
    {
        ["music-calm"] = new[] { ("calm", 2.0) },
        ["music-happy"] = new[] { ("joyful", 2.0) },
        ["music-cinematic"] = new[] { ("epic", 1.5), ("calm", 0.5) },
        ["music-nostalgic"] = new[] { ("nostalgic", 2.0), ("calm", 0.5) },
    };

    /// <summary>The mood a library entry declares through its category and tags.</summary>
    public static double[] FromManifest(string? category, IEnumerable<string> tags)
    {
        var v = new double[Moods.Count];
        if (category is not null && CategoryBase.TryGetValue(category, out var baseMoods))
        {
            foreach (var (mood, weight) in baseMoods)
            {
                v[Moods.Index(mood)] += weight;
            }
        }

        var folded = tags.Select(AudioLibrary.Fold).ToList();
        foreach (var (words, mood, weight) in Keywords)
        {
            if (folded.Any(t => words.Any(w => t.Contains(AudioLibrary.Fold(w), StringComparison.Ordinal))))
            {
                v[Moods.Index(mood)] += weight;
            }
        }

        return Moods.Normalize(v);
    }

    /// <summary>The mood the sound itself suggests: slow, quiet, minor music is calm or nostalgic; fast, loud, major, bright music is joyful, playful or festive.</summary>
    public static double[] FromFeatures(AudioFeatures f)
    {
        var a = Moods.Clamp01(f.Energy);
        var bright = Moods.Clamp01((f.CentroidHz - 600) / 2400.0);
        var valence = Moods.Clamp01(0.5 + 0.3 * f.Mode + 0.3 * (bright - 0.4));
        var dynamics = Moods.Clamp01(f.DynamicsDb / 8.0);
        var v = new double[Moods.Count];
        v[Moods.Index("calm")] = 1.2 * Math.Pow(1 - a, 1.5) * (0.4 + 0.6 * valence);
        v[Moods.Index("nostalgic")] = 1.1 * Math.Pow(1 - a, 1.2) * (1 - valence) + 0.05;
        v[Moods.Index("romantic")] = 0.35 * (1 - a) * valence;
        v[Moods.Index("joyful")] = a * valence + 0.2 * valence * (1 - Math.Abs(a - 0.5));
        v[Moods.Index("playful")] = 1.3 * Math.Pow(a, 1.2) * valence * bright;
        v[Moods.Index("festive")] = 1.2 * Math.Pow(a, 1.5) * valence;
        v[Moods.Index("epic")] = a * dynamics * (1.1 - 0.4 * valence);
        for (var i = 0; i < v.Length; i++)
        {
            v[i] += 0.02;
        }

        return Moods.Normalize(v);
    }

    /// <summary>A library song: the curated tags weigh more than what the sound suggests; without features the tags alone place it.</summary>
    public static SongProfile ForLibrary(LibraryItem item, AudioFeatures? features, string? file = null)
    {
        var declared = FromManifest(item.Category, item.Tags);
        var mood = features is null ? declared : Moods.Blend(FromFeatures(features), declared, 0.6);
        var energy = features?.Energy ?? Moods.EnergyOf(mood);
        return new SongProfile(item.Id, string.IsNullOrWhiteSpace(item.TitleEs) ? item.Title : item.TitleEs, "library", item.Duration > 0 ? item.Duration : features?.Duration ?? 0, mood, energy, features?.Bpm ?? 0, item.Category, file, item.Tags);
    }

    /// <summary>A song of the person's: only the sound can place it.</summary>
    public static SongProfile ForFile(string file, string title, AudioFeatures features)
    {
        var mood = FromFeatures(features);
        return new SongProfile(file, title, "own", features.Duration, mood, features.Energy, features.Bpm, null, file);
    }
}

/// <summary>How a film paces itself (from its style): 0 = slow and gentle, 1 = fast cuts.</summary>
public static class Pacing
{
    public static double ForStyle(string? style)
    {
        return style switch
        {
            "energetic" => 0.85,
            "travel" => 0.5,
            _ => 0.25,
        };
    }
}

public sealed record MoodChapter(double Start, double Duration, MoodProfile Mood);

public sealed record Suggestion(SongProfile Song, double Score, double MoodMatch, string Reason);

public sealed record PlaylistEntry(SongProfile Song, double Start, double Duration, string Reason, double Score);

/// <summary>Scores songs against the mood of a film, picks a varied top list, and plans which song plays where.</summary>
public static class MusicMatcher
{
    public const double MoodWeight = 0.55;
    public const double EnergyWeight = 0.20;
    public const double TempoWeight = 0.10;
    public const double DurationWeight = 0.15;

    /// <summary>Added when the photos show a subject the song's tags name too (beach photos and a song tagged «playa»).</summary>
    public const double TopicBonus = 0.08;

    private static readonly Dictionary<string, string[]> Topics = new(StringComparer.Ordinal)
    {
        ["de playa y verano"] = new[] { "playa", "beach", "verano", "summer", "tropical" },
        ["de nieve"] = new[] { "nieve", "snow", "winter", "invierno", "navidad", "christmas" },
        ["de Navidad"] = new[] { "navidad", "christmas", "winter", "invierno" },
        ["de boda"] = new[] { "boda", "wedding" },
        ["de pareja"] = new[] { "boda", "wedding", "romantic", "romantico" },
        ["de niños"] = new[] { "kids", "infantil", "playful", "childhood", "infancia" },
        ["de bebés"] = new[] { "kids", "infantil", "childhood", "infancia" },
        ["de cumpleaños"] = new[] { "birthday", "cumple", "party", "fiesta" },
        ["de fiesta"] = new[] { "party", "fiesta", "celebration", "celebr" },
        ["de paisajes"] = new[] { "landscape", "paisaje" },
        ["de paisajes tranquilos"] = new[] { "landscape", "paisaje", "naturaleza" },
        ["de naturaleza"] = new[] { "landscape", "paisaje", "naturaleza", "nature" },
        ["de aventura"] = new[] { "epic", "epico", "travel", "viaje", "road" },
        ["de viaje"] = new[] { "travel", "viaje", "road", "carretera" },
        ["de familia"] = new[] { "family", "familia" },
        ["antiguas de familia"] = new[] { "family", "familia", "memories", "recuerdos" },
        ["de mascotas"] = new[] { "playful", "juguet" },
    };

    private static double TopicMatch(MoodProfile film, SongProfile song)
    {
        if (film.Phrase is null || song.Tags is null || !Topics.TryGetValue(film.Phrase, out var words))
        {
            return 0;
        }

        var tags = song.Tags.Select(AudioLibrary.Fold).ToList();
        return words.Any(w => tags.Any(t => t.Contains(w, StringComparison.Ordinal))) ? TopicBonus : 0;
    }

    /// <summary>The energy the film calls for: its mood and its pace count alike for the mood, a little less for the pace.</summary>
    public static double FilmEnergy(MoodProfile mood, double pace)
    {
        return Moods.Clamp01(0.6 * mood.Energy + 0.4 * pace);
    }

    public static (double Score, double MoodMatch) Score(MoodProfile film, double pace, double filmSeconds, SongProfile song)
    {
        var moodMatch = Moods.Cosine(film.Vector, song.Mood);
        var energy = FilmEnergy(film, pace);
        var energyFit = 1 - Math.Abs(energy - song.Energy);
        var target = 60 + 90 * energy;
        var tempoFit = song.Bpm > 0 ? 1 - Math.Min(1, Math.Abs(song.Bpm - target) / 60.0) : 0.5;
        var score = MoodWeight * moodMatch + EnergyWeight * energyFit + TempoWeight * tempoFit + DurationWeight * DurationFit(song.Duration, filmSeconds) + TopicMatch(film, song);
        return (score, moodMatch);
    }

    /// <summary>1 when the song covers the film (a longer one is just cut, a little less good), less the shorter it is.</summary>
    public static double DurationFit(double song, double film)
    {
        if (film <= 1 || song <= 0)
        {
            return 0.5;
        }

        var ratio = song / film;
        return ratio >= 1 ? (ratio <= 1.6 ? 1.0 : 0.85) : 0.35 + 0.65 * ratio;
    }

    /// <summary>The best songs for the film, one after another: each pick is held back a little when it sounds like one already chosen, so the list is varied.</summary>
    public static List<Suggestion> Suggest(MoodProfile film, double pace, double filmSeconds, IReadOnlyList<SongProfile> songs, int count = 5, ISet<string>? exclude = null, int? currentYear = null)
    {
        var scored = songs.Where(s => exclude is null || !exclude.Contains(s.Id)).Select(s => (Song: s, S: Score(film, pace, filmSeconds, s))).ToList();
        var picked = new List<Suggestion>();
        while (picked.Count < count && scored.Count > 0)
        {
            var best = scored
                .Select(x => (x.Song, x.S, Adjusted: x.S.Score - Similarity(x.Song, picked.Select(p => p.Song))))
                .OrderByDescending(x => x.Adjusted)
                .ThenBy(x => x.Song.Id, StringComparer.Ordinal)
                .First();
            picked.Add(new Suggestion(best.Song, Math.Round(best.S.Score, 4), Math.Round(best.S.MoodMatch, 4), Reasons.Explain(film, best.Song, currentYear)));
            scored.RemoveAll(x => x.Song.Id == best.Song.Id);
        }

        return picked;
    }

    private static double Similarity(SongProfile song, IEnumerable<SongProfile> chosen)
    {
        var penalty = 0.0;
        foreach (var other in chosen)
        {
            var p = 0.10 * Moods.Cosine(song.Mood, other.Mood);
            if (song.Category is not null && song.Category == other.Category)
            {
                p += 0.02;
            }

            penalty = Math.Max(penalty, p);
        }

        return penalty;
    }

    /// <summary>
    /// Runs of chapters whose moods agree (cosine to the run so far at least <paramref name="agree"/>) form a segment; a new song starts where the mood changes.
    /// </summary>
    public static List<MoodChapter> Segments(IReadOnlyList<MoodChapter> chapters, double agree = 0.8)
    {
        var result = new List<MoodChapter>();
        MoodChapter? current = null;
        foreach (var chapter in chapters.OrderBy(c => c.Start))
        {
            if (current is not null && Moods.Cosine(current.Mood.Vector, chapter.Mood.Vector) >= agree)
            {
                var total = current.Duration + chapter.Duration;
                var w = total > 0 ? chapter.Duration / total : 0.5;
                var vector = Moods.Blend(current.Mood.Vector, chapter.Mood.Vector, w);
                var year = current.Mood.MedianYear ?? chapter.Mood.MedianYear;
                var phrase = current.Mood.Phrase ?? chapter.Mood.Phrase;
                current = new MoodChapter(current.Start, total, new MoodProfile(vector, current.Mood.Energy * (1 - w) + chapter.Mood.Energy * w, year, phrase, current.Mood.Photos + chapter.Mood.Photos));
            }
            else
            {
                if (current is not null)
                {
                    result.Add(current);
                }

                current = chapter;
            }
        }

        if (current is not null)
        {
            result.Add(current);
        }

        return result;
    }

    /// <summary>
    /// Songs for the whole film, in playing order, no song twice: for each mood segment the best song left, and more of the same mood when the first one ends
    /// before the segment does. The last song is cut at the end of the film.
    /// </summary>
    public static List<PlaylistEntry> Playlist(IReadOnlyList<MoodChapter> chapters, double pace, double filmSeconds, IReadOnlyList<SongProfile> songs, int? currentYear = null)
    {
        var plan = new List<PlaylistEntry>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var segment in Segments(chapters))
        {
            var covered = 0.0;
            while (covered < segment.Duration - 8 && plan.Count < songs.Count)
            {
                var remaining = segment.Duration - covered;
                var next = Suggest(segment.Mood, pace, remaining, songs, 1, used, currentYear).FirstOrDefault();
                if (next is null)
                {
                    break;
                }

                used.Add(next.Song.Id);
                var start = segment.Start + covered;
                var length = Math.Min(next.Song.Duration > 0 ? next.Song.Duration : remaining, Math.Max(0, filmSeconds - start));
                if (length <= 0)
                {
                    break;
                }

                plan.Add(new PlaylistEntry(next.Song, Math.Round(start, 2), Math.Round(length, 2), next.Reason, next.Score));
                covered += next.Song.Duration > 0 ? next.Song.Duration : remaining;
            }
        }

        return plan;
    }
}

/// <summary>The one short Spanish line that says why a song goes with the photos.</summary>
public static class Reasons
{
    private static readonly Dictionary<string, string> PhraseSlugs = new(StringComparer.Ordinal)
    {
        ["de paisajes tranquilos"] = "calmLandscapes",
        ["de naturaleza"] = "nature",
        ["de nieve"] = "snow",
        ["de playa y verano"] = "beach",
        ["de familia"] = "family",
        ["de comidas"] = "meals",
        ["antiguas"] = "old",
        ["antiguas de familia"] = "oldFamily",
        ["de paisajes"] = "landscapes",
        ["de aventura"] = "adventure",
        ["de viaje"] = "travel",
        ["de ciudad"] = "city",
        ["de deporte"] = "sport",
        ["de boda"] = "wedding",
        ["de pareja"] = "couple",
        ["de niños"] = "children",
        ["de bebés"] = "babies",
        ["de mascotas"] = "pets",
        ["de cumpleaños"] = "birthday",
        ["de fiesta"] = "party",
        ["de Navidad"] = "christmas",
    };

    /// <summary>The mood phrase (kept as a Spanish key such as «de playa y verano») in the current language ("beach and summer" in English).</summary>
    public static string PhraseText(string phrase)
    {
        return PhraseSlugs.TryGetValue(phrase, out var slug) ? Loc.T("analysis.mood.phrase." + slug) : phrase;
    }

    /// <summary>«Tranquila y nostálgica, como tus fotos de 1998» / "Calm and nostalgic, like your photos from 1998".</summary>
    public static string Explain(MoodProfile film, SongProfile song, int? currentYear = null)
    {
        var shared = Enumerable.Range(0, Moods.Count)
            .Where(m => film.Vector[m] >= 0.12 && song.Mood[m] >= 0.12)
            .OrderByDescending(m => film.Vector[m] * song.Mood[m])
            .Take(2)
            .ToList();
        if (shared.Count == 0)
        {
            shared.Add(Moods.Top(song.Mood, 1)[0]);
        }

        var adjectives = shared.Select(m => Loc.T("analysis.mood.adjective." + Moods.Ids[m])).ToList();
        var words = adjectives.Count == 1 ? adjectives[0] : Loc.T("core.list.and", ("a", adjectives[0]), ("b", adjectives[1]));
        var head = char.ToUpperInvariant(words[0]) + words[1..];
        var year = currentYear ?? DateTime.Now.Year;
        string tail;
        if (film.MedianYear is { } y && year - y >= 12 && film.Vector[Moods.Index("nostalgic")] >= 0.2 && shared.Contains(Moods.Index("nostalgic")))
        {
            tail = Loc.T("analysis.mood.tailYear", ("year", y));
        }
        else if (film.Phrase is { } phrase)
        {
            tail = Loc.T("analysis.mood.tailPhrase", ("phrase", PhraseText(phrase)));
        }
        else
        {
            tail = Loc.T("analysis.mood.tail");
        }

        return $"{head}, {tail}";
    }
}
