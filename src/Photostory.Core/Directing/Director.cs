using System.Text.Json;
using Photostory.Core.Beats;
using Photostory.Core.Model;

namespace Photostory.Core.Directing;

/// <summary>A probed photo or video the director can use.</summary>
public sealed record MediaItem(
    string Path,
    ClipKind Kind,
    int Width,
    int Height,
    double Duration,
    bool HasAudio,
    DateTimeOffset? CapturedAt,
    DateTimeOffset Modified,
    bool Hdr);

public sealed record SongInput(string File, double Duration, BeatAnalysis? Beats = null, string? Title = null);

public sealed record DirectorOptions
{
    public long Seed { get; init; } = 1;
    public string Style { get; init; } = "soft";
    public OutputSettings Output { get; init; } = new();

    /// <summary>Wanted film length. When null every song is used in full and the film ends with the music.</summary>
    public double? TargetDuration { get; init; }

    /// <summary>Longest natural segment kept from a video, in seconds.</summary>
    public double MaxVideoSegment { get; init; } = 8;

    public double? Crossfade { get; init; }
    public bool ChapterCards { get; init; }
    public string ProjectName { get; init; } = "Photostory";
    public string FilmId { get; init; } = "film-1";
    public string FilmName { get; init; } = "Film";
}

/// <summary>
/// Automatic montage. Pure and deterministic: the same input and seed always give the same project.
/// The film is fitted to the music: it lasts exactly as long as the song playlist (minus crossfades),
/// optionally trimmed (on a downbeat) to <see cref="DirectorOptions.TargetDuration"/>, and the last song fades out with the picture.
/// </summary>
public static class Director
{
    private sealed class Item
    {
        public required MediaItem Media { get; init; }
        public int Cells { get; set; }
        public int MaxCells { get; set; } = int.MaxValue;
        public int MinCells { get; set; } = 1;
        public bool IsVideo => Media.Kind == ClipKind.Video;
    }

    private sealed class Slot
    {
        public required MediaItem Media { get; init; }
        public required double Start { get; init; }
        public required double End { get; init; }
        public required int Song { get; init; }
        public required double Bpm { get; init; }
    }

