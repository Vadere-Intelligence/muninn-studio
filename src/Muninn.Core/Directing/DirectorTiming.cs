using Muninn.Core.Beats;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>Seconds of picture each clip carries on its own: its duration minus the halves of the two transitions that overlap it.</summary>
public static class ClipTimes
{
    public static double[] Visible(Film film)
    {
        var clips = film.Tracks.Visual;
        var result = new double[clips.Count];
        for (var i = 0; i < clips.Count; i++)
        {
            var before = i > 0 ? clips[i - 1].Transition?.Duration ?? 0 : (film.Intro is { Active: true } intro ? intro.Transition?.Duration ?? 0 : 0);
            var after = i < clips.Count - 1 ? clips[i].Transition?.Duration ?? 0 : 0;
            result[i] = Math.Max(0.05, clips[i].Duration - (before / 2) - (after / 2));
        }

        return result;
    }

    /// <summary>Seconds the opening slide leaves before the first clip's own picture starts (0 without a slide).</summary>
    public static double Lead(Film film)
    {
        if (film.Intro is not { Active: true } intro)
        {
            return 0;
        }

        return Math.Max(0, intro.Duration - ((intro.Transition?.Duration ?? 0) / 2));
    }
}

public static partial class Director
{
    /// <summary>Visible seconds of the clips whose length was set by hand, keyed by source.</summary>
    private static Dictionary<string, double> LockedDurations(Project? previous)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (previous?.Films.FirstOrDefault() is not { } film)
        {
            return result;
        }

        var visible = ClipTimes.Visible(film);
        for (var i = 0; i < film.Tracks.Visual.Count; i++)
        {
            if (film.Tracks.Visual[i].DurationLocked)
            {
                result[film.Tracks.Visual[i].Source] = Round(visible[i]);
            }
        }

