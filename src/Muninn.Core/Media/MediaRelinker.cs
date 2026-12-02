namespace Muninn.Core.Media;

/// <summary>What <see cref="MediaRelinker.Find"/> found: old path → new path, and the files still not found.</summary>
public sealed record RelinkResult(IReadOnlyDictionary<string, string> Found, IReadOnlyList<string> StillMissing);

/// <summary>
/// Finds missing files of a project inside a folder the person points at («Buscar archivos»): by file name, preferring the candidate whose parent folders
/// match the old path best (<c>viaje/dia1/IMG_0001.JPG</c> beats another <c>IMG_0001.JPG</c>). One answer fixes every file that moved together.
/// </summary>
public static class MediaRelinker
{
    /// <summary>Most files looked at (a whole disk can be chosen by mistake).</summary>
    public const int MaxFiles = 500_000;

    public static RelinkResult Find(IReadOnlyCollection<string> missing, string folder)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (missing.Count == 0 || !Directory.Exists(folder))
        {
            return new RelinkResult(found, missing.ToList());
        }

        var wanted = new HashSet<string>(missing.Select(m => Path.GetFileName(m)), StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, ReturnSpecialDirectories = false };
        var seen = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            if (++seen > MaxFiles)
            {
                break;
            }

            var name = Path.GetFileName(file);
            if (!wanted.Contains(name) || Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar).Any(s => s.StartsWith('.')))
            {
                continue;
            }

            if (!byName.TryGetValue(name, out var list))
            {
                byName[name] = list = new List<string>();
            }

            list.Add(file);
        }

        var still = new List<string>();
        foreach (var old in missing)
        {
            if (!byName.TryGetValue(Path.GetFileName(old), out var candidates) || candidates.Count == 0)
            {
                still.Add(old);
                continue;
            }

            found[old] = candidates
                .OrderByDescending(c => SharedTail(old, c))
                .ThenBy(c => c.Length)
                .ThenBy(c => c, StringComparer.Ordinal)
                .First();
        }

        return new RelinkResult(found, still);
    }

    /// <summary>How many trailing path segments two paths share (the file name counts as one).</summary>
    internal static int SharedTail(string a, string b)
    {
        var x = a.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);
        var y = b.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);
        var n = 0;
        while (n < x.Length && n < y.Length && string.Equals(x[^(n + 1)], y[^(n + 1)], StringComparison.OrdinalIgnoreCase))
        {
            n++;
        }

        return n;
    }
}
