using System.Text.Json;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Select;
using Muninn.Core.Photobook;

namespace Muninn.Analysis.Integration;

/// <summary>
/// What the photobook layout asks of the analysis: aesthetic score, sharpness, faces (YuNet) and the salient region, all from the analysis cache (photos that were
/// never analysed are analysed now, as <see cref="PhotoFocusService"/> does), and the main subject (ISNet) as a box when the model is installed.
/// </summary>
public static class PhotoPrintFacts
{
    /// <summary>The most photos whose subject is measured in one go: ISNet takes a second or so per photo on a CPU.</summary>
    public const int SubjectLimit = 160;

    public static IReadOnlyDictionary<string, PhotoFacts> Analyze(IReadOnlyList<string> paths, string aiCache, string? subjectCacheDir, Action<string, int, int>? progress = null, Action<string>? log = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, PhotoFacts>(StringComparer.Ordinal);
        var distinct = paths.Distinct(StringComparer.Ordinal).Where(File.Exists).ToList();
        progress?.Invoke("faces", 0, distinct.Count);
        // fills the cache (faces, focus, aesthetic) for the photos that are not in it yet
        PhotoFocusService.Analyze(distinct, aiCache, log, ct);
        var cache = new AnalysisCache(aiCache);
        // path + size + date → content hash: a plan or a change of format does not read every photo again
        var index = PhotoFocusService.HashIndex(aiCache);
        SubjectSegmenter? segmenter = null;
        var measured = 0;
        try
        {
            for (var i = 0; i < distinct.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var path = distinct[i];
                string hash;
                try
                {
                    hash = index?.GetOrCompute(path, AnalysisCache.HashFile) ?? AnalysisCache.HashFile(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                var raw = cache.TryGetPhoto(hash);
                var faces = raw?.Faces.Select(f => new BoxN(f.X, f.Y, f.W, f.H)).ToList() ?? new List<BoxN>();
                BoxN? focus = raw is { Focus: { W: > 0, H: > 0 } fr } && fr.Source != "center" ? new BoxN(fr.X, fr.Y, fr.W, fr.H) : null;
                BoxN? subject = null;
                if (faces.Count == 0 && measured < SubjectLimit && SubjectSegmenter.ModelInstalled)
                {
                    var (known, box) = ReadSubject(subjectCacheDir, hash);
                    subject = box;
                    if (!known)
                    {
                        try
                        {
                            progress?.Invoke("subjects", i, distinct.Count);
                            segmenter ??= new SubjectSegmenter();
                            var (plane, w, h) = segmenter.Segment(path, ct);
                            subject = SafeCrop.BoxOfMask(plane, w, h);
                            WriteSubject(subjectCacheDir, hash, subject);
                            measured++;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            log?.Invoke($"subject of {path} not measured: {ex.Message}");
                        }
                    }
                }

                result[path] = new PhotoFacts
                {
                    Aesthetic = raw is { Aesthetic: > 0 } ? raw.Aesthetic : null,
                    Sharpness = raw?.Sharpness,
                    Favourite = raw?.Favourite ?? false,
                    Faces = faces,
                    Focus = focus,
                    Subject = subject,
                    Width = raw?.Width ?? 0,
                    Height = raw?.Height ?? 0,
                };
            }
        }
        finally
        {
            segmenter?.Dispose();
            PhotoFocusService.SaveQuietly(index);
        }

        progress?.Invoke("faces", distinct.Count, distinct.Count);
        return result;
    }

    /// <summary>The subject measured before: <c>Known</c> is true when the photo was measured, even if no subject was found (an empty list on disk).</summary>
    private static (bool Known, BoxN? Box) ReadSubject(string? dir, string hash)
    {
        if (dir is null)
        {
            return (false, null);
        }

        var file = Path.Combine(dir, hash + ".subject.json");
        try
        {
            if (!File.Exists(file))
            {
                return (false, null);
            }

            var values = JsonSerializer.Deserialize<double[]>(File.ReadAllText(file));
            return values is { Length: 4 } ? (true, new BoxN(values[0], values[1], values[2], values[3])) : (values is { Length: 0 }, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return (false, null);
        }
    }

    private static void WriteSubject(string? dir, string hash, BoxN? box)
    {
        if (dir is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(dir);
            // no subject found is remembered too (an empty list), so the photo is not segmented again on every plan
            File.WriteAllText(Path.Combine(dir, hash + ".subject.json"), JsonSerializer.Serialize(box is null ? Array.Empty<double>() : new[] { box.X, box.Y, box.W, box.H }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // measured again next time
        }
    }
}