        return result;
    }

    /// <summary>Locked transitions of the previous project, keyed by the source of the clip they leave.</summary>
    private static Dictionary<string, Transition> LockedTransitions(Project? previous)
    {
        var result = new Dictionary<string, Transition>(StringComparer.Ordinal);
        if (previous?.Films.FirstOrDefault() is not { } film)
        {
            return result;
        }

        foreach (var clip in film.Tracks.Visual)
        {
            if (clip.Transition is { Locked: true } transition && TransitionCatalog.Default.Contains(transition.Name))
            {
                result[clip.Source] = transition;
            }
        }

        return result;
    }

    /// <summary>Opening slide in fixed-time mode: the downbeat nearest to the wanted length when it is within a second (and snapping is on), else the wanted length.</summary>
    internal static double FixedIntroLead(BeatAnalysis analysis, double wanted, bool snap)
    {
        if (!snap)
        {
            return wanted;
        }

        var near = BeatGrid.Nearest(analysis.EffectiveDownbeats(), wanted);
        return !double.IsNaN(near) && Math.Abs(near - wanted) <= 1.0 ? near : wanted;
    }

    private static double NaturalSeconds(MediaItem m, IReadOnlyDictionary<string, VideoPlan> videoPlans, DirectorOptions options)
    {
        return videoPlans.TryGetValue(m.Path, out var plan) ? plan.End - plan.Start : Math.Min(m.Duration, options.MaxVideoSegment);
    }

    private sealed record FixedPlan(List<Slot> Slots, List<PlaylistEntry> Entries, double Total, double Crossfade);

    /// <summary>
    /// Fixed photo time. The pictures decide the length: ideal film = intro + videos + locked clips + photos x seconds (or the target duration when given).
    /// The music is built to that length (trimmed on a downbeat or repeated) and then every cut is placed on the music.
    /// </summary>
    private static FixedPlan PlanFixed(
        List<MediaItem> sorted,
        IReadOnlyList<(SongInput Song, BeatAnalysis Analysis)> songs,
        DirectorOptions options,
        StyleProfile style,
        double lead,
        IReadOnlyDictionary<string, VideoPlan> videoPlans,
        IReadOnlyDictionary<string, double> lockedVisible,
        double photoSeconds)
    {
        var desired = new List<CutItem>();
        foreach (var m in sorted)
        {
            if (lockedVisible.TryGetValue(m.Path, out var seconds))
            {
                desired.Add(new CutItem(seconds, CutKind.Locked));
            }
            else if (m.Kind == ClipKind.Video)
            {
                desired.Add(new CutItem(Math.Max(1.0, NaturalSeconds(m, videoPlans, options)), CutKind.Rigid));
            }
            else
            {
                desired.Add(new CutItem(photoSeconds * (m.Companion is null ? 1.0 : PairLayout.TimeFactor), CutKind.Flexible));
            }
        }

        var plan = FixedTimeline.Plan(desired, songs, options.Crossfade, style, lead, photoSeconds, options.TargetDuration, options.Timing.SnapToBeat);
        var slots = new List<Slot>();
        var cursor = lead;
        for (var i = 0; i < sorted.Count; i++)
        {
            var entry = MusicPlaylist.At(plan.Entries, cursor);
            slots.Add(new Slot { Media = sorted[i], Start = cursor, End = plan.Ends[i], Song = entry.Index, Bpm = entry.Analysis.Bpm, Plan = videoPlans.GetValueOrDefault(sorted[i].Path) });
            cursor = plan.Ends[i];
        }

        return new FixedPlan(slots, plan.Entries, plan.Total, plan.Crossfade);
    }

    /// <summary>Auto mode with hand-set clip lengths: the locked clips keep theirs and the others are scaled to take what is left, with their cuts back on the beat.</summary>
    private static List<Slot> ApplyLockedDurations(List<Slot> slots, IReadOnlyDictionary<string, double> lockedVisible, double lead, double total, BeatGrid grid)
    {
        if (slots.Count == 0 || !slots.Any(s => lockedVisible.ContainsKey(s.Media.Path)))
        {
            return slots;
        }

        var items = slots
            .Select(s => lockedVisible.TryGetValue(s.Media.Path, out var seconds)
                ? new CutItem(seconds, CutKind.Locked)
                : new CutItem(s.End - s.Start, CutKind.Flexible))
            .ToList();
        var ends = TimingCutter.Cut(items, slots[0].Start, total, grid, true, out _);
        _ = lead;
        var result = new List<Slot>();
        var cursor = slots[0].Start;
        for (var i = 0; i < slots.Count; i++)
        {
            result.Add(new Slot { Media = slots[i].Media, Start = cursor, End = ends[i], Song = slots[i].Song, Bpm = slots[i].Bpm, Plan = slots[i].Plan });
            cursor = ends[i];
        }

        return result;
    }
}

/// <summary>The fixed-photo-time plan shared by the director and <c>muninn retime</c>: music built to the length of the pictures, cuts placed on it.</summary>
public static class FixedTimeline
{
    public sealed record Result(List<PlaylistEntry> Entries, double Total, double[] Ends, double Crossfade);

    /// <param name="items">One per visible clip, in order.</param>
    /// <param name="crossfadeOption">Crossfade between songs; null = the style's.</param>
    /// <param name="target">Wanted film length. Wins over the length the pictures add up to (as long as there are enough pictures).</param>
    public static Result Plan(
        IReadOnlyList<CutItem> items,
        IReadOnlyList<(SongInput Song, BeatAnalysis Analysis)> songs,
        double? crossfadeOption,
        StyleProfile style,
        double lead,
        double photoSeconds,
        double? target,
        bool snap)
    {
        var ideal = lead + items.Sum(d => d.Desired);
        var length = target is { } wanted && ideal >= wanted - photoSeconds ? wanted : ideal;

        var crossfade = crossfadeOption ?? style.Crossfade;
        crossfade = Math.Min(crossfade, songs.Min(s => s.Song.Duration) * 0.25);
        var entries = MusicPlaylist.Build(songs, crossfade, length, 0.4 * photoSeconds);
        if (entries.Count == 1)
        {
            crossfade = 0;
        }

        var total = MusicPlaylist.Total(entries);
        var ends = TimingCutter.Cut(items, lead, total, BeatGrid.FromPlaylist(entries), snap, out _);
        return new Result(entries, total, ends, crossfade);
    }
}
