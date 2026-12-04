using System.Text.Json;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Captioning;

/// <summary>What the analysis says about one photo for naming it: Spanish tag names, number of faces and the English description.</summary>
public sealed record PhotoLook(IReadOnlyList<string> Tags, int Faces, string? Caption);

/// <summary>
/// Gathers the signals of photos for the title suggester. Tags and faces come from the analysis cache (the photo is analysed first when it is
/// not there); the description comes from Florence-2 when the model is installed and is cached next to the analysis by file hash, so a photo is
/// described once. Without the model the description is simply missing and the suggestions use the tags.
/// </summary>
public static class PhotoDescriber
{
    public const string ModelName = "florence2-base";

    private sealed record CaptionFile(string Model, string Caption);

    public static IReadOnlyDictionary<string, PhotoLook> Describe(IReadOnlyList<string> paths, string? aiCache, bool captions, Action<string>? log = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, PhotoLook>(StringComparer.Ordinal);
        if (paths.Count == 0)
        {
            return result;
        }

        PhotoFocusService.Analyze(paths, aiCache, log, ct);
        var cache = new AnalysisCache(aiCache);
        TagClassifier? classifier = null;
        try
        {
            classifier = new TagClassifier();
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException)
        {
            log?.Invoke("tags unavailable: " + ex.Message);
        }

        FlorenceCaptioner? captioner = null;
        var captionerTried = false;
        try
        {
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var hash = AnalysisCache.HashFile(path);
                    var raw = cache.TryGetPhoto(hash);
                    var tags = raw is { Embedding.Length: > 0 } && classifier is not null
                        ? classifier.Classify(raw.Embedding, 5).Where(t => !Selection.IsExcludeTag(t.Label)).Select(t => t.LabelEs ?? t.Label).ToList()
                        : new List<string>();
                    string? caption = ReadCaption(cache.Directory_, hash);
                    if (caption is null && captions && FlorenceCaptioner.Available)
                    {
                        if (!captionerTried)
                        {
                            captionerTried = true;
                            captioner = TryCreate(log);
                        }

                        if (captioner is not null)
                        {
                            caption = captioner.Caption(ImageLoader.Load(path, FlorenceCaptioner.ImageSize));
                            WriteCaption(cache.Directory_, hash, caption);
                        }
                    }

                    result[path] = new PhotoLook(tags, raw?.Faces.Count ?? 0, string.IsNullOrWhiteSpace(caption) ? null : caption);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    log?.Invoke($"description skipped {path}: {ex.Message}");
                }
            }
        }
        finally
        {
            captioner?.Dispose();
        }

        return result;
    }

    private static FlorenceCaptioner? TryCreate(Action<string>? log)
    {
        try
        {
            return new FlorenceCaptioner(new OnnxRuntimeFactory(ComputeMode.Auto));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.Invoke("captioning model unavailable: " + ex.Message);
            return null;
        }
    }

    private static string CaptionPath(string directory, string hash)
    {
        return Path.Combine(directory, hash + ".caption.json");
    }

    internal static string? ReadCaption(string directory, string hash)
    {
        var file = CaptionPath(directory, hash);
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var entry = JsonSerializer.Deserialize<CaptionFile>(File.ReadAllText(file));
            return entry?.Model == ModelName ? entry.Caption : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void WriteCaption(string directory, string hash, string caption)
    {
        var file = CaptionPath(directory, hash);
        var tmp = $"{file}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new CaptionFile(ModelName, caption)));
        File.Move(tmp, file, true);
    }
}
