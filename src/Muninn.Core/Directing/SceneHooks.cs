using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// What is placed on film time (voice and sounds, texts and stickers not tied to a scene, titles, subtitles) belongs to the scene it was put over: every re-fit of a film whose
/// songs were changed (<see cref="TimedTo.Arranged"/>) puts it there again, from its <see cref="SceneHook"/> and never from where the last re-fit left it. Nothing is cut or
/// taken out, and everything keeps its length. The rules a person sees:
/// <list type="bullet">
/// <item>It starts as long after the start of its scene as it was put, or sooner in proportion while the scene is shorter. What starts over the opening slide, or in the first
/// second, belongs to the start of the film.</item>
/// <item>Two voices of a track (or two subtitles) never start to talk at once: one waits for the one before, and gives way when the film ends. Two that were put one over the
/// other stay like that. Other sounds may meet: each one is where its scene is.</item>
/// <item>What would go on after the end of the film starts sooner. Voices that are longer than the film all together end up one over the other at its end.</item>
/// <item>A text or sticker over the whole film is over the whole film.</item>
/// </list>
/// </summary>
internal static class SceneHooks
{
    private const string FilmStart = "^";
    private const string FilmEnd = "$";
    private const string AllTheFilm = "*";
    private const string OverClip = "clip/";
    private const string OverCue = "cue/";

    /// <summary>Two moments are the same.</summary>
    private const double Same = 0.002;

    /// <param name="before">The film as it came, with the person's edit and its items where they were left: something without a hook belongs where it is here.</param>
    /// <param name="after">The same film with its new cuts.</param>
    /// <param name="fresh">The songs of this film change for the first time: every hook is made now.</param>
    public static Film Follow(Film before, Film after, bool fresh)
    {
        var scenes = new Scenes(before, after);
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

            // the volume drawn over a voice or a sound goes with it: a point belongs to the nearest one
            var curve = track.Envelope.Select(p =>
            {
                var nearest = Enumerable.Range(0, clips.Count).MinBy(i => Math.Max(track.Clips[i].Start - p.Time, p.Time - track.Clips[i].Start - track.Clips[i].Duration) is var far && far > 0 ? far : 0);
                return p with { Time = Director.Round(Math.Max(0, p.Time + clips[nearest].Start - track.Clips[nearest].Start)) };
            });
            return track with { Clips = clips, Envelope = curve.OrderBy(p => p.Time).ToList() };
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
            TextItems = texts,
            Overlays = overlays,
            Titles = titles,
            Subtitles = after.Subtitles is { Cues.Count: > 0 } subtitles ? subtitles with { Cues = MoveCues(subtitles.Cues, scenes, voices, fresh) } : after.Subtitles,
        };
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
        var overAll = stretches && (piece.Stands ? known!.To == AllTheFilm && Math.Abs(known.Of - length) < Same : start < 0.05 && Math.Abs(length - scenes.OldEnd) < 0.11);
        if (overAll)
        {
            var end = Director.Round(scenes.NewEnd);
            return (new SceneHook(AllTheFilm, 0, end, 0), end);
        }

        var hook = piece.Stands && known!.To != AllTheFilm && scenes.Holds(known, start) ? known : scenes.HookAt(start);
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
            if (piece.Stands && Known(piece.Hook!, i) && !(overlaps && !pieces[under].Stands))
            {
                hooks[i] = piece.Hook!;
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

        bool Known(SceneHook hook, int i)
        {
            if (over is not null && hook.To.StartsWith(over, StringComparison.Ordinal))
            {
                return byId.TryGetValue(hook.To[over.Length..], out var other) && pieces[other].Stands && place[other] < place[i];
            }

            return hook.To.StartsWith(OverClip, StringComparison.Ordinal)
                ? voices.Any(v => OverClip + v.Old.Id == hook.To && v.Old.Hook is { } own && Math.Abs(own.Start - v.Old.Start) < Same)
                : scenes.Holds(hook, pieces[i].Start);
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
            .OrderBy(b => b.Wanted)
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

    /// <summary>The scenes of the film as it came and with its new cuts.</summary>
    private sealed class Scenes
    {
        private readonly List<Clip> _clips;
        private readonly double[] _before;
        private readonly double[] _after;
        private readonly double _slide;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        public Scenes(Film before, Film after)
        {
            _clips = before.Tracks.Visual;
            _before = Edges(before);
            _after = Edges(after);
            _slide = _before[0];
            for (var i = 0; i < _clips.Count; i++)
            {
                _index.TryAdd(_clips[i].Id, i);
            }
        }

        public double OldEnd => _before[^1];

        public double NewEnd => _after[^1];

        /// <summary>The start of every scene, and the end of the last one.</summary>
        private static double[] Edges(Film film)
        {
            var edges = new List<double> { ClipTimes.Lead(film) };
            foreach (var seconds in ClipTimes.Visible(film))
            {
                edges.Add(edges[^1] + seconds);
            }

            return edges.ToArray();
        }

        /// <summary>The hook of something that starts at a moment of the film as it came; one on a cut (or a hair before it) belongs to the scene that starts there.</summary>
        public SceneHook HookAt(double t)
        {
            if (t < Math.Max(_slide - 0.05, 1))
            {
                return new SceneHook(FilmStart, Director.Round(t), 0, 0);
            }

            var i = _before.Length - 1;
            while (i > 0 && _before[i] - 0.05 > t)
            {
                i--;
            }

            return i == _clips.Count
                ? new SceneHook(FilmEnd, Director.Round(t - _before[i]), 0, 0)
                : new SceneHook(_clips[i].Id, Director.Round(t - _before[i]), Director.Round(_before[i + 1] - _before[i]), 0);
        }

        /// <summary>Whether the scene of a hook is still there. When it has been split, what was over its second half belongs to that one (not what is there because it waits for the voice before).</summary>
        public bool Holds(SceneHook hook, double start)
        {
            if (hook.To is FilmStart or FilmEnd)
            {
                return true;
            }

            if (!_index.TryGetValue(hook.To, out var i))
            {
                return false;
            }

            var split = i + 1 < _clips.Count && _clips[i + 1].Source == _clips[i].Source && _clips[i].Transition is { Duration: <= 0.001 } && start > _before[i + 1] - Same
                && hook.At * (_before[i + 2] - _before[i]) > hook.Of * (_before[i + 1] - _before[i]);
            return !split;
        }

        /// <summary>The moment of a hook in the film with its new cuts.</summary>
        public double At(SceneHook hook)
        {
            if (hook.To == FilmStart)
            {
                return hook.At;
            }

            var i = hook.To == FilmEnd ? _clips.Count : _index[hook.To];
            var share = i < _clips.Count && hook is { Of: > 0, At: > 0 } ? Math.Min(1, (_after[i + 1] - _after[i]) / hook.Of) : 1;
            return Math.Max(0, _after[i] + (hook.At * share));
        }
    }
}
