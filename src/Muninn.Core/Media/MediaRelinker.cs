using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Core.Media;

/// <summary>A missing file of the project and everything the project knows of it, to tell it from another file with the same name.</summary>
/// <param name="Path">The path the project names it by.</param>
/// <param name="Known">What its <c>.muninn</c> remembers (size, date, fingerprint); null in an old <c>.muninn.json</c>.</param>
/// <param name="Width">Display size of the photo or video (0 = not known).</param>
/// <param name="Height">See <paramref name="Width"/>.</param>
/// <param name="MinSeconds">The film uses it up to this second, so it is at least this long (0 = not known).</param>
public sealed record WantedMedia(string Path, PackageFile? Known = null, int Width = 0, int Height = 0, double MinSeconds = 0);

/// <summary>Why a file with the right name was not taken.</summary>
public static class RelinkDoubt
{
    /// <summary>There is a file with that name, but it is another one.</summary>
    public const string Different = "different";

    /// <summary>Several files could be it and nothing tells which.</summary>
    public const string Several = "several";
}

/// <summary>What <see cref="MediaRelinker.FindAsync"/> found: old path → new path, and the files with the same name that were not taken (path → <see cref="RelinkDoubt"/>).</summary>
/// <param name="LeftOut">Files that could not be looked at.</param>
public sealed record RelinkResult(IReadOnlyDictionary<string, string> Found, IReadOnlyDictionary<string, string> Doubts, int LeftOut = 0);

/// <summary>
/// Finds missing files of a project inside a folder the person points at. Phones repeat names (<c>IMG_0001.JPG</c>), and a scene that shows another photo
/// is worse than one that says its file is missing, so the name alone is not enough:
/// <list type="bullet">
/// <item>a <c>.muninn</c> remembers the fingerprint of each file: the same content is the file, also when it was renamed;</item>
/// <item>without the same content, a file with the same name is taken only when its date is the one remembered (its tags were edited);</item>
/// <item>an old project has no fingerprints: the size of the picture and the length must fit, the candidate whose parent folders match the old path best
/// wins (<c>viaje/dia1/IMG_0001.JPG</c> beats another <c>IMG_0001.JPG</c>), and a draw between different files is left to the person.</item>
/// </list>
/// </summary>
public static class MediaRelinker
{
    /// <summary>Most files looked at (a whole disk can be chosen by mistake).</summary>
    public const int MaxFiles = 500_000;

    /// <summary>Dates are the same within this (FAT keeps them to two seconds).</summary>
    private static readonly TimeSpan SameDate = TimeSpan.FromSeconds(2);

    /// <summary>Every missing file of the project, with what the project and its package (<paramref name="known"/>, by path) know of it.</summary>
    public static IReadOnlyList<WantedMedia> Wanted(Project project, IReadOnlyDictionary<string, PackageFile> known)
    {
        var wanted = new Dictionary<string, WantedMedia>(StringComparer.Ordinal);
        foreach (var path in MediaGuard.Missing(project).Concat(MediaGuard.MissingCompanions(project)))
        {
            wanted.TryAdd(path, new WantedMedia(path, known.GetValueOrDefault(path)));
        }

        void Learn(string? path, int width, int height, double seconds)
        {
            if (path is not null && wanted.TryGetValue(path, out var w))
            {
                wanted[path] = w with { Width = w.Width > 0 ? w.Width : width, Height = w.Height > 0 ? w.Height : height, MinSeconds = Math.Max(w.MinSeconds, seconds) };
            }
        }

        foreach (var film in project.Films)
        {
            foreach (var clip in film.Tracks.Visual)
            {
                Learn(clip.Source, clip.SourceWidth, clip.SourceHeight, clip.Kind == ClipKind.Video ? clip.In : 0);
                Learn(clip.Pair?.Source, clip.Pair?.SourceWidth ?? 0, clip.Pair?.SourceHeight ?? 0, 0);
                foreach (var cell in clip.Collage?.Cells ?? [])
                {
                    Learn(cell.Source, cell.SourceWidth, cell.SourceHeight, 0);
                }
            }

            foreach (var overlay in film.Overlays)
            {
                Learn(overlay.Source, overlay.SourceWidth, overlay.SourceHeight, 0);
            }

            foreach (var song in film.Tracks.Audio.SelectMany(t => t.Songs))
            {
                // a song that repeats a part lasts longer than its file
                Learn(song.File, 0, 0, song.Loop is null ? song.In + song.Duration : song.In);
            }
        }

        return wanted.Values.ToList();
    }

