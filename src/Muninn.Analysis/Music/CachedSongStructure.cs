using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Video;
using Muninn.Core.Beats;

namespace Muninn.Analysis.Music;

/// <summary>
/// Sections of a song (<see cref="SongStructureAnalyzer"/>), cached by the content hash of the audio and a fingerprint of the beat grid they were cut on
/// (<c>&lt;cache&gt;/structure/&lt;hash&gt;.&lt;beats&gt;.v1.structure.json</c>), so a song is listened to once. Needs only ffmpeg; no model.
/// </summary>
public static class CachedSongStructure
{
    private const int SampleRate = 22050;

    /// <summary>Longest stretch of a song that is listened to, in seconds (the sections of the rest are not known).</summary>
    private const double MaxSeconds = 20 * 60;

    /// <summary>The structure of the song, or null when it cannot be worked out (unreadable audio): the film then follows only the beat.</summary>
    public static SongStructure? Get(string file, Muninn.Core.Beats.BeatAnalysis beats, string? cacheDirectory, Action<string>? log, CancellationToken ct = default)
    {
        try
        {
            var directory = Path.Combine(cacheDirectory ?? AnalysisCache.DefaultDirectory(), "structure");
            Directory.CreateDirectory(directory);
            var cached = Path.Combine(directory, $"{AnalysisCache.HashFile(file)}.{BeatsKey(beats)}.v{SongStructure.CurrentVersion}.structure.json");
            if (File.Exists(cached))
            {
                try
                {
                    var hit = JsonSerializer.Deserialize<SongStructure>(File.ReadAllBytes(cached), Muninn.Analysis.Contract.AnalysisJson.Compact);
                    if (hit is { Sections.Count: > 0 } && hit.Version == SongStructure.CurrentVersion)
                    {
                        return hit;
                    }
                }
                catch (JsonException)
                {
                }
            }

            log?.Invoke($"structure of {Path.GetFileName(file)}");
            var audio = Ffmpeg.ReadAudio(file, SampleRate, MaxSeconds, ct);
            if (audio.Length < SampleRate)
            {
                return null;
            }

            var result = SongStructureAnalyzer.Analyze(audio, SampleRate, beats);
            var tmp = Muninn.Core.Processing.CacheFile.TempPath(cached);
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(result, Muninn.Analysis.Contract.AnalysisJson.Compact));
            File.Move(tmp, cached, true);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.Invoke($"no structure for {Path.GetFileName(file)} ({ex.Message.Split('\n')[0]}); the cuts follow only the beat");
            return null;
        }
    }

    /// <summary>Short fingerprint of the bars the sections are cut on, so another beat analysis of the same file (a hand-made one) does not reuse them.</summary>
    internal static string BeatsKey(Muninn.Core.Beats.BeatAnalysis beats)
    {
        var text = new StringBuilder();
        text.Append(beats.Bpm.ToString("0.##", CultureInfo.InvariantCulture));
        foreach (var d in beats.EffectiveDownbeats())
        {
            text.Append('|').Append(d.ToString("0.##", CultureInfo.InvariantCulture));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..10].ToLowerInvariant();
    }
}
