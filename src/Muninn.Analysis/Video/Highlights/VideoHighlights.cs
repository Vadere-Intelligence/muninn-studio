using System.Text.Json;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Video.Highlights;

/// <summary>What <see cref="VideoHighlights.Analyze"/> found.</summary>
public sealed class HighlightResult
{
    public double Duration { get; init; }

    /// <summary>Score of every second of the video, 0..1.</summary>
    public double[] Scores { get; init; } = Array.Empty<double>();

    public IReadOnlyList<HighlightSegment> Segments { get; init; } = Array.Empty<HighlightSegment>();

    /// <summary>The best moment for a still picture, seconds into the video.</summary>
    public double BestFrame { get; init; }

    /// <summary>The measures came from the cache.</summary>
    public bool Cached { get; init; }

    public bool HasAesthetic { get; init; }

    public bool HasFaces { get; init; }

    public bool HasAudio { get; init; }

    public bool HasSpeech { get; init; }
}

/// <summary>
/// «Mejores momentos»: the entry points. The measures of a video are cached by the hash of the file (next to the other analyses), so the first call costs
/// a pass over the video and every later one, with any target length, only a few milliseconds.
/// </summary>
public static class VideoHighlights
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Measures of a video: from the cache or read now.</summary>
    public static (HighlightSignals Signals, bool Cached) Signals(string path, string? aiCache, Action<string>? log = null, CancellationToken ct = default)
    {
        var dir = aiCache ?? AnalysisCache.DefaultDirectory();
        Directory.CreateDirectory(dir);
        var index = new FileHashIndex(dir);
        var hash = index.GetOrCompute(path, AnalysisCache.HashVideo);
        index.Save();
        var cache = new HighlightCache(dir);
        if (cache.TryGet(hash) is { } hit)
        {
            return (hit, true);
        }

        OneAtATime.Wait(ct);
        try
        {
            // another call may have measured the same file while this one waited
            if (cache.TryGet(hash) is { } again)
            {
                return (again, true);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var signals = new HighlightAnalyzer { Log = log }.Analyze(path, ct);
            cache.Put(hash, signals);
            log?.Invoke($"highlights {Path.GetFileName(path)} ({signals.Duration:0.#} s): {watch.Elapsed.TotalSeconds:0.0} s");
            return (signals, false);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    public static HighlightResult Analyze(string path, string? aiCache, HighlightOptions? options = null, Action<string>? log = null, CancellationToken ct = default)
    {
        var (signals, cached) = Signals(path, aiCache, log, ct);
        return Choose(signals, options ?? new HighlightOptions(), cached);
    }

    /// <summary>Scores and chooses from measures already in hand (no video is read).</summary>
    public static HighlightResult Choose(HighlightSignals signals, HighlightOptions options, bool cached = false)
    {
        var scores = HighlightScorer.Score(signals);
        return new HighlightResult
        {
            Duration = signals.Duration,
            Scores = scores.Score.Select(s => Math.Round(s, 3)).ToArray(),
            Segments = HighlightSelector.Select(signals, scores, options),
            BestFrame = HighlightScorer.BestFrame(signals),
            Cached = cached,
            HasAesthetic = signals.HasAesthetic,
            HasFaces = signals.HasFaces,
            HasAudio = signals.HasAudio,
            HasSpeech = signals.HasSpeech,
        };
    }

    /// <summary>The best still of a video, in seconds into it: sharp, well lit, pleasant, with a face when there is one. For covers and photobook pages.</summary>
    public static double BestFrame(string path, string? aiCache = null, CancellationToken ct = default)
    {
        return HighlightScorer.BestFrame(Signals(path, aiCache, null, ct).Signals);
    }

    /// <summary>The measures of a video when they are already cached; null otherwise (nothing is decoded).</summary>
    public static HighlightSignals? CachedSignals(string path, string? aiCache)
    {
        var dir = aiCache ?? AnalysisCache.DefaultDirectory();
        if (!Directory.Exists(dir))
        {
            return null;
        }

        var index = new FileHashIndex(dir);
        var hash = index.GetOrCompute(path, AnalysisCache.HashVideo);
        index.Save();
        return new HighlightCache(dir).TryGet(hash);
    }

    /// <summary>
    /// The best still inside a part of a video (seconds <paramref name="from"/> to <paramref name="to"/>), from the cached measures only: null when the video
    /// was never measured or no measure falls inside. A full analysis is minutes for a long video and would mostly pick a moment outside the part used.
    /// </summary>
    public static double? CachedBestFrame(string path, string? aiCache, double from, double to)
    {
        return CachedSignals(path, aiCache) is { } signals ? HighlightScorer.BestFrame(signals, from, to) : null;
    }
}

/// <summary>One JSON file per video (by content hash) next to the other analyses.</summary>
public sealed class HighlightCache
{
    private readonly string _dir;

    public HighlightCache(string dir)
    {
        _dir = dir;
    }

    private string FileOf(string hash) => Path.Combine(_dir, hash + ".highlights.json");

    public HighlightSignals? TryGet(string hash)
    {
        var path = FileOf(hash);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var signals = JsonSerializer.Deserialize<HighlightSignals>(File.ReadAllBytes(path), AnalysisJson.Compact);
            return signals is { Schema: HighlightSignals.CurrentSchema } ? signals : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // damaged, or held for a moment by a scanner: a cache miss, never a failed analysis
            return null;
        }
    }

    public void Put(string hash, HighlightSignals signals)
    {
        var path = FileOf(hash);
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(signals, AnalysisJson.Compact));
        File.Move(tmp, path, true);
    }
}
