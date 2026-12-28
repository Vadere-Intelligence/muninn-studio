using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// What is placed on film time (voice and sounds, texts and stickers not tied to a scene, titles, subtitles) belongs to the scene it was put over: every re-fit of a film whose
/// songs were changed (<see cref="TimedTo.Arranged"/>) puts it there again, from its <see cref="SceneHook"/> and never from where the last re-fit left it. Nothing is cut or
/// taken out, and everything keeps its length. The rules a person sees:
/// <list type="bullet">
/// <item>It starts as long after the start of its scene as it was put, or sooner in proportion while the scene is shorter. What starts over the opening slide, or in the first
/// second, belongs to the start of the film. When scenes are taken out, what was over them is where they were.</item>
/// <item>Over a video it stays on its picture: the second of the file counts, whatever is trimmed, however fast it plays and in whichever piece it is now. What was over a
/// part that is gone is over the nearest one left.</item>
/// <item>Two voices of a track (or two subtitles) never start to talk at once: one waits for the one before, and gives way when the film ends. Two that were put one over the
/// other stay like that. Other sounds may meet: each one is where its scene is.</item>
/// <item>What would go on after the end of the film starts sooner. Voices that are longer than the film all together end up one over the other at its end.</item>
/// <item>A text or sticker over the whole film is over the whole film.</item>
/// </list>
/// </summary>
internal static class SceneHooks
{
    private const string FilmStart = "^";

    /// <summary>The end of the film, or with the id of a scene after it, the end of that scene.</summary>
    private const string FilmEnd = "$";
    private const string AllTheFilm = "*";
    private const string OverClip = "clip/";
    private const string OverCue = "cue/";

    /// <summary>What was over scenes that were taken out comes together in this many seconds.</summary>
    private const double Gathered = 0.3;

    /// <summary>Two moments are the same.</summary>
    private const double Same = 0.002;

    /// <param name="before">The film as it came, with the person's edit and its items where they were left: something without a hook belongs to the scene that was there in the
    /// film the person saw (<see cref="TimedTo.Scenes"/>), or where it was when that scene is gone.</param>
    /// <param name="after">The same film with its new cuts.</param>
    /// <param name="fresh">The songs of this film change for the first time: every hook is made now.</param>
    public static Film Follow(Film before, Film after, bool fresh)
    {
        var scenes = new Scenes(before, after, fresh ? null : before.TimedTo?.Scenes);
        var voices = new List<(AudioClip Old, AudioClip New)>();
        var audio = after.Tracks.Audio.Select(track =>
        {
            if (track.Kind == AudioTrackKind.Music || track.Clips.Count == 0)
            {
                return track;
            }

            var pieces = track.Clips.Select(c => new Piece(c.Id, fresh ? null : c.Hook, c.Start, c.Duration)).ToList();
            var talks = track.Kind == AudioTrackKind.Voice;
            var placed = Place(pieces, scenes, talks ? OverClip : null, Array.Empty<(AudioClip, AudioClip)>());
            var clips = track.Clips.Select((c, i) => c with { Start = placed[i].Start, Hook = placed[i] }).ToList();
            if (talks)
            {
                voices.AddRange(track.Clips.Zip(clips));
            }

            return track with { Clips = clips, Envelope = MoveLine(track, clips, fresh) };
        }).ToList();

        var texts = after.TextItems.Select(t =>
        {
            if (t.Anchor != TextAnchor.Time)
            {
                return t.Hook is null ? t : t with { Hook = null };
            }

            var (hook, length) = PlaceAlone(fresh ? null : t.Hook, t.Start, t.Duration, scenes);
            return t with { Start = hook.Start, Duration = length, Hook = hook };
        }).ToList();
        var overlays = after.Overlays.Select(o =>
        {
            if (o.Anchor != TextAnchor.Time)
            {
                return o.Hook is null ? o : o with { Hook = null };
            }

            // a video on top has the footage it has
            var (hook, length) = PlaceAlone(fresh ? null : o.Hook, o.Start, o.Duration, scenes, stretches: o.Kind != OverlayKind.Video);
            return o with { Start = hook.Start, Duration = length, Hook = hook };
        }).ToList();
        var titles = after.Titles.Select(t =>
        {
            if (t.Kind != TitleKind.Text)
            {
                return t;
            }

            var (hook, length) = PlaceAlone(fresh ? null : t.Hook, t.Start, t.Duration, scenes);
            return t with { Start = hook.Start, Duration = length, Hook = hook };
        }).ToList();
        return after with
        {
            Tracks = after.Tracks with { Audio = audio },
            TimedTo = after.TimedTo! with { Scenes = Layout(after) },
            TextItems = texts,
            Overlays = overlays,
            Titles = titles,
            Subtitles = after.Subtitles is { Cues.Count: > 0 } subtitles ? subtitles with { Cues = MoveCues(subtitles.Cues, scenes, voices, fresh) } : after.Subtitles,
        };
    }

