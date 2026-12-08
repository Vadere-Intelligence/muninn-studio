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
    public static IReadOnlyDictionary<string, PhotoInsight> Analyze(IReadOnlyList<string> photos, string? aiCache, Action<string>? log = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, PhotoInsight>(StringComparer.Ordinal);
        if (photos.Count == 0)
        {
            return result;
        }

        var cache = new AnalysisCache(aiCache);
        var index = HashIndex(aiCache);
        PhotoAnalyzer? analyzer = null;
        try
        {
            var pending = new List<(string Path, string Hash)>();
            foreach (var path in photos)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var hash = index?.GetOrCompute(path, AnalysisCache.HashFile) ?? AnalysisCache.HashFile(path);
                    if (cache.TryGetPhoto(hash) is { } hit)
                    {
                        result[path] = ToInsight(path, hit);
                    }
                    else
                    {
                        pending.Add((path, hash));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log?.Invoke($"focus analysis skipped {path}: {ex.Message}");
                }
            }

            if (pending.Count > 0)
            {
                analyzer = new PhotoAnalyzer(new OnnxRuntimeFactory(ComputeMode.Auto));
                var prepared = new List<PhotoAnalyzer.Prepared>();
                foreach (var (path, hash) in pending)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        prepared.Add(analyzer.Prepare(path, hash));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        log?.Invoke($"focus analysis failed for {path}: {ex.Message}");
                    }
                }

                for (var i = 0; i < prepared.Count; i += 16)
                {
                    var batch = prepared.Skip(i).Take(16).ToList();
                    analyzer.Encode(batch);
                    foreach (var p in batch)
                    {
                        cache.PutPhoto(p.Raw);
                        result[p.Path] = ToInsight(p.Path, p.Raw);
                    }
                }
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
            SaveQuietly(index);
        }

        return result;
    }

    private static PhotoInsight ToInsight(string path, PhotoRaw raw)
    {
        var focus = raw.Focus.W > 0 && raw.Focus.H > 0 ? new FocusBox(raw.Focus.X, raw.Focus.Y, raw.Focus.W, raw.Focus.H, raw.Focus.Source) : null;
        var faces = raw.Faces.Select(f => new FocusBox(f.X, f.Y, f.W, f.H, FocusBox.SourceFaces)).ToList();
        return new PhotoInsight(path, 1.0, true, Array.Empty<string>(), Array.Empty<string>(), raw.Faces.Count, focus, false, null, faces, raw.Embedding);
    }
}
