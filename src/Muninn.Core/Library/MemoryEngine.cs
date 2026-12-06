using System.Globalization;
using Muninn.Core.Directing;
using Muninn.Core.Localization;

namespace Muninn.Core.Library;

/// <summary>
/// «Recuerdos»: looks through the library index and proposes ready-made films. Pure and offline: the input is the list of items (date, GPS, place, faces,
/// tags, aesthetic score), the output at most <see cref="MemoryOptions.Max"/> suggestions ranked by quality. Five kinds:
/// <list type="bullet">
/// <item><c>trip</c>: runs of photos far from home. Home is the most common place of the library (its median coordinates); photos more than
/// <see cref="HomeRadiusKm"/> from it form a trip, cut where two of them are more than <see cref="TripGapHours"/> apart, or far apart in space and in time.</item>
/// <item><c>ago</c>: this week in past years.</item>
/// <item><c>day</c>: a day with unusually many photos (a wedding, a birthday).</item>
/// <item><c>person</c>: a year with a named person.</item>
/// <item><c>season</c>: a whole season, with a good spread of photos.</item>
/// </list>
/// </summary>
public static class MemoryEngine
{
    public const double HomeRadiusKm = 50;
    public const double TripGapHours = 36;
    public const int MinTripItems = 12;
    public const int MinTripGood = 8;
    public const int MinGpsItems = 20;
    public const int MinAgoItems = 15;
    public const int MinAgoGood = 8;
    public const int MinBigDayItems = 30;
    public const double BigDayTimesMedian = 4;
    public const int MinPersonItems = 40;
    public const int MinPersonMonths = 5;
    public const int MinSeasonItems = 40;
    public const int MinSeasonWeeks = 6;
    public const int MaxPerKind = 3;

    /// <summary>A photo with an aesthetic score at or above this counts as good (the LAION predictor is centred near 5).</summary>
    public const double GoodAesthetic = 4.8;

    /// <summary>The most photos a film made from one suggestion starts with (the best ones, in date order).</summary>
    public const int MaxFilmItems = 400;

    private const double JaccardDuplicate = 0.6;

    private sealed class Candidate
    {
        public required string Kind { get; init; }

        public string? Subject { get; init; }

        public required DateOnly KeyFrom { get; init; }

        public required DateOnly KeyTo { get; init; }

        public required List<MemoryItem> Items { get; init; }

        /// <summary>The span the photos are spread over (what <see cref="Spread"/> is measured against).</summary>
        public required DateTime SpanFrom { get; init; }

        public required DateTime SpanTo { get; init; }

        public double Score { get; set; }

        // kind specific
        public string? City { get; set; }

        public string[] Countries { get; set; } = Array.Empty<string>();

        public int Km { get; set; }

        public int AgoYears { get; set; }

        public int Days { get; set; }

        public string? PersonName { get; set; }

        public int Year { get; set; }

        public string? SeasonId { get; set; }

        public int SeasonYearEnd { get; set; }

        public int Weeks { get; set; }

        public int Months { get; set; }

        public int Ratio { get; set; }

        public string Key => MemoryKeys.Of(Kind, Subject, KeyFrom, KeyTo);
    }

    public static IReadOnlyList<Memory> Compute(IReadOnlyList<MemoryItem> source, MemoryOptions? options = null)
    {
        options ??= new MemoryOptions();
        var items = source.Where(i => i.TakenAt > 0).OrderBy(i => i.TakenAt).ThenBy(i => i.Id).ToList();
        if (items.Count == 0 || options.Max <= 0)
        {
            return Array.Empty<Memory>();
        }

        var candidates = new List<Candidate>();
        candidates.AddRange(Trips(items));
        candidates.AddRange(AgoWeeks(items, options.Now));
        candidates.AddRange(BigDays(items));
        candidates.AddRange(People(items, options.People));
        candidates.AddRange(Seasons(items, options.Now));

        foreach (var c in candidates)
        {
            c.Score = ScoreOf(c);
        }

        var alive = candidates
            .Where(c => !options.Dismissed.Any(d => MemoryKeys.Matches(d, c.Kind, c.Subject, c.KeyFrom, c.KeyTo, c.Key)))
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .ToList();

        var chosen = Choose(alive, options.Max);
        return chosen.Select(c => Finish(c, options)).OrderByDescending(m => m.Score).ThenBy(m => m.Key, StringComparer.Ordinal).ToList();
    }