    public static Project Generate(
        IReadOnlyList<MediaItem> media,
        IReadOnlyList<SongInput> songs,
        DirectorOptions options,
        Project? previous = null)
    {
        if (media.Count == 0)
        {
            throw new ArgumentException("The director needs at least one photo or video.", nameof(media));
        }

        if (songs.Count == 0)
        {
            throw new ArgumentException("The director needs at least one song.", nameof(songs));
        }

        var style = StyleProfile.Get(options.Style);
        var rng = new Prng(options.Seed);
        var fps = options.Output.Fps.Value;

        var lockedClips = previous?.Films.FirstOrDefault()?.Tracks.Visual.Where(c => c.Locked).ToList() ?? new List<Clip>();
        var lockedSources = lockedClips.Select(c => c.Source).ToHashSet(StringComparer.Ordinal);

        var sorted = media
            .OrderBy(m => m.CapturedAt ?? m.Modified)
            .ThenBy(m => m.Path, StringComparer.Ordinal)
            .ToList();

        // Songs: never more songs than media.
        var songList = songs.Take(Math.Max(1, Math.Min(songs.Count, sorted.Count))).ToList();
        var analyses = songList.Select(s => s.Beats ?? BeatAnalysis.Fallback(s.File, s.Duration)).ToList();
        var n = songList.Count;
        var crossfade = options.Crossfade ?? style.Crossfade;
        if (n > 1)
        {
            var shortest = songList.Min(s => s.Duration);
            crossfade = Math.Min(crossfade, shortest * 0.25);
        }
        else
        {
            crossfade = 0;
        }

        // Used length of each song (trim on a downbeat when a target duration is wanted).
        var used = new double[n];
        for (var i = 0; i < n; i++)
        {
            used[i] = songList[i].Duration;
        }

        if (options.TargetDuration is { } target)
        {
            var perSong = (target + ((n - 1) * crossfade)) / n;
            for (var i = 0; i < n; i++)
            {
                if (perSong < used[i])
                {
                    used[i] = SnapDown(analyses[i], perSong);
                }
            }
        }

        // Spread the media across songs proportionally to their visual span.
        var spans = Enumerable.Range(0, n).Select(i => used[i] - (i < n - 1 ? crossfade : 0)).ToArray();
        var counts = Allocate(sorted.Count, spans);

        // Do not stretch a few photos over a long song: trim the music instead.
        for (var i = 0; i < n; i++)
        {
            var maxSpan = Math.Max(counts[i], 1) * style.MaxShot;
            if (spans[i] > maxSpan && counts[i] > 0)
            {
                var snapped = SnapDown(analyses[i], maxSpan);
                used[i] = snapped + (i < n - 1 ? crossfade : 0);
                spans[i] = snapped;
            }
        }

        var starts = new double[n];
        for (var i = 1; i < n; i++)
        {
            starts[i] = starts[i - 1] + used[i - 1] - crossfade;
        }

        var totalDuration = starts[n - 1] + used[n - 1];

        // Cut each song's span into slots on its beat grid.
        var slots = new List<Slot>();
        var cursor = 0;
        for (var i = 0; i < n; i++)
        {
            var songItems = sorted.GetRange(cursor, counts[i]);
            cursor += counts[i];
            slots.AddRange(CutSong(songItems, analyses[i], spans[i], starts[i], i, style, options, lockedSources, rng));
        }

        // Fix tiny float drift so the slots tile [0, totalDuration] exactly.
        if (slots.Count > 0)
        {
            slots[^1] = new Slot { Media = slots[^1].Media, Start = slots[^1].Start, End = totalDuration, Song = slots[^1].Song, Bpm = slots[^1].Bpm };
        }

        var clips = BuildClips(slots, style, options, crossfade, rng);

        if (lockedClips.Count > 0)
        {
            clips = ApplyLocks(clips, lockedClips, style, rng.NextUInt());
        }

        var chapters = new List<Chapter>();
        var titles = new List<TextOverlay>();
        var songsOut = new List<Song>();
        for (var i = 0; i < n; i++)
        {
            var title = songList[i].Title ?? CleanTitle(songList[i].File);
            chapters.Add(new Chapter(title, Round(starts[i])));
            songsOut.Add(new Song { File = songList[i].File, In = 0, Duration = Round(used[i]), Title = title, Bpm = analyses[i].Bpm });
            if (options.ChapterCards)
            {
                titles.Add(new TextOverlay { Text = title, Start = Round(starts[i] + 0.8), Duration = 3.2, Kind = TitleKind.ChapterCard });
            }
        }

        var audio = new List<AudioTrack>
        {
            new() { Id = "music", Kind = AudioTrackKind.Music, Volume = 1.0, Songs = songsOut, Crossfade = Round(crossfade) },
        };
        if (clips.Any(c => c.Kind == ClipKind.Video && c.HasAudio))
        {
            audio.Add(new AudioTrack { Id = "original", Kind = AudioTrackKind.Original, Volume = 1.0 });
        }

        var film = new Film
        {
            Id = options.FilmId,
            Name = options.FilmName,
            Tracks = new FilmTracks { Visual = clips, Audio = audio },
            Chapters = chapters,
            Titles = titles,
            FadeIn = 0.6,
            FadeOut = Math.Min(2.0, totalDuration / 4),
        };

        _ = fps;
        return new Project
        {
            Name = options.ProjectName,
            Seed = options.Seed,
            Style = style.Name,
            Output = options.Output,
            Films = new List<Film> { film },
        };
    }

    // ---- allocation of items to songs and cells ----

    private static int[] Allocate(int itemCount, double[] spans)
    {
        var total = spans.Sum();
        var counts = new int[spans.Length];
        var done = 0;
        var cumulative = 0.0;
        for (var i = 0; i < spans.Length; i++)
        {
            cumulative += spans[i];
            var upTo = i == spans.Length - 1 ? itemCount : (int)Math.Round(itemCount * cumulative / total);
            upTo = Math.Max(upTo, done + (itemCount - done >= spans.Length - i ? 1 : 0));
            upTo = Math.Min(upTo, itemCount);
            counts[i] = upTo - done;
            done = upTo;
        }

        return counts;
    }

    private static double SnapDown(BeatAnalysis analysis, double t)
    {
        var floor = 0.0;
        foreach (var d in analysis.EffectiveDownbeats())
        {
            if (d <= t)
            {
                floor = d;
            }
            else
            {
                break;
            }
        }

        // Keep at least a few bars.
        var minimum = 8 * 60.0 / analysis.Bpm;
        return floor >= minimum ? floor : Math.Min(t, analysis.Duration);
    }

