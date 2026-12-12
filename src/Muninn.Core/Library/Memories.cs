namespace Muninn.Core.Library;

/// <summary>What the suggestions need of one photo or video of the library.</summary>
/// <param name="TakenAt">Local wall-clock capture time as Unix seconds with a zero offset (the library's convention).</param>
/// <param name="Aesthetic">The LAION aesthetic score, typically 3 to 8; null or 0 when it is not known.</param>
/// <param name="Faces">How many faces were found in it.</param>
/// <param name="People">The named people in it (ids).</param>
/// <param name="Tags">The tags the person gave it.</param>
public sealed record MemoryItem(
    long Id,
    string Path,
    string Kind,
    long TakenAt,
    double? Lat,
    double? Lon,
    string? Place,
    string? Country,
    int Rating,
    double? Aesthetic,
    int Faces,
    IReadOnlyList<long> People,
    IReadOnlyList<string> Tags,
    bool Motion = false)
{
    public DateTime Time => DateTimeOffset.FromUnixTimeSeconds(TakenAt).UtcDateTime;

    public DateOnly Day => DateOnly.FromDateTime(Time);

    public bool IsVideo => Kind == "video";

    public bool HasGps => Lat is not null && Lon is not null && !(Lat == 0 && Lon == 0);
}

/// <summary>A suggestion the person hid. <see cref="Subject"/> tells apart two suggestions of one kind over the same dates (the person of «Un año con Ana»).</summary>
public sealed record MemoryDismissal(string Key, string Kind, string? Subject, DateOnly From, DateOnly To);

public sealed record MemoryPhoto(long Id, string Path);

/// <summary>One suggested film.</summary>
/// <param name="Key">Stable across rescans: kind, subject and day range (<c>trip:2025-05-10..2025-05-17</c>).</param>
/// <param name="Kind"><c>trip</c>, <c>ago</c>, <c>day</c>, <c>person</c> or <c>season</c>.</param>
/// <param name="Theme">The id of the film theme to preselect (<c>viaje</c>, <c>boda</c>, <c>navidad</c>...).</param>
/// <param name="ItemIds">Every photo and video of it, in capture order.</param>
public sealed record Memory(
    string Key,
    string Kind,
    string? Subject,
    DateOnly From,
    DateOnly To,
    string Title,
    string Reason,
    int Photos,
    int Videos,
    string Theme,
    double Score,
    MemoryPhoto Cover,
    IReadOnlyList<MemoryPhoto> Thumbs,
    IReadOnlyList<long> ItemIds)
{
    /// <summary>For a <c>season</c>: which one (<c>spring</c>, <c>summer</c>, <c>autumn</c> or <c>winter</c>, by the hemisphere of the photos), so the card can be labelled with its name. Null for the other kinds.</summary>
    public string? Season { get; init; }
}

/// <summary>Zero-shot CLIP labels (<c>wedding</c>, <c>party</c>...) of some library items, by id. Items without labels are left out.</summary>
public delegate IReadOnlyDictionary<long, IReadOnlyList<string>> MemoryLabeler(IReadOnlyList<long> ids);

public sealed class MemoryOptions
{
    /// <summary>Today, as the wall-clock time of the person (tests pass a fixed day).</summary>
    public DateTime Now { get; init; } = DateTime.Now;

    /// <summary>How many suggestions to return at most.</summary>
    public int Max { get; init; } = 8;

    public IReadOnlyDictionary<long, string> People { get; init; } = new Dictionary<long, string>();

    public IReadOnlyList<MemoryDismissal> Dismissed { get; init; } = Array.Empty<MemoryDismissal>();

    public MemoryLabeler? Labeler { get; init; }
}