    // ---------- choosing ----------

    /// <summary>Best first, no two suggestions that are the same photos, a few of each kind first and then whatever is left to fill the row.</summary>
    private static List<Candidate> Choose(List<Candidate> ranked, int max)
    {
        var kept = new List<Candidate>();
        var sets = new List<HashSet<long>>();
        foreach (var c in ranked)
        {
            var ids = c.Items.Select(i => i.Id).ToHashSet();
            var same = false;
            foreach (var other in sets)
            {
                var inter = ids.Count < other.Count ? ids.Count(other.Contains) : other.Count(ids.Contains);
                var union = ids.Count + other.Count - inter;
                if (union > 0 && (double)inter / union >= JaccardDuplicate)
                {
                    same = true;
                    break;
                }
            }

            if (!same)
            {
                kept.Add(c);
                sets.Add(ids);
            }
        }

        var chosen = new List<Candidate>();
        bool OnePerSubject(Candidate c) => c.Kind != "person" || !chosen.Any(x => x.Kind == c.Kind && x.Subject == c.Subject);
        foreach (var c in kept)
        {
            if (chosen.Count >= max)
            {
                break;
            }

            if (chosen.Count(x => x.Kind == c.Kind) < MaxPerKind && OnePerSubject(c))
            {
                chosen.Add(c);
            }
        }

        foreach (var c in kept)
        {
            if (chosen.Count >= max)
            {
                break;
            }

            if (!chosen.Contains(c) && OnePerSubject(c))
            {
                chosen.Add(c);
            }
        }

        return chosen;
    }

    // ---------- quality ----------

    private static bool IsGood(MemoryItem i)
    {
        if (i.IsVideo || i.Rating >= 4)
        {
            return true;
        }

        return i.Aesthetic is not > 0 || i.Aesthetic >= GoodAesthetic;
    }

    /// <summary>0..1: the aesthetic score as a share of the useful range (unknown is middling), with a push for stars.</summary>
    private static double Quality(MemoryItem i)
    {
        var q = i.Aesthetic is > 0 ? Math.Clamp((i.Aesthetic.Value - 4.0) / 3.0, 0, 1) : 0.5;
        if (i.Rating >= 4)
        {
            q += 0.15;
        }

        return Math.Clamp(q, 0, 1);
    }

    private static double Target(string kind) => kind switch
    {
        "trip" => 60,
        "ago" => 40,
        "day" => 80,
        "person" => 120,
        _ => 150,
    };

    private static double Prior(string kind) => kind switch
    {
        "trip" => 1.0,
        "person" => 0.95,
        "ago" => 0.92,
        "day" => 0.9,
        _ => 0.8,
    };

    private static double ScoreOf(Candidate c)
    {
        var items = c.Items;
        var good = items.Count(IsGood);
        var volume = Math.Min(1.0, good / Target(c.Kind));
        var spread = Spread(items, c.SpanFrom, c.SpanTo);
        var faces = Math.Min(1.0, items.Count(i => i.Faces > 0) / (double)items.Count * 1.5);
        var best = items.Select(Quality).OrderByDescending(q => q).Take(30).DefaultIfEmpty(0).Average();
        var raw = (0.35 * volume) + (0.20 * spread) + (0.15 * faces) + (0.30 * best);
        return Math.Round(raw * Prior(c.Kind), 4);
    }

