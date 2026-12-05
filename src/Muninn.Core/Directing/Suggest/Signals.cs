using System.Text.RegularExpressions;

namespace Muninn.Core.Directing.Suggest;

public enum DayPart
{
    Morning,
    Afternoon,
    Night,
}

/// <summary>Everything the templates can know about a set of photos (a film, a chapter, one photo), worked out once.</summary>
public sealed class Signals
{
    private static readonly Regex Background = new(@"\b(in the background|behind|in the distance|far away)\b", RegexOptions.Compiled);

    public int Count { get; private init; }

    /// <summary>Place line for the whole set ("Gijón", "Asturias", "Gijón · Oviedo", "De Aveiro a Sonoma"), or null.</summary>
    public string? PlaceText { get; private init; }

    /// <summary>Most frequent town, or null.</summary>
    public string? Town { get; private init; }

    public IReadOnlyList<string> Towns { get; private init; } = Array.Empty<string>();

    public bool IsRoute => PlaceText is not null && PlaceText.StartsWith("De ", StringComparison.Ordinal);

    public bool IsPair => PlaceText is not null && !IsRoute && PlaceText.Contains(" · ", StringComparison.Ordinal);

    /// <summary>Destination of a route ("Sonoma" in "De Aveiro a Sonoma").</summary>
    public string? RouteEnd => IsRoute ? PlaceText![(PlaceText.LastIndexOf(" a ", StringComparison.Ordinal) + 3)..] : null;

    public DateTime? First { get; private init; }

    public DateTime? Last { get; private init; }

    /// <summary>Calendar days from the first to the last photo, both included.</summary>
    public int SpanDays => First is null || Last is null ? 0 : (int)(Last.Value.Date - First.Value.Date).TotalDays + 1;

    public string? Season { get; private init; }

    public string? Holiday { get; private init; }

    public DayPart? Part { get; private init; }

    public DayOfWeek? Weekday { get; private init; }

    public bool HasWeekend { get; private init; }

    public int MaxFaces { get; private init; }

    public double AverageFaces { get; private init; }

    /// <summary>Topic id to the share of photos that show it (0..1), weighted by how early it comes in the description.</summary>
    public IReadOnlyDictionary<string, double> Topics { get; private init; } = new Dictionary<string, double>();

    /// <summary>The words of the English descriptions, lower-cased, to look for objects.</summary>
    public IReadOnlyList<string> Captions { get; private init; } = Array.Empty<string>();

    public double Share(string topic)
    {
        return Topics.GetValueOrDefault(topic);
    }

