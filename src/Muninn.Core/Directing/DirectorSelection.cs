using System.Globalization;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>The part of a video the director shows: where it starts and ends in the source and whether it carries speech.</summary>
public sealed record VideoPlan(double Start, double End, bool Speech, IReadOnlyList<string> Why);

public static partial class Director
{
    /// <summary>Ken Burns for a photo: aimed at its focus region (faces / subject) when the analysis has one, otherwise random.</summary>
    internal static KenBurns? MakeClipKenBurns(Prng rng, StyleProfile style, MediaItem media, FitMode fit, OutputSettings output, PhotoInsight? insight, List<string> why, string? panoramaMode = null)
    {
        var panorama = panoramaMode ?? Panoramas.Detect(media.Path, media.Width, media.Height);
        if (media.Kind == ClipKind.Photo && panorama != PanoramaModes.Off && fit == FitMode.Cover && Panoramas.Move(panorama, media.Width, media.Height, output, rng.NextDouble() < 0.5) is { } pan)
        {
            why.Add(panorama == PanoramaModes.Sweep ? "360° picture: smooth sweep across the whole width" : "Panoramic photo: smooth pan from one end to the other");
            return pan;
        }

        if (insight is not null)
        {
            var imageRect = FocusKenBurns.ImageRect(fit, media.Width, media.Height, output.Width, output.Height);
            if (FocusKenBurns.Target(insight, imageRect) is { } target)
            {
                var faces = insight.Focus!.Source == FocusBox.SourceFaces;
                var label = faces
                    ? (insight.People.Count > 0 ? $"faces ({string.Join(", ", insight.People)})" : "faces")
                    : "the main subject";
                var kb = FocusKenBurns.Make(rng, style, target.MustKeep, target.AimX, target.AimY);
                if (kb is not null)
                {
                    var kind = kb.From.W >= 0.999 ? "zooms in on" : kb.To.W >= 0.999 ? "zooms out from" : "pans onto";
                    why.Add($"Ken Burns {kind} {label}; the focus region stays in frame during the whole move");
                    return kb;
                }

                if (faces)
                {
                    why.Add("Ken Burns: the faces fill the frame, so the photo stays still");
                    return null;
                }
            }
        }

        return MakeKenBurns(rng, style);
    }
}

/// <summary>Uses the analysis to decide which media enter the film and which part of each video is shown.</summary>
public static class InsightSelection
{
    private static string F2(double value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>Score used to rank photos when some must be cut: quality, with a preference for photos of people.</summary>
    public static double Score(PhotoInsight? insight)
    {
        if (insight is null)
        {
            return 0.5;
        }

        return insight.Quality + (insight.FaceCount > 0 ? 0.10 : 0) + (0.04 * Math.Min(insight.People.Count, 4) / 4.0);
    }

    /// <summary>
    /// Drops photos the analysis rejected (blurry, bad exposure, screenshots, non-best duplicates) unless locked, then
    /// brings back the best rejected photo of every person who would otherwise not appear at all.
    /// </summary>
    public static List<MediaItem> Apply(List<MediaItem> media, DirectorInsights insights, HashSet<string> locked, List<ExcludedMedia> excluded, Dictionary<string, string> notes)
    {
        var kept = new List<MediaItem>();
        var rejected = new List<(MediaItem Media, PhotoInsight Insight)>();
        foreach (var m in media)
        {
            var insight = m.Kind == ClipKind.Photo ? insights.Photo(m.Path) : null;
            if (insight is { Include: false } && !locked.Contains(m.Path))
            {
                rejected.Add((m, insight));
            }
            else
            {
                kept.Add(m);
            }
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in kept)
        {
            if (m.Kind == ClipKind.Photo && insights.Photo(m.Path) is { } insight)
            {
                present.UnionWith(insight.People);
            }
        }

        var people = media.Where(m => m.Kind == ClipKind.Photo).SelectMany(m => insights.Photo(m.Path)?.People ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal)
            .ToList();
        var revived = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var person in people.Where(p => !present.Contains(p)))
        {
            var candidate = rejected
                .Where(r => r.Insight.People.Contains(person) && !r.Insight.HardReject && r.Insight.Quality >= 0.35 && !revived.ContainsKey(r.Media.Path))
                .OrderByDescending(r => r.Insight.Quality).ThenBy(r => r.Media.Path, StringComparer.Ordinal)
                .Select(r => ((MediaItem Media, PhotoInsight Insight)?)r)
                .FirstOrDefault();
            if (candidate is { } c)
            {
                revived[c.Media.Path] = person;
                present.UnionWith(c.Insight.People);
                kept.Add(c.Media);
            }
        }

        foreach (var (m, insight) in rejected.Where(r => !revived.ContainsKey(r.Media.Path)))
        {
            excluded.Add(new ExcludedMedia(m.Path, m.Kind, insight.Reasons.Count > 0 ? insight.Reasons.ToList() : new List<string> { "excluded by the analysis" }));
        }

        foreach (var (path, person) in revived)
        {
            notes[path] = $"re-included although the analysis rejected it: best available photo of {person}, who would not appear otherwise";
        }

        return kept;
    }

