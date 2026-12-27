using Muninn.Core.Beats;

namespace Muninn.Core.Directing;

/// <summary>One song of the soundtrack as played: where it starts on the film timeline and how much of it is used.</summary>
/// <param name="Index">Position in the playlist (a song that is repeated has several entries).</param>
/// <param name="SourceIndex">Index of the song in the list the playlist was built from.</param>
/// <param name="Start">Start on the film timeline.</param>
/// <param name="Used">Seconds of the song that are played (it is trimmed on a downbeat when it is the last one).</param>
/// <param name="Visible">Seconds that carry the picture alone: <paramref name="Used"/> minus the crossfade into the next song.</param>
public sealed record PlaylistEntry(int Index, int SourceIndex, SongInput Song, BeatAnalysis Analysis, double Start, double Used, double Visible);

/// <summary>Beats and downbeats of the whole soundtrack on the film timeline (every song at its start offset).</summary>
public sealed class BeatGrid
{
    public double[] Beats { get; }
    public double[] Downbeats { get; }

    public BeatGrid(double[] beats, double[] downbeats)
    {
        Beats = beats;
        Downbeats = downbeats;
    }

    public static BeatGrid FromPlaylist(IReadOnlyList<PlaylistEntry> entries)
    {
        var beats = new List<double>();
        var downbeats = new List<double>();
        foreach (var e in entries)
        {
            foreach (var b in e.Analysis.Beats)
            {
                if (b >= 0 && b < e.Visible - 0.05)
                {
                    beats.Add(e.Start + b);
                }
            }

            foreach (var d in e.Analysis.EffectiveDownbeats())
            {
                if (d >= 0 && d < e.Visible - 0.05)
                {
                    downbeats.Add(e.Start + d);
                }
            }
        }

        beats.Sort();
        downbeats.Sort();
        return new BeatGrid(beats.ToArray(), downbeats.ToArray());
    }

    public static double Nearest(double[] sorted, double t)
    {
        if (sorted.Length == 0)
        {
            return double.NaN;
        }

        var i = Array.BinarySearch(sorted, t);
        if (i >= 0)
        {
            return sorted[i];
        }

        i = ~i;
        if (i == 0)
        {
            return sorted[0];
        }

        if (i == sorted.Length)
        {
            return sorted[^1];
        }

        return t - sorted[i - 1] <= sorted[i] - t ? sorted[i - 1] : sorted[i];
    }
}

public enum CutKind
{
    /// <summary>Exact length (hand-set): never scaled and never snapped.</summary>
    Locked,

    /// <summary>Natural length (a video): not scaled to fit the music, but its cut still follows the beat.</summary>
    Rigid,

    /// <summary>Takes the time that is left (photos): scaled so the whole film matches the music.</summary>
    Flexible,
}

public sealed record CutItem(double Desired, CutKind Kind);

/// <summary>
/// Places the cuts of a film on the music. Every item has a wanted length; locked ones are exact, rigid ones keep their own length and
/// flexible ones are scaled so everything adds up to the music. Each cut is then nudged to a nearby downbeat (else beat). The nudges are
/// measured against the ideal running total, so they never accumulate and the average length stays what was asked for.
/// </summary>
public static class TimingCutter
{
    /// <summary>Shortest slot that is ever produced, seconds.</summary>
    public const double MinSlot = 0.5;

    /// <summary>Shortest share of its wanted length a flexible item is squeezed to.</summary>
    internal const double MinFlexScale = 0.2;

