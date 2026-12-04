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
        var films = project.Films.Select(film => film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => Reframe(c, target, style, project.Seed, insights, chosen, videoPaths)).ToList() } }).ToList();
        return project with { Output = target, Films = films, Reframe = mode is null && project.Reframe is null ? null : chosen };
    }

    /// <summary>One clip worked out again for the project's own frame (a stitched panorama, a photo that was swapped).</summary>
    public static Clip ReframeClip(Project project, Clip clip, IReadOnlyDictionary<string, PhotoInsight>? insights = null)
    {
        return Reframe(clip, project.Output, FilmThemes.For(project), project.Seed, insights, ReframeModes.Normalize(project.Reframe), null);
    }

    private static Clip Reframe(Clip clip, OutputSettings target, StyleProfile style, long seed, IReadOnlyDictionary<string, PhotoInsight>? insights, string mode, IReadOnlyDictionary<string, ReframeSpec>? videoPaths)
    {
        var (shownWidth, shownHeight) = Media.VideoFx.DisplaySize(clip);
        var aspect = (double)shownWidth / Math.Max(1, shownHeight);
        var ratio = (double)target.Width / target.Height;
        var panorama = clip.Kind == ClipKind.Photo ? (clip.Panorama ?? Panoramas.Detect(clip.Source, clip.SourceWidth, clip.SourceHeight)) : PanoramaModes.Off;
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

    private static long StableHash(string text)
    {
        long h = 1469598103934665603L;
        foreach (var ch in text)
        {
            h = unchecked((h ^ ch) * 1099511628211L);
        }

        return h;
    }
}
