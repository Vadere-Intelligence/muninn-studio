using Muninn.Core.Beats;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// The person has changed the songs of a finished film (order, one more, one less) and the <see cref="Retimer"/> puts the film together again on the new list:
/// the cuts fall on its beats and the film ends with it. Here is what that takes besides the usual re-fit: how much of each song is played, where the opening
/// slide ends, how long the transitions last, and what hangs on film time instead of on a scene. The scenes, their order and the lengths set by hand are not touched.
/// </summary>
internal static class NewMusic
{
    /// <summary>The shortest the last song plays, seconds: less is not hearing it (the same limit as when the film is made).</summary>
    private const double MinTail = 20.0;

    /// <summary>
    /// Seconds of every song at the automatic pace when the person has arranged the list. Every song is played, all but the last one for the length they have.
    /// The last one ends on the downbeat nearest to where the pictures end at the style's pace, unless it was added to be heard (<see cref="Song.Whole"/>): then the
    /// pictures take its time. Songs are only left out when not even the longest photos (<paramref name="longest"/>) would reach them.
    /// </summary>
    /// <param name="wholes">What is left of every song file from its start point.</param>
    /// <param name="ideal">Length of the pictures at the style's pace.</param>
    /// <param name="slack">A last song that ends this close to the pictures stays as it is, so fitting again changes nothing.</param>
    public static (double[] Used, bool Trimmed) Lengths(IReadOnlyList<Song> list, IReadOnlyList<SongInput> songs, List<BeatAnalysis> analyses, IReadOnlyList<double> wholes, double crossfade, double ideal, double longest, double slack)
    {
        var used = songs.Select(s => s.Duration).ToArray();
        var last = used.Length - 1;
        var start = used.Take(last).Sum() - (last * crossfade);
        if (!list[last].Whole)
        {
            var whole = list[last].Loop is null ? Math.Max(wholes[last], used[last]) : used[last];
            if (Math.Abs(start + used[last] - ideal) > slack)
            {
                used[last] = Director.TrimMusic(new List<SongInput> { songs[last] with { Duration = whole } }, new List<BeatAnalysis> { analyses[last] }, 0, Math.Max(MinTail, ideal - start)).Used[0];
            }
        }

        if (start + used[last] - longest > slack)
        {
            used = Director.TrimMusic(songs.Select((s, k) => s with { Duration = used[k] }).ToList(), analyses, crossfade, longest).Used;
            last = used.Length - 1;
        }

        return (used, list[last].Loop is null && used[last] < wholes[last] - 1);
    }

    /// <summary>The end of the opening slide on the nearest bar of the first song; as it was when no bar is near.</summary>
    public static double LeadOnBeat(double lead, BeatAnalysis first)
    {
        if (lead <= 0)
        {
            return lead;
        }

        var bar = BeatGrid.Nearest(first.EffectiveDownbeats(), lead);
        return double.IsNaN(bar) || bar < 1 || Math.Abs(bar - lead) > 2.5 ? lead : bar;
    }

    /// <summary>Beats an automatic transition lasts, drawn once and for all for the scene it follows: songs moved away and back again give the same film.</summary>
    public static double TransitionBeats(long seed, string clipId, StyleProfile style)
    {
        var hash = clipId.Aggregate(17L, (h, c) => unchecked((h * 31) + c));
        return new Prng(seed ^ hash).NextDouble(style.TransitionBeats.Min, style.TransitionBeats.Max);
    }

