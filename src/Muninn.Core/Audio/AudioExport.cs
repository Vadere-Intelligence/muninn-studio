using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Audio;

/// <summary>Export of the soundtrack alone (the same mix as the film, two-pass loudness) as WAV, MP3 or FLAC.</summary>
public static class AudioExport
{
    public static readonly string[] Formats = { "wav", "mp3", "flac" };

    public static string Extension(string format)
    {
        return format.ToLowerInvariant() switch
        {
            "wav" => ".wav",
            "mp3" => ".mp3",
            "flac" => ".flac",
            _ => throw new ArgumentException($"Unknown audio format '{format}': use wav, mp3 or flac."),
        };
    }

    /// <summary>ffmpeg arguments that turn the finished mix (a 48 kHz WAV) into the wanted file.</summary>
    public static List<string> ConvertArgs(string mixWav, string output, string format, Film film)
    {
        var args = new List<string> { "-v", "error", "-y", "-i", mixWav, "-vn" };
        switch (format.ToLowerInvariant())
        {
            case "wav":
                args.AddRange(new[] { "-c:a", "pcm_s16le" });
                break;
            case "mp3":
                args.AddRange(new[] { "-c:a", "libmp3lame", "-b:a", "320k" });
                break;
            case "flac":
                args.AddRange(new[] { "-c:a", "flac" });
                break;
            default:
                throw new ArgumentException($"Unknown audio format '{format}': use wav, mp3 or flac.");
        }

        args.AddRange(new[] { "-metadata", $"title={film.Name}", "-metadata", "encoder=Muninn" });
        args.Add(output);
        return args;
    }

    public static async Task ExportAsync(Film film, RenderPlan plan, string output, string format, LoudnessSpec loudness, string workDir, CancellationToken cancellationToken, Action<string>? log = null)
    {
        _ = Extension(format);
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".");
        var mix = Path.Combine(workDir, $"{Muninn.Core.Pipeline.OutputFiles.SafeName(film.Id)}.export-mix.wav");
        try
        {
            // «Separar sonido»: the scenes that ask for it get their stems first (cached ones cost nothing)
            if (Muninn.Core.Media.SoundStems.CacheRoot is { } stemRoot)
            {
                await Muninn.Core.Media.SoundStems.EnsureAsync(film.Tracks.Visual, stemRoot, Muninn.Core.Media.SoundSeparators.Default, log, null, cancellationToken).ConfigureAwait(false);
            }

            await AudioMixer.MixTwoPassAsync(film, plan, mix, loudness, cancellationToken, AudioMix.Full, log).ConfigureAwait(false);
            await ProcessRunner.RunCheckedAsync("ffmpeg", ConvertArgs(mix, output, format, film), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(mix))
            {
                File.Delete(mix);
            }
        }
    }
}