    /// <summary>Whether the scenes are where the last re-fit left them (<see cref="TimedTo.Scenes"/>).</summary>
    public static bool Match(Film film)
    {
        static bool Near(double? a, double? b) => a is { } x && b is { } y ? Math.Abs(x - y) < 0.01 : a is null && b is null;
        return film.TimedTo?.Scenes is { } known && Layout(film) is var now && known.Count == now.Count
            && known.Zip(now).All(s => s.First.Id == s.Second.Id && Near(s.First.Start, s.Second.Start) && Near(s.First.Seconds, s.Second.Seconds) && Near(s.First.First, s.Second.First) && Near(s.First.Last, s.Second.Last));
    }

    /// <summary>Where every scene of a film is.</summary>
    private static List<TimedScene> Layout(Film film)
    {
        var (clips, visible) = (film.Tracks.Visual, ClipTimes.Visible(film));
        var layout = new List<TimedScene>();
        var start = ClipTimes.Lead(film);
        for (var i = 0; i < clips.Count; i++)
        {
            var head = Head(film, i);
            double? Second(double offset) => Plays(clips[i]) ? Director.Round(VideoFx.SourceTimeAt(clips[i], offset)) : null;
            layout.Add(new TimedScene(clips[i].Id, Director.Round(start), Director.Round(visible[i]), Second(head), Second(head + visible[i])));
            start += visible[i];
        }

        return layout;
    }

    /// <summary>Seconds a scene has already played, under the transition into it, when it counts as on screen.</summary>
    private static double Head(Film film, int i)
    {
        return (i > 0 ? film.Tracks.Visual[i - 1].Transition?.Duration ?? 0 : film.Intro is { Active: true } intro ? intro.Transition?.Duration ?? 0 : 0) / 2;
    }

    private static bool Plays(Clip clip)
    {
        return clip.Kind == ClipKind.Video && !VideoFx.IsFrozen(clip);
    }

    /// <summary>The volume drawn over the voices or the sounds of a track goes with them: a point belongs to the clip that was nearest when it was drawn, and none goes past another.</summary>
    private static List<VolumePoint> MoveLine(AudioTrack track, List<AudioClip> clips, bool fresh)
    {
        var line = new List<VolumePoint>();
        foreach (var point in track.Envelope.OrderBy(p => p.Time))
        {
            var known = !fresh && point.Hook is { } hook && Math.Abs(hook.Start - point.Time) < Same ? track.Clips.FindIndex(c => OverClip + c.Id == hook.To) : -1;
            var i = known >= 0 ? known : Enumerable.Range(0, clips.Count).MinBy(k => Math.Max(0, Math.Max(track.Clips[k].Start - point.Time, point.Time - track.Clips[k].Start - track.Clips[k].Duration)));
            var at = known >= 0 ? point.Hook!.At : Director.Round(point.Time - track.Clips[i].Start);
            var time = Director.Round(Math.Max(line.Count > 0 ? line[^1].Time : 0, clips[i].Start + at));
            line.Add(point with { Time = time, Hook = new SceneHook(OverClip + clips[i].Id, at, 0, time) });
        }

        return line;
    }

