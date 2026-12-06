using System.Globalization;
using Muninn.Core.Processing;

namespace Muninn.Disc;

public enum ExtraKind
{
    /// <summary>An animated GIF of a stretch of the film.</summary>
    Gif,

    /// <summary>A folder of numbered pictures.</summary>
    Frames,

    /// <summary>Only the sound (MP3, FLAC, M4A or WAV).</summary>
    Audio,

    /// <summary>One picture.</summary>
    Frame,
}

/// <summary>Other things to make out of a finished film: a GIF, a sequence of pictures, the sound alone, one frame. ffmpeg does all of it.</summary>
public static class OutputExtras
{
    public static readonly string[] AudioFormats = { "mp3", "flac", "m4a", "wav" };
    public static readonly string[] ImageFormats = { "jpg", "png" };

    private static string Num(double v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>GIF with its own palette (two passes in one graph): 12 fps and 480 px wide by default, so a 10 s snippet stays near 5 MB.</summary>
    public static List<string> GifArgs(string video, string output, double start, double seconds, int width = 480, int fps = 12)
    {
        var filter = $"fps={fps},scale={width}:-2:flags=lanczos,split[a][b];[a]palettegen=max_colors=192:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4";
        return new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-ss", Num(start), "-t", Num(seconds), "-i", video, "-an", "-filter_complex", filter, "-loop", "0", output };
    }

    /// <summary>Pictures named <c>frame_00001.jpg</c> in <paramref name="folder"/>, <paramref name="perSecond"/> of them for every second of film.</summary>
    public static List<string> FramesArgs(string video, string folder, double perSecond, string format, double start = 0, double? seconds = null)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-ss", Num(start) };
        if (seconds is { } s)
        {
            args.AddRange(new[] { "-t", Num(s) });
        }

        args.AddRange(new[] { "-i", video, "-vf", $"fps={Num(perSecond)}" });
        if (format == "jpg")
        {
            args.AddRange(new[] { "-q:v", "2" });
        }

        // the image muxer reads % in the whole name as a pattern: a folder such as "100% fotos" must be written as "100%% fotos"
        args.Add(Path.Combine(folder.Replace("%", "%%", StringComparison.Ordinal), $"frame_%05d.{format}"));
        return args;
    }

    public static List<string> AudioArgs(string video, string output, string format)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", video, "-vn" };
        args.AddRange(format switch
        {
            "mp3" => new[] { "-c:a", "libmp3lame", "-q:a", "2" },
            "flac" => new[] { "-c:a", "flac" },
            "m4a" => new[] { "-c:a", "aac", "-b:a", "256k" },
            "wav" => new[] { "-c:a", "pcm_s16le" },
            _ => throw new ArgumentException($"Unknown audio format '{format}': use {string.Join(", ", AudioFormats)}."),
        });
        args.Add(output);
        return args;
    }

    public static List<string> FrameArgs(string video, string output, double at)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-ss", Num(at), "-i", video, "-frames:v", "1" };
        if (output.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || output.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-q:v", "2" });
        }

        args.Add(output);
        return args;
    }

    /// <summary>Where the YouTube upload page is; the film is sent from there by the person (no keys and no sign-in on our side).</summary>
    public const string YouTubeUploadUrl = "https://www.youtube.com/upload";

    public static async Task<string> RunAsync(ExtraKind kind, string video, string output, CancellationToken ct, double start = 0, double seconds = 8, int width = 480, int fps = 12, double perSecond = 1, string format = "jpg")
    {
        if (!File.Exists(video))
        {
            throw new FileNotFoundException($"The video does not exist: {video}", video);
        }

        switch (kind)
        {
            case ExtraKind.Gif:
                await ProcessRunner.RunCheckedAsync("ffmpeg", GifArgs(video, output, start, Math.Clamp(seconds, 1, 60), Math.Clamp(width, 120, 1920), Math.Clamp(fps, 5, 30)), cancellationToken: ct).ConfigureAwait(false);
                break;
            case ExtraKind.Frames:
                Directory.CreateDirectory(output);
                await ProcessRunner.RunCheckedAsync("ffmpeg", FramesArgs(video, output, Math.Clamp(perSecond, 0.05, 30), format, start), cancellationToken: ct).ConfigureAwait(false);
                break;
            case ExtraKind.Audio:
                await ProcessRunner.RunCheckedAsync("ffmpeg", AudioArgs(video, output, format), cancellationToken: ct).ConfigureAwait(false);
                break;
            default:
                await ProcessRunner.RunCheckedAsync("ffmpeg", FrameArgs(video, output, start), cancellationToken: ct).ConfigureAwait(false);
                break;
        }

        return output;
    }
}
