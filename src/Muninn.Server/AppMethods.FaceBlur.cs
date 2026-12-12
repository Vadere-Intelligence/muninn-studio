using Muninn.Core.Localization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Faces;
using Muninn.Core.Faces;
using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Server;

/// <param name="Search">False = only the thumbnails of what the scene already knows (the inspector opens quickly).</param>
public sealed record FaceBlurAnalyzeParams(Project Project, string ClipId, bool Search = true);

/// <param name="At">Source seconds (of the file) at which the region was drawn; ignored for photos.</param>
/// <param name="Box">The region, as fractions of the upright picture (top-left corner and size).</param>
public sealed record FaceBlurRegionParams(Project Project, string ClipId, double At, TrackBox Box);

/// <summary>«Difuminar caras»: the faces of a scene, the people among them, regions added by hand.</summary>
public sealed partial class AppMethods
{
    private FaceBlurAnalyzer? _faceBlur;
    private readonly SemaphoreSlim _faceBlurLock = new(1, 1);

    private void RegisterFaceBlur(RpcDispatcher rpc)
    {
        rpc.Register("faceblur.analyze", FaceBlurAnalyze);
        rpc.Register("faceblur.addRegion", FaceBlurAddRegion);
    }

    private FaceBlurAnalyzer FaceBlurFinder()
    {
        return _faceBlur ??= new FaceBlurAnalyzer();
    }

    private static Clip FaceClip(Project project, string clipId)
    {
        var film = FirstFilm(project);
        var clip = film.Tracks.Visual.FirstOrDefault(c => c.Id == clipId) ?? throw RpcException.Say(-32602, "server.scene.notInFilm");
        if (clip.Kind is not (ClipKind.Photo or ClipKind.Video))
        {
            throw RpcException.Say(-32602, "server.faces.photosVideos");
        }

        return clip;
    }

    /// <summary>
    /// <c>faceblur.analyze</c> <c>{ project, clipId, search? }</c>: finds the faces of the scene (YuNet on five frames a second, SFace to tell people apart,
    /// cached by file hash) and returns <c>{ spec, people }</c>. <c>spec</c> is the scene's <c>faceBlur</c> with the analysis inside (the client puts it on the clip);
    /// <c>people</c> is <c>[{ id, kind, sightings, thumb }]</c> with <c>thumb</c> a JPEG data URL.
    /// </summary>
    private async Task<object?> FaceBlurAnalyze(RpcContext ctx)
    {
        var p = ctx.Get<FaceBlurAnalyzeParams>();
        var clip = FaceClip(p.Project, p.ClipId);
        RequireFile(clip.Source);
        FaceBlurSpec spec;
        await _faceBlurLock.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        try
        {
            if (!p.Search && clip.FaceBlur?.Analysis is not null)
            {
                spec = clip.FaceBlur;
            }
            else
            {
                spec = await FaceBlurWorkflow.AnalyzeAsync(FaceBlurFinder(), clip, _cacheDir, ctx.Cancellation, fraction => ctx.Notify("progress", new { requestId = ctx.Id, task = "faceblur", stage = "searching", done = (int)(fraction * 100), total = 100 })).ConfigureAwait(false);
            }

            var people = await FaceThumbnails(clip, spec, ctx.Cancellation).ConfigureAwait(false);
            return new { spec, people };
        }
        finally
        {
            _faceBlurLock.Release();
        }
    }

