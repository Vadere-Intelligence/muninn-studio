using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Core.Media;

/// <summary>What a separation run took.</summary>
public sealed record SoundSeparationOutcome(double AudioSeconds, double Seconds, string Device);

/// <summary>Splits a stretch of a file's sound into voices, music and noise (implemented in Muninn.Analysis with HTDemucs; Core only knows the contract).</summary>
public interface ISoundSeparator
{
    /// <summary>True when the model is installed.</summary>
    bool Available { get; }

    /// <summary>Where the work runs, for the log and the hint in the app («CUDA (ONNX Runtime GPU)» or «CPU»).</summary>
    string DeviceDescription { get; }

    /// <summary>Writes <c>voices.wav</c>, <c>music.wav</c> and <c>noise.wav</c> (stereo, 44.1 kHz, same length) for the seconds <paramref name="start"/> to <paramref name="end"/> of the file's first audio stream into <paramref name="outputDir"/>. Progress is 0..1.</summary>
    Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct);

    /// <summary>A separator that runs on the processor, to retry once when the graphics card failed; null when there is none (or this one already runs there).</summary>
    ISoundSeparator? CpuFallback => null;

    /// <summary>Gives back what the model holds (graphics memory) once an export has made its stems.</summary>
    void Release()
    {
    }
}

/// <summary>Process-wide default separator, registered like the photo colouriser.</summary>
public static class SoundSeparators
{
    public static ISoundSeparator? Default { get; set; }
}

/// <summary>The three stems of a stretch of a source: the stretch they cover, in source seconds.</summary>
public sealed record SoundStemSet(string Voices, string Music, string Noise, double Start, double End);

/// <summary>
/// Where the stems of «Separar sonido» live and how a scene finds them. The separation runs once per source file and range and is cached by the file's
/// content fingerprint and the model version (<see cref="SoundSeparationSettings.Version"/>); the preview, the export, the disc and the CLI read the same
/// files, so they match. A scene whose stems are not there yet plays its sound as filmed.
/// </summary>
public static class SoundStems
{
    public const string VoicesFile = "voices.wav";
    public const string MusicFile = "music.wav";
    public const string NoiseFile = "noise.wav";

    private const double Tolerance = 0.06;
    private const double MergeGap = 1.0;

    /// <summary>One separation at a time (the model fills the graphics card): the app's request and an export that asks for the same stretch never run it twice, the second finds the cache.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The cache folder the mixer looks in (the server and the CLI set it once; null = the mixer never reads stems, as in a plain unit test).</summary>
    public static string? CacheRoot { get; set; }

    /// <summary>True when the scene's own sound is to be processed: a video with sound that plays it, and levels that are not 1 / 1 / 1.</summary>
    public static bool Wants(Clip clip)
    {
        return clip.Kind == ClipKind.Video
            && clip.HasAudio
            && clip.Volume > 0
            && clip.Separation is { IsIdentity: false }
            && File.Exists(clip.Source)
            && VideoFx.AudioFilter(clip) is not null;
    }

    /// <summary>The seconds of the source the scene plays, snapped outwards to a tenth so a small trim reuses the same stems.</summary>
    public static (double Start, double End) RequiredRange(Clip clip)
    {
        var start = Math.Max(0, clip.In);
        var end = clip.In + (clip.Duration * VideoFx.SpeedOf(clip));
        return (Math.Floor(start * 10) / 10, Math.Ceiling(end * 10) / 10);
    }

