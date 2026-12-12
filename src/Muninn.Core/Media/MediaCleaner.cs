using System.Globalization;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>What «Limpiar un archivo» does to one audio or video file. Strings come from the app: <c>off|soft|normal|strong</c> and <c>off|light|strong</c>.</summary>
public sealed record CleanOptions(bool AudioNoise = false, string? Stabilize = null, string? ImageNoise = null, bool Normalize = false)
{
    public StabilizeLevel StabilizeLevel => Enum.TryParse<StabilizeLevel>(Stabilize, true, out var level) ? level : StabilizeLevel.Off;

    public DenoiseLevel DenoiseLevel => Enum.TryParse<DenoiseLevel>(ImageNoise, true, out var level) ? level : DenoiseLevel.Off;

    public bool Any => AudioNoise || Normalize || StabilizeLevel != StabilizeLevel.Off || DenoiseLevel != DenoiseLevel.Off;
}

/// <summary>
/// Cleans one file without a film: noise and loudness of the sound (the same RNNoise / <c>afftdn</c> and <c>loudnorm</c> the film uses), shake and picture noise of a video
/// (the same <c>vidstab</c> and <c>hqdn3d</c> levels of a scene). The result is written next to the original as «name (limpio).ext».
/// </summary>
public static class MediaCleaner
{
    public static readonly string[] AudioExtensions = { ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".aac", ".opus", ".wma" };

    /// <summary>Loudness target of «Normalizar el volumen»: the online / streaming one, one dynamic pass.</summary>
    public const string NormalizeFilter = "loudnorm=I=-16:TP=-1.5:LRA=11";

