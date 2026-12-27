using Muninn.Core.Beats;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// The person has changed the songs of a finished film (order, one more, one less) and the <see cref="Retimer"/> puts the film together again on the new list:
/// the cuts fall on its beats and the film ends with it. Here is what that takes besides the usual re-fit: how much of each song is played, where the opening
/// slide ends, how long the transitions last, and what hangs on film time instead of on a scene. The scenes, their order and the lengths set by hand are not touched.
/// <para>
/// Everything is placed from the film as it was before the first change (<see cref="MusicReference"/>), never from the result of the last one: a scene that was short for
/// a while, a slide that went to another bar or a voice that had to wait for the one before leave nothing behind.
/// </para>
/// </summary>
internal static class NewMusic
{
    /// <summary>The shortest the last song plays, seconds: less is not hearing it (the same limit as when the film is made).</summary>
    private const double MinTail = 20.0;

    /// <summary>The opening slide goes this far from its own length to end on a bar, and to a beat when no bar is that near; never under what it takes to read it.</summary>
    private const double BarReach = 1.5;
    private const double BeatReach = 0.75;
    private const double MinSlide = 3.0;

    /// <summary>A scene that starts this near to where it was is still the place of what hangs on it.</summary>
    private const double SamePlace = 1.0;

    private const string OpeningSlide = "^";
    private const string FilmEnd = "$";

    /// <summary>What the change starts from: what the film remembers, less what was edited since, and the film as it is for what it does not remember yet.</summary>
    public static MusicReference Remember(Film film)
    {
        var known = film.MusicReference;
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        var scenes = new Dictionary<string, double>(StringComparer.Ordinal);
        var stored = known?.Scenes ?? new Dictionary<string, double>();

        // A scene added since counts as the others do: its length now, over what the rest have been stretched since the reference was taken.
        var kept = Enumerable.Range(0, clips.Count).Where(i => stored.GetValueOrDefault(clips[i].Id) > 0 && !clips[i].DurationLocked).ToList();
        var stretch = kept.Count == 0 ? 1.0 : kept.Sum(i => visible[i]) / kept.Sum(i => stored[clips[i].Id]);
        for (var i = 0; i < clips.Count; i++)
        {
            var seconds = stored.GetValueOrDefault(clips[i].Id);
            scenes[clips[i].Id] = seconds > 0 ? seconds : Director.Round(Math.Max(0.05, visible[i] / Math.Max(0.01, stretch)));
        }

        // (without its slide the film has no lead: the reference waits for it)
        var now = ClipTimes.Lead(film);
        var lead = known is not null && (now <= 0 || Math.Abs(now - known.LeadNow) < 0.01) ? known.Lead : Director.Round(now);
        return new MusicReference { Lead = now <= 0 && known is null ? 0 : lead, LeadNow = Director.Round(now), Scenes = scenes, Items = known?.Items ?? new List<SceneAnchor>() };
    }

    /// <summary>
    /// Seconds of every song at the automatic pace when the person has arranged the list. Every song is played, all but the last one for the length they have.
    /// The last one ends on the downbeat nearest to where the pictures end at the style's pace, unless its length is the person's (<see cref="Song.Whole"/>): then the
    /// pictures take its time. Songs that not even the longest photos (<paramref name="longest"/>) would reach are left out, and the film is made on the others as if
    /// they had not been asked for.
    /// </summary>
    /// <param name="wholes">What is left of every song file from its start point.</param>
    /// <param name="ideal">Length of the pictures at the style's pace.</param>
    /// <param name="slack">A last song that ends this close to the pictures stays as it is, so fitting again changes nothing.</param>
    public static (double[] Used, bool Trimmed) Lengths(IReadOnlyList<Song> list, IReadOnlyList<BeatAnalysis> analyses, IReadOnlyList<double> wholes, double crossfade, double ideal, double longest, double slack)
    {
        var count = list.Count;
        double StartOf(int k) => list.Take(k).Sum(s => s.Duration) - (k * crossfade);
        while (count > 1 && longest - StartOf(count - 1) < Math.Min(MinTail, list[count - 1].Duration))
        {
            count--;
        }

        var used = list.Take(count).Select(s => s.Duration).ToArray();
        var last = count - 1;
        var start = StartOf(last);
        var whole = list[last].Loop is null ? Math.Max(wholes[last], used[last]) : used[last];
        if (!list[last].Whole && Math.Abs(start + used[last] - ideal) > slack)
        {
            var input = new SongInput(list[last].File, whole, analyses[last]);
            used[last] = Director.TrimMusic(new List<SongInput> { input }, new List<BeatAnalysis> { analyses[last] }, 0, Math.Max(MinTail, ideal - start)).Used[0];
        }

        if (start + used[last] > longest + 0.5)
        {
            var room = longest - start;
            var bar = analyses[last].EffectiveDownbeats().LastOrDefault(d => d <= room);
            used[last] = room - bar <= 6 ? bar : room;
        }

        return (used, list[last].Loop is null && used[last] < wholes[last] - 1);
    }

