using System.Collections.Concurrent;
using System.Globalization;

namespace Muninn.Analysis.Pipeline;

/// <summary>
/// Remembers the content hash of every file already hashed, keyed by full path + size + modification time, so a second analysis of the same
/// folder (or of the folder plus a few new files) does not read gigabytes of photos again just to find the cache key. One tab-separated file.
/// A file that changes size or time is hashed again; a file moved or renamed keeps its cached analysis through its content hash.
/// </summary>
public sealed class FileHashIndex
{
    private readonly string _file;
    private readonly ConcurrentDictionary<string, string> _map = new(StringComparer.Ordinal);
    private int _dirty;
    private int _hitCount;
    private int _missCount;

    public FileHashIndex(string directory)
    {
        _file = Path.Combine(directory, "hash-index.tsv");
        Load();
    }

    /// <summary>Hashes served from the index / hashes that had to read the file, since this object was created.</summary>
    public (int Hits, int Misses) Counters => (Volatile.Read(ref _hitCount), Volatile.Read(ref _missCount));

    public static string KeyOf(string path)
    {
        var info = new FileInfo(path);
        return string.Create(CultureInfo.InvariantCulture, $"{info.FullName}\t{info.Length}\t{info.LastWriteTimeUtc.Ticks}");
    }

    public string GetOrCompute(string path, Func<string, string> compute)
    {
        var key = KeyOf(path);
        if (_map.TryGetValue(key, out var known))
        {
            Interlocked.Increment(ref _hitCount);
            return known;
        }

        var hash = compute(path);
        _map[key] = hash;
        Interlocked.Exchange(ref _dirty, 1);
        Interlocked.Increment(ref _missCount);
        return hash;
    }

    public void Save()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0)
        {
            return;
        }

        var tmp = Muninn.Core.Processing.CacheFile.TempPath(_file);
        using (var w = new StreamWriter(tmp, false, new System.Text.UTF8Encoding(false)))
        {
            foreach (var (key, hash) in _map)
            {
                w.Write(key);
                w.Write('\t');
                w.Write(hash);
                w.Write('\n');
            }
        }

        File.Move(tmp, _file, true);
    }

    private void Load()
    {
        if (!File.Exists(_file))
        {
            return;
        }

        try
        {
            foreach (var line in File.ReadLines(_file))
            {
                var cut = line.LastIndexOf('\t');
                if (cut > 0 && line.Length - cut - 1 == 64)
                {
                    _map[line[..cut]] = line[(cut + 1)..];
                }
            }
        }
        catch (IOException)
        {
            // a damaged index only costs a re-hash
        }
    }
}
