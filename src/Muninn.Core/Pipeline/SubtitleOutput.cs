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

    /// <summary>Text of the sidecar <c>.srt</c> beside the film, written by <see cref="PublishSidecar"/> once the film itself is in place.</summary>
    public string? SidecarText { get; set; }

    /// <summary>Writes the sidecar next to the finished film. Called after the film is published: a cancelled or failed export leaves the earlier one alone.</summary>
    public void PublishSidecar(string outputFull)
    {
        if (SidecarText is { } text)
        {
            OutputFiles.PublishText(Path.ChangeExtension(outputFull, ".srt"), text);
        }
    }

    /// <summary>The cues that start before the end of the film, the last one cut at the end (a cue past it makes MKV and WebM report a longer film).</summary>
    public static List<SubtitleCue> WithinFilm(IEnumerable<SubtitleCue> cues, double duration)
    {
        return cues.Where(c => c.Start < duration - 0.01).Select(c => c.End > duration ? c with { End = duration } : c).ToList();
    }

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

    public static async Task<SubtitleOutput> PrepareAsync(Film film, RenderPlan plan, string workDir, string videoPath, string outputFull, string codec, CancellationToken cancellationToken, Action<string>? log = null)
    {
        var result = new SubtitleOutput { Video = videoPath };
        if (film.Subtitles is not { Enabled: true } subs || subs.Cues.Count == 0)
        {
            return result;
        }

        var srt = Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.srt");
        var text = SubtitleWriter.ToSrt(WithinFilm(subs.Cues, plan.Duration));
        await File.WriteAllTextAsync(srt, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        result._temporary.Add(srt);

        // A sidecar next to the film, for players and for YouTube: written once the film is in place (see PublishSidecar).
        result.SidecarText = text;
        result.Language = Iso3(subs.Language);
        if (!subs.Burn)
        {
            result.SoftSrt = srt;
            return result;
        }

        // Burnt in: the renderer already painted the cues through the text layer (see SubtitleLayer), nothing else to do.
        log?.Invoke($"[{film.Id}] {subs.Cues.Count} subtitles painted on the picture by the text layer");
        return result;
    }
}