    private static List<SubtitleCue> MoveCues(List<SubtitleCue> cues, Scenes scenes, List<(AudioClip Old, AudioClip New)> voices, bool fresh)
    {
        var placed = Place(cues.Select(c => new Piece(c.Id, fresh ? null : c.Hook, c.Start, Director.Round(c.End - c.Start))).ToList(), scenes, OverCue, voices);
        return cues.Select((c, i) =>
        {
            var shift = placed[i].Start - c.Start;
            return c with
            {
                Start = placed[i].Start,
                End = Director.Round(c.End + shift),
                Words = c.Words.Select(w => w with { Start = Director.Round(w.Start + shift), End = Director.Round(w.End + shift) }).ToList(),
                Hook = placed[i],
            };
        }).ToList();
    }

    /// <summary>Something placed on film time, where it was left.</summary>
    private sealed record Piece(string Id, SceneHook? Hook, double Start, double Length)
    {
        /// <summary>It is still where its hook left it: nobody has moved it.</summary>
        public bool Stands => Hook is { } hook && Math.Abs(hook.Start - Start) < Same;

        public double End => Start + Length;
    }

    /// <summary>A text, a sticker or a title: alone on its scene.</summary>
    private static (SceneHook Hook, double Length) PlaceAlone(SceneHook? known, double start, double length, Scenes scenes, bool stretches = true)
    {
        var piece = new Piece(string.Empty, known, start, length);
        // (the app writes «all the film» in tenths of a second)
        var overAll = stretches && (piece.Stands ? known!.To == AllTheFilm && Math.Abs(known.Of - length) < Same : start < 0.05 && scenes.Ends.Any(e => Math.Abs(length - e) < 0.11));
        if (overAll)
        {
            var end = Director.Round(scenes.NewEnd);
            return (new SceneHook(AllTheFilm, 0, end, 0), end);
        }

        var hook = (piece.Stands && known!.To != AllTheFilm ? scenes.Home(known) : null) ?? scenes.HookAt(start);
        return (hook with { Start = Director.Round(Math.Max(0, Math.Min(scenes.At(hook), scenes.NewEnd - length))) }, length);
    }