    private static List<double> Grid(BeatAnalysis analysis, int level, double span)
    {
        var beatLength = 60.0 / analysis.Bpm;
        var margin = beatLength * 0.5;
        IEnumerable<double> times;
        if (level == 0)
        {
            times = analysis.EffectiveDownbeats();
        }
        else
        {
            var beats = analysis.Beats;
            var firstDown = analysis.EffectiveDownbeats().FirstOrDefault();
            var anchor = 0;
            var best = double.MaxValue;
            for (var i = 0; i < beats.Length; i++)
            {
                var diff = Math.Abs(beats[i] - firstDown);
                if (diff < best)
                {
                    best = diff;
                    anchor = i;
                }
            }

            var list = new List<double>();
            for (var i = 0; i < beats.Length; i++)
            {
                if (level == 2 || ((i - anchor) % 2 == 0))
                {
                    list.Add(beats[i]);
                }
            }

            times = list;
        }

        var result = new List<double> { 0 };
        foreach (var t in times)
        {
            if (t > 0.25 && t < span - margin && t > result[^1] + (beatLength * 0.4))
            {
                result.Add(t);
            }
        }

        result.Add(span);
        return result;
    }

    private static List<Slot> CutSong(
        List<MediaItem> songItems,
        BeatAnalysis analysis,
        double span,
        double songStart,
        int songIndex,
        StyleProfile style,
        DirectorOptions options,
        HashSet<string> lockedSources,
        Prng rng)
    {
        var result = new List<Slot>();
        if (songItems.Count == 0)
        {
            return result;
        }

        // Pick the coarsest grid that has at least one cell per item; otherwise drop photos.
        var level = 0;
        var grid = Grid(analysis, 0, span);
        while (grid.Count - 1 < songItems.Count && level < 2)
        {
            level++;
            grid = Grid(analysis, level, span);
        }

        var cellCount = grid.Count - 1;
        var items = songItems;
        if (cellCount < items.Count)
        {
            items = DropPhotos(items, cellCount, lockedSources);
        }

        var cellBars = level == 0 ? 1.0 : level == 1 ? 0.5 : 0.25;
        var cellLength = span / cellCount;
        var bars = style.BarsFor(analysis.Bpm);

        var list = new List<Item>();
        foreach (var m in items)
        {
            var item = new Item { Media = m };
            if (m.Kind == ClipKind.Video)
            {
                var segment = Math.Min(m.Duration, options.MaxVideoSegment);
                item.Cells = Math.Max(1, (int)Math.Round(segment / cellLength));
                item.MaxCells = Math.Max(1, (int)Math.Floor(Math.Min(m.Duration, options.MaxVideoSegment * 1.5) / cellLength));
                item.Cells = Math.Min(item.Cells, item.MaxCells);
            }
            else
            {
                var wantedBars = rng.NextInt(bars.Min, bars.Max);
                item.Cells = Math.Max(1, (int)Math.Ceiling(wantedBars / cellBars));
                item.MaxCells = Math.Max(1, (int)Math.Ceiling(bars.Max / cellBars));
            }

            list.Add(item);
        }

        FitCells(list, cellCount, rng);

        var index = 0;
        foreach (var item in list)
        {
            var start = grid[index];
            index += item.Cells;
            var end = grid[Math.Min(index, grid.Count - 1)];
            result.Add(new Slot { Media = item.Media, Start = songStart + start, End = songStart + end, Song = songIndex, Bpm = analysis.Bpm });
        }

        return result;
    }

    private static List<MediaItem> DropPhotos(List<MediaItem> items, int keep, HashSet<string> lockedSources)
    {
        var drop = items.Count - keep;
        var photoIndexes = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Kind == ClipKind.Photo && !lockedSources.Contains(items[i].Path))
            .ToList();
        drop = Math.Min(drop, photoIndexes.Count);
        var removed = new HashSet<int>();
        for (var k = 0; k < drop; k++)
        {
            removed.Add(photoIndexes[(int)(((k + 0.5) * photoIndexes.Count) / drop)]);
        }