    /// <param name="inUse">Files the project already uses: one of them is not taken for another only because of its name.</param>
    /// <param name="mayLook">Whether a file may be looked at, asked before anything else about it; null for all.</param>
    public static async Task<RelinkResult> FindAsync(IReadOnlyCollection<WantedMedia> wanted, string folder, IReadOnlySet<string> inUse, string cacheDir, Func<string, bool>? mayLook = null, CancellationToken ct = default)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var doubts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wanted.Count == 0 || !Directory.Exists(folder))
        {
            return new RelinkResult(found, doubts);
        }

        var names = new HashSet<string>(wanted.Select(w => Path.GetFileName(w.Path)), StringComparer.OrdinalIgnoreCase);
        var sizes = new HashSet<long>(wanted.Where(w => w.Known is { Size: > 0 }).Select(w => w.Known!.Size));
        var byName = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
        var bySize = new Dictionary<long, List<FileInfo>>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, ReturnSpecialDirectories = false };
        var seen = 0;
        var leftOut = 0;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            ct.ThrowIfCancellationRequested();
            if (++seen > MaxFiles)
            {
                break;
            }

            if (mayLook is not null && !mayLook(file.FullName))
            {
                leftOut++;
                continue;
            }

            var sameName = names.Contains(file.Name);
            var size = LengthOf(file);
            var sameSize = size is not null && sizes.Contains(size.Value);
            if (size is null || (!sameName && !sameSize) || Path.GetRelativePath(folder, file.FullName).Split(Path.DirectorySeparatorChar).Any(s => s.StartsWith('.')))
            {
                continue;
            }

            if (sameName)
            {
                Add(byName, file.Name, file);
            }

            if (sameSize)
            {
                Add(bySize, size.Value, file);
            }
        }

        var prints = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? Print(FileInfo file)
        {
            if (!prints.TryGetValue(file.FullName, out var print))
            {
                ct.ThrowIfCancellationRequested();
                prints[file.FullName] = print = FingerprintOf(file.FullName);
            }

            return print;
        }

        // the same content: it is the file, whatever it is called now
        foreach (var w in wanted)
        {
            if (w.Known is { } known && bySize.TryGetValue(known.Size, out var same)
                && Ranked(w, same).FirstOrDefault(f => Print(f) == known.Fingerprint) is { } exact)
            {
                found[w.Path] = exact.FullName;
            }
        }

        // the same name, when everything else that is known fits
        var taken = new HashSet<string>(found.Values.Concat(inUse), StringComparer.Ordinal);
        var claims = new List<(WantedMedia Wanted, string File, int Tail)>();
        foreach (var w in wanted.Where(w => !found.ContainsKey(w.Path)))
        {
            if (!byName.TryGetValue(Path.GetFileName(w.Path), out var candidates))
            {
                continue;
            }

            var fitting = new List<FileInfo>();
            foreach (var candidate in Ranked(w, candidates).Where(c => !taken.Contains(c.FullName)))
            {
                if (await FitsAsync(w, candidate, cacheDir, ct).ConfigureAwait(false))
                {
                    fitting.Add(candidate);
                }
            }

            if (fitting.Count == 0)
            {
                doubts[w.Path] = RelinkDoubt.Different;
                continue;
            }

            var tail = Tail(w, fitting[0]);
            var best = fitting.Where(f => Tail(w, f) == tail).ToList();
            if (best.Count > 1 && best.Select(Print).Distinct().Count() > 1)
            {
                doubts[w.Path] = RelinkDoubt.Several;
                continue;
            }

            claims.Add((w, best[0].FullName, tail));
        }

        // one file is not two: it goes to the one whose folders match it best, and to none in a draw
        foreach (var claim in claims.GroupBy(c => c.File, StringComparer.Ordinal))
        {
            var tail = claim.Max(c => c.Tail);
            var first = claim.Where(c => c.Tail == tail).ToList();
            foreach (var c in claim)
            {
                if (first.Count == 1 && c == first[0])
                {
                    found[c.Wanted.Path] = c.File;
                }
                else
                {
                    doubts[c.Wanted.Path] = first.Count == 1 ? RelinkDoubt.Different : RelinkDoubt.Several;
                }
            }
        }

        return new RelinkResult(found, doubts, leftOut);
    }

    /// <summary>How many trailing path segments two paths share (the file name counts as one).</summary>
    internal static int SharedTail(string a, string b)
    {
        // as an array: Split('/', '\\', options) takes the second one for a count
        char[] separators = ['/', '\\'];
        var x = a.Split(separators, StringSplitOptions.RemoveEmptyEntries);
        var y = b.Split(separators, StringSplitOptions.RemoveEmptyEntries);
        var n = 0;
        while (n < x.Length && n < y.Length && string.Equals(x[^(n + 1)], y[^(n + 1)], StringComparison.OrdinalIgnoreCase))
        {
            n++;
        }

        return n;
    }

    private static int Tail(WantedMedia wanted, FileInfo file)
    {
        return Math.Max(SharedTail(wanted.Path, file.FullName), wanted.Known is { } known ? SharedTail(known.Path, file.FullName) : 0);
    }

    private static IEnumerable<FileInfo> Ranked(WantedMedia wanted, IEnumerable<FileInfo> files)
    {
        return files.OrderByDescending(f => Tail(wanted, f)).ThenBy(f => f.FullName.Length).ThenBy(f => f.FullName, StringComparer.Ordinal);
    }

    /// <summary>Whether a file with the right name can be the one missing, by its date (when a package remembers it), picture size and length.</summary>
    private static async Task<bool> FitsAsync(WantedMedia wanted, FileInfo file, string cacheDir, CancellationToken ct)
    {
        if (wanted.Known is { } known && (file.LastWriteTimeUtc - known.Modified.ToUniversalTime()).Duration() > SameDate)
        {
            return false;
        }

        if (wanted is { Width: <= 0, MinSeconds: <= 0 })
        {
            return true;
        }

        try
        {
            var info = await MediaProbe.ProbeInfoAsync(file.FullName, cacheDir, ct).ConfigureAwait(false);
            return (wanted.Width <= 0 || wanted.Height <= 0 || (info.Width == wanted.Width && info.Height == wanted.Height))
                && (wanted.MinSeconds <= 0 || info.Duration >= wanted.MinSeconds - 1);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // it cannot be read: the film could not use it either
            return false;
        }
    }

    private static void Add<TKey>(Dictionary<TKey, List<FileInfo>> index, TKey key, FileInfo file)
        where TKey : notnull
    {
        if (!index.TryGetValue(key, out var list))
        {
            index[key] = list = [];
        }

        list.Add(file);
    }

    private static long? LengthOf(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a link to nowhere, a file removed meanwhile
            return null;
        }
    }

    private static string? FingerprintOf(string file)
    {
        try
        {
            return ProjectPackage.Fingerprint(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