    /// <summary>Hash of what identifies the file's content: its size and three blocks of it (start, middle, end). Not the path, so a moved or copied file hits the same stems.</summary>
    public static string Fingerprint(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var length = stream.Length;
        hash.AppendData(Encoding.ASCII.GetBytes(length.ToString(CultureInfo.InvariantCulture)));
        var block = new byte[1 << 20];
        foreach (var offset in new[] { 0L, Math.Max(0, (length / 2) - (block.Length / 2)), Math.Max(0, length - block.Length) }.Distinct())
        {
            stream.Seek(offset, SeekOrigin.Begin);
            var read = stream.Read(block, 0, block.Length);
            hash.AppendData(block, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()[..20];
    }

    /// <summary>The folder of a source's stems for the current model version.</summary>
    public static string SourceDirectory(string cacheDir, string source)
    {
        return Path.Combine(cacheDir, "sound-separation", $"{Fingerprint(source)}-{SoundSeparationSettings.Version}");
    }

    public static string RangeDirectory(string sourceDirectory, double start, double end)
    {
        return Path.Combine(sourceDirectory, $"{Ms(start)}-{Ms(end)}");
    }

    /// <summary>The cached stems that cover what the scene plays, or null.</summary>
    public static SoundStemSet? Find(Clip clip, string cacheDir)
    {
        if (!Wants(clip))
        {
            return null;
        }

        var (start, end) = RequiredRange(clip);
        return FindRange(SourceDirectory(cacheDir, clip.Source), start, end);
    }

    public static SoundStemSet? FindRange(string sourceDirectory, double start, double end)
    {
        if (!Directory.Exists(sourceDirectory))
        {
            return null;
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDirectory))
        {
            var parts = Path.GetFileName(dir).Split('-');
            if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a) || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b))
            {
                continue;
            }

            var from = a / 1000.0;
            var to = b / 1000.0;
            if (from > start + Tolerance || to < end - Tolerance)
            {
                continue;
            }

