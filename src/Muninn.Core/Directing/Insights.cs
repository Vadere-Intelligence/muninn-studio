namespace Muninn.Core.Directing;

/// <summary>Normalised region of an oriented photo (0..1, origin top-left) where the Ken Burns move should aim.</summary>
public sealed record FocusBox(double X, double Y, double W, double H, string Source)
{
    public const string SourceFaces = "faces";
    public const string SourceSaliency = "saliency";
    public const string SourceCenter = "center";
}

/// <summary>What the local AI analysis knows about one photo. Core does not depend on the analysis library; the CLI maps one to the other.</summary>
public sealed record PhotoInsight(
    string Path,
    double Quality,
    bool Include,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> People,
    int FaceCount,
    FocusBox? Focus,
    bool HardReject = false,
    string? GroupId = null,
    IReadOnlyList<FocusBox>? FaceBoxes = null,
    float[]? Embedding = null);

public sealed record SpeechRange(double Start, double End);

public sealed record VideoSegmentInsight(double Start, double End, double Score, IReadOnlyList<string> Reasons);

public sealed record VideoInsight(string Path, IReadOnlyList<VideoSegmentInsight> Segments, IReadOnlyList<SpeechRange> Speech);

/// <summary>A chapter proposed by the analysis (day / place / theme), as the paths of the media it contains.</summary>
public sealed record ChapterInsight(string Title, IReadOnlyList<string> Paths);

/// <summary>What the analysis knows about one photo or video for naming chapters: capture time and Spanish tag names, most relevant first.</summary>
public sealed record ChapterMeta(string Path, DateTimeOffset? TakenAt, IReadOnlyList<string> Tags, PlaceInfo? Place = null, double? Lat = null, double? Lon = null);

/// <summary>Town where a photo or video was captured (offline reverse geocoding of its GPS).</summary>
public sealed record PlaceInfo(string Name, string? Region, string? Country);

public sealed class DirectorInsights
{
    private readonly Dictionary<string, ChapterMeta> _meta;

    private readonly Dictionary<string, PhotoInsight> _photos;
    private readonly Dictionary<string, VideoInsight> _videos;

    public DirectorInsights(IEnumerable<PhotoInsight> photos, IEnumerable<VideoInsight> videos, IEnumerable<ChapterInsight>? chapters = null, IEnumerable<ChapterMeta>? meta = null)
    {
        _meta = new Dictionary<string, ChapterMeta>(StringComparer.Ordinal);
        foreach (var m in meta ?? Array.Empty<ChapterMeta>())
        {
            _meta[m.Path] = m;
        }

        _photos = photos.ToDictionary(p => p.Path, StringComparer.Ordinal);
        _videos = videos.ToDictionary(v => v.Path, StringComparer.Ordinal);
        Chapters = (chapters ?? Array.Empty<ChapterInsight>()).ToList();
    }

    public IReadOnlyList<ChapterInsight> Chapters { get; }

    public ChapterMeta? Meta(string path)
    {
        return _meta.GetValueOrDefault(path);
    }

    public PhotoInsight? Photo(string path)
    {
        return _photos.GetValueOrDefault(path);
    }

    public VideoInsight? Video(string path)
    {
        return _videos.GetValueOrDefault(path);
    }
}
