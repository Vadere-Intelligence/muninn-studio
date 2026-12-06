using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Music;

/// <summary>
/// Finds the mood signals of photos: from the analysis cache when the film (or the library) already analysed them, otherwise a quick CLIP pass over
/// a sample (nothing else runs), remembered next to the cache so the film's own analysis later does not repeat it.
/// </summary>
public sealed class PhotoSignalLoader : IDisposable
{
    private readonly AnalysisCache _cache;
    private readonly string _sidecars;
    private ClipService? _clip;

    public PhotoSignalLoader(string aiCache)
    {
        _cache = new AnalysisCache(aiCache);
        _sidecars = Path.Combine(aiCache, "mood");
    }

    /// <summary>Evenly spaced picks (always the first and last) so a sample of a big folder covers all of it.</summary>
    public static List<T> Sample<T>(IReadOnlyList<T> items, int max)
    {
        if (items.Count <= max)
        {
            return items.ToList();
        }

        return Enumerable.Range(0, max).Select(i => items[(int)Math.Round(i * (items.Count - 1) / (double)(max - 1))]).ToList();
    }

    public List<(string Path, PhotoSignal Signal)> Load(IReadOnlyList<string> photos, CancellationToken ct = default)
    {
        var found = new List<(string Path, PhotoSignal? Signal, string Hash)>();
        foreach (var path in photos)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var hash = AnalysisCache.HashFile(path);
                var raw = _cache.TryGetPhoto(hash);
                if (raw is { Embedding.Length: > 0 })
                {
                    found.Add((path, new PhotoSignal(raw.Embedding, raw.TakenAtSource == TakenAtSources.Mtime ? null : raw.TakenAt, raw.Faces.Count(f => f.Score >= 0.7f)), hash));
                    continue;
                }

                var sidecar = ReadSidecar(hash);
                found.Add((path, sidecar is null ? null : new PhotoSignal(sidecar, DateOf(path), 0), hash));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a file that disappeared or cannot be read is simply not counted
            }
        }

        var missing = found.Where(f => f.Signal is null).ToList();
        if (missing.Count > 0 && ModelLocator.HasModel("clip_vit_l14_image.onnx") && ModelLocator.HasModel("aesthetic_l14.onnx"))
        {
            _clip ??= new ClipService(new OnnxRuntimeFactory(ComputeMode.Auto));
            var plane = 3 * ClipService.Size * ClipService.Size;
            const int batchSize = 8;
            for (var offset = 0; offset < missing.Count; offset += batchSize)
            {
                ct.ThrowIfCancellationRequested();
                var batch = new List<(string Path, string Hash, float[] Pixels)>();
                foreach (var m in missing.Skip(offset).Take(batchSize))
                {
                    try
                    {
                        var pixels = new float[plane];
                        ClipService.Preprocess(ImageLoader.Load(m.Path, 384), pixels);
                        batch.Add((m.Path, m.Hash, pixels));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
                    {
                        // damaged photo: left out
                    }
                }

                if (batch.Count == 0)
                {
                    continue;
                }

                var input = new float[batch.Count * plane];
                for (var i = 0; i < batch.Count; i++)
                {
                    Array.Copy(batch[i].Pixels, 0, input, i * plane, plane);
                }

                var (embeddings, _) = _clip.Encode(input, batch.Count);
                for (var i = 0; i < batch.Count; i++)
                {
                    WriteSidecar(batch[i].Hash, embeddings[i]);
                    var index = found.FindIndex(f => f.Path == batch[i].Path);
                    found[index] = (batch[i].Path, new PhotoSignal(embeddings[i], DateOf(batch[i].Path), 0), batch[i].Hash);
                }
            }
        }

        return found.Where(f => f.Signal is not null).Select(f => (f.Path, f.Signal!)).ToList();
    }

    private static DateTimeOffset? DateOf(string path)
    {
        try
        {
            var meta = MediaMetadata.ReadPhoto(path);
            return meta.TakenAtSource == TakenAtSources.Mtime ? null : meta.TakenAt;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private float[]? ReadSidecar(string hash)
    {
        var path = Path.Combine(_sidecars, hash + ".clip");
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        var v = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, v, 0, v.Length * 4);
        return v.Length > 0 ? v : null;
    }

    private void WriteSidecar(string hash, float[] embedding)
    {
        Directory.CreateDirectory(_sidecars);
        var bytes = new byte[embedding.Length * 4];
        Buffer.BlockCopy(embedding, 0, bytes, 0, bytes.Length);
        var path = Path.Combine(_sidecars, hash + ".clip");
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, true);
    }

    public void Dispose()
    {
        _clip?.Dispose();
    }
}