    /// <summary>The (at most two) topics that most of the photos show: a topic needs a share of 0.3 and to be one of the two biggest.</summary>
    public HashSet<string> MainTopics()
    {
        return Topics.Where(t => t.Value >= 0.3).OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).Take(2).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
    }

    public bool Has(string topic, double min = 0.3)
    {
        return Share(topic) >= min;
    }

    public string? YearText
    {
        get
        {
            if (First is null || Last is null)
            {
                return null;
            }

            return First.Value.Year == Last.Value.Year ? First.Value.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{First.Value.Year}–{Last.Value.Year}";
        }
    }

    public static Signals From(IReadOnlyList<SuggestPhoto> photos, bool ignoreOutliers = false)
    {
        var use = photos.ToList();
        if (ignoreOutliers && use.Count >= 6)
        {
            var late = TripOutliers.ByDate(use.Select(p => p.TakenAt).ToList());
            var far = TripOutliers.ByDateAndPlace(use.Select(p => (p.TakenAt, p.Lat, p.Lon)).ToList());
            use = use.Where((_, i) => !late[i] && !far[i]).ToList();
            if (use.Count == 0)
            {
                use = photos.ToList();
            }
        }

        var located = use.Where(p => p.Place is not null).Select(p => new IntroText.Located(p.Place!, p.Lat, p.Lon, p.TakenAt)).ToList();
        var placeText = located.Count == 0 ? null : IntroText.Place(located);
        var towns = located.GroupBy(l => l.Place.Name).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        var days = use.Where(p => p.TakenAt.HasValue).Select(p => p.TakenAt!.Value.DateTime).OrderBy(d => d).ToList();
        DateTime? first = days.Count > 0 ? days[0] : null;
        DateTime? last = days.Count > 0 ? days[^1] : null;
        var southern = use.Where(p => p.Lat.HasValue).Select(p => p.Lat!.Value).DefaultIfEmpty(1).Average() < -5;
        var mid = days.Count > 0 ? days[days.Count / 2] : (DateTime?)null;
        var hours = days.Select(d => d.Hour).OrderBy(h => h).ToList();
        DayPart? part = null;
        if (hours.Count > 0 && first is not null && last is not null && (last.Value.Date - first.Value.Date).TotalDays < 1)
        {
            var hour = hours[hours.Count / 2];
            part = hour is >= 6 and < 14 ? DayPart.Morning : hour is >= 14 and < 21 ? DayPart.Afternoon : DayPart.Night;
        }

        var weekend = false;
        if (first is not null && last is not null && (last.Value.Date - first.Value.Date).TotalDays is >= 1 and <= 2)
        {
            for (var d = first.Value.Date; d <= last.Value.Date; d = d.AddDays(1))
            {
                weekend |= d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            }
        }

        var captions = use.Select(p => (p.Caption ?? string.Empty).ToLowerInvariant()).Where(c => c.Length > 0).ToList();
        return new Signals
        {
            Count = use.Count,
            PlaceText = placeText,
            Town = towns.FirstOrDefault(),
            Towns = towns,
            First = first,
            Last = last,
            Season = mid is null || first is null || last is null || (last.Value - first.Value).TotalDays > 100 ? null : SeasonOf(mid.Value, southern),
            Holiday = first is null || last is null || (last.Value - first.Value).TotalDays > 12 ? null : HolidayOf(first.Value, last.Value),
            Part = part,
            Weekday = part is not null && first is not null ? first.Value.DayOfWeek : null,
            HasWeekend = weekend,
            MaxFaces = use.Count == 0 ? 0 : use.Max(p => p.Faces),
            AverageFaces = use.Count == 0 ? 0 : use.Average(p => (double)p.Faces),
            Topics = TopicShares(use),
            Captions = captions,
        };
    }

    public static string SeasonOf(DateTime date, bool southern)
    {
        var d = southern ? date.AddMonths(6) : date;
        var key = (d.Month * 100) + d.Day;
        return key switch
        {
            >= 321 and < 621 => "primavera",
            >= 621 and < 923 => "verano",
            >= 923 and < 1221 => "otoño",
            _ => "invierno",
        };
    }

    public static string? HolidayOf(DateTime first, DateTime last)
    {
        var easter = EasterSunday(first.Year);
        if (first.Date >= easter.AddDays(-8) && last.Date <= easter.AddDays(2))
        {
            return "Semana Santa";
        }

        bool Within(int fromMonth, int fromDay, int toMonth, int toDay)
        {
            foreach (var year in new[] { first.Year - 1, first.Year })
            {
                var from = new DateTime(year, fromMonth, fromDay);
                var to = new DateTime(toMonth == 1 && fromMonth == 12 ? year + 1 : year, toMonth, toDay);
                if (first.Date >= from && last.Date <= to)
                {
                    return true;
                }
            }

            return false;
        }

        if (Within(12, 28, 1, 2))
        {
            return "Fin de año";
        }

        if (Within(12, 20, 1, 6))
        {
            return "Navidad";
        }

        return null;
    }

    /// <summary>Gregorian Easter (anonymous algorithm).</summary>
    public static DateTime EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var day = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateTime(year, month, day);
    }

    private static Dictionary<string, double> TopicShares(IReadOnlyList<SuggestPhoto> photos)
    {
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var photo in photos)
        {
            foreach (var (topic, weight) in PhotoTopics(photo))
            {
                totals[topic] = totals.GetValueOrDefault(topic) + weight;
            }
        }

        var n = Math.Max(1, photos.Count);
        return totals.ToDictionary(kv => kv.Key, kv => Math.Min(1.0, kv.Value / n), StringComparer.Ordinal);
    }

    /// <summary>The topics of one photo with a weight (a tag in first place or a word early in the description weighs most).</summary>
    public static IEnumerable<(string Topic, double Weight)> PhotoTopics(SuggestPhoto photo)
    {
        var found = new Dictionary<string, double>(StringComparer.Ordinal);
        var caption = (photo.Caption ?? string.Empty).ToLowerInvariant();
        var fromCaption = new HashSet<string>(StringComparer.Ordinal);
        if (caption.Length > 0)
        {
            var cut = Background.Match(caption);
            foreach (var (topic, pattern) in PhraseBook.CaptionTopics)
            {
                var match = pattern.Match(caption);
                if (match.Success)
                {
                    var weight = cut.Success && match.Index > cut.Index ? 0.35 : 0.9;
                    found[topic] = Math.Max(found.GetValueOrDefault(topic), weight);
                    fromCaption.Add(topic);
                }
            }
        }

        // The CLIP tags are a guess: when the description says nothing about a topic the tag counts half, and a topic that is easy to get
        // wrong (a party, a wedding, a group of people...) is dropped unless the description confirms it.
        for (var rank = 0; rank < Math.Min(3, photo.Tags.Count); rank++)
        {
            var name = photo.Tags[rank].Trim().ToLowerInvariant();
            if (!PhraseBook.TagTopics.TryGetValue(name, out var topics))
            {
                continue;
            }

            foreach (var topic in topics)
            {
                var weight = rank == 0 ? 1.0 : rank == 1 ? 0.7 : 0.45;
                if (!fromCaption.Contains(topic))
                {
                    if (PhraseBook.RiskyTopics.Contains(topic) && (caption.Length > 0 || rank > 0))
                    {
                        continue;
                    }

                    if (caption.Length > 0)
                    {
                        weight *= 0.5;
                    }
                }

                found[topic] = Math.Max(found.GetValueOrDefault(topic), weight);
            }
        }

        if (photo.Faces >= 3)
        {
            found["group"] = Math.Max(found.GetValueOrDefault("group"), 1.0);
        }

        return found.Select(kv => (kv.Key, kv.Value));
    }
}