    /// <summary>Share of 12 equal slices of <paramref name="from"/>..<paramref name="to"/> that hold at least one photo (a film that is all from one hour is not a good film).</summary>
    public static double Spread(IReadOnlyList<MemoryItem> items, DateTime from, DateTime to)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var span = (to - from).TotalSeconds;
        if (span < 60)
        {
            return 0.1;
        }

        const int bins = 12;
        var seen = new bool[bins];
        foreach (var i in items)
        {
            var at = (int)Math.Floor((i.Time - from).TotalSeconds / span * bins);
            seen[Math.Clamp(at, 0, bins - 1)] = true;
        }

        return seen.Count(s => s) / (double)bins;
    }

    // ---------- trips ----------

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0)
        {
            return 0;
        }

        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    /// <summary>Home: the most common place of the whole library, as the median coordinates of its photos (null when there are too few located photos to say).</summary>
    public static (double Lat, double Lon)? InferHome(IReadOnlyList<MemoryItem> items)
    {
        var gps = items.Where(i => i.HasGps).ToList();
        if (gps.Count < MinGpsItems)
        {
            return null;
        }

        List<MemoryItem> at;
        var named = gps.Where(i => !string.IsNullOrWhiteSpace(i.Place)).GroupBy(i => i.Place!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
        if (named is not null)
        {
            at = named.ToList();
        }
        else
        {
            // no place names (the offline data is missing): the busiest cell of half a degree
            at = gps.GroupBy(i => ((int)Math.Floor(i.Lat!.Value * 2), (int)Math.Floor(i.Lon!.Value * 2))).OrderByDescending(g => g.Count()).First().ToList();
        }

        return (Median(at.Select(i => i.Lat!.Value)), Median(at.Select(i => i.Lon!.Value)));
    }

    private static double FromHome((double Lat, double Lon) home, MemoryItem i) => MapPlanner.DistanceKm(home.Lat, home.Lon, i.Lat!.Value, i.Lon!.Value);

    private static string? CityOf(MemoryItem i)
    {
        if (string.IsNullOrWhiteSpace(i.Place))
        {
            return null;
        }

        var first = i.Place.Split(',')[0].Trim();
        return first.Length == 0 ? null : first;
    }

    private static IEnumerable<Candidate> Trips(List<MemoryItem> items)
    {
        if (InferHome(items) is not { } home)
        {
            yield break;
        }

        var away = items.Where(i => i.HasGps && FromHome(home, i) > HomeRadiusKm).ToList();
        var runs = new List<List<MemoryItem>>();
        foreach (var i in away)
        {
            var run = runs.Count > 0 ? runs[^1] : null;
            if (run is not null)
            {
                var last = run[^1];
                var gap = (i.Time - last.Time).TotalHours;
                var jump = MapPlanner.DistanceKm(last.Lat!.Value, last.Lon!.Value, i.Lat!.Value, i.Lon!.Value);
                if (gap <= TripGapHours && !(gap > 18 && jump > 400))
                {
                    run.Add(i);
                    continue;
                }
            }

            runs.Add(new List<MemoryItem> { i });
        }

        foreach (var run in runs)
        {
            var from = run[0].Time;
            var to = run[^1].Time;
            // photos without GPS taken during the trip belong to it (cameras, scans, old phones)
            var inside = items.Where(i => !i.HasGps && i.Time >= from && i.Time <= to).ToList();
            var all = run.Concat(inside).OrderBy(i => i.TakenAt).ThenBy(i => i.Id).ToList();
            var days = all.Select(i => i.Day).Distinct().Count();
            if (all.Count < MinTripItems || all.Count(IsGood) < MinTripGood || (to - from).TotalDays > 60)
            {
                continue;
            }

            var cities = run.Select(CityOf).Where(c => c is not null).GroupBy(c => c!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
            var countries = run.Where(i => !string.IsNullOrWhiteSpace(i.Country)).GroupBy(i => i.Country!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToArray();
            var dominant = cities.Count > 0 && cities[0].Count() >= run.Count * 0.45 ? cities[0].Key : null;
            var km = (int)(Math.Round(Median(run.Select(i => FromHome(home, i))) / 10) * 10);
            yield return new Candidate
            {
                Kind = "trip",
                KeyFrom = all[0].Day,
                KeyTo = all[^1].Day,
                Items = all,
                SpanFrom = all[0].Time,
                SpanTo = all[^1].Time,
                City = dominant,
                Countries = countries,
                Km = Math.Max(km, 50),
                Days = days,
            };
        }
    }

    // ---------- this week in past years ----------

    private static IEnumerable<Candidate> AgoWeeks(List<MemoryItem> items, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var firstYear = items[0].Day.Year;
        for (var back = 1; today.Year - back >= firstYear && back <= 15; back++)
        {
            var from = weekStart.AddYears(-back);
            var to = from.AddDays(6);
            var inside = items.Where(i => i.Day >= from && i.Day <= to).ToList();
            if (inside.Count < MinAgoItems || inside.Count(IsGood) < MinAgoGood)
            {
                continue;
            }

            yield return new Candidate
            {
                Kind = "ago",
                KeyFrom = from,
                KeyTo = to,
                Items = inside,
                SpanFrom = from.ToDateTime(TimeOnly.MinValue),
                SpanTo = to.ToDateTime(new TimeOnly(23, 59, 59)),
                AgoYears = back,
                Year = from.Year,
                Days = inside.Select(i => i.Day).Distinct().Count(),
            };
        }
    }

    // ---------- big days ----------

    private static IEnumerable<Candidate> BigDays(List<MemoryItem> items)
    {
        var byDay = items.GroupBy(i => i.Day).ToDictionary(g => g.Key, g => g.ToList());
        if (byDay.Count < 5)
        {
            yield break;
        }

        var median = Median(byDay.Values.Select(v => (double)v.Count));
        var threshold = Math.Max(MinBigDayItems, median * BigDayTimesMedian);
        foreach (var (day, list) in byDay.OrderBy(p => p.Key))
        {
            if (list.Count < threshold || list.Count(IsGood) < MinBigDayItems / 2 || list.Select(i => i.Time.Hour).Distinct().Count() < 3)
            {
                continue;
            }

            yield return new Candidate
            {
                Kind = "day",
                KeyFrom = day,
                KeyTo = day,
                Items = list,
                SpanFrom = list[0].Time,
                SpanTo = list[^1].Time,
                Ratio = (int)Math.Max(2, Math.Floor(list.Count / Math.Max(1.0, median))),
            };
        }
    }

    // ---------- people ----------

    private static IEnumerable<Candidate> People(List<MemoryItem> items, IReadOnlyDictionary<long, string> people)
    {
        if (people.Count == 0)
        {
            yield break;
        }

        foreach (var (personId, name) in people.OrderBy(p => p.Key))
        {
            var mine = items.Where(i => i.People.Contains(personId)).ToList();
            foreach (var year in mine.GroupBy(i => i.Day.Year).OrderBy(g => g.Key))
            {
                var list = year.ToList();
                var months = list.Select(i => i.Day.Month).Distinct().Count();
                if (list.Count < MinPersonItems || months < MinPersonMonths || list.Count(IsGood) < MinPersonItems / 2)
                {
                    continue;
                }

                yield return new Candidate
                {
                    Kind = "person",
                    Subject = personId.ToString(CultureInfo.InvariantCulture),
                    KeyFrom = new DateOnly(year.Key, 1, 1),
                    KeyTo = new DateOnly(year.Key, 12, 31),
                    Items = list,
                    SpanFrom = new DateTime(year.Key, 1, 1),
                    SpanTo = new DateTime(year.Key, 12, 31, 23, 59, 59),
                    PersonName = name,
                    Year = year.Key,
                    Months = months,
                };
            }
        }
    }

    // ---------- seasons ----------

    private static readonly string[] NorthSeasons = { "winter", "spring", "summer", "autumn" };
    private static readonly string[] SouthSeasons = { "summer", "autumn", "winter", "spring" };

    private static IEnumerable<Candidate> Seasons(List<MemoryItem> items, DateTime now)
    {
        var lats = items.Where(i => i.HasGps).Select(i => i.Lat!.Value).ToList();
        var south = lats.Count >= 10 && Median(lats) < -5;
        var names = south ? SouthSeasons : NorthSeasons;
        var today = DateOnly.FromDateTime(now);
        var first = items[0].Day;
        var last = items[^1].Day;
        // seasons start in December, March, June and September; the winter that starts in December of year y ends in February of y + 1
        for (var year = first.Year - 1; year <= last.Year; year++)
        {
            for (var q = 0; q < 4; q++)
            {
                var startMonth = q == 0 ? 12 : (q * 3);
                var from = new DateOnly(year, startMonth, 1);
                var to = from.AddMonths(3).AddDays(-1);
                if (to < first || from > last || from > today)
                {
                    continue;
                }

                // the season has to be over, or well under way
                if (to >= today && today.DayNumber - from.DayNumber < 60)
                {
                    continue;
                }

                var inside = items.Where(i => i.Day >= from && i.Day <= to).ToList();
                var weeks = inside.Select(i => (i.Day.DayNumber - from.DayNumber) / 7).Distinct().Count();
                if (inside.Count < MinSeasonItems || weeks < MinSeasonWeeks || inside.Count(IsGood) < MinSeasonItems * 5 / 8)
                {
                    continue;
                }

                var id = names[q];
                yield return new Candidate
                {
                    Kind = "season",
                    KeyFrom = from,
                    KeyTo = to,
                    Items = inside,
                    SpanFrom = from.ToDateTime(TimeOnly.MinValue),
                    SpanTo = to.ToDateTime(new TimeOnly(23, 59, 59)),
                    SeasonId = id,
                    Year = from.Year,
                    SeasonYearEnd = to.Year,
                    Weeks = weeks,
                };
            }
        }
    }

    // ---------- the finished suggestion ----------

    private static readonly string[] WeddingWords = { "boda", "wedding", "novia", "novio", "bride", "groom" };
    private static readonly string[] PartyWords = { "cumpleanos", "birthday", "fiesta", "party", "cumple" };
    private static readonly string[] ChristmasWords = { "navidad", "christmas", "nochebuena", "reyes" };

    private static bool TagShare(IReadOnlyList<MemoryItem> items, string[] words, double share)
    {
        var hits = items.Count(i => i.Tags.Any(t => words.Any(w => TextFold.Fold(t).Contains(w, StringComparison.Ordinal))));
        return hits >= Math.Max(2, items.Count * share);
    }

    private static Memory Finish(Candidate c, MemoryOptions options)
    {
        var items = c.Items;
        var labels = LabelsOf(items, options.Labeler);
        double LabelShare(string label)
        {
            if (labels.Count == 0)
            {
                return 0;
            }

            return labels.Values.Count(l => l.Contains(label)) / (double)labels.Count;
        }

        var wedding = LabelShare("wedding") >= 0.25 || TagShare(items, WeddingWords, 0.2);
        var party = LabelShare("party") >= 0.30 || TagShare(items, PartyWords, 0.2);
        var christmas = items.Count(i => IsChristmas(i.Day)) >= items.Count * 0.6 || TagShare(items, ChristmasWords, 0.3);
        var theme = wedding ? "boda" : christmas ? "navidad" : party ? "cumpleanos" : c.Kind switch
        {
            "trip" => "viaje",
            "ago" => "retro",
            _ => "familia",
        };

        var photos = items.Count(i => !i.IsVideo);
        var videos = items.Count - photos;
        var what = Counted(photos, videos);
        string title;
        string reason;
        switch (c.Kind)
        {
            case "trip":
                title = TripTitle(c);
                reason = Loc.T("memories.trip.reason", ("what", what), ("km", c.Km), ("count", c.Days));
                break;
            case "ago":
                title = Loc.T("memories.ago.title", ("count", c.AgoYears));
                reason = Loc.T("memories.ago.reason", ("year", c.Year), ("what", what));
                break;
            case "day":
                var date = LongDate(c.KeyFrom);
                var variant = wedding ? "wedding" : party ? "party" : christmas ? "christmas" : "plain";
                title = Loc.T("memories.day.title." + variant, ("date", date));
                reason = Loc.T("memories.day.reason", ("what", what), ("ratio", c.Ratio));
                break;
            case "person":
                title = Loc.T("memories.person.title", ("name", c.PersonName), ("year", c.Year));
                reason = Loc.T("memories.person.reason", ("name", c.PersonName), ("what", what), ("year", c.Year), ("months", c.Months));
                break;
            default:
                var years = c.SeasonId == "winter" ? $"{c.Year}-{(c.SeasonYearEnd % 100):D2}" : c.Year.ToString(CultureInfo.InvariantCulture);
                title = Loc.T("memories.season.title." + c.SeasonId, ("year", years));
                reason = Loc.T("memories.season.reason", ("what", what), ("weeks", c.Weeks));
                break;
        }

        var (cover, thumbs) = Pictures(items);
        var film = items.Count > MaxFilmItems ? Best(items, MaxFilmItems) : items;
        return new Memory(
            c.Key,
            c.Kind,
            c.Subject,
            c.KeyFrom,
            c.KeyTo,
            title,
            reason,
            photos,
            videos,
            theme,
            c.Score,
            cover,
            thumbs,
            film.Select(i => i.Id).ToList());
    }

    private static bool IsChristmas(DateOnly d) => (d.Month == 12 && d.Day >= 20) || (d.Month == 1 && d.Day <= 6);

    private static Dictionary<long, IReadOnlyList<string>> LabelsOf(IReadOnlyList<MemoryItem> items, MemoryLabeler? labeler)
    {
        if (labeler is null)
        {
            return new Dictionary<long, IReadOnlyList<string>>();
        }

        // an even sample is enough to know what the photos are of
        var photos = items.Where(i => !i.IsVideo).ToList();
        const int sample = 300;
        var ids = (photos.Count <= sample ? photos : Enumerable.Range(0, sample).Select(k => photos[k * photos.Count / sample]).ToList()).Select(i => i.Id).ToList();
        var found = labeler(ids);
        return found.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => p.Value);
    }

    private static List<MemoryItem> Best(List<MemoryItem> items, int count)
    {
        return items.OrderByDescending(Quality).ThenBy(i => i.TakenAt).ThenBy(i => i.Id).Take(count).OrderBy(i => i.TakenAt).ThenBy(i => i.Id).ToList();
    }

    /// <summary>The cover is the best photo; the other thumbnails are the best of the other parts of the time span, so the row shows the whole story.</summary>
    private static (MemoryPhoto Cover, IReadOnlyList<MemoryPhoto> Thumbs) Pictures(List<MemoryItem> items)
    {
        double Value(MemoryItem i) => Quality(i) + (i.Faces is >= 1 and <= 3 ? 0.08 : 0) + (i.IsVideo ? -0.2 : 0);
        var best = items.OrderByDescending(Value).ThenBy(i => i.Id).First();
        var chosen = new List<MemoryItem> { best };
        var slices = Math.Min(4, items.Count);
        var per = (double)items.Count / slices;
        for (var s = 0; s < slices && chosen.Count < 4; s++)
        {
            var from = (int)Math.Floor(s * per);
            var to = (int)Math.Floor((s + 1) * per);
            var slice = items.Skip(from).Take(Math.Max(1, to - from)).ToList();
            if (slice.Any(i => i.Id == best.Id))
            {
                continue;
            }

            var pick = slice.OrderByDescending(Value).ThenBy(i => i.Id).First();
            if (chosen.All(x => x.Id != pick.Id))
            {
                chosen.Add(pick);
            }
        }

        var ordered = chosen.Skip(1).OrderBy(i => i.TakenAt).ToList();
        ordered.Insert(0, best);
        return (new MemoryPhoto(best.Id, best.Path), ordered.Select(i => new MemoryPhoto(i.Id, i.Path)).ToList());
    }

    // ---------- names ----------

    private static string Counted(int photos, int videos)
    {
        var text = Loc.T("memories.photos", ("count", photos));
        return videos > 0 ? Loc.T("memories.and", ("a", text), ("b", Loc.T("memories.videos", ("count", videos)))) : text;
    }

    private static string MonthName(int month) => Loc.T("memories.month." + month.ToString(CultureInfo.InvariantCulture));

    private static string LongDate(DateOnly d) => Loc.T("memories.date.long", ("day", d.Day), ("month", MonthName(d.Month)), ("year", d.Year));

    private static string TripTitle(Candidate c)
    {
        var when = Loc.T("memories.monthYear", ("month", MonthName(c.KeyFrom.Month)), ("year", c.KeyFrom.Year));
        if (!string.IsNullOrEmpty(c.City))
        {
            return Loc.T("memories.trip.title.city", ("place", MemoryNames.City(c.City)), ("when", when));
        }

        if (c.Countries.Length >= 2)
        {
            return Loc.T("memories.trip.title.countries", ("a", MemoryNames.Country(c.Countries[0])), ("b", MemoryNames.Country(c.Countries[1])), ("when", when));
        }

        if (c.Countries.Length == 1)
        {
            return Loc.T("memories.trip.title.city", ("place", MemoryNames.Country(c.Countries[0])), ("when", when));
        }

        return Loc.T("memories.trip.title.plain", ("when", when));
    }
}

/// <summary>Keys of the suggestions and the rule that tells whether a hidden one is this one.</summary>
public static class MemoryKeys
{
    public static string Of(string kind, string? subject, DateOnly from, DateOnly to)
    {
        var range = $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}";
        return subject is null ? $"{kind}:{range}" : $"{kind}:{subject}:{range}";
    }

    /// <summary>Reads a key back into the dismissal it stands for (<c>kind:from..to</c> or <c>kind:subject:from..to</c>).</summary>
    public static bool TryParse(string? key, out MemoryDismissal dismissal)
    {
        dismissal = null!;
        var parts = (key ?? string.Empty).Split(':');
        if (parts.Length is < 2 or > 3 || parts[0].Length == 0)
        {
            return false;
        }

        var range = parts[^1].Split("..");
        if (range.Length != 2
            || !DateOnly.TryParseExact(range[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(range[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to < from)
        {
            return false;
        }

        dismissal = new MemoryDismissal(key!, parts[0], parts.Length == 3 ? parts[1] : null, from, to);
        return true;
    }

    /// <summary>The same key, or the same kind and subject over mostly the same days (a rescan that adds a photo at the edge of a trip does not bring it back).</summary>
    public static bool Matches(MemoryDismissal d, string kind, string? subject, DateOnly from, DateOnly to, string key)
    {
        if (string.Equals(d.Key, key, StringComparison.Ordinal))
        {
            return true;
        }

        if (d.Kind != kind || d.Subject != subject)
        {
            return false;
        }

        var start = from > d.From ? from : d.From;
        var end = to < d.To ? to : d.To;
        if (end < start)
        {
            return false;
        }

        var overlap = end.DayNumber - start.DayNumber + 1;
        var shorter = Math.Min(to.DayNumber - from.DayNumber, d.To.DayNumber - d.From.DayNumber) + 1;
        return overlap >= shorter * 0.5;
    }
}