    /// <summary>
    /// Removes the lowest-scoring photos until at most <paramref name="capacity"/> remain. Locked photos and the best photo of each person are kept.
    /// Without analysis there are no scores: the photos that go are spread evenly over the film, so no part of the trip is thinned more than another.
    /// </summary>
    public static List<MediaItem> Cull(List<MediaItem> sorted, int capacity, DirectorInsights? insights, HashSet<string> locked, List<ExcludedMedia> excluded)
    {
        var photos = sorted.Where(m => m.Kind == ClipKind.Photo).ToList();
        if (photos.Count <= capacity)
        {
            return sorted;
        }

        if (insights is null)
        {
            return CullEvenly(sorted, photos, capacity, locked, excluded);
        }

        double ScoreOf(MediaItem m)
        {
            return Score(insights?.Photo(m.Path));
        }

        var protectedPaths = new HashSet<string>(photos.Where(p => locked.Contains(p.Path)).Select(p => p.Path), StringComparer.Ordinal);
        if (insights is not null)
        {
            var byPerson = new Dictionary<string, MediaItem>(StringComparer.Ordinal);
            foreach (var p in photos)
            {
                foreach (var person in insights.Photo(p.Path)?.People ?? Array.Empty<string>())
                {
                    if (!byPerson.TryGetValue(person, out var best)
                        || ScoreOf(p) > ScoreOf(best)
                        || (ScoreOf(p) == ScoreOf(best) && string.CompareOrdinal(p.Path, best.Path) < 0))
                    {
                        byPerson[person] = p;
                    }
                }
            }

            protectedPaths.UnionWith(byPerson.Values.Select(m => m.Path));
        }

        var remove = photos
            .Where(p => !protectedPaths.Contains(p.Path))
            .OrderBy(ScoreOf).ThenBy(p => p.Path, StringComparer.Ordinal)
            .Take(photos.Count - capacity)
            .ToList();
        var removed = new HashSet<string>(remove.Select(r => r.Path), StringComparer.Ordinal);
        foreach (var m in remove.OrderBy(r => r.Path, StringComparer.Ordinal))
        {
            excluded.Add(new ExcludedMedia(m.Path, m.Kind, new List<string>
            {
                $"dropped to fit {capacity} photos into the music (score {F2(ScoreOf(m))} is among the lowest; photos of people and the best photo of each person are kept first)",
            }));
        }

        return sorted.Where(m => !removed.Contains(m.Path)).ToList();
    }

    /// <summary>The start of the reason written for a photo dropped to fit the music when there was no analysis to rank it.</summary>
    public const string DroppedEvenly = "dropped to fit";

    private static List<MediaItem> CullEvenly(List<MediaItem> sorted, List<MediaItem> photos, int capacity, HashSet<string> locked, List<ExcludedMedia> excluded)
    {
        var free = photos.Where(p => !locked.Contains(p.Path)).ToList();
        var drop = Math.Min(photos.Count - capacity, free.Count);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        for (var k = 0; k < drop; k++)
        {
            removed.Add(free[(int)(((k + 0.5) * free.Count) / drop)].Path);
        }

        foreach (var m in free.Where(m => removed.Contains(m.Path)))
        {
            excluded.Add(new ExcludedMedia(m.Path, m.Kind, new List<string> { $"{DroppedEvenly} {capacity} photos into the music (no analysis: the photos left out are spread evenly over the film)" }));
        }

        return sorted.Where(m => !removed.Contains(m.Path)).ToList();
    }

