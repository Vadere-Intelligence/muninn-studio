using System.Collections.Concurrent;

namespace Muninn.Core.Processing;

/// <summary>Safe writing of cache files: a unique temporary name per writer and one job per cache key.</summary>
public static class CacheFile
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<object?>>> InFlight = new();

    /// <summary>
    /// A temporary name next to <paramref name="output"/> that no other writer (thread or process) shares:
    /// <c>{output}.{pid}.{guid}.part{ext}</c>. The extension is kept so ffmpeg can pick the muxer from it.
    /// </summary>
    public static string TempPath(string output)
    {
        return $"{output}.{Environment.ProcessId}.{Guid.NewGuid():N}.part{Path.GetExtension(output)}";
    }

    /// <summary>
    /// Atomic publication of a finished temporary file. Two writers of the same cache entry can finish together; on Windows the second move then fails
    /// (access denied or sharing violation) while the first file is being replaced or read. A cache entry is the same content whoever made it, so when
    /// the output already exists the loser's copy is dropped instead of failing the caller. Windows also refuses to move a file just written while
    /// something else (an antivirus, the indexer) is looking at it: that lasts an instant, so it is tried again for a couple of seconds.
    /// </summary>
    public static void Commit(string partial, string output)
    {
        for (var wait = 10; ; wait *= 2)
        {
            try
            {
                File.Move(partial, output, overwrite: true);
                return;
            }
            catch (Exception ex) when ((ex is UnauthorizedAccessException || ex is IOException) && File.Exists(output))
            {
                DeleteQuietly(partial);
                return;
            }
            catch (Exception ex) when ((ex is UnauthorizedAccessException || ex is IOException) && OperatingSystem.IsWindows() && wait <= 1280 && File.Exists(partial))
            {
                Thread.Sleep(wait);
            }
        }
    }

    /// <summary>
    /// Copies one of the person's files into the cache. The copy is the cache's own: it does not keep a read-only mark (Windows would never let it be deleted), and it
    /// counts as used now, not when the original was written.
    /// </summary>
    public static void CopyIn(string source, string partial)
    {
        File.Copy(source, partial, overwrite: true);
        File.SetAttributes(partial, FileAttributes.Normal);
        Touch(partial);
    }

    /// <summary>
    /// Keeps a cache folder within bounds: when its entries (files, or sub-folders counted with what they hold) pass <paramref name="maxBytes"/> or
    /// <paramref name="maxEntries"/>, the oldest ones (by last write) go until it is back under three quarters of both. Files being written (<c>.part</c>)
    /// and anything that cannot be deleted right now are left. Never throws.
    /// </summary>
    public static void Prune(string dir, long maxBytes, int maxEntries)
    {
        try
        {
            if (!Directory.Exists(dir))
            {
                return;
            }

            var entries = new List<(string Path, bool Folder, long Bytes, DateTime When)>();
            foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if (info.Name.Contains(".part", StringComparison.Ordinal))
                {
                    continue;
                }

                if (info is DirectoryInfo d)
                {
                    var files = d.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                    entries.Add((d.FullName, true, files.Sum(f => f.Length), files.Count == 0 ? d.LastWriteTimeUtc : files.Max(LastUsed)));
                }
                else if (info is FileInfo f)
                {
                    entries.Add((f.FullName, false, f.Length, LastUsed(f)));
                }
            }

            var total = entries.Sum(e => e.Bytes);
            var count = entries.Count;
            if (total <= maxBytes && count <= maxEntries)
            {
                return;
            }

            foreach (var e in entries.OrderBy(e => e.When))
            {
                if (total <= maxBytes * 3 / 4 && count <= maxEntries * 3 / 4)
                {
                    break;
                }

                try
                {
                    if (e.Folder)
                    {
                        Directory.Delete(e.Path, true);
                    }
                    else
                    {
                        File.Delete(e.Path);
                    }

                    total -= e.Bytes;
                    count--;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // in use right now: the next prune takes it
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a cache that cannot be listed is left as it is
        }
    }

    /// <summary>
    /// Marks a cache file as just used, so <see cref="Prune"/> and <see cref="CacheJanitor"/> keep it longest. Only its access time changes: the
    /// write time is part of the cache keys of what is made from the file (the AI steps of a normalised photo), which must not change. Never throws.
    /// </summary>
    public static void Touch(string path)
    {
        try
        {
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only the order of pruning is affected
        }
    }

    /// <summary>When a cache file was last used: written, or marked by <see cref="Touch"/> (or read, where the system records it).</summary>
    public static DateTime LastUsed(FileInfo file)
    {
        return file.LastAccessTimeUtc > file.LastWriteTimeUtc ? file.LastAccessTimeUtc : file.LastWriteTimeUtc;
    }

    public static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> once per <paramref name="key"/> at a time: concurrent callers with the same key wait for the first
    /// one's result instead of doing the work again. A caller whose own token is not cancelled never inherits another caller's cancellation.
    /// </summary>
    public static async Task<T> SingleFlightAsync<T>(string key, Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var lazy = InFlight.GetOrAdd(key, k => new Lazy<Task<object?>>(async () =>
            {
                try
                {
                    return await work(ct).ConfigureAwait(false);
                }
                finally
                {
                    InFlight.TryRemove(key, out _);
                }
            }));
            try
            {
                return (T)(await lazy.Value.WaitAsync(ct).ConfigureAwait(false))!;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // the first caller cancelled; try again with our own token
            }
        }
    }
}
