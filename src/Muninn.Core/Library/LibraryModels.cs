using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Core.Library;

/// <param name="Pending">Items whose dates, size and place are still to be read.</param>
/// <param name="PendingAi">Photos that are still to be analysed.</param>
public sealed record LibraryFolder(long Id, string Path, long AddedAt, long? ScannedAt, int Items, bool Exists, int Pending = 0, int PendingAi = 0);

/// <summary>What the grid needs of a photo or video (lean: thousands of these travel in one reply).</summary>
public sealed record LibraryRow(long Id, string Path, string Kind, long? TakenAt, int Width, int Height, double Duration, int Rating, bool HasPlace, double? Score = null, bool Motion = false);

public sealed record LibraryItemDetail(
    long Id,
    string Path,
    string Kind,
    long Size,
    long? TakenAt,
    string? TakenSource,
    int Width,
    int Height,
    double Duration,
    double? Lat,
    double? Lon,
    string? Place,
    string? Country,
    int Rating,
    IReadOnlyList<string> Tags,
    IReadOnlyList<LibraryFaceRef> Faces,
    bool Analysed,
    string? Description = null,
    bool Motion = false);

public sealed record LibraryFaceRef(long FaceId, long? PersonId, string? PersonName, double X, double Y, double W, double H);

public sealed record LibraryPerson(long Id, string? Name, int Items, long? SampleItem, string? SamplePath, double X, double Y, double W, double H);

public sealed record LibraryCount(string Name, int Count);

public sealed record LibraryAlbum(long Id, string Name, string Kind, LibraryFilter? Filter, int Items, long? CoverItem, string? CoverPath);

/// <summary>
/// A saved or typed filter. Every field narrows the result. <see cref="Text"/> is the free search sentence (what the photos show, and also
/// «agosto 2024», «Lisboa» or a person's name: the search layer takes those out and turns them into the other fields).
/// </summary>
public sealed record LibraryFilter
{
    public string? Text { get; init; }

    /// <summary>Whether the words of <see cref="Text"/> may stand for the people, tags and places of the library. Without it they are only dates and what the photos show.</summary>
    public bool NamesInText { get; init; } = true;

    /// <summary>First and last day included, as <c>yyyy-MM-dd</c>.</summary>
    public string? From { get; init; }

    public string? To { get; init; }

    public List<int> Years { get; init; } = new();

    public List<int> Months { get; init; } = new();

    /// <summary>Days of the month, 1 to 31.</summary>
    public List<int> Days { get; init; } = new();

    public string? Place { get; init; }

    public List<long> People { get; init; } = new();

    public List<string> Tags { get; init; } = new();

    public int MinRating { get; init; }

    /// <summary><c>photo</c>, <c>video</c> or null for both.</summary>
    public string? Kind { get; init; }

    public long? AlbumId { get; init; }

    public long? FolderId { get; init; }

    /// <summary><c>date-desc</c> (default), <c>date-asc</c>, <c>rating</c> or <c>name</c>.</summary>
    public string Sort { get; init; } = "date-desc";

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && From is null && To is null && Years.Count == 0 && Months.Count == 0 && Days.Count == 0 && string.IsNullOrWhiteSpace(Place)
        && People.Count == 0 && Tags.Count == 0 && MinRating == 0 && Kind is null && AlbumId is null && FolderId is null;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static LibraryFilter? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LibraryFilter>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
