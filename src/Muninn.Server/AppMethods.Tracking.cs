using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Directing;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Server;

public sealed record TrackBox(double X, double Y, double W, double H);

/// <param name="At">Seconds after the start of the scene, on the film, at which the box was drawn.</param>
public sealed record TrackParams(Project Project, string ClipId, TrackBox Box, double At = 0, double? Seconds = null);

/// <param name="Style"><c>soft</c> (blur) or <c>mosaic</c>.</param>
public sealed record BlurFacesParams(Project Project, string ClipId, string? Style = null, double Strength = 0.7);

/// <summary>Object tracking: follow something in a video scene so a text or an overlay can stay on it.</summary>
public sealed partial class AppMethods
{
    /// <summary>Longest stretch of the source the tracker looks at (seconds).</summary>
    private const double TrackLimitSeconds = 90;

    /// <summary>Frames per second the tracker looks at. Positions between them are interpolated.</summary>
    private const double TrackFps = 20;

    private void RegisterTracking(RpcDispatcher rpc)
    {
        rpc.Register("track.start", TrackStart);
        rpc.Register("blur.faces", BlurFaces);
    }

    /// <summary>Frames per second the face finder looks at (a face does not leave its place in 0.2 s; the track is interpolated in between).</summary>
    private const double FaceFps = 5;

    /// <summary>Width of the frames the face finder looks at: faces in a wide shot are small, so it needs more than the tracker does.</summary>
    private const int FaceFrameWidth = 800;

    /// <summary>Longest stretch (seconds) searched for faces: the frames are kept in memory while they are read.</summary>
    private const double FaceLimitSeconds = 60;

    private static readonly ConcurrentDictionary<string, List<(double T, List<FaceBox> Faces)>> VideoFaceCache = new();

