using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Server;

public sealed record TrackBox(double X, double Y, double W, double H);

/// <param name="At">Seconds after the start of the scene, on the film, at which the box was drawn.</param>
public sealed record TrackParams(Project Project, string ClipId, TrackBox Box, double At = 0, double? Seconds = null);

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
    }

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

        var speed = clip.Freeze ? 1 : Math.Clamp(clip.Speed, 0.25, 4);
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