    private async Task<List<object>> FaceThumbnails(Clip clip, FaceBlurSpec spec, CancellationToken ct)
    {
        var video = clip.Kind == ClipKind.Video;
        var wanted = new List<(string Id, FaceKey Face, string Kind, int Sightings)>();
        if (spec.Analysis is { } analysis)
        {
            foreach (var person in analysis.Persons)
            {
                if (person.Best is { } best)
                {
                    wanted.Add((person.Id, best, "person", person.Sightings));
                }
            }
        }

        foreach (var manual in spec.Manual)
        {
            if (manual.Keys.Count > 0)
            {
                wanted.Add((manual.Id, manual.Keys[0], "manual", manual.Keys.Count));
            }
        }

        var folder = Path.Combine(_cacheDir, "face-thumbs");
        var baseKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{FaceBlurAnalyzer.CacheKey(clip.Source, spec.Analysis?.From ?? 0, spec.Analysis?.Seconds ?? 0)}")))[..16];
        var result = new List<object>();
        var missing = new List<(string Id, FaceKey Face)>();
        string FileFor(string id, FaceKey k)
        {
            // The id comes from the project (a file someone else may have made): it is hashed, never used as text, so it cannot pick the folder.
            var face = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{id}|{k.T:F2}|{k.X:F3}|{k.Y:F3}"))))[..24];
            return Path.Combine(folder, $"{baseKey}-{face}.jpg");
        }

        foreach (var (id, face, _, _) in wanted)
        {
            if (!File.Exists(FileFor(id, face)))
            {
                missing.Add((id, face));
            }
        }

        if (missing.Count > 0)
        {
            Directory.CreateDirectory(folder);
            var made = await FaceBlurFinder().ThumbnailsAsync(clip.Source, video, missing, clip.SourceWidth, clip.SourceHeight, ct).ConfigureAwait(false);
            foreach (var (id, face) in missing)
            {
                if (made.TryGetValue(id, out var bytes))
                {
                    await WriteCacheFileAsync(FileFor(id, face), partial => File.WriteAllBytesAsync(partial, bytes, ct)).ConfigureAwait(false);
                }
            }
        }

        foreach (var (id, face, kind, sightings) in wanted)
        {
            var file = FileFor(id, face);
            var thumb = File.Exists(file) ? "data:image/jpeg;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false)) : null;
            result.Add(new { id, kind, sightings, thumb });
        }

        return result;
    }

    /// <summary>
    /// <c>faceblur.addRegion</c> <c>{ project, clipId, at, box }</c>: a face the finder missed. The region is followed forwards and backwards from the moment it
    /// was drawn (the same patch tracker as «Seguimiento») and comes back as a manual track: <c>{ spec, track }</c>, <c>spec</c> with the track added.
    /// </summary>
    private async Task<object?> FaceBlurAddRegion(RpcContext ctx)
    {
        var p = ctx.Get<FaceBlurRegionParams>();
        var clip = FaceClip(p.Project, p.ClipId);
        RequireFile(clip.Source);
        if (p.Box.W < 0.01 || p.Box.H < 0.01 || p.Box.X < -0.01 || p.Box.Y < -0.01 || p.Box.X + p.Box.W > 1.01 || p.Box.Y + p.Box.H > 1.01)
        {
            throw RpcException.Say(-32602, "server.faces.areaOutside");
        }

        var spec = clip.FaceBlur ?? new FaceBlurSpec();
        var number = 1;
        while (spec.Manual.Any(m => m.Id == $"m{number}"))
        {
            number++;
        }

        var centre = (X: p.Box.X + (p.Box.W / 2), Y: p.Box.Y + (p.Box.H / 2));
        var keys = new List<FaceKey>();
        if (clip.Kind == ClipKind.Photo)
        {
            keys.Add(new FaceKey(0, centre.X, centre.Y, p.Box.W, p.Box.H));
        }
        else
        {
            var (from, seconds) = FaceBlurWorkflow.SourceRange(clip);
            var start = Math.Clamp(p.At, from, from + seconds);
            const double fps = 20;
            var index = (int)Math.Round((start - from) * fps);
            // tracked while the video is read: a five-minute scene never sits in memory whole
            var (result, _) = await ObjectTracker.TrackVideoAsync(clip.Source, from, seconds, fps, clip.SourceWidth, clip.SourceHeight, index, (p.Box.X, p.Box.Y, p.Box.W, p.Box.H), ctx.Cancellation).ConfigureAwait(false);
            var lostAt = result.LostAt is { } lost ? from + lost : double.PositiveInfinity;
            foreach (var k in result.Keyframes)
            {
                var t = from + k.T;
                if ((int)Math.Round(k.T * fps) % 2 == 0 && (t <= lostAt + 0.3 || t <= start))
                {
                    keys.Add(new FaceKey(Math.Round(t, 3), k.X, k.Y, p.Box.W, p.Box.H));
                }
            }
        }

        var track = new FaceTrackData { Id = $"m{number}", PersonId = $"m{number}", Keys = keys, Manual = true };
        return new { spec = spec with { Manual = spec.Manual.Append(track).ToList() }, track };
    }
}