    /// <summary>Best window of every analysed video, preferring speech when <see cref="DirectorOptions.PreferSpeech"/>.</summary>
    public static Dictionary<string, VideoPlan> PlanVideos(IEnumerable<MediaItem> media, DirectorInsights insights, DirectorOptions options)
    {
        var plans = new Dictionary<string, VideoPlan>(StringComparer.Ordinal);
        foreach (var m in media.Where(m => m.Kind == ClipKind.Video))
        {
            if (insights.Video(m.Path) is not { } insight)
            {
                continue;
            }

            var plan = PlanVideo(m, insight, options);
            if (plan is not null)
            {
                plans[m.Path] = plan;
            }
        }

        return plans;
    }

    public static VideoPlan? PlanVideo(MediaItem media, VideoInsight insight, DirectorOptions options)
    {
        double Overlap(double a, double b)
        {
            return insight.Speech.Sum(r => Math.Max(0, Math.Min(b, r.End) - Math.Max(a, r.Start)));
        }

        VideoSegmentInsight? best = null;
        var bestValue = double.MinValue;
        foreach (var segment in insight.Segments)
        {
            var value = segment.Score + (options.PreferSpeech && Overlap(segment.Start, segment.End) >= 0.5 ? 0.20 : 0);
            if (value > bestValue + 1e-9 || (Math.Abs(value - bestValue) <= 1e-9 && best is not null && segment.Start < best.Start))
            {
                best = segment;
                bestValue = value;
            }
        }

        double start;
        double end;
        var why = new List<string>();
        if (best is null)
        {
            start = 0;
            end = Math.Min(media.Duration, options.MaxVideoSegment);
            why.Add("no analysed segment: using the start of the video");
        }
        else
        {
            start = best.Start;
            end = best.End;
            why.Add($"best segment {start.ToString("0.0", CultureInfo.InvariantCulture)}-{end.ToString("0.0", CultureInfo.InvariantCulture)} s (score {F2(best.Score)}{(best.Reasons.Count > 0 ? ": " + string.Join(", ", best.Reasons) : string.Empty)})");
        }

        var speech = false;
        if (options.PreferSpeech && Overlap(start, end) >= 0.5)
        {
            speech = true;
            foreach (var r in insight.Speech.Where(r => Math.Min(end, r.End) - Math.Max(start, r.Start) > 0).ToList())
            {
                start = Math.Min(start, Math.Max(0, r.Start - 0.3));
                end = Math.Max(end, r.End + 0.3);
            }

            if (end - start > options.MaxVideoSegment)
            {
                end = start + options.MaxVideoSegment;
            }

            why.Add("segment widened to whole spoken phrases");
        }

        end = Math.Min(end, media.Duration);
        if (end - start < 2.0 && media.Duration >= 2.0)
        {
            end = Math.Min(media.Duration, start + 2.0);
            start = Math.Max(0, end - 2.0);
        }

        return end - start < 0.5 ? null : new VideoPlan(Math.Round(start, 3), Math.Round(end, 3), speech, why);
    }

    /// <summary>Chapters from the analysis (single song): each starts where its first photo appears; chapters closer than <paramref name="minSeconds"/> merge into the previous one.</summary>
    public static List<Chapter> PlanChapters(IReadOnlyList<ChapterInsight> chapters, IReadOnlyList<(string Source, double Start)> slotStarts, double minSeconds)
    {
        var startBySource = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (source, start) in slotStarts)
        {
            if (!startBySource.TryGetValue(source, out var existing) || start < existing)
            {
                startBySource[source] = start;
            }
        }

        var found = new List<(double Time, string Title)>();
        foreach (var chapter in chapters)
        {
            var times = chapter.Paths.Where(startBySource.ContainsKey).Select(p => startBySource[p]).ToList();
            if (times.Count > 0)
            {
                found.Add((times.Min(), chapter.Title));
            }
        }

        var result = new List<Chapter>();
        foreach (var (time, title) in found.OrderBy(f => f.Time).ThenBy(f => f.Title, StringComparer.Ordinal))
        {
            if (result.Count == 0)
            {
                result.Add(new Chapter(title, 0));
            }
            else if (time - result[^1].Time >= minSeconds)
            {
                result.Add(new Chapter(title, Director.Round(time)));
            }
        }

        return result;
    }
}