            var set = new SoundStemSet(Path.Combine(dir, VoicesFile), Path.Combine(dir, MusicFile), Path.Combine(dir, NoiseFile), from, to);
            if (File.Exists(set.Voices) && File.Exists(set.Music) && File.Exists(set.Noise))
            {
                return set;
            }
        }

        return null;
    }

    /// <summary>The stretches of the film's scenes that still have to be separated, merged per source (close or overlapping ones become one run).</summary>
    public static List<(string Source, double Start, double End)> Missing(IEnumerable<Clip> clips, string cacheDir)
    {
        var result = new List<(string, double, double)>();
        foreach (var group in clips.Where(Wants).Where(c => Find(c, cacheDir) is null).GroupBy(c => Path.GetFullPath(c.Source)))
        {
            var ranges = group.Select(RequiredRange).OrderBy(r => r.Start).ToList();
            var (s, e) = ranges[0];
            foreach (var r in ranges.Skip(1))
            {
                if (r.Start <= e + MergeGap)
                {
                    e = Math.Max(e, r.End);
                }
                else
                {
                    result.Add((group.Key, s, e));
                    (s, e) = r;
                }
            }

            result.Add((group.Key, s, e));
        }

        return result;
    }

    /// <summary>Separates what the clips need and the cache does not have yet. No separator or no model: nothing is done and those scenes play as filmed. Returns how many runs were made.</summary>
    public static async Task<int> EnsureAsync(IEnumerable<Clip> clips, string cacheDir, ISoundSeparator? separator, Action<string>? log, Action<double>? progress, CancellationToken ct)
    {
        var missing = Missing(clips, cacheDir);
        if (missing.Count == 0)
        {
            return 0;
        }

        if (separator is not { Available: true })
        {
            log?.Invoke("sound separation: the model is not installed, the scenes keep their sound as filmed");
            return 0;
        }

        var made = 0;
        try
        {
            for (var i = 0; i < missing.Count; i++)
            {
                var (source, start, end) = missing[i];
                var done = i;
                var lastPercent = -1;
                void Report(double f)
                {
                    progress?.Invoke((done + f) / missing.Count);
                    var percent = (int)(f * 10) * 10;
                    if (log is not null && percent != lastPercent)
                    {
                        lastPercent = percent;
                        log($"sound separation {i + 1}/{missing.Count}: {percent} %");
                    }
                }

                try
                {
                    await SeparateWithFallbackAsync(source, start, end, cacheDir, separator, Report, log, ct).ConfigureAwait(false);
                    made++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The scenes of this stretch keep their sound as filmed (what the preview plays while stems are missing); the export goes on.
                    log?.Invoke(Loc.T("core.sound.separationFailed", ("file", Path.GetFileName(source)), ("error", ex.Message.Split('\n')[0])));
                }
            }
        }
        finally
        {
            separator.Release();
        }

        return made;
    }

    /// <summary>One separation; after a failure on the graphics card it is tried once more on the processor when the separator offers that.</summary>
    private static async Task SeparateWithFallbackAsync(string source, double start, double end, string cacheDir, ISoundSeparator separator, Action<double>? progress, Action<string>? log, CancellationToken ct)
    {
        try
        {
            await SeparateRangeAsync(source, start, end, cacheDir, separator, progress, log, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && separator.CpuFallback is { } cpu)
        {
            log?.Invoke($"sound separation failed on {separator.DeviceDescription} ({ex.Message.Split('\n')[0]}); trying again on the processor");
            await SeparateRangeAsync(source, start, end, cacheDir, cpu, progress, log, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Runs one separation into the cache (nothing when it is already there). Returns null when the stems were cached.</summary>
    public static async Task<SoundSeparationOutcome?> SeparateRangeAsync(string source, double start, double end, string cacheDir, ISoundSeparator separator, Action<double>? progress, Action<string>? log, CancellationToken ct)
    {
        var sourceDir = SourceDirectory(cacheDir, source);
        if (FindRange(sourceDir, start, end) is not null)
        {
            return null;
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (FindRange(sourceDir, start, end) is not null)
            {
                return null;
            }

            var final = RangeDirectory(sourceDir, start, end);
            var partial = final + ".part-" + Guid.NewGuid().ToString("N")[..8];
            Directory.CreateDirectory(partial);
            try
            {
                log?.Invoke($"separating the sound of {Path.GetFileName(source)} ({start:0.#}s to {end:0.#}s)");
                var outcome = await separator.SeparateAsync(source, start, end, partial, progress, ct).ConfigureAwait(false);
                log?.Invoke($"sound separated: {outcome.AudioSeconds:0.#} s of sound in {outcome.Seconds:0.#} s on {outcome.Device}");
                if (Directory.Exists(final))
                {
                    Directory.Delete(final, true);
                }

                Directory.Move(partial, final);
                RemoveSuperseded(sourceDir, final, start, end);
                return outcome;
            }
            finally
            {
                if (Directory.Exists(partial))
                {
                    Directory.Delete(partial, true);
                }
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Deletes the range folders of a source that the newly made one covers completely (a widened trim leaves its narrower predecessors behind).</summary>
    internal static void RemoveSuperseded(string sourceDirectory, string keep, double start, double end)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(sourceDirectory))
            {
                if (string.Equals(dir, keep, StringComparison.Ordinal) || !TryRange(dir, out var from, out var to))
                {
                    continue;
                }

                if (from >= start - Tolerance && to <= end + Tolerance)
                {
                    Directory.Delete(dir, true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: an old folder in use stays until the next run
        }
    }

    private static bool TryRange(string dir, out double from, out double to)
    {
        from = 0;
        to = 0;
        var parts = Path.GetFileName(dir).Split('-');
        if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a) || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        from = a / 1000.0;
        to = b / 1000.0;
        return true;
    }

    /// <summary>Removes the half-written <c>*.part-*</c> folders a killed run left in the stem cache (older than <paramref name="olderThan"/>, so another window's run is safe).</summary>
    public static void SweepStaleParts(string cacheDir, TimeSpan olderThan)
    {
        try
        {
            var root = Path.Combine(cacheDir, "sound-separation");
            if (!Directory.Exists(root))
            {
                return;
            }

            var limit = DateTime.UtcNow - olderThan;
            foreach (var dir in Directory.EnumerateDirectories(root).SelectMany(d => Directory.EnumerateDirectories(d, "*.part-*")).Where(d => Directory.GetLastWriteTimeUtc(d) < limit).ToList())
            {
                Directory.Delete(dir, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the next start tries again
        }
    }

    private static string Ms(double seconds)
    {
        return ((long)Math.Round(seconds * 1000)).ToString(CultureInfo.InvariantCulture);
    }
}
