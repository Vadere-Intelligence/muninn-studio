using System.Collections.Concurrent;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;

namespace Muninn.Analysis.Integration;

/// <summary>
/// Face / saliency analysis of a few photos added by hand, so they get the same smart Ken Burns as the director's photos.
/// Results share the analysis cache (by file hash): a photo that was analysed before costs nothing.
/// </summary>
public static class PhotoFocusService
{
    /// <summary>The index of content hashes by path, size and date (shared with the other analyses), or null when the cache folder cannot be made.</summary>
    public static FileHashIndex? HashIndex(string? aiCache)
    {
        try
        {
            var dir = aiCache ?? AnalysisCache.DefaultDirectory();
            Directory.CreateDirectory(dir);
            return new FileHashIndex(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Saves the index; a failure only means the hashes are worked out again next time.</summary>
    public static void SaveQuietly(FileHashIndex? index)
    {
        try
        {
            index?.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // worked out again next time
        }
    }

    /// <summary>Analyses the photos (cache first) and returns an insight with the focus region and faces per path. Photos that fail to load are left out.</summary>
    /// <param name="progress">Photos done, photos in all and the one just finished. Called from several threads.</param>
    /// <param name="framingOnly">
    /// True when only the focus and the faces are used: the CLIP model, which is nearly all of the time without a CUDA card, is left out and the insight has no
    /// <see cref="PhotoInsight.Embedding"/> unless the photo was analysed before.
    /// </param>
    /// <param name="gentle">True for work done while the person keeps editing: a quarter of the cores instead of nearly all.</param>
    public static IReadOnlyDictionary<string, PhotoInsight> Analyze(IReadOnlyList<string> photos, string? aiCache, Action<string>? log = null, CancellationToken ct = default, Action<int, int, string?>? progress = null, bool framingOnly = false, bool gentle = false)
    {
        var result = new Dictionary<string, PhotoInsight>(StringComparer.Ordinal);
        var gentleThreads = Math.Max(1, Environment.ProcessorCount / 4);
        var parallelism = gentle ? gentleThreads : PhotoStage.DefaultParallelism;
        if (photos.Count == 0)
        {
            return result;
        }

        var cache = new AnalysisCache(aiCache);
        var index = HashIndex(aiCache);
        PhotoAnalyzer? analyzer = null;
        Lazy<PhotoAnalyzer>? framing = null;
        try
        {
            // Reading, hashing and parsing the cached analyses is work for all cores: thousands of photos are gigabytes of reading.
            var done = 0;
            void Report(int more, string? current)
            {
                progress?.Invoke(Interlocked.Add(ref done, more), photos.Count, current);
            }

            progress?.Invoke(0, photos.Count, null);
            // Without the analysis models a photo keeps a random move, whether or not CLIP takes part in the work: those photos go to the full stage, which says so.
            framing = framingOnly && ClipService.ModelsInstalled ? new Lazy<PhotoAnalyzer>(() => new PhotoAnalyzer(new OnnxRuntimeFactory(ComputeMode.Auto), framingOnly: true)) : null;
            var hashes = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var hits = new ConcurrentDictionary<string, PhotoInsight>(StringComparer.Ordinal);
            Parallel.ForEach(photos, new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct }, path =>
            {
                try
                {
                    var hash = index?.GetOrCompute(path, AnalysisCache.HashFile) ?? AnalysisCache.HashFile(path);
                    if ((framingOnly ? cache.TryGetFraming(hash) : cache.TryGetPhoto(hash)) is { } hit)
                    {
                        hits[path] = ToInsight(path, hit);
                        Report(1, path);
                    }
                    else if (framing is not null)
                    {
                        // Straight after hashing it: the file is still in the system's memory, and the progress moves from the first photo.
                        var raw = framing.Value.Prepare(path, hash).Raw;
                        cache.PutFraming(raw);
                        hits[path] = ToInsight(path, raw);
                        Report(1, path);
                    }
                    else
                    {
                        hashes[path] = hash;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException && (framing is not null || ex is IOException or UnauthorizedAccessException))
                {
                    log?.Invoke($"focus analysis skipped {path}: {ex.Message}");
                    Report(1, path);
                }
            });
            foreach (var (path, hit) in hits)
            {
                result[path] = hit;
            }

            var pending = photos.Where(hashes.ContainsKey).ToList();
            if (pending.Count > 0)
            {
                // The same bounded stage as the automatic film: decoded photos wait in a short queue, never all of them in memory.
                analyzer = new PhotoAnalyzer(new OnnxRuntimeFactory(ComputeMode.Auto), clipThreads: gentle ? gentleThreads : 0);
                PhotoStage.Run(
                    pending,
                    path => analyzer.Prepare(path, hashes[path]),
                    (path, ex) =>
                    {
                        log?.Invoke($"focus analysis failed for {path}: {ex.Message}");
                        Report(1, path);
                    },
                    batch =>
                    {
                        analyzer.Encode(batch);
                        foreach (var p in batch)
                        {
                            cache.PutPhoto(p.Raw);
                            result[p.Path] = ToInsight(p.Path, p.Raw);
                        }

                        Report(batch.Count, batch[^1].Path);
                    },
                    parallelism,
                    PhotoStage.DefaultBatch,
                    ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The models are optional: without them the photo keeps a random move.
            log?.Invoke($"focus analysis unavailable: {ex.Message}");
        }
        finally
        {
            analyzer?.Dispose();
            if (framing is { IsValueCreated: true })
            {
                framing.Value.Dispose();
            }

            SaveQuietly(index);
        }

        return result;
    }

    private static PhotoInsight ToInsight(string path, PhotoRaw raw)
    {
        var focus = raw.Focus.W > 0 && raw.Focus.H > 0 ? new FocusBox(raw.Focus.X, raw.Focus.Y, raw.Focus.W, raw.Focus.H, raw.Focus.Source) : null;
        var faces = raw.Faces.Select(f => new FocusBox(f.X, f.Y, f.W, f.H, FocusBox.SourceFaces)).ToList();
        return new PhotoInsight(path, 1.0, true, Array.Empty<string>(), Array.Empty<string>(), raw.Faces.Count, focus, false, null, faces, raw.Embedding.Length > 0 ? raw.Embedding : null);
    }
}
