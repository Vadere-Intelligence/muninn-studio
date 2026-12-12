using Muninn.Core.Beats;

namespace Muninn.Core.Directing;

/// <summary>
/// «Seguir la estructura de la canción»: places the cuts of an automatic film on the sections of the music. Shots are longer in the quiet sections
/// (the first and the last one never get shorter than a calm shot), shorter in the loud ones (choruses, drops), and a cut lands on every section boundary it
/// can reach, preferring the cuts where a chapter starts. Pure and deterministic; used by the director and by the retimer so an edit keeps the structure.
/// Only the cuts move: which picture is where is the director's business (see <c>Director.PromotePhotos</c>).
/// </summary>
public static class SongStructureTiming
{
    /// <summary>Shot length factor of the quietest music.</summary>
    public const double CalmFactor = 1.55;

    /// <summary>Shot length factor of the loudest music.</summary>
    public const double DriveFactor = 0.55;

    /// <summary>The first and the last section keep at least this factor (a quiet start and a quiet end).</summary>
    public const double OpenCloseFactor = 1.3;

    /// <summary>A section with this energy or more (or a chorus) is a peak: the strongest photos go there.</summary>
    public const double PeakEnergy = 0.7;

    /// <summary>How much longer or shorter a shot is than the pace of the film, for music of the given energy (0..1).</summary>
    public static double Factor(double energy)
    {
        return Math.Clamp(CalmFactor - ((CalmFactor - DriveFactor) * Math.Clamp(energy, 0, 1)), DriveFactor, CalmFactor);
    }

    /// <summary>A stretch of the film timeline with the energy and the kind of the music that plays there.</summary>
    public sealed record Span(double Start, double End, double Energy, string Label, bool Opening, bool Closing)
    {
        public bool IsPeak => Label == SectionLabels.Chorus || Energy >= PeakEnergy;
    }

    /// <summary>Whether any song of the playlist has a structure to follow.</summary>
    public static bool HasStructure(IReadOnlyList<PlaylistEntry> entries)
    {
        return entries.Any(e => e.Song.Structure is { Sections.Count: > 0 });
    }

    /// <summary>The sections of every playlist entry on the film timeline, in order. A song without structure is one neutral span.</summary>
    public static List<Span> Timeline(IReadOnlyList<PlaylistEntry> entries)
    {
        var spans = new List<Span>();
        for (var k = 0; k < entries.Count; k++)
        {
            var entry = entries[k];
            var end = entry.Start + Math.Max(entry.Visible, 0.01);
            if (entry.Song.Structure is not { Sections.Count: > 0 } structure)
            {
                spans.Add(new Span(entry.Start, end, 0.5, SectionLabels.Verse, false, false));
                continue;
            }

            var used = structure.Sections.Where(s => s.Start < entry.Visible - 0.5).ToList();
            if (used.Count == 0)
            {
                // a damaged structure (its first section starts past what is heard): one neutral span, as without a structure
                spans.Add(new Span(entry.Start, end, 0.5, SectionLabels.Verse, false, false));
                continue;
            }

            for (var i = 0; i < used.Count; i++)
            {
                var section = used[i];
                var start = entry.Start + section.Start;
                var stop = i == used.Count - 1 ? end : Math.Min(end, entry.Start + section.End);
                spans.Add(new Span(start, stop, section.Energy, section.Label, k == 0 && i == 0, k == entries.Count - 1 && i == used.Count - 1));
            }
        }

        return spans;
    }

    private static Span At(IReadOnlyList<Span> spans, double t)
    {
        for (var i = spans.Count - 1; i >= 0; i--)
        {
            if (t >= spans[i].Start - 1e-6)
            {
                return spans[i];
            }
        }

        return spans[0];
    }

    private static double FactorAt(IReadOnlyList<Span> spans, double t)
    {
        var span = At(spans, t);
        var factor = Factor(span.Energy);
        return span.Opening || span.Closing ? Math.Max(factor, OpenCloseFactor) : factor;
    }