    /// <summary>The end of the opening slide on the bar of the first song (or else the beat) nearest to the length it had before the songs changed; that length when none is near.</summary>
    public static double LeadOnBeat(double wanted, BeatAnalysis first)
    {
        if (wanted <= 0)
        {
            return wanted;
        }

        var shortest = Math.Min(wanted, MinSlide) - 0.01;
        var bar = BeatGrid.Nearest(first.EffectiveDownbeats().Where(d => d >= shortest).ToArray(), wanted);
        if (Math.Abs(bar - wanted) <= BarReach)
        {
            return bar;
        }

        var beat = BeatGrid.Nearest(first.Beats.Where(d => d >= shortest).ToArray(), wanted);
        return Math.Abs(beat - wanted) <= BeatReach ? beat : wanted;
    }

    /// <summary>Beats an automatic transition lasts, drawn once and for all for the scene it follows: songs moved away and back again give the same film.</summary>
    public static double TransitionBeats(long seed, string clipId, StyleProfile style)
    {
        var hash = clipId.Aggregate(17L, (h, c) => unchecked((h * 31) + c));
        return new Prng(seed ^ hash).NextDouble(style.TransitionBeats.Min, style.TransitionBeats.Max);
    }

    /// <summary>What a fit is made under (see <see cref="Timing.FitSettings"/>).</summary>
    public static string FitSettings(Timing timing)
    {
        static string Of(TimeSetting setting) => setting.Seconds is { } s ? s.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "auto";
        return $"{(timing.FitToMusic ? "mode" : "once")}|{Of(timing.PhotoSeconds)}|{Of(timing.TransitionSeconds)}";
    }

    /// <summary>
    /// Whether a film that was fitted is fitted to its new songs: a one-off fit whose times nobody changed since. The mode decides by itself while it is on, and once it is
    /// off the next change of songs is at the automatic pace. An older version did not write what it fitted under: then only a fixed photo time says that it is over.
    /// </summary>
    public static bool KeepsFit(Timing timing)
    {
        return timing.FitSettings is { } settings ? settings == FitSettings(timing with { FitToMusic = false }) : timing.FixedPhoto is null;
    }

