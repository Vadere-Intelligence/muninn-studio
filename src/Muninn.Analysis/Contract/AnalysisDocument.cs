using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Analysis.Contract;

public sealed class Rect
{
    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; }

    public double H { get; set; }
}

public sealed class FocusRegionDto
{
    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; }

    public double H { get; set; }

    /// <summary>"faces", "saliency" or "center".</summary>
    public string Source { get; set; } = "center";
}

public sealed class Gps
{
    public double Lat { get; set; }

    public double Lon { get; set; }

    public double? Alt { get; set; }
}

/// <summary>Town the media was captured in, from the offline GeoNames reverse geocoder (null without GPS or without the data).</summary>
public sealed class PlaceDto
{
    /// <summary>Local name of the nearest populated place, e.g. "Gijón".</summary>
    public string Name { get; set; } = "";

    /// <summary>First-level administrative division, e.g. "Asturias".</summary>
    public string? Region { get; set; }

    /// <summary>ISO 3166 country code.</summary>
    public string? Country { get; set; }

    public string? CountryName { get; set; }
}

public sealed class ExposureDto
{
    public double Score { get; set; }

    public double MeanLuma { get; set; }

    public double ClippedDark { get; set; }

    public double ClippedBright { get; set; }
}

public sealed class TagScore
{
    public string Label { get; set; } = "";

    /// <summary>Spanish display name.</summary>
    public string? LabelEs { get; set; }

    public double Score { get; set; }
}

public sealed class FaceDto
{
    public Rect Box { get; set; } = new();

    public double Score { get; set; }

    public string? PersonId { get; set; }

    public bool EyesClosed { get; set; }

    public double EyeOpenness { get; set; }

    public bool CutOff { get; set; }
}

public sealed class PhotoEntry
{
    public string Id { get; set; } = "";

    public string Path { get; set; } = "";

    public string Hash { get; set; } = "";

    public int Width { get; set; }

    public int Height { get; set; }

    public DateTimeOffset? TakenAt { get; set; }

    /// <summary>"exif" | "container" | "mtime". Only non-mtime dates may appear in human-visible labels.</summary>
    public string TakenAtSource { get; set; } = "mtime";

    public Gps? Gps { get; set; }

    public PlaceDto? Place { get; set; }

    /// <summary>Starred in Google Photos (Takeout sidecar): its chance to be chosen goes up.</summary>
    public bool Favourite { get; set; }

    /// <summary>The description the person wrote in Google Photos: a candidate for the caption of this photo.</summary>
    public string? Description { get; set; }

    /// <summary>Names of the people Google Photos had tagged in the photo.</summary>
    public List<string> People { get; set; } = new();

    /// <summary>0..1 normalised sharpness (75th percentile tile Laplacian variance, log scale).</summary>
    public double Sharpness { get; set; }

    /// <summary>Raw Laplacian variance at the reference resolution.</summary>
    public double SharpnessRaw { get; set; }

    /// <summary>True when the file is truncated or damaged (the decoder reported incomplete data): excluded as <c>damaged</c>, never as blurry or dark.</summary>
    public bool Damaged { get; set; }

    public ExposureDto Exposure { get; set; } = new();

    /// <summary>0 (clean) .. 1 (very noisy).</summary>
    public double Noise { get; set; }

    /// <summary>LAION aesthetic predictor score, typically 3..8 (higher is better).</summary>
    public double Aesthetic { get; set; }

    /// <summary>Composite 0..1 used to rank photos.</summary>
    public double Quality { get; set; }

    public List<TagScore> Tags { get; set; } = new();

    /// <summary>CLIP embedding (unit length), kept in memory only so the director can tell whether two photos show the same kind of thing; never written to the document.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public float[]? Embedding { get; set; }

    public List<FaceDto> Faces { get; set; } = new();

    public FocusRegionDto? FocusRegion { get; set; }

    public string? DuplicateGroupId { get; set; }

    public bool IsBestInGroup { get; set; } = true;

    public bool Include { get; set; } = true;

    public List<string> Reasons { get; set; } = new();

