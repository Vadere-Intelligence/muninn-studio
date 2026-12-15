namespace Muninn.Core.Processing;

/// <summary>
/// Keeps the app cache from growing for ever: removes what crashed or killed jobs left behind (work folders, half-written <c>.part</c> files) and
/// bounds the folders of derived media (normalised clips and photos, proxies, previews, disc streams), which are made again when needed.
/// Results that cost real work to remake or that a project may point at (analysis, object removal, sound separation, voice-overs, panoramas,
/// AI photo steps) are never touched.
/// </summary>
public static class CacheJanitor
{
    /// <summary>Folders of the cache whose entries are made again on demand, so the oldest can go when the cache is too big.</summary>
    public static readonly IReadOnlyList<string> DerivedFolders = new[]
    {
        "videos", "photos", "photos-jpg", "thumbs", "stabilize", "rife", "heif", "raw", "video-proxies", "preview-audio", "photos-preview",
        "style-preview", "retouch-preview", "restore-preview", "erase-preview", "library-preview", "waveforms", "menus", "face-thumbs", "disc-streams", "posters", "photo-tiles",
        // parts of big photos at their own resolution: made again from the photo and the steps that are kept
        "photos-patch", "photos-detail",
    };

    /// <summary>Default bound of the derived folders together; <c>MUNINN_CACHE_MAX_GB</c> changes it.</summary>
    public const long DefaultMaxBytes = 40L * 1024 * 1024 * 1024;

    /// <summary>The cache is always allowed this much: less would make it remake the photos of the film that is open over and over.</summary>
    public const long MinBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>Entries used more recently than this are never pruned: another window may be exporting with them right now.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromHours(24);

    /// <summary>A work folder or a <c>.part</c> file whose newest content is older than this belongs to no running job.</summary>
    public static readonly TimeSpan StaleAge = TimeSpan.FromHours(12);