    /// <summary>
    /// The end time of every item, with the shot lengths following the energy of the music and the cuts on the section boundaries; null when no song has a structure.
    /// </summary>
    /// <param name="items">One per scene, as <see cref="TimingCutter.Cut"/> takes them; the lengths of the flexible ones are only used as the film's pace (their mean per weight).</param>
    /// <param name="weights">How many normal shots each scene is worth (a diptych 1.3, a panorama more); 1 when null. Only flexible scenes use it.</param>
    /// <param name="chapterStarts">Indexes of the scenes that start a chapter: the cut before one is the first to be moved onto a section boundary.</param>
    /// <remarks>
    /// The result depends only on the pace, the weights and the music, never on where the cuts are now: shaping a shaped film gives the same film, so a re-fit
    /// does not move every cut back and forth.
    /// </remarks>
    public static double[]? Shape(
        IReadOnlyList<CutItem> items,
        IReadOnlyList<double>? weights,
        double lead,
        double total,
        IReadOnlyList<PlaylistEntry> entries,
        bool snap,
        IReadOnlyCollection<int>? chapterStarts = null)
    {
        if (items.Count == 0 || entries.Count == 0 || !HasStructure(entries))
        {
            return null;
        }

        var spans = Timeline(entries);
        double Weight(int i)
        {
            return weights is null ? 1.0 : Math.Max(0.1, weights[i]);
        }

        var flexible = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == CutKind.Flexible).ToList();
        var pace = flexible.Count == 0 ? 0 : flexible.Sum(i => items[i].Desired) / flexible.Sum(Weight);
        var beat = 60.0 / Math.Max(40, entries[0].Analysis.Bpm);
        var floor = Math.Max(1.0, 2 * beat);
        var grid = BeatGrid.FromPlaylist(entries);

        // The first layout is the plain pace (every flexible scene its weight's share), not the lengths the scenes have now.
        var plain = items.Select((item, i) => item.Kind == CutKind.Flexible ? new CutItem(pace * Weight(i), CutKind.Flexible) : item).ToList();
        var ends = TimingCutter.Cut(plain, lead, total, grid, snap, out _);
        for (var round = 0; round < 3 && flexible.Count > 0; round++)
        {
            var wanted = new List<CutItem>(items.Count);
            var start = lead;
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Kind == CutKind.Flexible)
                {
                    var basis = pace * Weight(i);
                    var length = Math.Max(basis * FactorAt(spans, (start + ends[i]) / 2), Math.Min(basis, floor * Weight(i)));
                    wanted.Add(new CutItem(length, CutKind.Flexible));
                }
                else
                {
                    wanted.Add(items[i]);
                }

                start = ends[i];
            }

            ends = TimingCutter.Cut(wanted, lead, total, grid, snap, out _);
        }

        SnapToBoundaries(items, spans, ends, lead, total, chapterStarts);
        return ends;
    }

    /// <summary>Moves cuts onto the section boundaries (which are downbeats) when one is close enough that no shot becomes much shorter; a cut at the start of a chapter is preferred. A shot may become 40 % of its length (30 % for a chapter cut), never under 0.9 s.</summary>
    private static void SnapToBoundaries(IReadOnlyList<CutItem> items, IReadOnlyList<Span> spans, double[] ends, double lead, double total, IReadOnlyCollection<int>? chapterStarts)
    {
        const double Reach = 4.0;
        var taken = new HashSet<int>();

        // cut i (the end of scene i) opens a chapter when scene i + 1 starts one
        var chapterCut = new bool[items.Count];
        foreach (var start in chapterStarts ?? Array.Empty<int>())
        {
            if (start >= 1 && start < items.Count)
            {
                chapterCut[start - 1] = true;
            }
        }

        foreach (var boundary in spans.Skip(1).Select(s => s.Start).Where(t => t > lead + 1.0 && t < total - 1.0))
        {
            var best = -1;
            var bestScore = double.MaxValue;

            // The cuts are in time order: only the ones within reach of the boundary are looked at.
            var first = Array.BinarySearch(ends, 0, Math.Max(0, items.Count - 1), boundary - Reach);
            first = first < 0 ? ~first : first;
            while (first > 0 && ends[first - 1] >= boundary - Reach)
            {
                first--;
            }

            for (var i = first; i < items.Count - 1 && ends[i] <= boundary + Reach; i++)
            {
                if (taken.Contains(i) || items[i].Kind == CutKind.Locked || items[i + 1].Kind == CutKind.Locked)
                {
                    continue;
                }

                var previous = i == 0 ? lead : ends[i - 1];
                var lengthA = ends[i] - previous;
                var lengthB = ends[i + 1] - ends[i];
                var chapter = chapterCut[i];
                var distance = Math.Abs(ends[i] - boundary);
                var keep = chapter ? 0.3 : 0.4;
                if (distance > Reach || boundary - previous < Math.Max(0.9, keep * lengthA) || ends[i + 1] - boundary < Math.Max(0.9, keep * lengthB))
                {
                    continue;
                }

                if ((items[i].Kind == CutKind.Rigid || items[i + 1].Kind == CutKind.Rigid) && distance > 0.75)
                {
                    continue;
                }

                var score = distance * (chapter ? 0.5 : 1.0);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            if (best >= 0)
            {
                ends[best] = boundary;
                taken.Add(best);
            }
        }
    }
}