    public static bool IsAudioFile(string path)
    {
        return AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The sound filter chain: noise first (it works best on the untouched level), then the volume. Null when the options do not touch the sound.</summary>
    public static string? AudioFilter(CleanOptions options)
    {
        var chain = new List<string>();
        if (options.AudioNoise)
        {
            chain.Add(AudioFx.Denoise());
        }

        if (options.Normalize)
        {
            chain.Add(NormalizeFilter);
        }

        return chain.Count == 0 ? null : string.Join(',', chain);
    }

    /// <summary>The picture filter chain after the stabiliser analysis (<paramref name="trf"/>, null = no stabilising). Null when the options do not touch the picture.</summary>
    public static string? VideoFilter(CleanOptions options, string? trf)
    {
        var chain = new List<string>();
        var level = options.StabilizeLevel;
        if (level != StabilizeLevel.Off && trf is not null)
        {
            chain.Add("format=yuv420p");
            chain.Add($"vidstabtransform=input={VideoFx.EscapeFilterPath(trf)}:smoothing={VideoFx.SmoothingFrames(level)}:optzoom=1:zoom=0:interpol=bicubic");
            chain.Add("unsharp=5:5:0.6:3:3:0.3");
        }

        var denoise = VideoFx.DenoiseFilter(options.DenoiseLevel);
        if (denoise is not null)
        {
            chain.Add(denoise);
        }

        return chain.Count == 0 ? null : string.Join(',', chain);
    }

    /// <summary>The stabiliser analysis pass (writes the motion file, no output).</summary>
    public static string DetectFilter(string trf)
    {
        return $"format=yuv420p,vidstabdetect=shakiness=6:accuracy=12:result={VideoFx.EscapeFilterPath(trf)}";
    }

    /// <summary>Where the result goes: «name (limpio).ext» beside the original, «name (limpio 2).ext» when that exists already.</summary>
    public static string OutputPath(string source, string extension, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var dir = Path.GetDirectoryName(Path.GetFullPath(source)) ?? ".";
        var name = Path.GetFileNameWithoutExtension(source);
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        var candidate = Path.Combine(dir, $"{name} (limpio){ext}");
        for (var n = 2; exists(candidate); n++)
        {
            candidate = Path.Combine(dir, $"{name} (limpio {n.ToString(CultureInfo.InvariantCulture)}){ext}");
        }

        return candidate;
    }

    /// <summary>The audio encoder and extension for a sound file: WAV, FLAC and MP3 stay what they were; the rest become FLAC (no second lossy pass), M4A stays AAC.</summary>
    public static (string Extension, string[] Codec) AudioTarget(string source)
    {
        return Path.GetExtension(source).ToLowerInvariant() switch
        {
            ".wav" => (".wav", new[] { "-c:a", "pcm_s16le" }),
            ".mp3" => (".mp3", new[] { "-c:a", "libmp3lame", "-q:a", "2" }),
            ".m4a" or ".aac" => (".m4a", new[] { "-c:a", "aac", "-b:a", "256k" }),
            ".ogg" => (".ogg", new[] { "-c:a", "libvorbis", "-q:a", "6" }),
            ".opus" => (".opus", new[] { "-c:a", "libopus", "-b:a", "192k" }),
            _ => (".flac", new[] { "-c:a", "flac" }),
        };
    }

    /// <summary>The ffmpeg arguments of the single pass that writes the result (<paramref name="hevc"/> keeps an HEVC original HEVC).</summary>
    /// <param name="highBitDepth">The source picture has more than 8 bits (an iPhone HDR video): an HEVC result keeps 10 bits, so its HDR tags still describe it.</param>
    public static List<string> BuildArguments(string source, string output, bool isAudio, bool hasAudio, bool hevc, string? videoFilter, string? audioFilter, int sampleRate = 0, bool highBitDepth = false)
    {
        var args = new List<string> { "-v", "error", "-y", "-nostats", "-progress", "pipe:1", "-i", source, "-map_metadata", "0" };
        if (isAudio)
        {
            args.AddRange(new[] { "-vn" });
            if (audioFilter is not null)
            {
                args.AddRange(new[] { "-af", audioFilter });
            }

            // loudnorm resamples to 192 kHz: the sound keeps the rate it had.
            if (sampleRate > 0)
            {
                args.AddRange(new[] { "-ar", sampleRate.ToString(CultureInfo.InvariantCulture) });
            }

            args.AddRange(AudioTarget(source).Codec);
        }
        else
        {
            args.AddRange(new[] { "-map", "0:v:0" });
            if (hasAudio)
            {
                args.AddRange(new[] { "-map", "0:a:0?" });
            }

            if (videoFilter is not null)
            {
                args.AddRange(new[] { "-vf", videoFilter });
            }

            if (hevc)
            {
                args.AddRange(new[] { "-c:v", "libx265", "-crf", "20", "-preset", "medium", "-tag:v", "hvc1" });
            }
            else
            {
                args.AddRange(new[] { "-c:v", "libx264", "-crf", "18", "-preset", "medium" });
            }

            args.AddRange(new[] { "-pix_fmt", hevc && highBitDepth ? "yuv420p10le" : "yuv420p" });
            if (hasAudio)
            {
                if (audioFilter is not null)
                {
                    args.AddRange(new[] { "-af", audioFilter });
                }

                if (sampleRate > 0)
                {
                    args.AddRange(new[] { "-ar", sampleRate.ToString(CultureInfo.InvariantCulture) });
                }

                args.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
            }
            else
            {
                args.Add("-an");
            }

            args.AddRange(new[] { "-movflags", "+faststart" });
        }

        args.Add(output);
        return args;
    }

    /// <summary>Cleans <paramref name="source"/>; <paramref name="progress"/> gets 0..1 over both passes. Returns the written file.</summary>
    public static async Task<string> CleanAsync(string source, CleanOptions options, string? output, IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct)
    {
        if (!options.Any)
        {
            throw new InvalidOperationException("Nothing to clean: choose at least one option.");
        }

        var isAudio = IsAudioFile(source);
        var kinds = await StreamKindsAsync(source, ct).ConfigureAwait(false);
        var hasVideo = kinds.Video != null;
        var hasAudio = kinds.HasAudio;
        // Video options on a sound file (or sound options on a silent video) simply have nothing to work on.
        var audioFilter = hasAudio || isAudio ? AudioFilter(options) : null;
        var stabilize = !isAudio && hasVideo && options.StabilizeLevel != StabilizeLevel.Off;
        var videoFilterNeeded = !isAudio && hasVideo;
        var duration = Math.Max(0.1, await MediaProbe.ProbeAudioDurationAsync(source, ct).ConfigureAwait(false));
        var target = output ?? OutputPath(source, isAudio ? AudioTarget(source).Extension : ".mp4");
        if (audioFilter is null && (!videoFilterNeeded || (!stabilize && options.DenoiseLevel == DenoiseLevel.Off)))
        {
            throw new InvalidOperationException("Those options do not apply to this file.");
        }

        if (stabilize && !FfmpegCapabilities.CanStabilize)
        {
            throw new InvalidOperationException(Loc.T("core.clean.noStabilize"));
        }

        var partial = target + ".partial" + Path.GetExtension(target);
        string? trf = null;
        try
        {
            var passes = stabilize ? 2 : 1;
            if (stabilize)
            {
                trf = Path.Combine(Path.GetTempPath(), "muninn-clean-" + Guid.NewGuid().ToString("N")[..10] + ".trf");
                var detect = new List<string> { "-v", "error", "-y", "-nostats", "-progress", "pipe:1", "-i", source, "-an", "-sn", "-vf", DetectFilter(trf), "-f", "null", "-" };
                await RunAsync(detect, duration, f => progress?.Report(("analysing", f / passes)), ct).ConfigureAwait(false);
            }

            var main = BuildArguments(source, partial, isAudio, hasAudio, kinds.Video == "hevc", videoFilterNeeded ? VideoFilter(options, trf) : null, audioFilter, kinds.SampleRate, kinds.HighBitDepth);
            await RunAsync(main, duration, f => progress?.Report(("cleaning", (passes - 1 + f) / passes)), ct).ConfigureAwait(false);
            File.Move(partial, target, overwrite: false);
            progress?.Report(("cleaning", 1));
            return target;
        }
        finally
        {
            foreach (var leftover in new[] { partial, trf })
            {
                if (leftover is not null && File.Exists(leftover))
                {
                    File.Delete(leftover);
                }
            }
        }
    }

    /// <summary>Runs ffmpeg and turns its <c>-progress</c> lines into a 0..1 fraction of <paramref name="duration"/>.</summary>
    private static async Task RunAsync(List<string> args, double duration, Action<double> report, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync("ffmpeg", args, onStdOutLine: line =>
        {
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
            {
                report(Math.Clamp(us / 1e6 / duration, 0, 0.999));
            }
        }, cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var tail = string.Join('\n', result.StdErr.Split('\n').TakeLast(15)).Trim();
            throw new ToolFailedException("ffmpeg", result.ExitCode, "ffmpeg " + string.Join(' ', args), tail, args.SkipWhile(a => a != "-i").Skip(1).FirstOrDefault());
        }
    }

    /// <summary>The codec of the first picture stream (null for a sound file) and whether the file has sound.</summary>
    private static async Task<(string? Video, bool HasAudio, int SampleRate, bool HighBitDepth)> StreamKindsAsync(string path, CancellationToken ct)
    {
        // ffprobe prints pix_fmt only for video and sample_rate only for audio, so the third field is one or the other.
        var result = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-show_entries", "stream=codec_name,codec_type,pix_fmt,sample_rate", "-of", "csv=p=0:s=,", path }, cancellationToken: ct).ConfigureAwait(false);
        string? video = null;
        var highBitDepth = false;
        var audio = false;
        var rate = 0;
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(',');
            if (parts.Length >= 2 && parts[1] == "video" && video is null)
            {
                video = parts[0];
                highBitDepth = parts.Length > 2 && (parts[2].Contains("10", StringComparison.Ordinal) || parts[2].Contains("12", StringComparison.Ordinal) || parts[2].StartsWith("p01", StringComparison.Ordinal));
            }

            if (parts.Length >= 2 && parts[1] == "audio")
            {
                audio = true;
                if (rate == 0 && parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hz))
                {
                    rate = hz;
                }
            }
        }

        return (video, audio, rate, highBitDepth);
    }
}