    /// <summary>
    /// What is placed on film time (voice and sounds, texts and stickers not tied to a scene, subtitles, the volume drawn over a track) stays with the scene it was over,
    /// because the scenes have moved under it. The music's own volume curve is left as it is.
    /// </summary>
    public static Film FollowScenes(Film before, Film after)
    {
        var map = new SceneMap(before, after);
        var anchors = new Anchors(before.MusicReference!.Items, map);
        var spoken = new List<(double From, double To, double Shift)>();
        var audio = after.Tracks.Audio.Select(track =>
        {
            if (track.Kind == AudioTrackKind.Music)
            {
                return track;
            }

            var starts = KeepApart(track.Clips.Select(c => anchors.Piece("clip", c.Id, c.Start, c.Duration)).ToList(), map);
            var clips = track.Clips.Select((c, i) => c with { Start = starts[i] }).ToList();
            for (var i = 0; i < clips.Count; i++)
            {
                anchors.Written("clip", clips[i].Id, track.Clips[i].Start, track.Clips[i].Duration, clips[i].Start, clips[i].Duration);
                if (track.Kind == AudioTrackKind.Voice)
                {
                    spoken.Add((track.Clips[i].Start, track.Clips[i].Start + clips[i].Duration, clips[i].Start - track.Clips[i].Start));
                }
            }

            // the volume drawn over a voice goes with the voice; elsewhere it keeps its share of the scene, which is the same again when the scene is
            var curve = track.Envelope.Select(p =>
            {
                var over = track.Clips.FindIndex(c => p.Time >= c.Start && p.Time <= c.Start + c.Duration);
                return p with { Time = Director.Round(over >= 0 ? p.Time + clips[over].Start - track.Clips[over].Start : map.Share(p.Time)) };
            });
            return track with { Clips = clips, Envelope = curve.OrderBy(p => p.Time).ToList() };
        }).ToList();

        var texts = after.TextItems.Select(t =>
        {
            if (t.Anchor != TextAnchor.Time)
            {
                return t;
            }

            var (start, length) = anchors.Place("text", t.Id, t.Start, t.Duration, spans: true);
            anchors.Written("text", t.Id, t.Start, t.Duration, start, length);
            return t with { Start = start, Duration = length };
        }).ToList();
        var overlays = after.Overlays.Select(o =>
        {
            if (o.Anchor != TextAnchor.Time)
            {
                return o;
            }

            // a video on top has the footage it has
            var (start, length) = anchors.Place("overlay", o.Id, o.Start, o.Duration, spans: o.Kind != OverlayKind.Video);
            anchors.Written("overlay", o.Id, o.Start, o.Duration, start, length);
            return o with { Start = start, Duration = length };
        }).ToList();
        var titles = after.Titles.Select(t =>
        {
            if (t.Kind != TitleKind.Text)
            {
                return t;
            }

            var start = anchors.Place("title", string.Empty, t.Start, t.Duration, spans: false).Start;
            anchors.Written("title", string.Empty, t.Start, t.Duration, start, t.Duration);
            return t with { Start = start };
        }).Where(t => t.Start < map.NewEnd - 1).ToList();
        var subtitles = after.Subtitles is not { Cues: { } cues } ? after.Subtitles : after.Subtitles with { Cues = MoveCues(cues, spoken, anchors) };
        return after with
        {
            Tracks = after.Tracks with { Audio = audio },
            TextItems = texts,
            Overlays = overlays,
            Titles = titles,
            Subtitles = subtitles,
            MusicReference = before.MusicReference with { LeadNow = Director.Round(ClipTimes.Lead(after)), Items = anchors.Kept },
        };
    }

    /// <summary>The words of a voice go with the voice; the ones a video says, with its scene. A subtitle never starts under the one before if it did not.</summary>
    private static List<SubtitleCue> MoveCues(List<SubtitleCue> cues, List<(double From, double To, double Shift)> spoken, Anchors anchors)
    {
        var moved = new SubtitleCue[cues.Count];
        var pieces = cues.Select(c => anchors.Piece("cue", c.Id, c.Start, Director.Round(c.End - c.Start))).ToList();
        var (oldEnd, newEnd) = ((-1, 0.0), 0.0);
        foreach (var index in Enumerable.Range(0, cues.Count).OrderBy(i => pieces[i].From))
        {
            var cue = cues[index];
            var length = pieces[index].Length;
            var voice = spoken.FirstOrDefault(s => cue.Start >= s.From - 0.05 && cue.Start < s.To);
            var start = cue.Start + voice.Shift;
            if (voice.To <= 0)
            {
                start = pieces[index].From.CompareTo(oldEnd) >= 0 ? Math.Max(pieces[index].Wanted, newEnd) : pieces[index].Wanted;
                anchors.Written("cue", cue.Id, cue.Start, length, Director.Round(start), length);
            }

            var shift = Director.Round(start) - cue.Start;
            moved[index] = cue with
            {
                Start = Director.Round(cue.Start + shift),
                End = Director.Round(cue.End + shift),
                Words = cue.Words.Select(w => w with { Start = Director.Round(w.Start + shift), End = Director.Round(w.End + shift) }).ToList(),
            };
            oldEnd = Later(oldEnd, pieces[index].To);
            newEnd = Math.Max(newEnd, moved[index].End);
        }

        return moved.ToList();
    }

