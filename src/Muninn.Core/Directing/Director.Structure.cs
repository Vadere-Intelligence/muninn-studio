using Muninn.Core.Beats;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

public static partial class Director
{
    /// <summary>How far, in photo scenes, a strong photo may be moved to reach a peak of the music (the film stays in time order everywhere else).</summary>
    private const int PromoteWindow = 4;

    /// <summary>A photo has to be this much better (importance, 0..1) than the one it replaces to be worth moving.</summary>
    private const double PromoteGain = 0.08;

    /// <summary>
    /// «Seguir la estructura de la canción», automatic pace only: the cuts follow the sections of the music (<see cref="SongStructureTiming"/>) and the strongest
    /// photos near a peak (chorus, drop) swap places with weaker ones that play in a quiet part. Songs without a structure leave the slots as they are.
    /// </summary>
    private static List<Slot> FollowStructure(
        List<Slot> slots,
        IReadOnlyList<PlaylistEntry> entries,
        double lead,
        double total,
        IReadOnlyDictionary<string, double> lockedVisible,
        HashSet<string> lockedSources,
        DirectorInsights? insights,
        DirectorOptions options)
    {
        if (slots.Count < 2 || !SongStructureTiming.HasStructure(entries))
        {
            return slots;
        }

        var items = slots.Select(s => lockedVisible.TryGetValue(s.Media.Path, out var held)
            ? new CutItem(held, CutKind.Locked)
            : new CutItem(s.End - s.Start, s.Media.Kind == ClipKind.Video ? CutKind.Rigid : CutKind.Flexible)).ToList();
        var weights = slots.Select(s => SceneWeight.Of(s.Media)).ToList();

        // Where the analysis would start its chapters (one song): those cuts are the first to move onto a section boundary. Kept as scene indexes, which the
        // shaping does not change (times do).
        List<int>? chapterStarts = null;
        if (entries.Count == 1 && insights is { Chapters.Count: > 0 })
        {
            var planned = InsightSelection.PlanChapters(insights.Chapters, slots.Select(sl => (sl.Media.Path, sl.Start)).ToList(), options.MinChapterSeconds);
            chapterStarts = planned.Skip(1)
                .Select(c => slots.FindIndex(sl => Round(sl.Start) >= c.Time - 0.0005))
                .Where(i => i > 0)
                .Distinct()
                .ToList();
        }

        var ends = SongStructureTiming.Shape(items, weights, lead, total, entries, options.Timing.SnapToBeat, chapterStarts);
        if (ends is null)
        {
            return slots;
        }

        var shaped = new List<Slot>(slots.Count);
        var cursor = slots[0].Start;
        for (var i = 0; i < slots.Count; i++)
        {
            var end = i == slots.Count - 1 ? total : ends[i];
            shaped.Add(new Slot { Media = slots[i].Media, Start = cursor, End = end, Song = slots[i].Song, Bpm = slots[i].Bpm, Plan = slots[i].Plan });
            cursor = end;
        }

        // The first scene of the film, of every song and of every analysis chapter stays where it is, and a photo only changes places with one of its own song and chapter,
        // so a chapter (and its marker, card or caption) still starts on its first photo and none of its photos plays inside another chapter.
        var chapterOf = ChapterIndex(insights);
        var group = slots.Select(sl => (sl.Song, chapterOf.TryGetValue(sl.Media.Path, out var c) ? c : -1)).ToList();
        var opening = new HashSet<int> { 0 };
        for (var i = 1; i < slots.Count; i++)
        {
            if (group[i] != group[i - 1])
            {
                opening.Add(i);
            }
        }

        return PromotePhotos(shaped, SongStructureTiming.Timeline(entries), lockedSources, opening, i => group[i], m => Importance(insights?.Photo(m.Path)));
    }

    /// <summary>
    /// The strongest photos go to the peaks: a plain photo that plays in a peak section swaps with a clearly better plain photo of the same group (song and chapter)
    /// that is at most <see cref="PromoteWindow"/> photo scenes away and plays outside a peak. Videos, diptychs, panoramas, motion photos, scenes the person pinned and
    /// the <paramref name="opening"/> scenes (first of the film, of a song, of a chapter) stay where they are. Without scores (no analysis) nothing moves.
    /// </summary>
    private static List<Slot> PromotePhotos(List<Slot> slots, IReadOnlyList<SongStructureTiming.Span> spans, HashSet<string> lockedSources, HashSet<int> opening, Func<int, (int Song, int Chapter)> group, Func<MediaItem, double> importance)
    {
        bool Movable(int index)
        {
            var m = slots[index].Media;
            return m.Kind == ClipKind.Photo
                && m.Companion is null
                && !lockedSources.Contains(m.Path)
                && Panoramas.Detect(m.Path, m.Width, m.Height) == PanoramaModes.Off
                && m.Motion is not { Moving: true }
                && !opening.Contains(index);
        }

        bool Peak(Slot s)
        {
            var t = (s.Start + s.End) / 2;
            for (var i = spans.Count - 1; i >= 0; i--)
            {
                if (t >= spans[i].Start - 1e-6)
                {
                    return spans[i].IsPeak;
                }
            }

            return false;
        }

        var movable = Enumerable.Range(0, slots.Count).Where(Movable).ToList();
        var candidates = new List<(int A, int B, double Gain)>();
        for (var x = 0; x < movable.Count; x++)
        {
            if (!Peak(slots[movable[x]]))
            {
                continue;
            }

            for (var y = Math.Max(0, x - PromoteWindow); y <= Math.Min(movable.Count - 1, x + PromoteWindow); y++)
            {
                if (y == x || Peak(slots[movable[y]]) || group(movable[x]) != group(movable[y]))
                {
                    continue;
                }

                var gain = importance(slots[movable[y]].Media) - importance(slots[movable[x]].Media);
                if (gain >= PromoteGain)
                {
                    candidates.Add((movable[x], movable[y], gain));
                }
            }
        }

        var used = new HashSet<int>();
        var result = slots.ToList();
        foreach (var (a, b, _) in candidates.OrderByDescending(c => c.Gain).ThenBy(c => c.A).ThenBy(c => c.B))
        {
            if (used.Contains(a) || used.Contains(b))
            {
                continue;
            }

            used.Add(a);
            used.Add(b);
            result[a] = new Slot { Media = slots[b].Media, Start = slots[a].Start, End = slots[a].End, Song = slots[a].Song, Bpm = slots[a].Bpm, Plan = slots[a].Plan };
            result[b] = new Slot { Media = slots[a].Media, Start = slots[b].Start, End = slots[b].End, Song = slots[b].Song, Bpm = slots[b].Bpm, Plan = slots[b].Plan };
        }

        return result;
    }
}
