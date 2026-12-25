using Muninn.Analysis.Integration;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Analysis.Faces;

/// <summary>What the face tools do to a project: look for faces where a scene asks to hide them, and work out the crop windows of a film in another shape.</summary>
public static class FaceBlurWorkflow
{
    /// <summary>Longest stretch of one scene (source seconds) that is searched.</summary>
    public const double MaxSeconds = 300;

    /// <summary>The stretch of the source a scene shows: where it starts and how many seconds (reverse, ramps and freeze taken into account).</summary>
    public static (double From, double Seconds) SourceRange(Clip clip)
    {
        if (clip.Kind != ClipKind.Video)
        {
            return (0, 0);
        }

        var a = VideoFx.SourceTimeAt(clip, 0);
        var b = VideoFx.SourceTimeAt(clip, clip.Duration);
        var from = Math.Min(a, b);
        return (Math.Max(0, from), Math.Clamp(Math.Abs(b - a), 0.4, MaxSeconds));
    }

    /// <summary>True when the scene hides faces but what is known about them does not cover what the scene shows (never analysed, or trimmed longer since).</summary>
    public static bool NeedsAnalysis(Clip clip)
    {
        if (clip.FaceBlur is not { Enabled: true } spec)
        {
            return false;
        }

        if (spec.Analysis is null)
        {
            return true;
        }

        if (clip.Kind != ClipKind.Video)
        {
            return false;
        }

        var (from, seconds) = SourceRange(clip);
        return from < spec.Analysis.From - 0.05 || from + seconds > spec.Analysis.From + spec.Analysis.Seconds + 0.05;
    }

    /// <summary>Searches the faces of a scene (cache first) and returns its spec with the analysis in it; the user's choices (style, people, removed tracks, manual regions) stay.</summary>
    public static async Task<FaceBlurSpec> AnalyzeAsync(FaceBlurAnalyzer analyzer, Clip clip, string? cacheDir, CancellationToken ct = default, Action<double>? progress = null)
    {
        var spec = clip.FaceBlur ?? new FaceBlurSpec();
        FaceAnalysisData analysis;
        if (clip.Kind == ClipKind.Video)
        {
            var (from, seconds) = SourceRange(clip);
            // A little more than the scene shows, so trimming it a moment longer later does not need a new search.
            var padFrom = Math.Max(0, from - 0.5);
            var padSeconds = Math.Min(MaxSeconds, seconds + (from - padFrom) + 0.5);
            analysis = await analyzer.AnalyzeVideoAsync(clip.Source, clip.SourceWidth, clip.SourceHeight, padFrom, padSeconds, cacheDir, ct, progress).ConfigureAwait(false);
        }
        else
        {
            analysis = await Task.Run(() => analyzer.AnalyzePhoto(clip.Source, cacheDir), ct).ConfigureAwait(false);
        }

        var tracks = analysis.Tracks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var people = analysis.Persons.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return spec with
        {
            Analysis = analysis,
            Removed = spec.Removed.Where(id => tracks.Contains(id) || spec.Manual.Any(m => m.Id == id)).ToList(),
            People = spec.People.Where(people.Contains).ToList(),
        };
    }

    /// <summary>Looks for the faces of every scene that hides them and has not been searched (or is stale). Returns the project unchanged when there is nothing to do.</summary>
    public static async Task<Project> EnsureAsync(Project project, string? cacheDir, CancellationToken ct = default)
    {
        var needed = project.Films.SelectMany(f => f.Tracks.Visual).Where(NeedsAnalysis).ToList();
        if (needed.Count == 0)
        {
            return project;
        }

        using var analyzer = new FaceBlurAnalyzer();
        var specs = new Dictionary<string, FaceBlurSpec>(StringComparer.Ordinal);
        foreach (var clip in needed)
        {
            if (File.Exists(clip.Source))
            {
                specs[clip.Id] = await AnalyzeAsync(analyzer, clip, cacheDir, ct).ConfigureAwait(false);
            }
        }

        return project with
        {
            Films = project.Films.Select(f => f with
            {
                Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(c => specs.TryGetValue(c.Id, out var s) ? c with { FaceBlur = s } : c).ToList() },
            }).ToList(),
        };
    }

    /// <summary>
    /// The project laid out for another picture shape (a vertical 9:16 film): photos get their fit and Ken Burns in the new frame, and in smart mode the
    /// crop window of every video follows its subject (analysed here, cached) and every photo's is centred on its faces.
    /// </summary>
    public static async Task<Project> ReframeAsync(Project project, OutputSettings target, string? mode, string? aiCache, string? cacheDir, CancellationToken ct = default, Action<string>? log = null)
    {
        var chosen = ReframeModes.Normalize(mode ?? project.Reframe);
        var photos = project.Films.SelectMany(f => f.Tracks.Visual).Where(c => c.Kind == ClipKind.Photo).SelectMany(c => c.Pair is { } pair ? new[] { c.Source, pair.Source } : new[] { c.Source }).Distinct(StringComparer.Ordinal).Where(File.Exists).ToList();
        var insights = await Task.Run(() => PhotoFocusService.Analyze(photos, aiCache, null, ct, framingOnly: true), ct).ConfigureAwait(false);
        Dictionary<string, ReframeSpec>? paths = null;
        if (chosen == ReframeModes.Smart && !FaceService.ModelsInstalled)
        {
            // Following the subject needs the face models; without them the videos are centred.
            log?.Invoke("face models not installed: videos are centred instead of following the subject");
        }
        else if (chosen == ReframeModes.Smart)
        {
            paths = new Dictionary<string, ReframeSpec>(StringComparer.Ordinal);
            var outputAspect = (double)target.Width / target.Height;
            var videos = project.Films.SelectMany(f => f.Tracks.Visual).Where(c => c.Kind == ClipKind.Video && File.Exists(c.Source)).ToList();
            if (videos.Count > 0)
            {
                using var faces = new FaceService(new OnnxRuntimeFactory(ComputeMode.Auto));
                var analyzer = new ReframeAnalyzer(faces);
                foreach (var clip in videos)
                {
                    ct.ThrowIfCancellationRequested();
                    var (dw, dh) = VideoFx.DisplaySize(clip);
                    if (Math.Abs((((double)dw / Math.Max(1, dh)) / outputAspect) - 1.0) < 0.08)
                    {
                        continue;
                    }

                    var (from, seconds) = SourceRange(clip);
                    log?.Invoke($"following the subject of {Path.GetFileName(clip.Source)}");
                    paths[clip.Id] = await analyzer.AnalyzeVideoAsync(clip.Source, clip.SourceWidth, clip.SourceHeight, from, seconds, outputAspect, cacheDir, ct).ConfigureAwait(false);
                }
            }
        }

        return OutputReframer.Reframe(project, target, insights, chosen, paths);
    }
}