    /// <summary>Something placed on film time: where it starts and ends in the film it was placed in (scene, seconds into it), how long it lasts, and where it should start now.</summary>
    private sealed record PlacedPiece((int Scene, double At) From, (int Scene, double At) To, double Length, double Wanted);

    private static (int Scene, double At) Later((int Scene, double At) a, (int Scene, double At) b)
    {
        return a.CompareTo(b) >= 0 ? a : b;
    }

    /// <summary>
    /// Two pieces that did not sound at once still do not: one waits for the piece before it, and gives way when that would push the last ones past the end of the film.
    /// The order and what sounded at once are those of the film the pieces were placed in, not of the last change, where some may have had to wait.
    /// </summary>
    private static double[] KeepApart(List<PlacedPiece> pieces, SceneMap map)
    {
        var order = Enumerable.Range(0, pieces.Count).OrderBy(i => pieces[i].From).ToList();
        var starts = new double[pieces.Count];
        var apart = new bool[order.Count];
        var (oldEnd, newEnd) = ((-1, 0.0), 0.0);
        for (var k = 0; k < order.Count; k++)
        {
            var piece = pieces[order[k]];
            apart[k] = piece.From.CompareTo(oldEnd) >= 0;
            starts[order[k]] = apart[k] ? Math.Max(piece.Wanted, newEnd) : piece.Wanted;
            oldEnd = Later(oldEnd, piece.To);
            newEnd = Math.Max(newEnd, starts[order[k]] + piece.Length);
        }

        var earlier = starts.ToArray();
        var limit = map.NewEnd;
        for (var k = order.Count - 1; k >= 0; k--)
        {
            var i = order[k];
            if (map.IsPastTheEnd(pieces[i].To))
            {
                continue;
            }

            earlier[i] = Math.Min(earlier[i], limit - pieces[i].Length);
            limit = apart[k] ? earlier[i] : limit;
        }

        return (earlier.Length > 0 && earlier.Min() >= 0 ? earlier : starts).Select(Director.Round).ToArray();
    }

    /// <summary>The places of what hangs on film time: the ones the film remembers, and new ones for what has been put or moved since.</summary>
    private sealed class Anchors
    {
        private readonly SceneMap _map;
        private readonly ILookup<(string, string), SceneAnchor> _known;
        private readonly Dictionary<(string, string, double, double), SceneAnchor> _placed = new();

        public Anchors(IEnumerable<SceneAnchor> known, SceneMap map)
        {
            _map = map;
            _known = known.ToLookup(a => (a.Kind, a.Id));
        }

        public List<SceneAnchor> Kept { get; } = new();

        /// <summary>An item that keeps its length and may have to wait for the one before it.</summary>
        public PlacedPiece Piece(string kind, string id, double start, double length)
        {
            var wanted = Place(kind, id, start, length, spans: false).Start;
            var from = _placed[(kind, id, start, length)].From;
            return new PlacedPiece((_map.IndexOf(from.Clip), from.At), _map.After(from, length), length, wanted);
        }

        public (double Start, double Length) Place(string kind, string id, double start, double length, bool spans)
        {
            var anchor = _known[(kind, id)].FirstOrDefault(a => Math.Abs(a.Start - start) < 0.002 && (!spans || Math.Abs(a.Now - length) < 0.002) && _map.Holds(a))
                ?? new SceneAnchor(kind, id, _map.PointAt(start), spans ? _map.PointAt(start + length) : null, length, start, length, 0);
            _placed[(kind, id, start, length)] = anchor;
            var from = _map.At(anchor.From);
            // never under a second (or what it had)
            var lasts = anchor.To is { } to ? Math.Max(_map.At(to) - from, Math.Min(1, anchor.Length)) : length;
            return (Director.Round(from), Director.Round(lasts));
        }

