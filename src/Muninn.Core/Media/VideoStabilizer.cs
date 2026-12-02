using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// Steadies shaky video with vid.stab (ffmpeg), in two passes: <c>vidstabdetect</c> measures the movement of the stretch of the source the scene uses and writes
/// it to a file in the cache; <c>vidstabtransform</c> (see <see cref="VideoNormalizer.BuildFilter"/>) then counter-moves every frame. The first pass is the slow one
/// (about real time at 1080p) and is cached by file, in point and length, so editing anything else about the scene does not repeat it.
/// </summary>
public static class VideoStabilizer
{
    private const string CacheVersion = "v1";

    /// <summary>Path of the motion file of a scene (null when it is not stabilised, is HDR or frozen, or ffmpeg has no vid.stab). Makes it when it is not cached yet.</summary>
    public static async Task<string?> EnsureAsync(Clip clip, string cacheDir, CancellationToken ct)
    {
        if (!clip.Stabilize || clip.Kind != ClipKind.Video || clip.Hdr || clip.Freeze || !File.Exists(clip.Source))
        {
            return null;
        }

        var dir = System.IO.Path.Combine(cacheDir, "stabilize");
        Directory.CreateDirectory(dir);
        var sourceSeconds = clip.Duration * Math.Clamp(clip.Speed, 0.25, 4) + 0.5;
        var key = PhotoNormalizer.CacheKey(clip.Source, $"{CacheVersion}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{Math.Ceiling(sourceSeconds)}");
        var file = System.IO.Path.Combine(dir, key + ".trf");
        if (File.Exists(file) && new FileInfo(file).Length > 0)
        {
            return file;
        }

        var partial = System.IO.Path.Combine(dir, key + ".part.trf");
        var result = await ProcessRunner.RunAsync(
            "ffmpeg",
            new[]
            {
                "-v", "error", "-y", "-ss", clip.In.ToString("F3", CultureInfo.InvariantCulture), "-t", sourceSeconds.ToString("F3", CultureInfo.InvariantCulture), "-i", clip.Source,
                "-an", "-sn", "-vf", $"vidstabdetect=shakiness=5:accuracy=9:result='{Escape(partial)}'", "-f", "null", "-",
            },
            cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(partial))
        {
            // No vid.stab in this ffmpeg, or the clip cannot be read: the scene plays as it is.
            return null;
        }

        File.Move(partial, file, overwrite: true);
        return file;
    }

    /// <summary>A path inside a filter argument: backslashes, colons and quotes escaped.</summary>
    public static string Escape(string path)
    {
        return path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(":", "\\:", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
    }
}
