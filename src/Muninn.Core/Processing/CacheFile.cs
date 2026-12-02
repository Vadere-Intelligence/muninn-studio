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

    /// <summary>Atomic publication of a finished temporary file.</summary>
    public static void Commit(string partial, string output)
    {
        File.Move(partial, output, overwrite: true);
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