        /// <summary>Remembers where an item placed with <see cref="Place"/> was left in the end.</summary>
        public void Written(string kind, string id, double oldStart, double oldLength, double start, double length)
        {
            var anchor = _placed[(kind, id, oldStart, oldLength)];
            Kept.Add(anchor with { Start = start, Now = length, Scene = Director.Round(_map.NewStart(anchor.From.Clip)) });
        }
    }

    /// <summary>The scenes of the film before and after a change of music.</summary>
    private sealed class SceneMap
    {
        private readonly string[] _ids;
        private readonly double[] _reference;
        private readonly double[] _before;
        private readonly double[] _after;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        public SceneMap(Film before, Film after)
        {
            _ids = before.Tracks.Visual.Select(c => c.Id).Prepend(OpeningSlide).Append(FilmEnd).ToArray();
            _reference = before.Tracks.Visual.Select(c => before.MusicReference!.Scenes[c.Id]).Prepend(before.MusicReference!.Lead).ToArray();
            _before = Edges(before);
            _after = Edges(after);
            for (var i = 0; i < _ids.Length; i++)
            {
                _index.TryAdd(_ids[i], i);
            }
        }

        public double NewEnd => _after[^1];

        /// <summary>The start of the film, the start of every scene (the first one after the opening slide) and the end.</summary>
        private static double[] Edges(Film film)
        {
            var edges = new List<double> { 0, ClipTimes.Lead(film) };
            foreach (var seconds in ClipTimes.Visible(film))
            {
                edges.Add(edges[^1] + seconds);
            }

            return edges.ToArray();
        }

        /// <summary>A moment of the film before the change as seconds into its scene; one on a cut (or a hair before it) belongs to the scene that starts there.</summary>
        public ScenePoint PointAt(double t)
        {
            var i = _before.Length - 1;
            while (i > 0 && _before[i] - 0.05 > t)
            {
                i--;
            }

            return new ScenePoint(_ids[i], Director.Round(t - _before[i]), i < _before.Length - 1 ? Director.Round(_before[i + 1] - _before[i]) : 0);
        }

        /// <summary>Whether the scenes of an anchor are still in the film, and where the last change left them.</summary>
        public bool Holds(SceneAnchor anchor)
        {
            return _index.TryGetValue(anchor.From.Clip, out var i) && Math.Abs(_before[i] - anchor.Scene) < SamePlace && (anchor.To is null || _index.ContainsKey(anchor.To.Clip));
        }

        public int IndexOf(string id)
        {
            return _index[id];
        }

        /// <summary>The moment <paramref name="length"/> seconds after another one, in the film they were placed in (a hair sooner: pieces that touch do not sound at once).</summary>
        public (int Scene, double At) After(ScenePoint from, double length)
        {
            var i = _index[from.Clip];
            var at = from.At + length - 0.002;
            for (var room = from.Of; i < _ids.Length - 1 && at >= room; room = i < _reference.Length ? _reference[i] : 0)
            {
                at -= room;
                i++;
            }

            return (i, at);
        }

        public bool IsPastTheEnd((int Scene, double At) point)
        {
            return point.Scene == _ids.Length - 1 && point.At > 0.1;
        }

        public double NewStart(string id)
        {
            return _after[_index[id]];
        }

        /// <summary>Where a moment is after the change: as long after the start of its scene as it was, or in proportion when the scene is shorter than it was.</summary>
        public double At(ScenePoint point)
        {
            var i = _index[point.Clip];
            var share = i < _after.Length - 1 && point.Of > 0 && point.At > 0 ? Math.Min(1, (_after[i + 1] - _after[i]) / point.Of) : 1;
            return Math.Max(0, _after[i] + (point.At * share));
        }

        /// <summary>The moment at the same share of the same scene.</summary>
        public double Share(double t)
        {
            if (t >= _before[^1])
            {
                return t - _before[^1] + _after[^1];
            }

            var i = 0;
            while (i < _before.Length - 2 && _before[i + 1] <= t)
            {
                i++;
            }

            return _after[i] + ((t - _before[i]) * (_after[i + 1] - _after[i]) / Math.Max(0.001, _before[i + 1] - _before[i]));
        }
    }
}