    /// <summary>The hooks of the pieces of a track, with the starts that follow from them.</summary>
    /// <param name="over">How a piece says that it was put over another one of these; null = they may meet, none waits.</param>
    /// <param name="voices">The voices the words may belong to, before and after.</param>
    private static SceneHook[] Place(List<Piece> pieces, Scenes scenes, string? over, IReadOnlyList<(AudioClip Old, AudioClip New)> voices)
    {
        var order = Enumerable.Range(0, pieces.Count).OrderBy(i => pieces[i].Start).ToList();
        var hooks = new SceneHook[pieces.Count];
        var byId = pieces.Select((p, i) => (p.Id, i)).Where(p => p.Id.Length > 0).GroupBy(p => p.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
        var place = new int[pieces.Count];
        for (var k = 0; k < order.Count; k++)
        {
            place[order[k]] = k;
        }

        var under = -1;
        foreach (var i in order)
        {
            var piece = pieces[i];
            var overlaps = over is not null && under >= 0 && pieces[under].End > piece.Start + Same && byId.ContainsKey(pieces[under].Id);
            if (piece.Stands && Known(piece.Hook!, i) is { } known && !(overlaps && !pieces[under].Stands))
            {
                hooks[i] = known;
            }
            else if (overlaps)
            {
                hooks[i] = new SceneHook(over + pieces[under].Id, Director.Round(piece.Start - pieces[under].Start), 0, 0);
            }
            else
            {
                hooks[i] = voices.FirstOrDefault(v => Spoken(v.Old, piece.Start)).Old is { Id.Length: > 0 } voice
                    ? new SceneHook(OverClip + voice.Id, Director.Round(piece.Start - voice.Start), 0, 0)
                    : scenes.HookAt(piece.Start);
            }

            under = under < 0 || piece.End > pieces[under].End ? i : under;
        }

        SceneHook? Known(SceneHook hook, int i)
        {
            if (over is not null && hook.To.StartsWith(over, StringComparison.Ordinal))
            {
                return byId.TryGetValue(hook.To[over.Length..], out var other) && pieces[other].Stands && place[other] < place[i] ? hook : null;
            }

            return hook.To.StartsWith(OverClip, StringComparison.Ordinal)
                ? voices.Any(v => OverClip + v.Old.Id == hook.To && v.Old.Hook is { } own && Math.Abs(own.Start - v.Old.Start) < Same) ? hook : null
                : scenes.Home(hook);
        }

        // Every piece with the ones put over it is a block; the blocks go to their scenes, and wait for each other.
        var root = new int[pieces.Count];
        var offset = new double[pieces.Count];
        foreach (var i in order)
        {
            var (at, late) = (i, 0.0);
            for (var guard = 0; over is not null && guard < pieces.Count && hooks[at].To.StartsWith(over, StringComparison.Ordinal); guard++)
            {
                late += hooks[at].At;
                at = byId[hooks[at].To[over.Length..]];
            }

            (root[i], offset[i]) = (at, late);
        }

        double Wanted(int i) => voices.FirstOrDefault(v => OverClip + v.Old.Id == hooks[i].To).New is { } voice ? voice.Start + hooks[i].At : scenes.At(hooks[i]);
        var blocks = order.GroupBy(i => root[i])
            .Select(g => (Root: g.Key, Wanted: Math.Max(0, Wanted(g.Key)), Length: g.Max(i => offset[i] + pieces[i].Length)))
            // (two that want the same moment keep the order of the list, wherever the last re-fit left them)
            .OrderBy(b => Math.Round(b.Wanted, 2))
            .ThenBy(b => b.Root)
            .ToList();
        var starts = blocks.Select(b => b.Wanted).ToArray();
        if (over is null)
        {
            starts = blocks.Select(b => Math.Max(0, Math.Min(b.Wanted, scenes.NewEnd - b.Length))).ToArray();
        }
        else
        {
            for (var k = 1; k < blocks.Count; k++)
            {
                starts[k] = Math.Max(starts[k], starts[k - 1] + blocks[k - 1].Length);
            }

            var sooner = starts.ToArray();
            var limit = scenes.NewEnd;
            for (var k = blocks.Count - 1; k >= 0; k--)
            {
                sooner[k] = Math.Min(sooner[k], limit - blocks[k].Length);
                limit = sooner[k];
            }

            starts = sooner.Length > 0 && sooner[0] >= 0 ? sooner : starts.Select((s, k) => Math.Max(0, Math.Min(s, scenes.NewEnd - blocks[k].Length))).ToArray();
        }

        var at0 = blocks.Select((b, k) => (b.Root, starts[k])).ToDictionary(b => b.Root, b => b.Item2);
        return hooks.Select((h, i) => h with { Start = Director.Round(at0[root[i]] + offset[i]) }).ToArray();
    }

    private static bool Spoken(AudioClip voice, double t)
    {
        return t >= voice.Start - 0.05 && t < voice.Start + voice.Duration;
    }

    /// <summary>The scenes of the film: as the person saw them, as they came and with their new cuts.</summary>
    private sealed class Scenes
    {
        private readonly List<Clip> _clips;
        private readonly Film _new;
        private readonly double[] _heads;
        private readonly List<TimedScene> _came;
        private readonly List<TimedScene> _seen;
        private readonly List<TimedScene> _after;
        private readonly HashSet<string>? _known;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        /// <param name="last">The scenes of the last re-fit; null = the film as it came is the one the person saw.</param>
        public Scenes(Film before, Film after, List<TimedScene>? last)
        {
            _clips = before.Tracks.Visual;
            _new = after;
            _heads = _clips.Select((_, i) => Head(before, i)).ToArray();
            _came = Layout(before);
            _seen = last ?? _came;
            _after = Layout(after);
            _known = last?.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < _clips.Count; i++)
            {
                _index.TryAdd(_clips[i].Id, i);
            }
        }

        public double NewEnd => End(_after);

        /// <summary>The ends of the film a person may have meant with «all of it».</summary>
        public double[] Ends => new[] { End(_seen), End(_came) };

        private static double End(List<TimedScene> scenes) => scenes[^1].Start + scenes[^1].Seconds;

        /// <summary>The hook of something that was put at a moment of the film the person saw.</summary>
        public SceneHook HookAt(double t)
        {
            var hook = HookIn(_seen, t);
            return Home(hook) ?? WhereItWas(hook.To, t);
        }

        /// <summary>
        /// The scene is gone: what was over it is over the new ones that took its place, or else where the scenes that were taken out were, at the start of the one that comes
        /// after them (at the end of the one before when none does), in the order it was in.
        /// </summary>
        private SceneHook WhereItWas(string gone, double t)
        {
            var i = _seen.FindIndex(s => s.Id == gone);
            var (first, next) = (i, i + 1);
            while (first > 0 && !_index.ContainsKey(_seen[first - 1].Id))
            {
                first--;
            }

            while (next < _seen.Count && !_index.ContainsKey(_seen[next].Id))
            {
                next++;
            }

            var since = Math.Max(0, t - _seen[first].Start);
            var place = first > 0 ? _index[_seen[first - 1].Id] + 1 : 0;
            var fresh = _came.Skip(place).TakeWhile(s => _known?.Contains(s.Id) == false).ToList();
            if (fresh.Count > 0)
            {
                return HookIn(_came, fresh[0].Start + Math.Min(since, Math.Max(0, fresh.Sum(s => s.Seconds) - 0.1)));
            }

            // (a hair apart, so that they stay in order)
            var late = Gathered * Math.Min(1, since / Math.Max(0.1, _seen[next - 1].Start + _seen[next - 1].Seconds - _seen[first].Start));
            if (next == _seen.Count)
            {
                // (with everything else taken out too, that is the end of the film)
                return new SceneHook(FilmEnd + (first > 0 ? _seen[first - 1].Id : string.Empty), Director.Round(late - Gathered), 0, 0);
            }

            var (scene, at) = (_came[_index[_seen[next].Id]], late);
            return new SceneHook(scene.Id, Director.Round(at), scene.Seconds, 0) { Source = SecondAt(scene, at) };
        }

        /// <summary>One on a cut (or a hair before it) belongs to the scene that starts there.</summary>
        private SceneHook HookIn(List<TimedScene> scenes, double t)
        {
            if (t < Math.Max(scenes[0].Start - 0.05, 1))
            {
                return new SceneHook(FilmStart, Director.Round(t), 0, 0);
            }

            if (t >= End(scenes) - 0.05)
            {
                return new SceneHook(FilmEnd, Director.Round(t - End(scenes)), 0, 0);
            }

            var scene = scenes[Math.Max(0, scenes.FindLastIndex(s => s.Start - 0.05 <= t))];
            return new SceneHook(scene.Id, Director.Round(t - scene.Start), scene.Seconds, 0) { Source = SecondAt(scene, t - scene.Start) };
        }

        /// <summary>The second of its file a video shows at a moment of the scene.</summary>
        private double? SecondAt(TimedScene scene, double at)
        {
            if (scene is not { First: { } first, Last: { } last })
            {
                return null;
            }

            // (between both ends the speed may change, with a curve: it is known when the scene is still the same)
            return _index.TryGetValue(scene.Id, out var i) && _came[i] == scene with { Start = _came[i].Start }
                ? Director.Round(VideoFx.SourceTimeAt(_clips[i], _heads[i] + at))
                : Director.Round(first + ((last - first) * Math.Clamp(at / scene.Seconds, 0, 1)));
        }

        /// <summary>
        /// The hook with the scene it belongs to now; null when that one is gone. A scene that has been cut since the last re-fit (in two, by a frozen frame, into its best
        /// moments) leaves its pieces one after another, the first with its id and the others new: what was over it goes to the piece it is on.
        /// </summary>
        public SceneHook? Home(SceneHook hook)
        {
            if (hook.To is FilmStart or FilmEnd)
            {
                return hook;
            }

            if (hook.To.StartsWith(FilmEnd, StringComparison.Ordinal))
            {
                if (!_index.TryGetValue(hook.To[FilmEnd.Length..], out var last))
                {
                    return null;
                }

                while (_known is not null && last + 1 < _clips.Count && !_known.Contains(_clips[last + 1].Id) && CutHere(last))
                {
                    last++;
                }

                return hook with { To = FilmEnd + _clips[last].Id };
            }

            if (!_index.TryGetValue(hook.To, out var i))
            {
                return null;
            }

            if (_known is null || !_known.Contains(hook.To))
            {
                return hook;
            }

            bool New(int k) => k < _clips.Count && !_known.Contains(_clips[k].Id);
            if (hook.Source is { } second && Plays(_clips[i]))
            {
                var best = i;
                for (var k = i + 1; New(k); k++)
                {
                    best = Plays(_clips[k]) && _clips[k].Source == _clips[i].Source && FarFrom(_clips[k], second) < FarFrom(_clips[best], second) - Same ? k : best;
                }

                return best == i ? hook : hook with { To = _clips[best].Id };
            }

            if (!New(i + 1) || !CutHere(i))
            {
                return hook;
            }

            var was = _seen.Find(s => s.Id == hook.To)!.Seconds;
            var at = Director.Round(hook.At * Share(hook, was));
            return at > _came[i].Seconds - Same
                ? hook with { To = _clips[i + 1].Id, At = Director.Round(at - _came[i].Seconds), Of = _came[i + 1].Seconds }
                : hook with { At = at, Of = _came[i].Seconds };
        }

        /// <summary>The next scene goes on with the same photo or video, without a transition: they were one.</summary>
        private bool CutHere(int i) => _clips[i + 1].Source == _clips[i].Source && _clips[i].Transition is { Duration: <= 0.001 };

        private static double Share(SceneHook hook, double seconds) => hook is { Of: > 0, At: > 0 } ? Math.Min(1, seconds / hook.Of) : 1;

        /// <summary>Seconds of the file between a moment of it and the part a video shows.</summary>
        private static double FarFrom(Clip clip, double second)
        {
            var (a, b) = (VideoFx.SourceTimeAt(clip, 0), VideoFx.SourceTimeAt(clip, clip.Duration));
            return Math.Max(0, Math.Max(Math.Min(a, b) - second, second - Math.Max(a, b)));
        }

        /// <summary>The moment of a hook in the film with its new cuts.</summary>
        public double At(SceneHook hook)
        {
            if (hook.To == FilmStart)
            {
                return hook.At;
            }

            if (hook.To == FilmEnd)
            {
                return Math.Max(0, NewEnd + hook.At);
            }

            if (hook.To.StartsWith(FilmEnd, StringComparison.Ordinal))
            {
                var last = _after[_index[hook.To[FilmEnd.Length..]]];
                return Math.Max(0, last.Start + last.Seconds + hook.At);
            }

            var i = _index[hook.To];
            var (clip, scene) = (_new.Tracks.Visual[i], _after[i]);
            if (hook.Source is not { } second || !Plays(clip))
            {
                return Math.Max(0, scene.Start + (hook.At * Share(hook, scene.Seconds)));
            }

            // (a moment that is not in the scene any more: the end of it that is nearer to it)
            var offset = VideoFx.OffsetOf(clip, second)
                ?? (Math.Abs(VideoFx.SourceTimeAt(clip, 0) - second) <= Math.Abs(VideoFx.SourceTimeAt(clip, clip.Duration) - second) ? 0 : clip.Duration);
            return scene.Start + Math.Clamp(offset - Head(_new, i), 0, Math.Max(0, scene.Seconds - 0.1));
        }
    }
}
