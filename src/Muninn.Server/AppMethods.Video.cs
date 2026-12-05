using Muninn.Core.Localization;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Video;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="At">Seconds after the scene begins (as it plays on the timeline).</param>
/// <param name="Out">Where to write the photo (jpg or png); null saves a JPEG in <c>~/Pictures/Muninn</c>.</param>
/// <param name="ForFilm">The frame is going into the film (freeze frame): a PNG in the stills folder (<c>~/.local/share/muninn/stills</c>, not the cache) named after what it shows, so asking twice is free.</param>
public sealed record VideoStillParams(Project Project, string ClipId, double At, string? Out = null, bool ForFilm = false);

public sealed record VideoShakeParams(string Path, double In = 0, double Seconds = 12);

/// <summary>
/// Video tools that need the server: one frame as a photo (for "save as photo" and "freeze frame") and the shake measure. Speed, direction, stabilising, turning,
/// freezing the whole scene and clean-up are fields of <c>clips[].video</c> that the client sets and sends through <c>project.update</c>; cutting a scene and
/// inserting the frozen photo are client-side edits of the project (<c>splitClip</c>, <c>freezeFrame</c> in the app).
/// </summary>
public sealed partial class AppMethods
{
    /// <summary>Where frozen frames live (they are part of the film, so they are not in the cache). Tests point it at a temporary folder.</summary>
    internal string StillsDir { get; set; } = Environment.GetEnvironmentVariable("MUNINN_STILLS")
        ?? Path.Combine(Muninn.Core.Platforms.PlatformPaths.DataRoot(), "stills");

    private void RegisterVideo(RpcDispatcher rpc)
    {
        rpc.Register("video.still", VideoStill);
        rpc.Register("video.shake", VideoShake);
        rpc.Register("video.motion", _ => Task.FromResult<object?>(new { rife = MotionInterpolation.Available, gpu = new Muninn.Analysis.Runtime.OnnxRuntimeFactory().UsesGpu }));
    }

    private static Clip VideoClipOf(Project project, string clipId)
    {
        var film = FirstFilm(project);
        var clip = film.Tracks.Visual.FirstOrDefault(c => c.Id == clipId);
        if (clip is null || clip.Kind != ClipKind.Video)
        {
            throw RpcException.Say(-32602, "server.video.chooseScene");
        }

        return clip;
    }

    private async Task<object?> VideoStill(RpcContext ctx)
    {
        var p = ctx.Get<VideoStillParams>();
        var clip = VideoClipOf(p.Project, p.ClipId);
        RequireFile(clip.Source);
        var at = Math.Clamp(p.At, 0, clip.Duration);
        var sourceTime = VideoFx.SourceTimeAt(clip, at);
        string output;
        if (p.ForFilm)
        {
            Directory.CreateDirectory(StillsDir);
            var info = new FileInfo(clip.Source);
            var edit = VideoFx.EditOf(clip);
            var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{sourceTime.ToString("F3", CultureInfo.InvariantCulture)}|{clip.Hdr}|{edit.Rotate}|{edit.FlipHorizontal}|{edit.FlipVertical}";
            var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
            output = Path.Combine(StillsDir, $"{Path.GetFileNameWithoutExtension(clip.Source)}-{key}.png");
        }
        else if (!string.IsNullOrWhiteSpace(p.Out))
        {
            output = p.Out;
        }
        else
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "Muninn");
            var stamp = sourceTime.ToString("F1", CultureInfo.InvariantCulture).Replace('.', '-');
            output = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(clip.Source)}-{stamp}s.jpg");
        }

        var ext = Path.GetExtension(output).ToLowerInvariant();
        if (ext is not ".jpg" and not ".png")
        {
            throw RpcException.Say(-32602, "server.video.photoFormat");
        }

        if (!p.ForFilm || !File.Exists(output))
        {
            await VideoStills.ExtractSourceAsync(clip, sourceTime, output, ctx.Cancellation).ConfigureAwait(false);
        }

        var (width, height) = VideoFx.DisplaySize(clip);
        return new { path = output, width, height };
    }

    private async Task<object?> VideoShake(RpcContext ctx)
    {
        var p = ctx.Get<VideoShakeParams>();
        RequireFile(p.Path);
        var score = await Task.Run(() => ShakeMeter.Measure(p.Path, Math.Max(0, p.In), Math.Clamp(p.Seconds, 1, 60)), ctx.Cancellation).ConfigureAwait(false);
        return new { shake = Math.Round(score, 3), shaky = score >= ShakeMeter.SuggestFrom };
    }
}