    /// <summary>
    /// <c>blur.faces</c> <c>{ project, clipId, style?, strength? }</c>: finds the faces in a video scene (YuNet on five frames a second, cached by file and stretch)
    /// and returns one ready blur overlay per person, each pinned to its face. Result: <c>{ items, faces }</c>; the client adds <c>items</c> to <c>films[0].overlays</c>.
    /// </summary>
    private async Task<object?> BlurFaces(RpcContext ctx)
    {
        var p = ctx.Get<BlurFacesParams>();
        var film = FirstFilm(p.Project);
        var clip = film.Tracks.Visual.FirstOrDefault(c => c.Id == p.ClipId) ?? throw new RpcException(-32602, "Esa escena no está en la película.");
        if (clip.Kind != ClipKind.Video)
        {
            throw new RpcException(-32602, "Las caras se buscan solo en vídeos.");
        }

        RequireFile(clip.Source);
        if (PhotoRestorers.Default is not FaceRestorer { Available: true } restorer)
        {
            throw new RpcException(-32000, "Buscar caras no está disponible en este equipo.");
        }

        var speed = Muninn.Core.Media.VideoFx.IsFrozen(clip) ? 1 : Muninn.Core.Media.VideoFx.SpeedOf(clip);
        var length = Math.Clamp(Muninn.Core.Media.VideoFx.IsFrozen(clip) ? 0.4 : clip.Duration * speed, 0.4, FaceLimitSeconds);
        var key = FaceCacheKey(clip, length);
        if (!VideoFaceCache.TryGetValue(key, out var found))
        {
            found = LoadFaceCache(key);
            if (found is null)
            {
                var frames = await FrameReader.ReadAsync(clip.Source, clip.In, length, FaceFps, clip.SourceWidth, clip.SourceHeight, ctx.Cancellation, FaceFrameWidth).ConfigureAwait(false);
                found = await Task.Run(() => DetectVideoFaces(restorer, frames, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
                SaveFaceCache(key, found);
            }

            VideoFaceCache[key] = found;
        }

        var aspect = (double)clip.SourceWidth / Math.Max(1, clip.SourceHeight);
        var tracks = FaceTracks.Link(found.Select(f => (f.T, (IReadOnlyList<FaceBox>)f.Faces)).ToList(), aspect);
        var items = OverlayFactory.FaceBlurs(clip, tracks, p.Style, p.Strength, p.Project.Output, film.Overlays.Select(o => o.Id));
        return new { items, faces = tracks.Count };
    }

    private static List<(double T, List<FaceBox> Faces)> DetectVideoFaces(FaceRestorer restorer, List<TrackFrame> frames, CancellationToken ct)
    {
        var result = new List<(double T, List<FaceBox> Faces)>();
        for (var i = 0; i < frames.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var frame = frames[i];
            var image = new RgbImage(frame.Width, frame.Height, frame.Rgb);
            var faces = restorer.DetectFaces(image)
                .Select(f => new FaceBox(i / FaceFps, f.X + (f.W / 2), f.Y + (f.H / 2), f.W, f.H))
                .ToList();
            result.Add((i / FaceFps, faces));
        }

        return result;
    }

    private string FaceCacheKey(Clip clip, double length)
    {
        var info = new FileInfo(clip.Source);
        var raw = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{clip.In:F3}|{length:F3}|{FaceFps}|{FaceFrameWidth}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..24];
    }

    private string FaceCachePath(string key)
    {
        return Path.Combine(_cacheDir, "video-faces", key + ".json");
    }

    private List<(double T, List<FaceBox> Faces)>? LoadFaceCache(string key)
    {
        try
        {
            var path = FaceCachePath(key);
            if (!File.Exists(path))
            {
                return null;
            }

            var raw = JsonSerializer.Deserialize<List<FaceCacheFrame>>(File.ReadAllText(path));
            return raw?.Select(f => (f.T, f.Faces)).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveFaceCache(string key, List<(double T, List<FaceBox> Faces)> frames)
    {
        try
        {
            var path = FaceCachePath(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(frames.Select(f => new FaceCacheFrame(f.T, f.Faces)).ToList()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be written is only slower next time.
        }
    }

    private sealed record FaceCacheFrame(double T, List<FaceBox> Faces);

    /// <summary><c>track.start</c>: tracks the object in the box (fractions of the picture) through the scene, forwards and backwards from the moment it was drawn. Returns the <c>TrackSpec</c> to put on a text or an overlay.</summary>
    private async Task<object?> TrackStart(RpcContext ctx)
    {
        var p = ctx.Get<TrackParams>();
        var film = FirstFilm(p.Project);
        var clip = film.Tracks.Visual.FirstOrDefault(c => c.Id == p.ClipId) ?? throw new RpcException(-32602, "That scene is not in the film.");
        if (clip.Kind != ClipKind.Video)
        {
            throw new RpcException(-32602, "Only videos can be tracked.");
        }

        RequireFile(clip.Source);
        if (p.Box.W < 0.01 || p.Box.H < 0.01 || p.Box.X < -0.01 || p.Box.Y < -0.01 || p.Box.X + p.Box.W > 1.01 || p.Box.Y + p.Box.H > 1.01)
        {
            throw new RpcException(-32602, "The box is not inside the picture.");
        }

        var speed = Muninn.Core.Media.VideoFx.IsFrozen(clip) ? 1 : Muninn.Core.Media.VideoFx.SpeedOf(clip);
        var wanted = (p.Seconds ?? clip.Duration) * speed;
        var length = Math.Clamp(wanted, 0.5, TrackLimitSeconds);
        var frames = await FrameReader.ReadAsync(clip.Source, clip.In, length, TrackFps, clip.SourceWidth, clip.SourceHeight, ctx.Cancellation).ConfigureAwait(false);
        var startIndex = (int)Math.Round(Math.Clamp(p.At * speed, 0, length) * TrackFps);
        var result = await Task.Run(() => ObjectTracker.Track(frames, startIndex, (p.Box.X, p.Box.Y, p.Box.W, p.Box.H), TrackFps, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
        var track = new TrackSpec
        {
            ClipId = clip.Id,
            SourceIn = clip.In,
            Keyframes = result.Keyframes,
            BoxW = p.Box.W,
            BoxH = p.Box.H,
            LostAt = result.LostAt,
        };
        return new { track, frames = frames.Count, fps = TrackFps };
    }
}