    /// <summary>
    /// What is placed on film time (voice and sounds, texts and stickers not tied to a scene, subtitles, the volume drawn over a track) stays with the scene it was over,
    /// because the scenes have moved under it. The music's own volume curve is left as it is.
    /// </summary>
    public static Film FollowScenes(Film before, Film after)
    {
        var map = new SceneMap(before, after);
        if (map.Still)
        {
            return after;
        }

        var spoken = new List<(double From, double To, double Shift)>();
        var audio = after.Tracks.Audio.Select(track =>
        {
            if (track.Kind == AudioTrackKind.Music)
            {
                return track;
            }

            var clips = new AudioClip[track.Clips.Count];
            (double Old, double New) end = (double.NegativeInfinity, 0);
            foreach (var (clip, index) in track.Clips.Select((c, i) => (c, i)).OrderBy(x => x.c.Start))
            {
                // two pieces that did not sound at once still do not
                var start = clip.Start >= end.Old - 0.001 ? Math.Max(map.At(clip.Start), end.New) : map.At(clip.Start);
                clips[index] = clip with { Start = Director.Round(start) };
                end = (Math.Max(end.Old, clip.Start + clip.Duration), Math.Max(end.New, start + clip.Duration));
                if (track.Kind == AudioTrackKind.Voice)
                {
                    spoken.Add((clip.Start, clip.Start + clip.Duration, start - clip.Start));
                }
            }

            return track with { Clips = clips.ToList(), Envelope = track.Envelope.Select(p => p with { Time = Director.Round(map.At(p.Time)) }).ToList() };
        }).ToList();

        var texts = after.TextItems.Select(t =>
        {
            var (start, length) = t.Anchor == TextAnchor.Time ? map.Span(t.Start, t.Duration) : (t.Start, t.Duration);
            return t with { Start = start, Duration = length };
        }).ToList();
        var overlays = after.Overlays.Select(o =>
        {
            if (o.Anchor != TextAnchor.Time)
            {
                return o;
            }

            var (start, length) = map.Span(o.Start, o.Duration);
            // a video on top has the footage it has
            return o with { Start = start, Duration = o.Kind == OverlayKind.Video ? o.Duration : length };
        }).ToList();
        var titles = after.Titles.Select(t => t.Kind == TitleKind.Text ? t with { Start = Director.Round(map.At(t.Start)) } : t).ToList();
        var subtitles = after.Subtitles is not { } track0 ? null : track0 with
        {
            Cues = track0.Cues.Select(cue =>
            {
                // words of a voice go with the voice; the ones a video says, with its scene
                var voice = spoken.FirstOrDefault(s => cue.Start >= s.From - 0.05 && cue.Start < s.To);
                var shift = voice.To > 0 ? voice.Shift : map.At(cue.Start) - cue.Start;
                return cue with
                {
                    Start = Director.Round(cue.Start + shift),
                    End = Director.Round(cue.End + shift),
                    Words = cue.Words.Select(w => w with { Start = Director.Round(w.Start + shift), End = Director.Round(w.End + shift) }).ToList(),
                };
            }).ToList(),
        };
        return after with { Tracks = after.Tracks with { Audio = audio }, TextItems = texts, Overlays = overlays, Titles = titles, Subtitles = subtitles };
    }

    /// <summary>Where a moment of the film is once its scenes have new lengths: in the same scene, as long after its start, or in proportion when the scene is now shorter.</summary>
    private sealed class SceneMap
    {
        private readonly double[] _before;
        private readonly double[] _after;

        public SceneMap(Film before, Film after)
        {
            _before = Edges(before);
            _after = Edges(after);
        }

        public bool Still => _before.Length == _after.Length && _before.Zip(_after).All(e => Math.Abs(e.First - e.Second) < 0.002);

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

        public double At(double t)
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

            var share = (_after[i + 1] - _after[i]) / Math.Max(0.001, _before[i + 1] - _before[i]);
            return _after[i] + ((t - _before[i]) * Math.Min(1, share));
        }

        /// <summary>A text or a sticker from one moment to another; one that lasted to the end of the film still does. Never under a second (or what it had).</summary>
        public (double Start, double Length) Span(double start, double length)
        {
            var from = At(start);
            var end = start + length;
            var to = end >= _before[^1] - 0.1 && end <= _before[^1] + 0.1 ? _after[^1] : At(end);
            return (Director.Round(from), Director.Round(Math.Max(to - from, Math.Min(1, length))));
        }
    }
}