    /// <summary>
    /// The bound in bytes for a cache that takes <paramref name="used"/> on a disk with <paramref name="free"/> left: <c>MUNINN_CACHE_MAX_GB</c> when set to
    /// a positive number; else <see cref="DefaultMaxBytes"/>, or a third of the room there would be without the cache when that is less, so a disk that is
    /// nearly full is not filled up by it (never under <see cref="MinBytes"/>). Null: the system cannot tell the free room.
    /// </summary>
    public static long Bound(long used, long? free)
    {
        var text = Environment.GetEnvironmentVariable("MUNINN_CACHE_MAX_GB");
        if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb) && gb > 0)
        {
            return (long)(gb * 1024 * 1024 * 1024);
        }

        return free is { } room ? Math.Clamp((used + room) / 3, MinBytes, DefaultMaxBytes) : DefaultMaxBytes;
    }

    /// <summary>Both jobs: the stale leftovers, then the size bound. Never throws.</summary>
    public static void Clean(string cacheDir, long? maxBytes = null)
    {
        SweepStale(cacheDir, StaleAge);
        PruneDerived(cacheDir, maxBytes, Recent);
    }

    /// <summary>
    /// Removes the leftovers of jobs that ended without cleaning up: work folders (<c>work/*</c>, <c>render-work/*</c>, <c>disc-work-*</c>,
    /// <c>frames-*</c>), the temporary films of GIFs and stills (<c>extra-*.mp4</c>) and <c>.part</c> files anywhere in the cache, once nothing
    /// in them changed for <paramref name="age"/>. A folder counts as changed when any file inside it did (a long encode writes one growing file,
    /// which leaves the folder's own time alone). Never throws.
    /// </summary>
    public static void SweepStale(string cacheDir, TimeSpan age)
    {
        try
        {
            if (!Directory.Exists(cacheDir))
            {
                return;
            }

            var limit = DateTime.UtcNow - age;
            var folders = new List<string>();
            foreach (var parent in new[] { "work", "render-work" })
            {
                var dir = Path.Combine(cacheDir, parent);
                if (Directory.Exists(dir))
                {
                    folders.AddRange(Directory.EnumerateDirectories(dir));
                }
            }

            folders.AddRange(Directory.EnumerateDirectories(cacheDir, "disc-work-*"));
            folders.AddRange(Directory.EnumerateDirectories(cacheDir, "frames-*"));
            foreach (var folder in folders.Where(f => Newest(f) < limit))
            {
                Pipeline.OutputFiles.TryDeleteDirectory(folder);
            }

            foreach (var file in Directory.EnumerateFiles(cacheDir, "extra-*.mp4").Where(f => File.GetLastWriteTimeUtc(f) < limit))
            {
                CacheFile.DeleteQuietly(file);
            }

            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(cacheDir, "*.part*", options))
            {
                if (Path.GetFileName(file).Contains(".part", StringComparison.Ordinal) && File.GetLastWriteTimeUtc(file) < limit)
                {
                    CacheFile.DeleteQuietly(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the next start tries again
        }
    }

    /// <summary>
    /// Bounds the <see cref="DerivedFolders"/> together: when their entries pass <paramref name="maxBytes"/> (null: <see cref="Bound"/> of this disk), the least recently used go (by the later
    /// of last write and last access, which <see cref="CacheFile.Touch"/> refreshes on a cache hit) until they are under three quarters of it. Entries used within
    /// <paramref name="recent"/> and <c>.part</c> files stay. A sub-folder (a disc stream) counts as one entry. Never throws.
    /// </summary>
    public static void PruneDerived(string cacheDir, long? maxBytes, TimeSpan recent)
    {
        PruneDerived(cacheDir, maxBytes, recent, null);
    }

    /// <param name="listed">Called once the entries are listed and before any goes (tests: what is used meanwhile).</param>
    internal static void PruneDerived(string cacheDir, long? maxBytes, TimeSpan recent, Action? listed)
    {
        try
        {
            var entries = new List<(string Path, bool Folder, long Bytes, DateTime When)>();
            foreach (var name in DerivedFolders)
            {
                var dir = Path.Combine(cacheDir, name);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if (info.Name.Contains(".part", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var (bytes, when) = Measure(info);
                    entries.Add((info.FullName, info is DirectoryInfo, bytes, when));
                }
            }

            var total = entries.Sum(e => e.Bytes);
            var bound = maxBytes ?? Bound(total, FreeBytes(cacheDir));
            if (total <= bound)
            {
                return;
            }

            var keepAfter = DateTime.UtcNow - recent;
            listed?.Invoke();
            foreach (var e in entries.Where(e => e.When < keepAfter).OrderBy(e => e.When))
            {
                if (total <= bound * 3 / 4)
                {
                    break;
                }

                // a film being opened may have taken it since it was listed
                if (UsedSince(e.Path, e.Folder, keepAfter))
                {
                    continue;
                }

                var gone = e.Folder ? Pipeline.OutputFiles.TryDeleteDirectory(e.Path) : TryDelete(e.Path);
                if (gone)
                {
                    total -= e.Bytes;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a cache that cannot be listed is left as it is
        }
    }

    /// <summary>The size of an entry and when it was last used: for a folder, the newest use of the files inside it.</summary>
    private static (long Bytes, DateTime When) Measure(FileSystemInfo entry)
    {
        if (entry is FileInfo file)
        {
            return (file.Length, CacheFile.LastUsed(file));
        }

        var files = ((DirectoryInfo)entry).EnumerateFiles("*", SearchOption.AllDirectories).ToList();
        return (files.Sum(f => f.Length), files.Count == 0 ? entry.LastWriteTimeUtc : files.Max(CacheFile.LastUsed));
    }

    /// <summary>Asks the disk again. An entry that cannot be read now is left alone (true); one that is gone already is not in use.</summary>
    private static bool UsedSince(string path, bool folder, DateTime limit)
    {
        try
        {
            return Measure(folder ? new DirectoryInfo(path) : new FileInfo(path)).When >= limit;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static long? FreeBytes(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Last write time of the newest file in a folder (the folder's own time when it is empty).</summary>
    private static DateTime Newest(string folder)
    {
        var newest = Directory.GetLastWriteTimeUtc(folder);
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            if (file.LastWriteTimeUtc > newest)
            {
                newest = file.LastWriteTimeUtc;
            }
        }

        return newest;
    }
}
