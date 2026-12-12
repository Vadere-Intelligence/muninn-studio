using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>What the pairing rules need to know about one photo (or about one scene of a film that is already made).</summary>
/// <param name="Aspect">Width over height of what is shown, after the photo's own crop and rotation.</param>
/// <param name="Photo">A plain photo: not a video, a panorama, a 360° picture or a motion photo that plays its clip.</param>
/// <param name="Pinned">The person fixed this scene (framing or length locked): it is never paired.</param>
/// <param name="Chapter">Number of the chapter it belongs to (a song, or a day / place / theme); photos of different chapters are never paired.</param>
/// <param name="Taken">Capture time with the device clocks corrected; null when not known.</param>
/// <param name="Embedding">L2-normalised CLIP embedding when the analysis has one.</param>
public sealed record PairCandidate(string Path, double Aspect, bool Photo, bool Pinned, int Chapter, DateTimeOffset? Taken, float[]? Embedding);

/// <summary>
/// Two portrait photos side by side in one scene (a diptych) in a landscape film. This is the rule of «Juntar fotos verticales»: which consecutive photos belong together,
/// and the edits on a film that is already made (join, split, swap, pair all, unpair all).
/// </summary>
public static class PortraitPairs
{
    /// <summary>A photo is portrait when it is at most this wide for its height (width / height) after its own crop and rotation.</summary>
    public const double MaxAspect = 0.85;

    /// <summary>Photos taken further apart than this are two different moments.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(15);

    /// <summary>Cosine of the CLIP embeddings from which two photos show the same kind of thing (a unit-length dot product; same scene is 0.8 and more, unrelated pictures 0.5 and less).</summary>
    public const double MinSimilarity = 0.70;

    /// <summary>A half frame that would show less than this share of a photo's height (21:9 with a very tall photo) is not used: the photo would be cropped too much.</summary>
    public const double MinVisibleShare = 0.6;

    /// <summary>No more than this many diptychs in a row: a film made only of pairs is monotonous, so a portrait photo stays single after them.</summary>
    public const int MaxPairsInARow = 2;

    /// <summary>What the scene says about why it shows two photos (the app turns the English sentence into the language of its interface, see <c>friendlyWhy</c>).</summary>
    public const string PairedWhy = "Shown beside the next portrait photo (taken close in time, same chapter)";

    public const string JoinedWhy = "Joined with the next portrait photo";

    /// <summary>The rule applies when the film's switch is on and the canvas is landscape.</summary>
    public static bool Enabled(OutputSettings output, bool? setting)
    {
        return setting == true && PairLayout.IsLandscape(output);
    }

    /// <summary>Width over height of a photo after its own quarter turn and crop (what the renderer calls the effective aspect).</summary>
    public static double EffectiveAspect(int width, int height, Look? look)
    {
        var steps = look?.Rotate is { } rotate ? (((rotate / 90) % 4) + 4) % 4 : 0;
        var w = steps % 2 == 1 ? height : width;
        var h = steps % 2 == 1 ? width : height;
        var crop = look?.Crop;
        var cw = crop is { } c && c.W > 0.01 ? c.W : 1.0;
        var ch = crop is { } d && d.H > 0.01 ? d.H : 1.0;
        return (cw * w) / Math.Max(1e-6, ch * h);
    }

