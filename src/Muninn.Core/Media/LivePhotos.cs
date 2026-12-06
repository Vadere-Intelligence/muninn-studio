using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// iPhone Live Photos come as a photo and a 2–3 s video with the same name (<c>IMG_0001.HEIC</c> + <c>IMG_0001.MOV</c>). They are one memory: the photo is used
/// and the video is left out, or the film shows the same moment twice in a row. The pair is recognised by the content identifier both files carry
/// (<c>com.apple.quicktime.content.identifier</c> in the MOV, the Apple maker note of the photo) and, when one of them has none, by the same base name and a
/// capture time within <see cref="MaxTimeDifference"/>.
/// </summary>
public static class LivePhotos
{
    /// <summary>Longest video taken as the moving part of a Live Photo.</summary>
    public const double MaxSeconds = 3.6;

    /// <summary>Capture times of the photo and the video of a pair may differ by this much.</summary>
    public static readonly TimeSpan MaxTimeDifference = TimeSpan.FromSeconds(2);

    /// <summary>The videos that are the moving part of a photo of the same folder and name (or the one a photo's motion says is its own).</summary>
    public static IReadOnlySet<string> CompanionVideos(IReadOnlyList<MediaItem> items)
    {
        static string Key(string path) => Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path)).ToLowerInvariant();
        var photos = items.Where(i => i.Kind == ClipKind.Photo).Select(i => Key(i.Path)).ToHashSet(StringComparer.Ordinal);
        var paired = items.Where(i => i.Kind == ClipKind.Photo && i.Motion is { Kind: MotionKinds.Apple, Companion: { Length: > 0 } }).Select(i => i.Motion!.Companion!).ToHashSet(StringComparer.Ordinal);
        return items
            .Where(i => i.Kind == ClipKind.Video && i.Duration > 0 && i.Duration <= MaxSeconds && (photos.Contains(Key(i.Path)) || paired.Contains(i.Path)))
            .Select(i => i.Path)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether a photo and a video are the two halves of one Live Photo. Both content identifiers known: they must be equal. Otherwise the clip must be short
    /// and the capture times, when both are known, within <see cref="MaxTimeDifference"/>.
    /// </summary>
    public static bool IsPair(string? photoId, string? videoId, DateTimeOffset? photoTime, DateTimeOffset? videoTime, double videoSeconds)
    {
        if (videoSeconds <= 0 || videoSeconds > MaxSeconds)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(photoId) && !string.IsNullOrWhiteSpace(videoId))
        {
            return string.Equals(photoId.Trim(), videoId.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        if (photoTime is { } p && videoTime is { } v)
        {
            return (p - v).Duration() <= MaxTimeDifference;
        }

        return true;
    }

    /// <summary>How long the listing of a folder is reused: long enough for a whole library scan, short enough that a file that appears is seen.</summary>
    private static readonly TimeSpan ListingLife = TimeSpan.FromSeconds(20);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, Dictionary<string, string> Movies)> Listings = new(StringComparer.Ordinal);

    /// <summary>The <c>.MOV</c> next to a photo (same folder and base name, any case), or null.</summary>
    public static string? FindSibling(string photoPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(photoPath));
            var name = Path.GetFileNameWithoutExtension(photoPath);
            if (directory is null)
            {
                return null;
            }

            // the movies of the folder are listed once for a scan, not once per photo
            var now = DateTime.UtcNow;
            if (!Listings.TryGetValue(directory, out var listing) || now - listing.At > ListingLife)
            {
                var movies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
                foreach (var file in Directory.EnumerateFiles(directory, "*.mov", options).OrderBy(f => f, StringComparer.Ordinal))
                {
                    if (string.Equals(Path.GetExtension(file), ".mov", StringComparison.OrdinalIgnoreCase))
                    {
                        movies.TryAdd(Path.GetFileNameWithoutExtension(file), file);
                    }
                }

                if (Listings.Count > 256)
                {
                    Listings.Clear();
                }

                listing = (now, movies);
                Listings[directory] = listing;
            }

            if (listing.Movies.TryGetValue(name, out var found) && File.Exists(found))
            {
                return found;
            }

            // a movie that appeared after the listing was made: the usual spellings are asked for by name
            foreach (var extension in new[] { ".MOV", ".mov", ".Mov" })
            {
                var candidate = Path.Combine(directory, name + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary><c>com.apple.quicktime.content.identifier</c> of a MOV, or null.</summary>
    public static async Task<string?> ReadVideoIdentifierAsync(string video, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-print_format", "json", "-show_format", video }, cancellationToken: cancellationToken).ConfigureAwait(false);
            using var json = JsonDocument.Parse(result.StdOut);
            if (json.RootElement.TryGetProperty("format", out var format) && format.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
            {
                foreach (var tag in tags.EnumerateObject())
                {
                    if (string.Equals(tag.Name, "com.apple.quicktime.content.identifier", StringComparison.OrdinalIgnoreCase) && tag.Value.GetString() is { Length: > 0 } id)
                    {
                        return id;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // no identifier: the name and the time decide
        }

        return null;
    }

    /// <summary>The motion of a photo that has a Live Photo video next to it, or null.</summary>
    public static async Task<MotionSpec?> PairAsync(string photoPath, string? photoId, DateTimeOffset? photoTime, string cacheDir, CancellationToken cancellationToken = default)
    {
        _ = cacheDir;
        var sibling = FindSibling(photoPath);
        if (sibling is null)
        {
            return null;
        }

        try
        {
            var probed = await MediaProbe.ProbeAsync(sibling, cacheDir, cancellationToken).ConfigureAwait(false);
            if (probed.Kind != ClipKind.Video)
            {
                return null;
            }

            var videoId = await ReadVideoIdentifierAsync(sibling, cancellationToken).ConfigureAwait(false);
            if (!IsPair(photoId, videoId, photoTime, probed.CapturedAt, probed.Duration))
            {
                return null;
            }

            var spec = new MotionSpec { Kind = MotionKinds.Apple, Companion = sibling, Video = sibling };
            var measured = await MotionPhotos.MeasureAsync(sibling, spec, cancellationToken).ConfigureAwait(false);
            // The key photo of a Live Photo is the middle of the clip (the phone records a second and a half either side of it).
            return measured is null ? null : measured with { KeyTime = measured.Seconds / 2 };
        }
        catch (Exception ex) when (ex is UnusableMediaException or IOException)
        {
            return null;
        }
    }
}
