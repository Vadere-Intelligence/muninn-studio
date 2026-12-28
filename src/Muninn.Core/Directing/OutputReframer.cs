using Muninn.Core.Faces;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// A film is laid out for one picture shape (16:9 by default). Exporting it in another shape (a vertical 9:16 film for the phone) needs the fit and
/// the Ken Burns of every clip worked out again for the new frame, because their windows are measured in the layout space of the output.
/// Photos aim at their faces / subject (analysis insights, when known) exactly like the director does.
/// </summary>
public static class OutputReframer
{
    /// <summary>True when the two shapes differ enough to need new framing.</summary>
    public static bool NeedsReframe(OutputSettings project, OutputSettings target)
    {
        var a = (double)project.Width / project.Height;
        var b = (double)target.Width / target.Height;
        return Math.Abs((a / b) - 1.0) > 0.01;
    }

    /// <param name="insights">Face / saliency data of the photos by source path (may be empty: the move is random then).</param>
    /// <param name="mode"><see cref="ReframeModes"/>: how media of another shape than the film are fitted (null = the project's own choice, bands by default).</param>
    /// <param name="videoPaths">Crop window paths of the videos by clip id (from the subject analysis); a video without one is cropped around the centre.</param>
    public static Project Reframe(Project project, OutputSettings target, IReadOnlyDictionary<string, PhotoInsight>? insights = null, string? mode = null, IReadOnlyDictionary<string, ReframeSpec>? videoPaths = null)
    {
        var style = FilmThemes.For(project);
        var chosen = ReframeModes.Normalize(mode ?? project.Reframe);
        var films = project.Films.Select(film => ReframeFilm(project, film, target, style, insights, chosen, videoPaths)).ToList();
        return project with { Output = target, Films = films, Reframe = mode is null && project.Reframe is null ? null : chosen };
    }

    /// <summary>
    /// A film in another frame. Diptychs (two portrait photos side by side) stay diptychs while the new frame is landscape, each half framed again for its half frame;
    /// in any other shape (9:16, 1:1, 4:5) they are split into two scenes, each framed for the whole frame, and the film's setting goes off.
    /// </summary>
    private static Film ReframeFilm(Project project, Film film, OutputSettings target, StyleProfile style, IReadOnlyDictionary<string, PhotoInsight>? insights, string mode, IReadOnlyDictionary<string, ReframeSpec>? videoPaths)
    {
        var keep = PairLayout.IsLandscape(target);
        var half = PairLayout.HalfOutput(target);
        var used = ProjectEditor.IdsInUse(film).ToList();
        var result = new List<Clip>();
        var split = false;
        foreach (var clip in film.Tracks.Visual)
        {
            if (clip.Pair is null)
            {
                result.Add(Reframe(clip, target, style, project.Seed, insights, mode, videoPaths));
                continue;
            }

            if (keep)
            {
                var left = FrameForHalf(clip with { Pair = null }, half, style, project.Seed, insights);
                var right = FrameForHalf(PairLayout.CompanionAsClip(clip), half, style, project.Seed, insights);
                result.Add(left with { Pair = PairLayout.ToSpec(right) });
                continue;
            }

            // Split with the new frame as the project's own, so the halves are framed for the whole frame.
            var moved = project with { Output = target, Reframe = mode, Films = new List<Film> { film } };
            var (first, second) = PortraitPairs.SplitClip(moved, clip, ProjectEditor.NextClipId(used), insights);
            used.Add(second.Id);
            result.Add(first);
            result.Add(second);
            split = true;
        }

        return film with { Tracks = film.Tracks with { Visual = result }, PairPortraits = split ? false : film.PairPortraits };
    }

    /// <summary>A photo framed for one half of a diptych: it always fills the half (cover), with the face-aware camera move of the director for that frame.</summary>
    internal static Clip FrameForHalf(Clip clip, OutputSettings half, StyleProfile style, long seed, IReadOnlyDictionary<string, PhotoInsight>? insights)
    {
        var insight = insights is not null && insights.TryGetValue(clip.Source, out var known) ? known : null;
        if (clip.Locked && clip.KenBurns is null)
        {
            return clip with { Fit = FitMode.Cover, Reframe = null };
        }

        var rng = new Prng(seed ^ StableHash(clip.Id.Replace("#pair", string.Empty, StringComparison.Ordinal)) ^ (clip.Id.EndsWith("#pair", StringComparison.Ordinal) ? 0x5DEECE66DL : 0));
        var media = new MediaItem(clip.Source, ClipKind.Photo, clip.SourceWidth, clip.SourceHeight, 0, false, null, DateTimeOffset.UnixEpoch, false);
        var scratch = new List<string>();
        var kenBurns = Director.MakeClipKenBurns(rng, style, media, FitMode.Cover, half, insight, scratch, PanoramaModes.Off);
        return clip with { Fit = FitMode.Cover, KenBurns = kenBurns, Reframe = null, Why = clip.Why.Where(w => !w.StartsWith("Ken Burns", StringComparison.OrdinalIgnoreCase)).Concat(scratch).ToList() };
    }

