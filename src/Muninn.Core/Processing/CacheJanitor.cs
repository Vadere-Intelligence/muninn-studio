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
        "style-preview", "retouch-preview", "restore-preview", "erase-preview", "library-preview", "waveforms", "menus", "face-thumbs", "disc-streams",
    };

    /// <summary>Default bound of the derived folders together; <c>MUNINN_CACHE_MAX_GB</c> changes it.</summary>
    public const long DefaultMaxBytes = 40L * 1024 * 1024 * 1024;

    /// <summary>Entries used more recently than this are never pruned: another window may be exporting with them right now.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromHours(24);

    /// <summary>A work folder or a <c>.part</c> file whose newest content is older than this belongs to no running job.</summary>
    public static readonly TimeSpan StaleAge = TimeSpan.FromHours(12);

    /// <summary>The bound in bytes: <c>MUNINN_CACHE_MAX_GB</c> when set to a positive number, else <see cref="DefaultMaxBytes"/>.</summary>
    public static long MaxBytes()
    {
        var text = Environment.GetEnvironmentVariable("MUNINN_CACHE_MAX_GB");
        return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb) && gb > 0
            ? (long)(gb * 1024 * 1024 * 1024)
            : DefaultMaxBytes;
    }

    /// <summary>Both jobs: the stale leftovers, then the size bound. Never throws.</summary>
    public static void Clean(string cacheDir, long? maxBytes = null)
    {
        SweepStale(cacheDir, StaleAge);
        PruneDerived(cacheDir, maxBytes ?? MaxBytes(), Recent);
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
    /// Bounds the <see cref="DerivedFolders"/> together: when their entries pass <paramref name="maxBytes"/>, the least recently used go (by the later
    /// of last write and last access, which <see cref="CacheFile.Touch"/> refreshes on a cache hit) until they are under three quarters of it. Entries used within
    /// <paramref name="recent"/> and <c>.part</c> files stay. A sub-folder (a disc stream) counts as one entry. Never throws.
    /// </summary>
    public static void PruneDerived(string cacheDir, long maxBytes, TimeSpan recent)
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

                    if (info is DirectoryInfo d)
                    {
                        var files = d.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                        entries.Add((d.FullName, true, files.Sum(f => f.Length), files.Count == 0 ? d.LastWriteTimeUtc : files.Max(CacheFile.LastUsed)));
                    }
                    else if (info is FileInfo f)
                    {
                        entries.Add((f.FullName, false, f.Length, CacheFile.LastUsed(f)));
                    }
                }
            }

            var total = entries.Sum(e => e.Bytes);
            if (total <= maxBytes)
            {
                return;
            }

            var keepAfter = DateTime.UtcNow - recent;
            foreach (var e in entries.Where(e => e.When < keepAfter).OrderBy(e => e.When))
            {
                if (total <= maxBytes * 3 / 4)
                {
                    break;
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
