using Muninn.Core.Processing;

namespace Muninn.Core.Pipeline;

/// <summary>A file format the film can be saved as: container, video and audio codec and what it is good for.</summary>
public sealed record OutputFormat(string Id, string Label, string Extension, string Hint, string Muxer, string Encoder)
{
    /// <summary>The video encoder that must exist in ffmpeg (the copied H.264 / HEVC of the renderer needs none).</summary>
    public bool CopiesVideo => Encoder.Length == 0;
}

/// <summary>
/// The standalone containers of the "Personalizado" export. The renderer always produces H.264 or HEVC; MP4, MKV and MOV keep that picture as it is,
/// the other formats re-encode it in the last step (ProRes for editing, VP9 / AV1 for the web, MPEG-2 and AVI for old players).
/// </summary>
public static class OutputFormats
{
    public const string Mp4 = "mp4";

    public static IReadOnlyList<OutputFormat> All { get; } = new[]
    {
        new OutputFormat(Mp4, "MP4", ".mp4", "El más compatible.", "mp4", string.Empty),
        new OutputFormat("mkv", "MKV", ".mkv", "Contenedor abierto; guarda subtítulos y capítulos.", "matroska", string.Empty),
        new OutputFormat("mov", "MOV", ".mov", "El de Apple, con el mismo vídeo H.264 o HEVC.", "mov", string.Empty),
        new OutputFormat("prores", "MOV ProRes 422 HQ", ".mov", "Para editar en otro programa: pesa mucho.", "mov", "prores_ks"),
        new OutputFormat("webm", "WebM (VP9)", ".webm", "Para páginas web.", "webm", "libvpx-vp9"),
        new OutputFormat("webm-av1", "WebM (AV1)", ".webm", "Más pequeño que VP9, tarda más.", "webm", "libsvtav1"),
        new OutputFormat("mpeg2", "MPEG-2 (.mpg)", ".mpg", "Para reproductores y aparatos antiguos.", "mpeg", "mpeg2video"),
        new OutputFormat("avi", "AVI (Xvid)", ".avi", "Para aparatos antiguos.", "avi", "libxvid"),
        new OutputFormat("avi-mjpeg", "AVI (MJPEG)", ".avi", "Cada imagen suelta; fácil de editar.", "avi", "mjpeg"),
        new OutputFormat("wmv", "WMV (.wmv)", ".wmv", "Para programas y aparatos de Windows antiguos.", "asf", "wmv2"),
    };

    /// <summary>Replaceable by tests: the names of the video encoders ffmpeg has.</summary>
    public static Func<ISet<string>> EncoderProbe { get; set; } = ProbeEncoders;

    private static ISet<string>? _encoders;

    public static OutputFormat Find(string? id)
    {
        return All.FirstOrDefault(f => string.Equals(f.Id, id ?? Mp4, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Unknown format '{id}': use {string.Join(", ", All.Select(f => f.Id))}.");
    }

    public static bool IsAvailable(OutputFormat format)
    {
        return format.CopiesVideo || Encoders().Contains(format.Encoder) || Fallback(format) is not null;
    }

    /// <summary>Xvid falls back to ffmpeg's own MPEG-4 encoder when libxvid is not built in.</summary>
    private static string? Fallback(OutputFormat format)
    {
        return format.Id == "avi" && Encoders().Contains("mpeg4") ? "mpeg4" : null;
    }

    private static ISet<string> Encoders()
    {
        return _encoders ??= EncoderProbe();
    }

    private static ISet<string> ProbeEncoders()
    {
        try
        {
            var result = ProcessRunner.RunAsync("ffmpeg", new[] { "-hide_banner", "-encoders" }).GetAwaiter().GetResult();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in result.StdOut.Split('\n'))
            {
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[0].Length == 6 && (parts[0][0] is 'V' or 'A'))
                {
                    names.Add(parts[1]);
                }
            }

            return names;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    /// <summary>True when the format can hold the selectable subtitle track and the chapters.</summary>
    public static bool HasSoftSubtitles(OutputFormat format)
    {
        return format.Id is "mp4" or "mkv" or "mov" or "prores" or "webm" or "webm-av1";
    }

    public static bool HasChapters(OutputFormat format)
    {
        return HasSoftSubtitles(format);
    }

    /// <summary>The encoding arguments of the video and the sound for a format (after the inputs and the maps).</summary>
    public static List<string> CodecArgs(OutputFormat format)
    {
        var args = new List<string>();
        switch (format.Id)
        {
            case "mp4":
            case "mov":
                args.AddRange(new[] { "-c:v", "copy", "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart" });
                break;
            case "mkv":
                args.AddRange(new[] { "-c:v", "copy", "-c:a", "aac", "-b:a", "256k" });
                break;
            case "prores":
                args.AddRange(new[] { "-c:v", "prores_ks", "-profile:v", "3", "-pix_fmt", "yuv422p10le", "-vendor", "apl0", "-c:a", "pcm_s16le" });
                break;
            case "webm":
                args.AddRange(new[] { "-c:v", "libvpx-vp9", "-crf", "30", "-b:v", "0", "-row-mt", "1", "-cpu-used", "4", "-pix_fmt", "yuv420p", "-c:a", "libopus", "-b:a", "160k" });
                break;
            case "webm-av1":
                args.AddRange(new[] { "-c:v", "libsvtav1", "-crf", "34", "-preset", "8", "-pix_fmt", "yuv420p", "-c:a", "libopus", "-b:a", "160k" });
                break;
            case "mpeg2":
                args.AddRange(new[] { "-c:v", "mpeg2video", "-b:v", "12M", "-maxrate", "15M", "-bufsize", "9M", "-g", "15", "-bf", "2", "-pix_fmt", "yuv420p", "-c:a", "mp2", "-b:a", "256k", "-ar", "48000" });
                break;
            case "avi":
                args.AddRange(new[] { "-c:v", Fallback(format) ?? "libxvid", "-q:v", "3", "-vtag", "XVID", "-pix_fmt", "yuv420p", "-c:a", "libmp3lame", "-b:a", "192k" });
                break;
            case "avi-mjpeg":
                args.AddRange(new[] { "-c:v", "mjpeg", "-q:v", "3", "-pix_fmt", "yuvj422p", "-c:a", "pcm_s16le" });
                break;
            case "wmv":
                args.AddRange(new[] { "-c:v", "wmv2", "-b:v", "8M", "-pix_fmt", "yuv420p", "-c:a", "wmav2", "-b:a", "192k" });
                break;
            default:
                throw new ArgumentException($"Unknown format '{format.Id}'.");
        }

        return args;
    }

    /// <summary>Codec of the selectable subtitle track in a container.</summary>
    public static string SubtitleCodec(OutputFormat format)
    {
        return format.Id switch
        {
            "mkv" => "srt",
            "webm" or "webm-av1" => "webvtt",
            _ => "mov_text",
        };
    }
}
