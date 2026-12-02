using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Media;

/// <summary>
/// iPhone Live Photos come as a photo and a 2–3 s video with the same name (<c>IMG_0001.HEIC</c> + <c>IMG_0001.MOV</c>). They are one memory: the photo is used
/// and the video is left out, or the film shows the same moment twice in a row.
/// </summary>
public static class LivePhotos
{
    /// <summary>Longest video taken as the moving part of a Live Photo.</summary>
    public const double MaxSeconds = 3.6;

    /// <summary>The videos that are the moving part of a photo of the same folder and name.</summary>
    public static IReadOnlySet<string> CompanionVideos(IReadOnlyList<MediaItem> items)
    {
        static string Key(string path) => Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path)).ToLowerInvariant();
        var photos = items.Where(i => i.Kind == ClipKind.Photo).Select(i => Key(i.Path)).ToHashSet(StringComparer.Ordinal);
        return items
            .Where(i => i.Kind == ClipKind.Video && i.Duration > 0 && i.Duration <= MaxSeconds && photos.Contains(Key(i.Path)))
            .Select(i => i.Path)
            .ToHashSet(StringComparer.Ordinal);
    }
}