        var result = new List<MediaItem>();
        for (var i = 0; i < items.Count; i++)
        {
            if (!removed.Contains(i))
            {
                result.Add(items[i]);
            }
        }

        return result.Take(keep).ToList();
    }

    /// <summary>Adjust the per-item cell counts so they add up to exactly <paramref name="cellCount"/>.</summary>
    private static void FitCells(List<Item> items, int cellCount, Prng rng)
    {
        var sum = items.Sum(i => i.Cells);
        var guard = 0;
        while (sum > cellCount && guard++ < 10000)
        {
            var photos = items.Where(i => !i.IsVideo && i.Cells > 1).ToList();
            var pool = photos.Count > 0 ? photos : items.Where(i => i.Cells > 1).ToList();
            if (pool.Count == 0)
            {
                break;
            }

            var max = pool.Max(i => i.Cells);
            var candidates = pool.Where(i => i.Cells == max).ToList();
            rng.Pick(candidates).Cells--;
            sum--;
        }

        guard = 0;
        while (sum < cellCount && guard++ < 10000)
        {
            var pool = items.Where(i => i.Cells < i.MaxCells).ToList();
            if (pool.Count == 0)
            {
                // Everything is at its preferred maximum: relax the cap on photos (or the last item).
                pool = items.Where(i => !i.IsVideo).ToList();
                if (pool.Count == 0)
                {
                    pool = new List<Item> { items[^1] };
                }
            }

            var min = pool.Min(i => i.Cells);
            var candidates = pool.Where(i => i.Cells == min).ToList();
            rng.Pick(candidates).Cells++;
            sum++;
        }
    }

    // ---- clips and transitions ----

    private static List<Clip> BuildClips(List<Slot> slots, StyleProfile style, DirectorOptions options, double crossfade, Prng rng)
    {
        var count = slots.Count;
        var catalog = TransitionCatalog.Default;
        var d = new double[Math.Max(0, count - 1)];
        var names = new string[Math.Max(0, count - 1)];

        string? previousName = null;
        for (var k = 0; k < count - 1; k++)
        {
            var beatLength = 60.0 / slots[k].Bpm;
            var crossSong = slots[k].Song != slots[k + 1].Song;
            double length;
            if (crossSong)
            {
                length = Math.Max(crossfade * 0.75, style.TransitionSeconds.Min);
            }
            else
            {
                var beats = rng.NextDouble(style.TransitionBeats.Min, style.TransitionBeats.Max);
                length = Math.Clamp(beats * beatLength, style.TransitionSeconds.Min, style.TransitionSeconds.Max);
            }

            var lenA = slots[k].End - slots[k].Start;
            var lenB = slots[k + 1].End - slots[k + 1].Start;
            length = Math.Min(length, 0.5 * Math.Min(lenA, lenB));
            d[k] = Round(length);
            names[k] = PickTransition(catalog, style, rng, previousName);
            previousName = names[k];
        }

        var clips = new List<Clip>();
        for (var i = 0; i < count; i++)
        {
            var slot = slots[i];
            var before = i > 0 ? d[i - 1] / 2 : 0;
            var after = i < count - 1 ? d[i] / 2 : 0;
            var duration = Round((slot.End + after) - (slot.Start - before));
            var m = slot.Media;
            var isVideo = m.Kind == ClipKind.Video;
            var aspectRatio = (double)m.Width / Math.Max(1, m.Height);
            var outputRatio = (double)options.Output.Width / options.Output.Height;
            var fit = Math.Abs((aspectRatio / outputRatio) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur;

            var inPoint = 0.0;
            if (isVideo)
            {
                var spare = Math.Max(0, m.Duration - duration);
                inPoint = Round(rng.NextDouble() * spare * 0.8);
            }

            clips.Add(new Clip
            {
                Id = $"c{i + 1:D3}",
                Kind = m.Kind,
                Source = m.Path,
                SourceWidth = m.Width,
                SourceHeight = m.Height,
                In = inPoint,
                Duration = duration,
                Fit = fit,
                KenBurns = isVideo ? null : MakeKenBurns(rng, style),
                Transition = i < count - 1 ? new Transition { Name = names[i], Duration = d[i] } : null,
                HasAudio = isVideo && m.HasAudio,
                Volume = 1.0,
                Hdr = m.Hdr,
            });
        }

        return clips;
    }

    private static string PickTransition(TransitionCatalog catalog, StyleProfile style, Prng rng, string? previous)
    {
        var weights = new List<(string Name, double Weight)>();
        foreach (var t in catalog.All)
        {
            if (t.Name == previous)
            {
                continue;
            }

            var w = style.WeightOf(t);
            if (w > 0)
            {
                weights.Add((t.Name, w));
            }
        }

        if (weights.Count == 0)
        {
            return catalog.All.First(t => t.Name != previous).Name;
        }

        var total = weights.Sum(x => x.Weight);
        var roll = rng.NextDouble() * total;
        foreach (var (name, weight) in weights)
        {
            roll -= weight;
            if (roll <= 0)
            {
                return name;
            }
        }

        return weights[^1].Name;
    }

    public static KenBurns MakeKenBurns(Prng rng, StyleProfile style)
    {
        var zoom = rng.NextDouble(style.ZoomMin, style.ZoomMax);
        var roll = rng.NextDouble();

        // Fractions of the available slack: -1 = window touches the left/top edge, +1 = right/bottom edge.
        double Frac() => rng.NextDouble(-0.7, 0.7);

        if (roll < 0.5)
        {
            return new KenBurns { From = Window(1.0, 0, 0), To = Window(1.0 + zoom, Frac(), Frac()), Easing = Easing.EaseInOut };
        }

        if (roll < 0.8)
        {
            return new KenBurns { From = Window(1.0 + zoom, Frac(), Frac()), To = Window(1.0, 0, 0), Easing = Easing.EaseInOut };
        }

        var z = 1.0 + (zoom * 0.9);
        var fy = rng.NextDouble(-0.5, 0.5);
        var horizontal = rng.NextDouble() < 0.5 ? 1.0 : -1.0;
        var fy2 = Math.Clamp(fy + rng.NextDouble(-0.2, 0.2), -0.8, 0.8);
        return new KenBurns { From = Window(z, -0.8 * horizontal, fy), To = Window(z, 0.8 * horizontal, fy2), Easing = Easing.EaseInOut };
    }

    /// <summary>Window with the given zoom whose centre sits at the given fraction of the available slack. Always inside [0,1].</summary>
    public static Rect Window(double zoom, double fx, double fy)
    {
        var size = 1.0 / zoom;
        var slack = (1.0 - size) / 2.0;
        var cx = 0.5 + (fx * slack);
        var cy = 0.5 + (fy * slack);
        return new Rect(Math.Round(cx - (size / 2), 4), Math.Round(cy - (size / 2), 4), Math.Round(size, 4), Math.Round(size, 4));
    }

    // ---- locks ----

    private static List<Clip> ApplyLocks(List<Clip> fresh, List<Clip> locked, StyleProfile style, uint repairSeed)
    {
        var result = new List<Clip>(fresh);
        var catalog = TransitionCatalog.Default;
        for (var i = 0; i < result.Count; i++)
        {
            var old = locked.FirstOrDefault(l => l.Source == result[i].Source && l.Kind == result[i].Kind);
            if (old is null)
            {
                continue;
            }

            var current = result[i];
            var transition = current.Transition;
            if (old.Transition is { Locked: true } lockedTransition && current.Transition is not null && catalog.Contains(lockedTransition.Name))
            {
                transition = lockedTransition with { Duration = Math.Min(lockedTransition.Duration, current.Transition.Duration) };
            }

            result[i] = current with
            {
                Fit = old.Fit,
                KenBurns = old.KenBurns ?? current.KenBurns,
                Volume = old.Volume,
                In = old.In,
                Transition = transition,
                Locked = true,
            };
        }

        // Never the same transition twice in a row: re-pick unlocked duplicates.
        var rng = new Prng(repairSeed);
        for (var i = 1; i < result.Count - 1; i++)
        {
            var prev = result[i - 1].Transition;
            var cur = result[i].Transition;
            if (prev is not null && cur is not null && prev.Name == cur.Name && !cur.Locked)
            {
                result[i] = result[i] with { Transition = cur with { Name = PickTransition(catalog, style, rng, prev.Name) } };
            }
        }

        return result;
    }

    // ---- helpers ----

    public static double Round(double value)
    {
        return Math.Round(value, 3);
    }

    private static string CleanTitle(string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Trim();
        return name.Length == 0 ? "Chapter" : name;
    }
}
