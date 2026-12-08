using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

public static partial class Director
{
    /// <summary>Number of the analysis chapter (day / place / theme) of every media path, in the order the chapters come; empty without analysis.</summary>
    private static Dictionary<string, int> ChapterIndex(DirectorInsights? insights)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (insights is null)
        {
            return map;
        }

        for (var i = 0; i < insights.Chapters.Count; i++)
        {
            foreach (var path in insights.Chapters[i].Paths)
            {
                map.TryAdd(path, i);
            }
        }

        return map;
    }

    /// <summary>
    /// «Juntar fotos verticales»: in the given run of media (one song's, so a song boundary is a chapter boundary) the portrait photos that belong together become one item,
    /// the first one carrying the second as its <see cref="MediaItem.Companion"/>. See <see cref="PortraitPairs.Choose"/> for the rule.
    /// </summary>
    private static List<MediaItem> PairPhotos(
        List<MediaItem> items,
        DirectorOptions options,
        DirectorInsights? insights,
        Dictionary<string, int> chapterOf,
        HashSet<string> lockedSources,
        IReadOnlyDictionary<string, double> lockedVisible)
    {
        var playsMotion = MotionModes.Normalize(options.MotionPhotos) != MotionModes.Still;
        var candidates = items.Select(m =>
        {
            var plain = m.Kind == ClipKind.Photo
                && Panoramas.Detect(m.Path, m.Width, m.Height) == PanoramaModes.Off
                && !(playsMotion && m.Motion is { Moving: true });
            var pinned = lockedSources.Contains(m.Path) || lockedVisible.ContainsKey(m.Path);
            var chapter = chapterOf.TryGetValue(m.Path, out var index) ? index : -1;
            return new PairCandidate(m.Path, (double)m.Width / Math.Max(1, m.Height), plain, pinned, chapter, CaptureClock.OrFileTime(m.CapturedAt, m.Modified), insights?.Photo(m.Path)?.Embedding);
        }).ToList();

        var starts = PortraitPairs.Choose(candidates, options.Output).ToHashSet();
        if (starts.Count == 0)
        {
            return items;
        }

        var result = new List<MediaItem>(items.Count - starts.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (starts.Contains(i))
            {
                result.Add(items[i] with { Companion = items[i + 1] });
                i++;
                continue;
            }

            result.Add(items[i]);
        }

        return result;
    }
}
