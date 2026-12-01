using System.Text;
using Muninn.Core.Audio;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>What the final mux needs about the subtitles: the picture to use (with the text painted on it when they are burnt in) and the track for players when they are not.</summary>
public sealed class SubtitleOutput
{
    private readonly List<string> _temporary = new();

    public string Video { get; set; } = string.Empty;

    /// <summary>SRT to add as a selectable (mov_text) track; null when burnt in or when there are no subtitles.</summary>
    public string? SoftSrt { get; set; }

    public string Language { get; set; } = "spa";

    public void Cleanup()
    {
        foreach (var file in _temporary.Where(File.Exists))
        {
            File.Delete(file);
        }
    }

    /// <summary>ISO 639-2 code of a two-letter language (the MP4 track language).</summary>
    public static string Iso3(string language)
    {
        return language.ToLowerInvariant() switch
        {
            "es" => "spa",
            "en" => "eng",
            "ca" => "cat",
            "gl" => "glg",
            "eu" => "eus",
            "fr" => "fra",
            "de" => "deu",
            "it" => "ita",
            "pt" => "por",
            _ => "und",
        };
    }

    /// <summary>ffmpeg arguments that paint the subtitles on the picture (libass), re-encoding it with the same codec at a high quality.</summary>
    public static List<string> BurnArgs(string video, string assPath, string output, string codec, string? fontsDir)
    {
        var filter = $"ass={AudioFx.EscapePath(assPath)}" + (fontsDir is not null ? $":fontsdir={AudioFx.EscapePath(fontsDir)}" : string.Empty);
        var hevc = string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase);
        var args = new List<string> { "-v", "error", "-y", "-i", video, "-vf", filter, "-an" };
        args.AddRange(hevc
            ? new[] { "-c:v", "libx265", "-crf", "18", "-preset", "medium", "-tag:v", "hvc1", "-pix_fmt", "yuv420p10le" }
            : new[] { "-c:v", "libx264", "-crf", "16", "-preset", "medium", "-pix_fmt", "yuv420p" });
        args.Add(output);
        return args;
    }

    public static async Task<SubtitleOutput> PrepareAsync(Film film, RenderPlan plan, string workDir, string videoPath, string outputFull, string codec, CancellationToken cancellationToken, Action<string>? log = null)
    {
        var result = new SubtitleOutput { Video = videoPath };
        if (film.Subtitles is not { Enabled: true } subs || subs.Cues.Count == 0)
        {
            return result;
        }

        var srt = Path.Combine(workDir, $"{film.Id}.srt");
        var text = SubtitleWriter.ToSrt(subs.Cues);
        await File.WriteAllTextAsync(srt, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        result._temporary.Add(srt);

        // A sidecar next to the film, for players and for YouTube.
        await File.WriteAllTextAsync(Path.ChangeExtension(outputFull, ".srt"), text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        result.Language = Iso3(subs.Language);
        if (!subs.Burn)
        {
            result.SoftSrt = srt;
            return result;
        }

        var ass = Path.Combine(workDir, $"{film.Id}.ass");
        await File.WriteAllTextAsync(ass, SubtitleWriter.ToAss(subs.Cues, subs.Style, plan.Width, plan.Height), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        var burnt = Path.Combine(workDir, $"{film.Id}.subtitled.mp4");
        result._temporary.Add(ass);
        result._temporary.Add(burnt);
        log?.Invoke($"[{film.Id}] painting {subs.Cues.Count} subtitles on the picture");
        var fonts = Environment.GetEnvironmentVariable("MUNINN_FONT_DIR");
        await ProcessRunner.RunCheckedAsync("ffmpeg", BurnArgs(videoPath, ass, burnt, codec, !string.IsNullOrWhiteSpace(fonts) && Directory.Exists(fonts) ? fonts : null), cancellationToken: cancellationToken).ConfigureAwait(false);
        result.Video = burnt;
        return result;
    }
}
