using System.Text.Json;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Music;
using Muninn.Analysis.Pipeline;
using Muninn.Core.Directing;

namespace Muninn.Analysis.Integration;

/// <summary>Maps the analysis documents to the neutral records the director in Muninn.Core understands.</summary>
public static class DirectorBridge
{
    public static DirectorInsights ToInsights(AnalysisDocument doc)
    {
        var photos = doc.Photos.Select(p => new PhotoInsight(
            Path.GetFullPath(p.Path),
            p.Quality,
            p.Include,
            p.Reasons.ToList(),
            p.Faces.Select(f => f.PersonId).Where(id => id is not null).Select(id => id!).Distinct(StringComparer.Ordinal).OrderBy(id => id.Length).ThenBy(id => id, StringComparer.Ordinal).ToList(),
            p.Faces.Count,
            p.FocusRegion is { } r ? new FocusBox(r.X, r.Y, r.W, r.H, r.Source) : null,
            p.Reasons.Any(reason => reason.StartsWith("excluded: looks like", StringComparison.Ordinal)),
            p.DuplicateGroupId,
            p.Faces.Select(f => new FocusBox(f.Box.X, f.Box.Y, f.Box.W, f.Box.H, FocusBox.SourceFaces)).ToList(),
            p.Embedding)).ToList();

        var videos = doc.Videos.Select(v => new VideoInsight(
            Path.GetFullPath(v.Path),
            v.Segments.Select(s => new VideoSegmentInsight(s.Start, s.End, s.Score, s.Reasons.ToList())).ToList(),
            v.HasSpeech.Select(s => new SpeechRange(s.Start, s.End)).ToList())).ToList();

        var pathById = doc.Photos.ToDictionary(p => p.Id, p => Path.GetFullPath(p.Path));
        foreach (var v in doc.Videos)
        {
            pathById[v.Id] = Path.GetFullPath(v.Path);
        }

        var chapters = doc.SuggestedChapters
            .Select(c => new ChapterInsight(c.Title, c.MediaIds.Where(pathById.ContainsKey).Select(id => pathById[id]).ToList()))
            .ToList();

        // Spanish names by tag id (videos only store ids), then one ChapterMeta per photo/video.
        var spanish = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tag in doc.Photos.SelectMany(p => p.Tags).Where(t => !string.IsNullOrEmpty(t.LabelEs)))
        {
            spanish[tag.Label] = tag.LabelEs!;
        }

        var meta = doc.Photos
            .Select(p => new ChapterMeta(
                Path.GetFullPath(p.Path),
                p.TakenAtSource == Pipeline.TakenAtSources.Mtime ? null : p.TakenAt,
                p.Tags.Where(t => !Pipeline.Selection.IsExcludeTag(t.Label)).OrderByDescending(t => t.Score).ThenBy(t => t.Label, StringComparer.Ordinal).Select(t => t.LabelEs ?? t.Label).ToList(),
                ToPlaceInfo(p.Place), p.Gps?.Lat, p.Gps?.Lon))
            .Concat(doc.Videos.Select(v => new ChapterMeta(
                Path.GetFullPath(v.Path),
                v.TakenAtSource == Pipeline.TakenAtSources.Mtime ? null : v.TakenAt,
                v.Tags.Where(t => !Pipeline.Selection.IsExcludeTag(t)).Select(t => spanish.GetValueOrDefault(t, t)).ToList(),
                ToPlaceInfo(v.Place), v.Gps?.Lat, v.Gps?.Lon)))
            .ToList();
        return new DirectorInsights(photos, videos, chapters, meta);
    }

    private static PlaceInfo? ToPlaceInfo(PlaceDto? place)
    {
        return place is null || string.IsNullOrWhiteSpace(place.Name) ? null : new PlaceInfo(place.Name, place.Region, place.Country);
    }

    public static Core.Beats.BeatAnalysis ToCore(Contract.BeatAnalysis b)
    {
        return new Core.Beats.BeatAnalysis
        {
            File = b.File,
            Duration = b.Duration,
            Bpm = b.Bpm,
            Beats = b.Beats.ToArray(),
            Downbeats = b.Downbeats.ToArray(),
            Energy = b.Energy.Select(e => new Core.Beats.EnergyPoint(e.T, e.V)).ToList(),
        };
    }
}

/// <summary>Beat analysis of songs with the ONNX model, cached by the content hash of the audio file.</summary>
public sealed class CachedMusicAnalysis : IDisposable
{
    private const int CacheSchema = 1;
    private readonly Runtime.OnnxRuntimeFactory _factory;
    private readonly string _cacheDir;
    private MusicAnalyzer? _analyzer;

    public CachedMusicAnalysis(Runtime.OnnxRuntimeFactory factory, string? cacheDirectory = null)
    {
        _factory = factory;
        _cacheDir = Path.Combine(cacheDirectory ?? AnalysisCache.DefaultDirectory(), "beats");
        Directory.CreateDirectory(_cacheDir);
    }

    public Action<string>? Log { get; set; }

    public Contract.BeatAnalysis Analyze(string file)
    {
        var hash = AnalysisCache.HashFile(file);
        var cached = Path.Combine(_cacheDir, $"{hash}.v{CacheSchema}.beats.json");
        if (File.Exists(cached))
        {
            try
            {
                var hit = JsonSerializer.Deserialize<Contract.BeatAnalysis>(File.ReadAllBytes(cached), AnalysisJson.Compact);
                if (hit is { Beats.Count: >= 2 })
                {
                    hit.File = Path.GetFullPath(file);
                    return hit;
                }
            }
            catch (JsonException)
            {
            }
        }

        _analyzer ??= new MusicAnalyzer(_factory);
        Log?.Invoke($"beat analysis of {Path.GetFileName(file)} on {_factory.DeviceDescription}");
        var result = _analyzer.Analyze(file);
        var tmp = Muninn.Core.Processing.CacheFile.TempPath(cached);
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(result, AnalysisJson.Compact));
        File.Move(tmp, cached, true);
        return result;
    }

    public void Dispose()
    {
        _analyzer?.Dispose();
    }
}
