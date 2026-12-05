using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>Names a chapter after what its photos show (dominant tags) and when they were taken.</summary>
public static class ChapterTitles
{
    /// <summary>"Montaña · 12–14/07/2026", "Ciudad y comida · 03/12/2016", only the date, only the tags, or null when nothing is known.</summary>
    public static string? Describe(IReadOnlyList<ChapterMeta> items)
    {
        var tags = TopTags(items);
        var date = DateRange(items.Where(i => i.TakenAt.HasValue).Select(i => i.TakenAt!.Value.Date).ToList());
        if (tags is not null && date is not null)
        {
            return $"{tags} · {date}";
        }

        return tags ?? date;
    }

    private static string? TopTags(IReadOnlyList<ChapterMeta> items)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            for (var rank = 0; rank < Math.Min(2, item.Tags.Count); rank++)
            {
                var tag = item.Tags[rank];
                scores[tag] = scores.GetValueOrDefault(tag) + (rank == 0 ? 2.0 : 1.0);
            }
        }

        var ordered = scores.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        if (ordered.Count == 0)
        {
            return null;
        }

        var names = new List<string> { Capitalize(ordered[0].Key) };
        if (ordered.Count > 1 && ordered[1].Value >= ordered[0].Value * 0.6)
        {
            names.Add(ordered[1].Key.ToLowerInvariant());
        }

        return names.Count == 1 ? names[0] : Loc.T("core.list.and", ("a", names[0]), ("b", names[1]));
    }

    internal static string? DateRange(IReadOnlyList<DateTime> days)
    {
        if (days.Count == 0)
        {
            return null;
        }

        var first = days.Min();
        var last = days.Max();
        var inv = CultureInfo.InvariantCulture;
        if (first == last)
        {
            return first.ToString("dd/MM/yyyy", inv);
        }

        if (first.Year == last.Year && first.Month == last.Month)
        {
            return $"{first.ToString("dd", inv)}–{last.ToString("dd/MM/yyyy", inv)}";
        }

        if (first.Year == last.Year)
        {
            return $"{first.ToString("dd/MM", inv)}–{last.ToString("dd/MM/yyyy", inv)}";
        }

        return $"{first.ToString("dd/MM/yyyy", inv)}–{last.ToString("dd/MM/yyyy", inv)}";
    }

    private static string Capitalize(string s)
    {
        return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }
}
