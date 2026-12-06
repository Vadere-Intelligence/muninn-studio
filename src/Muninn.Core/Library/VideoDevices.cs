namespace Muninn.Core.Library;

/// <summary>
/// The videos of a camera are the same device as its photos. A photo names its camera by make, model and body serial; the container of a video names
/// make and model at best (no serial) and often nothing, so its device is the folder it sits in. Left alone, those videos would be a second device that no
/// photo can ever match (videos carry no embedding), stored as «not aligned» and never corrected while the photos of the same camera move.
/// <para>Rules (only for a video whose device has no photo of its own in the selection):</para>
/// <list type="bullet">
/// <item>A video named by its folder takes the tagged photo device that took most (at least <see cref="FolderShare"/>) of the tagged photos of that folder:
/// a camera writes its videos with the same clock as its photos.</item>
/// <item>A video tagged with make and model takes the photo device of that make and model when the body serial is the only difference and there is one
/// such body (or one in its folder).</item>
/// </list>
/// Phones write no body serial, so their videos already share the key of their photos and are left as they are. That matters for the time zone: a phone
/// writes local time in the EXIF but true UTC in the video, so a time-zone offset of its photos may not apply to its videos; cameras write their own clock
/// in both, which is the case these rules cover.
/// </summary>
public static class VideoDevices
{
    /// <summary>Share of the tagged photos of a folder one device needs before its videos named by that folder are given to it.</summary>
    public const double FolderShare = 0.8;

    /// <summary>The new device of each video that belongs to a photo device of the selection (by item id). Videos not listed keep theirs.</summary>
    public static IReadOnlyDictionary<long, string> Owners(IReadOnlyList<DeviceItem> items)
    {
        var photos = items.Where(i => i.Kind == "photo" && i.Device is not null).ToList();
        var photoKeys = photos.Select(p => p.Device!).ToHashSet(StringComparer.Ordinal);
        var tagged = photos.Where(p => !IsFolder(p.Device!)).Select(p => (Key: p.Device!, Folder: FolderOf(p.Path))).ToList();
        var result = new Dictionary<long, string>();
        if (tagged.Count == 0)
        {
            return result;
        }

        foreach (var v in items.Where(i => i.Kind == "video" && i.Device is not null && !photoKeys.Contains(i.Device)))
        {
            var folder = FolderOf(v.Path);
            string? owner;
            if (IsFolder(v.Device!))
            {
                owner = Dominant(tagged.Where(p => p.Folder == folder).Select(p => p.Key).ToList());
            }
            else
            {
                var bodies = tagged.Where(p => p.Key.StartsWith(v.Device + "|", StringComparison.Ordinal)).Select(p => p.Key).Distinct(StringComparer.Ordinal).ToList();
                owner = bodies.Count == 1 ? bodies[0] : bodies.Count > 1 ? Dominant(tagged.Where(p => p.Folder == folder && bodies.Contains(p.Key)).Select(p => p.Key).ToList()) : null;
            }

            if (owner is not null)
            {
                result[v.Id] = owner;
            }
        }

        return result;
    }

    private static string? Dominant(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0)
        {
            return null;
        }

        var top = keys.GroupBy(k => k, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First();
        return top.Count() >= keys.Count * FolderShare ? top.Key : null;
    }

    private static bool IsFolder(string key)
    {
        return key.StartsWith("folder:", StringComparison.Ordinal);
    }

    private static string FolderOf(string path)
    {
        return (System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? "").ToLowerInvariant();
    }
}
