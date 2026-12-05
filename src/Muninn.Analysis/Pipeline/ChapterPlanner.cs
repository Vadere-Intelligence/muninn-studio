using System.Globalization;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Grouping;
using Muninn.Core.Localization;

namespace Muninn.Analysis.Pipeline;

/// <summary>Suggests chapters from capture-time gaps, day changes and GPS clusters.</summary>
public static class ChapterPlanner
{
    public sealed record Item(string Id, DateTimeOffset? Time, Gps? Gps, IReadOnlyList<TagScore> Tags, string? PlaceId, bool RealDate = true, string? PlaceName = null);

    public static Dictionary<string, string> AssignPlaces(IReadOnlyList<(string id, Gps gps)> located, double epsKm = 3, int minPts = 2)
    {
        var labels = Geo.Dbscan(located.Select(l => (l.gps.Lat, l.gps.Lon)).ToList(), epsKm, minPts);
        var map = new Dictionary<string, string>();
        for (var i = 0; i < located.Count; i++)
        {
            if (labels[i] >= 0)
            {
                map[located[i].id] = "place" + (labels[i] + 1);
            }
        }

        return map;
    }

    public static List<ChapterDto> Plan(IReadOnlyList<Item> items, double gapHours = 5, double placeChangeGapHours = 1)
    {
        var ordered = items.Where(i => i.Time.HasValue).OrderBy(i => i.Time).ToList();
        var chapters = new List<List<Item>>();
        foreach (var it in ordered)
        {
            if (chapters.Count == 0)
            {
                chapters.Add(new List<Item> { it });
                continue;
            }

            var cur = chapters[^1];
            var last = cur[^1];
            var gap = (it.Time!.Value - last.Time!.Value).TotalHours;
            var lastPlace = cur.Select(c => c.PlaceId).LastOrDefault(p => p != null);
            var placeChanged = it.PlaceId != null && lastPlace != null && it.PlaceId != lastPlace;
            var newDay = it.Time.Value.Date != last.Time.Value.Date && gap > 2.5;
            if (gap > gapHours || newDay || (placeChanged && gap > placeChangeGapHours))
            {
                chapters.Add(new List<Item> { it });
            }
            else
            {
                cur.Add(it);
            }
        }

        // Merge tiny trailing chapters (1-2 items) into their predecessor when the gap is small.
        var result = new List<ChapterDto>();
        foreach (var c in chapters)
        {
            var tagTotals = new Dictionary<string, (string es, double score)>();
            foreach (var it in c)
            {
                foreach (var t in it.Tags.Where(t => !Selection.IsExcludeTag(t.Label)).Take(2))
                {
                    tagTotals.TryGetValue(t.Label, out var cur);
                    tagTotals[t.Label] = (Loc.IsEnglish ? t.Label.Replace('_', ' ').Replace('-', ' ') : t.LabelEs ?? t.Label, cur.score + t.Score);
                }
            }

            var top = tagTotals.OrderByDescending(kv => kv.Value.score).Take(3).ToList();
            var place = c.Select(i => i.PlaceId).FirstOrDefault(p => p != null);
            var start = c[0].Time!.Value;
            var end = c[^1].Time!.Value;
            // File-mtime dates only order the chapters; they never appear in the title.
            var firstReal = c.FirstOrDefault(i => i.RealDate);
            var date = firstReal?.Time!.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            var title = top.Count > 0
                ? (date != null ? $"{Capitalize(top[0].Value.es)} · {date}" : Capitalize(top[0].Value.es))
                : (date ?? Loc.T("analysis.chapter.number", ("n", result.Count + 1)));
            // The geocoded town names the chapter; without a name the title stays as it is (never "(lugar N)").
            var town = c.Select(i => i.PlaceName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            if (town != null && !title.Contains(town, StringComparison.OrdinalIgnoreCase))
            {
                title += $" · {town}";
            }

            result.Add(new ChapterDto
            {
                Title = title,
                Start = start,
                End = end,
                MediaIds = c.Select(i => i.Id).ToList(),
                TopTags = top.Select(t => t.Key).ToList(),
                PlaceId = place,
            });
        }

        return result;
    }

    private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