    /// <summary>Portrait enough, and not so tall that its half frame would crop away too much of it.</summary>
    public static bool IsPortrait(double aspect, OutputSettings output)
    {
        var half = PairLayout.HalfOutput(output);
        var halfAspect = (double)half.Width / Math.Max(1, half.Height);
        return aspect > 0 && aspect <= MaxAspect && aspect / halfAspect >= MinVisibleShare;
    }

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> (consecutive, in film order) can share a scene.</summary>
    /// <param name="unknownTimes">Two photos whose capture times are both unknown may share a scene (the director always knows a time, at worst the file's).</param>
    public static bool Compatible(PairCandidate a, PairCandidate b, OutputSettings output, bool unknownTimes = true)
    {
        if (!a.Photo || !b.Photo || a.Pinned || b.Pinned || a.Chapter != b.Chapter)
        {
            return false;
        }

        if (!IsPortrait(a.Aspect, output) || !IsPortrait(b.Aspect, output))
        {
            return false;
        }

        // Time: both known and close, or both unknown (nothing to tell them apart by). One known and one not: no.
        if (a.Taken is { } ta && b.Taken is { } tb)
        {
            if ((ta - tb).Duration() > MaxGap)
            {
                return false;
            }
        }
        else if (a.Taken is not null || b.Taken is not null || !unknownTimes)
        {
            return false;
        }

        // Content: only when both photos have an embedding; without models time alone decides.
        if (a.Embedding is { Length: > 0 } ea && b.Embedding is { Length: > 0 } eb && ea.Length == eb.Length)
        {
            var dot = 0.0;
            for (var i = 0; i < ea.Length; i++)
            {
                dot += ea[i] * eb[i];
            }

            if (dot < MinSimilarity)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The photos that start a diptych: index <c>i</c> in the list means photos <c>i</c> and <c>i + 1</c> share a scene. Left to right, the first pair that is allowed is taken;
    /// after <see cref="MaxPairsInARow"/> pairs in a row the next portrait stays single, so the film breathes; an odd photo stays single.
    /// </summary>
    public static List<int> Choose(IReadOnlyList<PairCandidate> items, OutputSettings output, bool unknownTimes = true)
    {
        var starts = new List<int>();
        var run = 0;
        var i = 0;
        while (i < items.Count)
        {
            if (i + 1 < items.Count && run < MaxPairsInARow && Compatible(items[i], items[i + 1], output, unknownTimes))
            {
                starts.Add(i);
                run++;
                i += 2;
                continue;
            }

            // A single scene (whether or not it could have been paired) ends the run.
            run = 0;
            i++;
        }

        return starts;
    }

    // ---- scenes of a film that is already made ----

    /// <summary>A scene as a candidate: where it sits in the chapters, its capture time and, when known, its CLIP embedding.</summary>
    public static PairCandidate CandidateOf(Film film, Clip clip, double start, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        var chapter = film.Chapters.Count(c => c.Time <= start + 0.001);
        var plain = clip.Kind == ClipKind.Photo
            && clip.Pair is null
            && clip.Panorama is null or PanoramaModes.Off
            && Panoramas.Detect(clip.Source, clip.SourceWidth, clip.SourceHeight) == PanoramaModes.Off
            && !PlaysMotion(film, clip)
            && clip.Depth3d is not { Enabled: true };
        var pinned = clip.Locked || clip.DurationLocked;
        PhotoInsight? insight = null;
        _ = insights?.TryGetValue(clip.Source, out insight);
        return new PairCandidate(clip.Source, EffectiveAspect(clip.SourceWidth, clip.SourceHeight, clip.Look), plain, pinned, chapter, clip.TakenAt, insight?.Embedding);
    }

    /// <summary>A motion photo that plays its clip is a moving picture, not a still one: it is never paired.</summary>
    public static bool PlaysMotion(Film film, Clip clip)
    {
        return clip.Motion is not null && MotionModes.Normalize(clip.Motion.Mode ?? film.MotionPhotos) != MotionModes.Still;
    }

    /// <summary>
    /// Pairs the scenes of film 0 that the rules allow (a film that is already made: lengths are kept, so a pair lasts as long as the two scenes did and every cut stays on its beat).
    /// Scenes that are already paired are left alone. Sets <see cref="Film.PairPortraits"/>.
    /// </summary>
    /// <param name="takenOf">Capture time of a source (clocks corrected, the file's time when there is no other) for the scenes that do not carry one (a film made without analysis).
    /// Two scenes whose times stay unknown are never paired: nothing says they were taken close together.</param>
    public static Project PairAll(Project project, IReadOnlyDictionary<string, PhotoInsight>? insights, Func<string, DateTimeOffset?>? takenOf = null)
    {
        if (project.Films.Count == 0)
        {
            return project;
        }

        var film = project.Films[0];
        var clips = film.Tracks.Visual;
        var starts = ClipStartsOf(film);
        var candidates = clips.Select((c, i) =>
        {
            var candidate = CandidateOf(film, c, starts[i], insights);
            return candidate.Taken is null && takenOf is not null ? candidate with { Taken = takenOf(c.Source) } : candidate;
        }).ToList();
        var chosen = Enabled(project.Output, true) ? Choose(candidates, project.Output, unknownTimes: false).ToHashSet() : new HashSet<int>();
        var result = new List<Clip>();
        var joins = new List<(int Host, int Absorbed)>();
        for (var i = 0; i < clips.Count; i++)
        {
            if (chosen.Contains(i))
            {
                result.Add(JoinClips(project, clips[i], clips[i + 1], insights));
                joins.Add((i, i + 1));
                i++;
                continue;
            }

            result.Add(clips[i]);
        }

        return WithClips(project, Reanchor(film, joins, starts) with { PairPortraits = true }, result);
    }

    /// <summary>Splits every diptych of film 0 into two scenes (each framed again for the whole frame) and switches the film's setting off.</summary>
    public static Project UnpairAll(Project project, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        if (project.Films.Count == 0)
        {
            return project;
        }

        var film = project.Films[0];
        var used = ProjectEditor.IdsInUse(film).ToList();
        var result = new List<Clip>();
        foreach (var clip in film.Tracks.Visual)
        {
            if (clip.Pair is null)
            {
                result.Add(clip);
                continue;
            }

            var (first, second) = SplitClip(project, clip, ProjectEditor.NextClipId(used), insights);
            used.Add(second.Id);
            result.Add(first);
            result.Add(second);
        }

        return WithClips(project, film with { PairPortraits = false }, result);
    }

    /// <summary>
    /// Joins a scene with the next one when both are photos that can share a scene (same chapter and kind of photo, portrait; the person can join photos from any time). Null when they cannot.
    /// </summary>
    public static Project? Join(Project project, string clipId, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        if (project.Films.Count == 0 || !PairLayout.IsLandscape(project.Output))
        {
            return null;
        }

        var film = project.Films[0];
        var clips = film.Tracks.Visual;
        var index = clips.ToList().FindIndex(c => c.Id == clipId);
        if (index < 0 || index + 1 >= clips.Count || !CanJoin(film, clips[index], clips[index + 1], project.Output))
        {
            return null;
        }

        var joined = JoinClips(project, clips[index], clips[index + 1], insights);
        var result = clips.Take(index).Append(joined).Concat(clips.Skip(index + 2)).ToList();
        return WithClips(project, Reanchor(film, new[] { (index, index + 1) }, ClipStartsOf(film)), result);
    }

    /// <summary>
    /// The texts and overlays anchored to a scene that was joined into the one before it hang on that one now, at the same moment of the film
    /// (offset by where the absorbed scene started), so they neither disappear nor jump to whatever scene gets the freed id later.
    /// </summary>
    private static Film Reanchor(Film film, IReadOnlyList<(int Host, int Absorbed)> joins, double[] starts)
    {
        if (joins.Count == 0)
        {
            return film;
        }

        var clips = film.Tracks.Visual;
        var moved = joins.ToDictionary(j => clips[j.Absorbed].Id, j => (Host: clips[j.Host].Id, Offset: starts[j.Absorbed] - starts[j.Host]), StringComparer.Ordinal);
        var texts = film.TextItems.Select(t => t.Anchor == TextAnchor.Clip && t.ClipId is { } id && moved.TryGetValue(id, out var to)
            ? t with { ClipId = to.Host, Start = Director.Round(t.Start + to.Offset) }
            : t).ToList();
        var overlays = film.Overlays.Select(o => o.Anchor == TextAnchor.Clip && o.ClipId is { } id && moved.TryGetValue(id, out var to)
            ? o with { ClipId = to.Host, Start = Director.Round(o.Start + to.Offset) }
            : o).ToList();
        return film with { TextItems = texts, Overlays = overlays };
    }

    /// <summary>Whether two neighbouring scenes can be joined by hand: two plain portrait photos (a person joining them decides the moment and the chapter, so only the pictures count).</summary>
    public static bool CanJoin(Film film, Clip a, Clip b, OutputSettings output)
    {
        return IsJoinable(film, a, output) && IsJoinable(film, b, output);
    }

    private static bool IsJoinable(Film film, Clip clip, OutputSettings output)
    {
        return PairLayout.IsLandscape(output)
            && clip.Kind == ClipKind.Photo
            && clip.Pair is null
            && clip.Depth3d is not { Enabled: true }
            && !PlaysMotion(film, clip)
            && Panoramas.Detect(clip.Source, clip.SourceWidth, clip.SourceHeight) == PanoramaModes.Off
            && IsPortrait(EffectiveAspect(clip.SourceWidth, clip.SourceHeight, clip.Look), output);
    }

    /// <summary>Splits the diptych <paramref name="clipId"/> into two scenes. Null when the scene is not a diptych.</summary>
    public static Project? Split(Project project, string clipId, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        if (project.Films.Count == 0)
        {
            return null;
        }

        var film = project.Films[0];
        var clips = film.Tracks.Visual;
        var index = clips.ToList().FindIndex(c => c.Id == clipId);
        if (index < 0 || clips[index].Pair is null)
        {
            return null;
        }

        var (first, second) = SplitClip(project, clips[index], ProjectEditor.NextClipId(ProjectEditor.IdsInUse(film)), insights);
        var result = clips.Take(index).Append(first).Append(second).Concat(clips.Skip(index + 1)).ToList();
        return WithClips(project, film, result);
    }

    /// <summary>The two photos of a diptych change sides. Null when the scene is not a diptych.</summary>
    public static Project? Swap(Project project, string clipId)
    {
        if (project.Films.Count == 0)
        {
            return null;
        }

        var film = project.Films[0];
        var clips = film.Tracks.Visual;
        var index = clips.ToList().FindIndex(c => c.Id == clipId);
        if (index < 0 || clips[index].Pair is null)
        {
            return null;
        }

        var result = clips.Select((c, i) => i == index ? PairLayout.Swap(c) : c).ToList();
        return WithClips(project, film, result);
    }

    /// <summary>
    /// One scene made of two: the left one keeps the scene's place, id, text and overlays; the pair lasts as long as the two together, so every cut stays where it was.
    /// The right photo keeps its motion clip, mini map and 3D setting in the companion record, so splitting the scene gives them back.
    /// </summary>
    internal static Clip JoinClips(Project project, Clip host, Clip next, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        var style = FilmThemes.For(project);
        var half = PairLayout.HalfOutput(project.Output);
        var left = OutputReframer.FrameForHalf(WithoutPairState(host), half, style, project.Seed, insights);
        var right = OutputReframer.FrameForHalf(WithoutPairState(next) with { Id = host.Id + "#pair" }, half, style, project.Seed, insights);
        left = left with { Why = left.Why.Append(JoinedWhy).ToList() };
        var duration = host.Duration + next.Duration - (host.Transition?.Duration ?? 0);
        var weight = host.FitWeight is { } a && next.FitWeight is { } b ? Director.Round(a + b) : (double?)null;
        return PairLayout.WithPhoto(host, left) with
        {
            Pair = PairLayout.ToSpec(right),
            Duration = Director.Round(duration),
            Transition = next.Transition,
            DurationLocked = host.DurationLocked || next.DurationLocked,
            FitWeight = weight,
            Locked = host.Locked || next.Locked,
        };
    }

    private static Clip WithoutPairState(Clip clip)
    {
        return clip with { Pair = null };
    }

    /// <summary>The two scenes of a diptych: each photo framed again for the whole frame. They share the time with a hard cut between them (the same as cutting a scene in two).</summary>
    internal static (Clip First, Clip Second) SplitClip(Project project, Clip host, string secondId, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        var right = PairLayout.CompanionAsClip(host) with { Id = secondId };
        var left = PairLayout.WithoutCompanion(host);
        left = OutputReframer.ReframeClip(project, left, insights);
        right = OutputReframer.ReframeClip(project, right, insights);
        var firstLength = Director.Round(host.Duration / 2);
        var first = left with
        {
            Duration = firstLength,
            DurationLocked = host.DurationLocked,
            Transition = new Transition { Name = host.Transition?.Name ?? "fade", Duration = 0, Locked = true },
            FitWeight = host.FitWeight is { } w ? Director.Round(w / 2) : null,
        };
        var second = right with
        {
            Duration = Director.Round(host.Duration - firstLength),
            DurationLocked = host.DurationLocked,
            Transition = host.Transition,
            FitWeight = host.FitWeight is { } w2 ? Director.Round(w2 / 2) : null,
            Locked = host.Locked,
        };
        return (first, second);
    }

    private static double[] ClipStartsOf(Film film)
    {
        return TimelineResolver.ClipStarts(film);
    }

    private static Project WithClips(Project project, Film film, List<Clip> clips)
    {
        var edited = film with { Tracks = film.Tracks with { Visual = clips } };
        return project with { Films = project.Films.Select((f, i) => i == 0 ? edited : f).ToList() };
    }
}