    public string? PlaceId { get; set; }
}

public sealed class VideoSegment
{
    public double Start { get; set; }

    public double End { get; set; }

    public double Score { get; set; }

    public List<string> Reasons { get; set; } = new();
}

public sealed class TimeRange
{
    public double Start { get; set; }

    public double End { get; set; }
}

public sealed class ShotDto
{
    public double Start { get; set; }

    public double End { get; set; }
}

public sealed class VideoEntry
{
    public string Id { get; set; } = "";

    public string Path { get; set; } = "";

    public string Hash { get; set; } = "";

    public int Width { get; set; }

    public int Height { get; set; }

    public double Duration { get; set; }

    public double Fps { get; set; }

    public DateTimeOffset? TakenAt { get; set; }

    /// <summary>"exif" | "container" | "mtime". Only non-mtime dates may appear in human-visible labels.</summary>
    public string TakenAtSource { get; set; } = "mtime";

    public Gps? Gps { get; set; }

    public PlaceDto? Place { get; set; }

    public List<ShotDto> Shots { get; set; } = new();

    public List<VideoSegment> Segments { get; set; } = new();

    /// <summary>Time ranges where speech was detected (Silero VAD); the director can duck music there.</summary>
    public List<TimeRange> HasSpeech { get; set; } = new();

    public double MeanAesthetic { get; set; }

    public int FacesSeen { get; set; }

    public List<string> Tags { get; set; } = new();
}

public sealed class PersonDto
{
    public string Id { get; set; } = "";

    public int FaceCount { get; set; }

    public int PhotoCount { get; set; }

    /// <summary>Best face to show as avatar: media id + index into that media's faces[].</summary>
    public FaceRef? SampleFaceRef { get; set; }
}

public sealed class FaceRef
{
    public string MediaId { get; set; } = "";

    public int FaceIndex { get; set; }
}

public sealed class GroupDto
{
    public string Id { get; set; } = "";

    /// <summary>"burst" (close in time) or "duplicate" (same picture at another time/device).</summary>
    public string Kind { get; set; } = "duplicate";

    public List<string> MediaIds { get; set; } = new();

    public string BestId { get; set; } = "";

    public string Explanation { get; set; } = "";
}

public sealed class ChapterDto
{
    public string Title { get; set; } = "";

    public DateTimeOffset? Start { get; set; }

    public DateTimeOffset? End { get; set; }

    public List<string> MediaIds { get; set; } = new();

    public List<string> TopTags { get; set; } = new();

    public string? PlaceId { get; set; }
}

public sealed class StatsDto
{
    public int Photos { get; set; }

    public int Videos { get; set; }

    public int PhotosIncluded { get; set; }

    public int Failed { get; set; }

    public double PhotosPerSecond { get; set; }

    public double ElapsedSeconds { get; set; }

    /// <summary>Seconds spent in each stage (hashing, photos, people, duplicates, videos, places), for profiling.</summary>
    public Dictionary<string, double> StageSeconds { get; set; } = new();

    public string Device { get; set; } = "";

    public List<string> Errors { get; set; } = new();
}

public sealed class AnalysisDocument
{
    public int Version { get; set; } = 1;

    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.UtcNow;

    public string MediaRoot { get; set; } = "";

    public StatsDto Stats { get; set; } = new();

    public List<PhotoEntry> Photos { get; set; } = new();

    public List<VideoEntry> Videos { get; set; } = new();

    public List<PersonDto> People { get; set; } = new();

    public List<GroupDto> Groups { get; set; } = new();

    public List<ChapterDto> SuggestedChapters { get; set; } = new();
}

public sealed class EnergyPoint
{
    public double T { get; set; }

    public double V { get; set; }
}

public sealed class BeatAnalysis
{
    public int Version { get; set; } = 1;

    public string File { get; set; } = "";

    public double Duration { get; set; }

    public double Bpm { get; set; }

    public List<double> Beats { get; set; } = new();

    public List<double> Downbeats { get; set; } = new();

    public List<EnergyPoint> Energy { get; set; } = new();
}

public static class AnalysisJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };
}