    /// <summary>One clip worked out again for the project's own frame (a stitched panorama, a photo that was swapped).</summary>
    public static Clip ReframeClip(Project project, Clip clip, IReadOnlyDictionary<string, PhotoInsight>? insights = null)
    {
        return Reframe(clip, project.Output, FilmThemes.For(project), project.Seed, insights, ReframeModes.Normalize(project.Reframe), null);
    }

    /// <summary>
    /// The automatic camera move of some photos of the first film, worked out again for the project's own frame, also of those whose move the person chose or took away.
    /// The right photo of a diptych is <c>&lt;id&gt;#pair</c>. A photo shown as a panorama keeps crossing it.
    /// </summary>
    public static Project FrameAgain(Project project, IReadOnlyCollection<string> clipIds, IReadOnlyDictionary<string, PhotoInsight>? insights = null)
    {
        var wanted = clipIds.ToHashSet(StringComparer.Ordinal);
        var half = PairLayout.HalfOutput(project.Output);
        var style = FilmThemes.For(project);
        Clip Half(Clip photo) => wanted.Contains(photo.Id) ? FrameForHalf(photo with { Locked = false }, half, style, project.Seed, insights) with { Locked = true } : photo;
        Clip Again(Clip clip)
        {
            return clip.Kind != ClipKind.Photo ? clip
                : clip.Pair is not null ? Half(clip with { Pair = null }) with { Pair = PairLayout.ToSpec(Half(PairLayout.CompanionAsClip(clip))) }
                : wanted.Contains(clip.Id) ? ReframeClip(project, clip with { Locked = false }, insights) with { Locked = true }
                : clip;
        }

        return project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(Again).ToList() } } : f).ToList() };
    }

    private static Clip Reframe(Clip clip, OutputSettings target, StyleProfile style, long seed, IReadOnlyDictionary<string, PhotoInsight>? insights, string mode, IReadOnlyDictionary<string, ReframeSpec>? videoPaths)
    {
        var (shownWidth, shownHeight) = Media.VideoFx.DisplaySize(clip);
        var aspect = (double)shownWidth / Math.Max(1, shownHeight);
        var ratio = (double)target.Width / target.Height;
        var panorama = Panoramas.Of(clip);
        var similar = Math.Abs((aspect / ratio) - 1.0) < 0.08;
        var cropped = !similar && mode != ReframeModes.Bands && panorama == PanoramaModes.Off;
        var fit = panorama != PanoramaModes.Off || similar || cropped ? FitMode.Cover : FitMode.ContainBlur;
        if (clip.Kind is ClipKind.Map or ClipKind.Collage)
        {
            return clip;
        }

        var smart = cropped && mode == ReframeModes.Smart;
        if (clip.Kind == ClipKind.Video)
        {
            ReframeSpec? path = smart && videoPaths is not null && videoPaths.TryGetValue(clip.Id, out var found) ? found : null;
            return clip with { Fit = fit, Reframe = path };
        }

        var insight = insights is not null && insights.TryGetValue(clip.Source, out var known) ? known : null;
        var (cx, cy, how) = smart ? SubjectFraming.PhotoCenter(insight, (double)clip.SourceWidth / Math.Max(1, clip.SourceHeight), ratio) : (0.5, 0.5, "centre");
        var window = smart && how != "centre" ? new ReframeSpec { Keys = new List<ReframeKey> { new(0, cx, cy) }, Source = how } : null;

        // A photo the user chose to leave still stays still; everything else gets a move that suits the new frame.
        if (clip.Locked && clip.KenBurns is null)
        {
            return clip with { Fit = fit, Reframe = window };
        }

        var rng = new Prng(seed ^ StableHash(clip.Id));
        var media = new MediaItem(clip.Source, ClipKind.Photo, clip.SourceWidth, clip.SourceHeight, 0, false, null, DateTimeOffset.UnixEpoch, false);
        var scratch = new List<string>();
        var aimed = insight is not null && window is not null ? SubjectFraming.Shifted(insight, cx, cy) : insight;
        var kenBurns = Director.MakeClipKenBurns(rng, style, media, fit, target, aimed, scratch, panorama);
        return clip with { Fit = fit, KenBurns = kenBurns, Reframe = window };
    }

    internal static long StableHash(string text)
    {
        long h = 1469598103934665603L;
        foreach (var ch in text)
        {
            h = unchecked((h ^ ch) * 1099511628211L);
        }

        return h;
    }
}