    /// <summary>
    /// Returns the end time of every item; the first item starts at <paramref name="lead"/> and the last one ends at <paramref name="total"/>.
    /// <paramref name="scale"/> is the factor applied to the flexible items.
    /// </summary>
    /// <remarks>
    /// When the hand-set and rigid lengths do not leave the flexible items even their shortest share, nothing is squeezed further: every locked item keeps its
    /// exact length, every flexible one gets its shortest share (never under <see cref="MinSlot"/>) and the last item ends after <paramref name="total"/>
    /// (the film runs past its music).
    /// </remarks>
    public static double[] Cut(IReadOnlyList<CutItem> items, double lead, double total, BeatGrid grid, bool snap, out double scale)
    {
        var count = items.Count;
        var ends = new double[count];
        scale = 1.0;
        if (count == 0)
        {
            return ends;
        }

        var locked = items.Where(i => i.Kind == CutKind.Locked).Sum(i => i.Desired);
        var rigid = items.Where(i => i.Kind == CutKind.Rigid).Sum(i => i.Desired);
        var flexible = items.Where(i => i.Kind == CutKind.Flexible).Sum(i => i.Desired);
        var available = total - lead;
        var rigidScale = 1.0;
        var flexScale = 1.0;

        // What the items need at the least: locked and rigid ones their own length, flexible ones their shortest share.
        var flexFloor = items.Where(i => i.Kind == CutKind.Flexible).Sum(i => Math.Max(MinSlot, MinFlexScale * i.Desired));
        var overfull = locked + rigid + flexFloor > available + 1e-6;
        if (overfull)
        {
            available = locked + rigid + flexFloor;
            total = lead + available;
        }

        if (flexible > 0)
        {
            flexScale = Math.Max(MinFlexScale, (available - locked - rigid) / flexible);
        }
        else if (rigid > 0)
        {
            rigidScale = Math.Max(MinFlexScale, (available - locked) / rigid);
        }

        double Wanted(CutItem item)
        {
            return item.Kind switch
            {
                CutKind.Locked => item.Desired,
                CutKind.Rigid => item.Desired * rigidScale,
                _ => overfull ? Math.Max(MinSlot, MinFlexScale * item.Desired) : item.Desired * flexScale,
            };
        }

        scale = flexScale;

        double MinLength(CutItem item)
        {
            var wanted = Wanted(item);
            return Math.Min(wanted, Math.Max(MinSlot, 0.4 * wanted));
        }

        var reserve = new double[count + 1];
        for (var i = count - 1; i >= 0; i--)
        {
            reserve[i] = reserve[i + 1] + MinLength(items[i]);
        }

        var ideal = lead;
        var start = lead;
        for (var i = 0; i < count; i++)
        {
            var item = items[i];
            var wanted = Wanted(item);
            ideal += wanted;
            double end;
            if (i == count - 1)
            {
                end = total;
            }
            else if (item.Kind == CutKind.Locked || !snap)
            {
                end = item.Kind == CutKind.Locked ? start + wanted : ideal;
            }
            else
            {
                end = Snap(grid, ideal, wanted);
            }

            if (i < count - 1)
            {
                end = Math.Max(end, start + MinLength(item));
                end = Math.Min(end, total - reserve[i + 1]);
                end = Math.Max(end, start + 0.05);
            }

            ends[i] = end;
            start = end;
        }

        return ends;
    }

    /// <summary>Nearest downbeat within 15 % of the wanted length (at most 0.6 s), else the nearest beat within a quarter of it (at most 0.75 s), else the time itself.</summary>
    public static double Snap(BeatGrid grid, double t, double wanted)
    {
        var down = BeatGrid.Nearest(grid.Downbeats, t);
        if (!double.IsNaN(down) && Math.Abs(down - t) <= Math.Min(0.6, 0.15 * wanted))
        {
            return down;
        }

        var beat = BeatGrid.Nearest(grid.Beats, t);
        if (!double.IsNaN(beat) && Math.Abs(beat - t) <= Math.Min(0.75, 0.25 * wanted))
        {
            return beat;
        }

        return t;
    }
}

/// <summary>Builds the soundtrack for a film whose length is decided by the pictures: songs are trimmed on a downbeat at the end or repeated (with a crossfade).</summary>
public static class MusicPlaylist
{
    /// <summary>
    /// Plays the songs in order, repeating the list when it is shorter than <paramref name="length"/>, until a song ends (or is trimmed on a downbeat)
    /// within <paramref name="slack"/> seconds before <paramref name="length"/> or later. The last entry is the one that is trimmed.
    /// </summary>
    public static List<PlaylistEntry> Build(IReadOnlyList<(SongInput Song, BeatAnalysis Analysis)> songs, double crossfade, double length, double slack)
    {
        var entries = new List<PlaylistEntry>();
        var start = 0.0;
        for (var k = 0; k < 400; k++)
        {
            var source = k % songs.Count;
            var (song, analysis) = songs[source];
            var full = song.Duration;
            var minUsed = Math.Min(full, Math.Max(4.0, (2 * crossfade) + 1));
            var needed = length - slack - start;
            double used;
            if (full < needed)
            {
                used = full;
            }
            else
            {
                used = full;
                var best = Math.Abs(start + full - length);
                foreach (var d in analysis.EffectiveDownbeats())
                {
                    if (d < minUsed || d > full || d < needed)
                    {
                        continue;
                    }

                    var distance = Math.Abs(start + d - length);
                    if (distance < best)
                    {
                        best = distance;
                        used = d;
                    }
                }
            }

            var last = start + used >= length - slack - 1e-6 && full >= needed;
            entries.Add(new PlaylistEntry(k, source, song, analysis, start, used, used));
            if (last)
            {
                break;
            }

            start += used - crossfade;
        }

        // Visible = used minus the crossfade into the next song.
        for (var i = 0; i < entries.Count - 1; i++)
        {
            entries[i] = entries[i] with { Visible = entries[i].Used - crossfade };
        }

        return entries;
    }

    public static double Total(IReadOnlyList<PlaylistEntry> entries)
    {
        return entries.Count == 0 ? 0 : entries[^1].Start + entries[^1].Used;
    }

    /// <summary>Playlist entry that is playing at <paramref name="t"/> (the later song during a crossfade, once the picture has reached it).</summary>
    public static PlaylistEntry At(IReadOnlyList<PlaylistEntry> entries, double t)
    {
        var found = entries[0];
        foreach (var e in entries)
        {
            if (e.Start <= t + 1e-6)
            {
                found = e;
            }
        }

        return found;
    }
}
