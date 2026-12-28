using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Media;

namespace Muninn.Core.Model;

/// <summary>A file the project refers to, as the package remembers it.</summary>
/// <param name="Path">Absolute path when the package was saved.</param>
/// <param name="Relative">Path relative to the package's folder (<c>./fotos/a.jpg</c>), or null when the file was outside it.</param>
/// <param name="Size">Bytes.</param>
/// <param name="Modified">Last write time (UTC) when saved; given back to a copy unpacked from the package.</param>
/// <param name="Fingerprint">Hash of the size and the first and last 64 KiB: finds the file again after it moved or was renamed.</param>
/// <param name="Entry">Where a copy lives inside the package (<c>assets/…</c>, <c>media/…</c>), or null when only referred to.</param>
/// <param name="Cited">
/// Other paths the project and its history name this file by: it was missing when the package was saved, and the film had been opened from another folder
/// than the one <paramref name="Path"/> belongs to. Absolute, and also <c>./…</c> for those in the package's folder (the project text has them so).
/// Null when they only use <paramref name="Path"/> (R4-1).
/// </param>
public sealed record PackageFile(string Path, string? Relative, long Size, DateTime Modified, string Fingerprint, string? Entry, IReadOnlyList<string>? Cited = null);

/// <summary>A result that is slow to make again (an object removed from a video), kept in the package with the clip it belongs to.</summary>
/// <param name="Ops">
/// Hash of the removals it was made for (<see cref="VideoEraseResult.OpsKey"/>): a result kept while its video was not on disk is only given back
/// to a clip whose removals are still the same. Null in packages saved before it was written.
/// </param>
/// <param name="Film">The section the clip is in: every section numbers its scenes from <c>c001</c>. Null in packages saved before there were sections.</param>
public sealed record PackageResult(string Kind, string ClipId, string Entry, string? Ops = null, string? Film = null);

/// <summary><c>manifest.json</c> of a <c>.muninn</c> package.</summary>
public sealed record PackageManifest
{
    public string Format { get; init; } = ProjectPackage.FormatName;
    public int Version { get; init; } = ProjectPackage.CurrentVersion;
    public DateTimeOffset SavedAt { get; init; }

    /// <summary>The photos, videos and songs are inside (a copy to take to another computer).</summary>
    public bool IncludesMedia { get; init; }

    public List<PackageFile> Files { get; init; } = new();
    public List<PackageResult> Results { get; init; } = new();

    /// <summary>
    /// Hash of the project text <c>history.json</c> was written with. The history goes to disk once a minute, so after a crash in between the
    /// project can be newer than its history: its redo steps then lead to a branch the person had left, and are dropped on opening.
    /// </summary>
    public string? HistoryOf { get; init; }

    /// <summary>The ids of the project's sections, in order: a save that leaves one of them out keeps a backup first. Null in packages saved before there were sections.</summary>
    public List<string>? Sections { get; init; }
}

/// <summary>How a package is written.</summary>
public sealed record PackageSaveOptions
{
    /// <summary>The undo history as the app keeps it (any JSON); null keeps the one the package already has.</summary>
    public string? HistoryJson { get; init; }

    /// <summary>Copy the photos, videos and songs into the package too.</summary>
    public bool IncludeMedia { get; init; }

    /// <summary>The app's cache: files of the project that live there (voice recordings, panoramas) and slow results are packed. Default: the platform's.</summary>
    public string? CacheDir { get; init; }

    /// <summary>
    /// Pack the slow results (objects removed from videos, hundreds of MB each). The automatic saves leave them out (they stay in the cache);
    /// closing the film, «Guardar una copia» and the command line pack them.
    /// </summary>
    public bool IncludeResults { get; init; } = true;

    /// <summary>The project file this one is a copy of: its cover design goes into the copy («Guardar una copia»).</summary>
    public string? CopyOf { get; init; }

    /// <summary>
    /// The project file the film was opened from (or last saved to), when it is now saved somewhere else («Guardar en otro sitio»). What is not on disk
    /// (photos that stayed inside it, results of videos on an unplugged disk) and the cover are taken from it, as a save takes them from the file it
    /// replaces. <see cref="CopyOf"/> is taken the same way.
    /// </summary>
    public string? From { get; init; }

    /// <summary>Told how many bytes of photos and videos have been copied, of how many (a copy with the media can be many GB).</summary>
    public Action<long, long>? Progress { get; init; }

    /// <summary>Stops a long save; the file being written is removed and the old one stays as it was.</summary>
    public CancellationToken Cancellation { get; init; }
}

/// <summary>What <see cref="ProjectPackage.Save"/> wrote.</summary>
/// <param name="ResultsLeftOut">An automatic save left out slow results that exist (they are in the cache): the next full save must pack them.</param>
public sealed record PackageSaved(bool ResultsLeftOut);

/// <summary>What <see cref="ProjectPackage.Open"/> read.</summary>
/// <param name="Project">The project, with the paths of moved or unpacked files already pointing at them.</param>
/// <param name="HistoryJson">The undo history saved with it, or null.</param>
/// <param name="RecoveredFrom">The backup it came from when the package itself was damaged.</param>
/// <param name="Relocated">Files that were found again in another place (by their fingerprint).</param>
/// <param name="Unpacked">Files that were taken out of the package (photos and videos of a copy made on another computer).</param>
/// <param name="MediaFolder">Folder the photos and videos were unpacked to, if any.</param>
public sealed record LoadedPackage(Project Project, string? HistoryJson, string? RecoveredFrom, IReadOnlyList<string> Relocated, IReadOnlyList<string> Unpacked, string? MediaFolder)
{
    /// <summary>The package was a copy with the photos and videos inside: it is saved without them from now on (they are used from where they are).</summary>
    public bool IncludedMedia { get; init; }

    /// <summary>Photos and videos packed in it that could not be unpacked (no room, nowhere to write): they show as missing and stay in the package.</summary>
    public int KeptInside { get; init; }

    /// <summary>Every folder photos and videos were unpacked to (next to the package and, once that one is full, the folder of films), in that order.</summary>
    public IReadOnlyList<string> MediaFolders { get; init; } = [];

    /// <summary>The package that was read (a backup, when the file is damaged) names photos, videos or songs inside it.</summary>
    public bool HasMediaInside { get; init; }
}

/// <summary>
/// How a project is opened when nobody is there to see it, by the agent server: nothing is written outside the cache (the cover design and the photos a package
/// carries stay inside it), and no path that the file names is looked at before <paramref name="MayLook"/> agrees.
/// </summary>
public sealed record GuardedOpening(Func<string, bool> MayLook);

/// <summary>
/// The <c>.muninn</c> project file: one zip with everything a film needs to be closed and opened again without losing anything.
/// <list type="bullet">
/// <item><c>manifest.json</c>: format, version and the files the project refers to (absolute and relative path, size, date and fingerprint).</item>
/// <item><c>project.muninn.json</c>: the project exactly as a <c>.muninn.json</c> file holds it (<see cref="ProjectStore.Serialize"/>).</item>
/// <item><c>history.json</c>: the undo and redo steps, as the app sends them.</item>
/// <item><c>cover.json</c>: the cover design, when there is one next to the package.</item>
/// <item><c>assets/</c>: files of the project that live in the app's cache (voice recordings, panoramas): they never stay behind.</item>
/// <item><c>results/</c>: objects removed from videos (minutes of work each).</item>
/// <item><c>media/</c>: the photos, videos and songs, only in a copy made with «Incluir las fotos y vídeos».</item>
/// </list>
/// Saves are atomic and keep backups like <see cref="ProjectStore"/>; a damaged package opens from its newest good backup.
/// </summary>
public static class ProjectPackage
{
    public const string Extension = ".muninn";
    public const string FormatName = "muninn-project";
    public const int CurrentVersion = 1;

    public const string ManifestEntry = "manifest.json";
    public const string ProjectEntry = "project.muninn.json";
    public const string HistoryEntry = "history.json";
    public const string CoverEntry = "cover.json";
    private const string AssetsFolder = "assets/";
    private const string MediaFolderEntry = "media/";
    private const string ResultsFolder = "results/";

    /// <summary>Room a save leaves free on top of the photos it carries over from the package it replaces.</summary>
    private const long SaveMargin = 64L << 20;
    private const string VideoEraseKind = "video-erase";

    /// <summary>Folder of the cache where the assets of opened packages are unpacked.</summary>
    public const string CacheFolder = "packages";

    private const int FingerprintChunk = 64 * 1024;

    /// <summary>Most entries a package may have (a zip with millions of tiny entries is not a film).</summary>
    internal const int MaxEntries = 100_000;

    /// <summary>Largest text entry read (project, history, manifest): a «zip bomb» or a made-up package never fills the memory.</summary>
    internal const long MaxTextBytes = 64L * 1024 * 1024;

    /// <summary>Largest cover design read from a package (the same limit as a <c>*.cover.json</c> next to it).</summary>
    internal const long MaxCoverBytes = 1024 * 1024;

    /// <summary>Disk space left free when unpacking photos and videos; what does not fit stays in the package and shows as missing.</summary>
    private const long KeepFree = 512L * 1024 * 1024;

    /// <summary>Unpacked assets of a package that is no longer where it was are removed after this long.</summary>
    internal static readonly TimeSpan OrphanAssetsAfter = TimeSpan.FromDays(30);

    /// <summary>File in each folder of unpacked assets that says which package it belongs to.</summary>
    internal const string PackageMarker = ".package";

    private static readonly JsonSerializerOptions ManifestOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Whether a path is a <c>.muninn</c> package (and not an old <c>.muninn.json</c> project).</summary>
    public static bool IsPackage(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a file is a package by its content (a zip), whatever its name: an old project renamed by hand to <c>.muninn</c> still opens as text.</summary>
    public static bool LooksLikePackage(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> head = stackalloc byte[4];
            return stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4 && head[0] == (byte)'P' && head[1] == (byte)'K' && head[2] == 3 && head[3] == 4;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a project file is read as a package: a zip always; a <c>.muninn</c> file too unless it holds plain JSON (an old project renamed by hand), so a
    /// package emptied or cut short by a full disk is opened from its backups and not taken for a text project.
    /// </summary>
    public static bool OpensAsPackage(string path)
    {
        if (LooksLikePackage(path))
        {
            return true;
        }

        if (!IsPackage(path))
        {
            return false;
        }

        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            int c;
            while ((c = reader.Read()) >= 0 && char.IsWhiteSpace((char)c))
            {
            }

            return c != '{';
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Where the cover design of a project file lives: <c>Trip.muninn</c> and <c>Trip.muninn.json</c> both give <c>Trip.cover.json</c>.</summary>
    public static string CoverPathFor(string projectPath)
    {
        var full = Path.GetFullPath(projectPath);
        var name = Path.GetFileName(full);
        var stem = name.EndsWith(".muninn.json", StringComparison.OrdinalIgnoreCase) ? name[..^".muninn.json".Length] : Path.GetFileNameWithoutExtension(name);
        return Path.Combine(Path.GetDirectoryName(full)!, stem + ".cover.json");
    }

    // ---- saving ----

    /// <summary>Bytes of the photos, videos and songs a copy with «Incluir las fotos y vídeos» packs (the files of the cache travel in every package).</summary>
    public static long MediaBytes(Project project, string? cacheDir = null)
    {
        var cacheRoot = Path.GetFullPath(cacheDir ?? Platforms.PlatformPaths.CacheRoot()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        long total = 0;
        foreach (var file in ProjectStore.Paths(project).Distinct(StringComparer.Ordinal))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && !info.FullName.StartsWith(cacheRoot, StringComparison.Ordinal))
                {
                    total += info.Length;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // a path that cannot be read is not packed either
            }
        }

        return total;
    }

    /// <summary>Writes the project (and its history, assets, slow results and, if asked, media) to <paramref name="path"/> atomically.</summary>
    public static PackageSaved Save(Project project, string path, PackageSaveOptions options)
    {
        var resultsLeftOut = false;
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var cacheDir = Path.GetFullPath(options.CacheDir ?? Platforms.PlatformPaths.CacheRoot());
        var cacheRoot = cacheDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        // the package the film's files were last written to: the one replaced, or the one a copy (or a save in another place) is made from (R3-4)
        var sourcePackage = (options.From ?? options.CopyOf) is { } other ? Path.GetFullPath(other) : full;
        var sourceDir = Path.GetDirectoryName(sourcePackage)!;
        var previous = ReadPreviousManifest(sourcePackage) ?? ReadBackupManifest(sourcePackage);
        var history = options.HistoryJson ?? ReadEntryText(sourcePackage, HistoryEntry);
        var paths = new List<string>(ProjectStore.Paths(project));
        if (history is not null)
        {
            paths.AddRange(PathsIn(history));
        }

        var dirRoot = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var distinct = paths.Distinct(StringComparer.Ordinal).ToList();
        var known = previous?.Files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // A file the project still cites but that is not on disk now (an unplugged disk, photos that did not fit when a copy was unpacked): its record
        // is kept, so it is found again by its fingerprint, and so is its copy inside the package, which may be the only one left. It is looked for by
        // the path it had, by the paths an earlier save wrote down for it, and by its path next to the package (R3-2): a package that was moved cites
        // its files from its new folder, and the history that would still name the old place may have no step from before.
        var carried = new List<PackageFile>();
        if (previous is not null)
        {
            var byCited = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
            var byRelative = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
            foreach (var file in previous.Files)
            {
                foreach (var cited in CitedPaths(file, sourceDir))
                {
                    byCited.TryAdd(cited, file);
                }

                if (file.Relative is { Length: > 2 } relative && RelativeTarget(sourceDir, relative) is { } there)
                {
                    byRelative.TryAdd(there, file);
                }
            }

            var missing = new List<(PackageFile Record, List<string> Names)>();
            var taken = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var gone in distinct.Where(f => !File.Exists(f)))
            {
                if (known!.TryGetValue(gone, out var record) || byCited.TryGetValue(gone, out record) || byRelative.TryGetValue(gone, out record))
                {
                    if (!taken.TryGetValue(record.Path, out var names))
                    {
                        taken[record.Path] = names = [];
                        missing.Add((record, names));
                    }

                    if (gone != record.Path)
                    {
                        names.Add(gone);
                    }
                }
            }

            // The record keeps the place the file had (it may come back there), and says which paths the project names it by: written in another folder,
            // neither that place nor the path next to the package is one of them (R4-1). For the same reason its path next to the package is only
            // kept in the same folder: in another one it would name a different file that happens to be called the same.
            var sameFolder = SamePath(dir, sourceDir);
            foreach (var (record, names) in missing)
            {
                var cited = names.Concat(names.Select(n => RelativeTo(dirRoot, n)).OfType<string>()).ToList();
                carried.Add(record with { Relative = sameFolder ? record.Relative : RelativeTo(dirRoot, record.Path), Cited = cited.Count == 0 ? null : cited });
            }
        }

        var previousResults = previous?.Results.Where(r => r.Kind == VideoEraseKind && r.Ops is not null).ToList() ?? [];

        // what is carried over is written again whole: a disk without room for it is said at once, not after writing GB (R3-4)
        var carriedBytes = carried.Where(c => c.Entry is not null).Sum(c => c.Size);
        if (carriedBytes > 0 && Processing.DiskSpace.Probe(dir) is { } drive && drive.Free < carriedBytes + SaveMargin)
        {
            throw new Processing.NotEnoughSpaceException(drive.Volume, carriedBytes + SaveMargin, drive.Free);
        }

        var temp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var files = new List<PackageFile>();
                    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var infos = distinct.Where(File.Exists).Select(f => new FileInfo(f)).ToList();
                    var mediaTotal = options.IncludeMedia ? infos.Where(i => !i.FullName.StartsWith(cacheRoot, StringComparison.Ordinal)).Sum(i => i.Length) : 0;
                    long mediaDone = 0;
                    foreach (var info in infos)
                    {
                        options.Cancellation.ThrowIfCancellationRequested();
                        var inCache = info.FullName.StartsWith(cacheRoot, StringComparison.Ordinal);
                        string? entry = null;
                        if (inCache || options.IncludeMedia)
                        {
                            entry = UniqueEntry(inCache ? AssetsFolder : MediaFolderEntry, info.Name, used);
                            var start = mediaDone;
                            AddFile(zip, entry, info.FullName, options.Cancellation, inCache || options.Progress is null ? null : copied => options.Progress(start + copied, mediaTotal));
                            if (!inCache)
                            {
                                mediaDone += info.Length;
                            }
                        }

                        // the fingerprint of a file that did not change since the last save is not read again (a save comes after every edit)
                        var fingerprint = known is not null && known.TryGetValue(info.FullName, out var last) && last.Size == info.Length && last.Modified == info.LastWriteTimeUtc
                            ? last.Fingerprint
                            : Fingerprint(info.FullName);
                        files.Add(new PackageFile(info.FullName, RelativeTo(dirRoot, info.FullName), info.Length, info.LastWriteTimeUtc, fingerprint, entry));
                    }

                    using var before = previous is null ? null : OpenPrevious(sourcePackage);
                    foreach (var record in carried)
                    {
                        options.Cancellation.ThrowIfCancellationRequested();
                        files.Add(record with { Entry = KeepEntry(before, zip, record, used, options.Cancellation) });
                    }

                    var results = new List<PackageResult>();
                    foreach (var (film, clip) in project.Films.SelectMany(f => f.Tracks.Visual.Select(c => (f, c))))
                    {
                        options.Cancellation.ThrowIfCancellationRequested();
                        var ops = VideoEraseResult.Active(clip);
                        if (ops.Count == 0)
                        {
                            continue;
                        }

                        var opsKey = VideoEraseResult.OpsKey(ops);
                        var result = File.Exists(clip.Source) ? VideoEraseResult.FilePath(cacheDir, VideoEraseResult.Key(clip.Source, ops)) : null;
                        if (result is not null && File.Exists(result) && !options.IncludeResults)
                        {
                            resultsLeftOut = true;
                        }
                        else if (result is not null && File.Exists(result))
                        {
                            var entry = UniqueEntry(ResultsFolder + VideoEraseKind + "/", Path.GetFileName(result), used);
                            AddFile(zip, entry, result, options.Cancellation, null);
                            results.Add(new PackageResult(VideoEraseKind, clip.Id, entry, opsKey, film.Id));
                        }
                        else if (ResultOf(previousResults, project, film.Id, clip.Id, opsKey) is { } kept && KeepResult(before, zip, kept.Entry, used, options.Cancellation) is { } entry)
                        {
                            // Not in the cache (its video is on an unplugged disk, or the cache was emptied): the one in the package may be the only one
                            // left, minutes of work. It is carried over while its removals stay the same, also by the automatic saves (R3-3).
                            results.Add(kept with { ClipId = clip.Id, Entry = entry, Film = film.Id });
                            if (result is not null)
                            {
                                // the video is back: the cache gets the result again, so the preview and the export use it without opening the film anew
                                Quietly(() => Unpack(before!, kept.Entry, Inside(Path.GetDirectoryName(result)!, Path.GetFileName(result)), null));
                            }
                        }
                    }

                    var projectText = ProjectStore.Serialize(project, dir);
                    AddText(zip, ProjectEntry, projectText);
                    if (history is not null)
                    {
                        AddText(zip, HistoryEntry, history);
                    }

                    // the history is written for this project, or kept from the last save (then it belongs to the project that save had)
                    var historyOf = history is null ? null : options.HistoryJson is not null ? ShortHash(projectText) : previous?.HistoryOf;

                    // a copy takes the cover design of the film it copies; a save keeps the one next to it (or the one it already had)
                    var source = sourcePackage;
                    var cover = CoverPathFor(source);
                    var coverText = File.Exists(cover) ? File.ReadAllText(cover) : ReadEntryText(source, CoverEntry);
                    if (coverText is not null && Encoding.UTF8.GetByteCount(coverText) <= MaxCoverBytes)
                    {
                        AddText(zip, CoverEntry, coverText);
                    }

                    // The manifest goes last: a package cut short before it is plainly damaged and opens from a backup.
                    var manifest = new PackageManifest { SavedAt = DateTimeOffset.Now, IncludesMedia = options.IncludeMedia, Files = files, Results = results, HistoryOf = historyOf, Sections = project.Films.Select(f => f.Id).ToList() };
                    AddText(zip, ManifestEntry, JsonSerializer.Serialize(manifest, ManifestOptions));
                }

                stream.Flush(flushToDisk: true);
            }

            if (!options.IncludeMedia)
            {
                // a copy with the photos and videos is as big as they are: ten backups of it would fill the disk. The backups of a package leave
                // out the slow results (hundreds of MB each, and still in the cache): only the project, its history and its small assets.
                // A save that leaves a whole section out keeps the file as it was, however recent the last backup is.
                var gone = previous?.Sections is { } sections && SamePath(sourcePackage, full) && sections.Except(project.Films.Select(f => f.Id), StringComparer.Ordinal).Any();
                ProjectStore.KeepBackup(full, CopyWithoutResults, always: gone);
            }

            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return new PackageSaved(resultsLeftOut);
    }

    /// <summary>The project inside a package, without unpacking anything (the command line, the disc queue).</summary>
    public static Project Read(string path)
    {
        var full = Path.GetFullPath(path);
        using var zip = OpenZip(full);
        CheckManifest(zip);
        return ProjectStore.FromText(EntryText(zip, ProjectEntry) ?? throw new InvalidDataException("The package has no project."), Path.GetDirectoryName(full)!);
    }

    // ---- opening ----

    /// <summary>
    /// Opens a package: assets are unpacked into the cache, photos and videos packed in it (when they are not on this computer) into a folder next to it,
    /// files that moved are found again by their fingerprint, and slow results are put back where the app looks for them. A damaged package opens from its
    /// newest good backup; one made by a newer Muninn throws (see <see cref="ProjectStore.IsNewerVersion"/>).
    /// </summary>
    public static LoadedPackage Open(string path, string cacheDir, string? mediaFallback = null, GuardedOpening? guarded = null)
    {
        var full = Path.GetFullPath(path);
        try
        {
            return OpenFrom(full, full, cacheDir, null, mediaFallback, guarded);
        }
        catch (Exception ex) when (IsDamage(ex) && !ProjectStore.IsNewerVersion(ex))
        {
            foreach (var backup in ProjectStore.Backups(full).Where(b => guarded?.MayLook(b) ?? true))
            {
                try
                {
                    return OpenFrom(backup, full, cacheDir, backup, mediaFallback, guarded);
                }
                catch (Exception bad) when (IsDamage(bad) || bad is IOException)
                {
                    // try the one before
                }
            }

            throw;
        }
    }

    private static bool IsDamage(Exception ex)
    {
        return ex is InvalidDataException or JsonException or ArgumentException or NullReferenceException or EndOfStreamException;
    }

    private static LoadedPackage OpenFrom(string zipPath, string packagePath, string cacheDir, string? recoveredFrom, string? mediaFallback, GuardedOpening? guarded)
    {
        bool Look(string file) => guarded is null || guarded.MayLook(file);
        using var zip = OpenZip(zipPath);
        var manifest = CheckManifest(zip);
        var dir = Path.GetDirectoryName(packagePath)!;
        var text = EntryText(zip, ProjectEntry) ?? throw new InvalidDataException("The package has no project.");
        var project = ProjectStore.FromText(text, dir, guarded);
        var history = EntryText(zip, HistoryEntry);
        if (history is not null && manifest.HistoryOf is { } historyOf && historyOf != ShortHash(text))
        {
            // the film was saved after its history (a crash before the minute was up): its redo steps are gone
            history = WithoutFuture(history);
        }

        if (history is not null)
        {
            history = CheckedHistory(history);
        }

        var assets = Path.Combine(cacheDir, CacheFolder, ShortHash(packagePath));
        var packagesRoot = Path.Combine(cacheDir, CacheFolder) + Path.DirectorySeparatorChar;
        var assetsRoot = assets + Path.DirectorySeparatorChar;

        // The photos and videos of a copy go next to it; when that folder cannot be written (a read-only card, a network share, a disc) or has no room,
        // into the folder of Muninn's films. A guarded opening leaves them in the package.
        var mediaFolders = new List<string> { Path.Combine(dir, MediaFolderName(packagePath)) };
        if (mediaFallback is not null)
        {
            mediaFolders.Add(Path.Combine(mediaFallback, MediaFolderName(packagePath)));
        }

        var blockedFolders = new HashSet<string>(StringComparer.Ordinal);
        string? mediaFolder = null;
        var usedFolders = new List<string>();
        var keptInside = 0;
        var relocated = new List<string>();
        var unpacked = new List<string>();
        var moves = new List<(string From, string To)>();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var search = new FolderIndex(dir);
        var unpackedAssets = new HashSet<string>(StringComparer.Ordinal);
        var citedAs = new List<(string Cited, string Found)>();

        foreach (var file in manifest.Files)
        {
            string? found = null;
            if (file.Entry is { } entry && entry.StartsWith(AssetsFolder, StringComparison.Ordinal))
            {
                // The cache copy, if it is still there and the same, is used as it is; but not one in the folder of another package (this one before it
                // was renamed or moved): that folder is tidied away once it has been unused for a month, so the file is brought into this package's own.
                var target = Inside(assets, SafeEntryName(entry, AssetsFolder));
                var there = Look(file.Path) && File.Exists(file.Path) && Matches(file.Path, file);
                var otherPackage = there && OnPath(file.Path, packagesRoot) && !OnPath(file.Path, assetsRoot);
                found = there && !otherPackage ? file.Path : Quietly(() => Unpack(zip, entry, target, file)) ?? (there ? Quietly(() => CopyTo(file.Path, target, file)) ?? file.Path : null);
                unpackedAssets.Add(target);
            }
            else
            {
                // checked before anything is looked for: a package that names a place outside its folder is refused whole
                var name = file.Entry is { } media ? SafeEntryName(media, MediaFolderEntry) : null;
                foreach (var folder in mediaFolders)
                {
                    Inside(folder, name ?? "x");
                }

                found = Locate(file, dir, moves, search, guarded);
                if (found is null && name is not null)
                {
                    foreach (var folder in mediaFolders.Where(f => guarded is null && !blockedFolders.Contains(f)))
                    {
                        try
                        {
                            found = Unpack(zip, file.Entry!, Inside(folder, name), file, out var noRoom);
                            if (found is not null || !noRoom)
                            {
                                if (found is not null)
                                {
                                    mediaFolder ??= folder;
                                    if (!usedFolders.Contains(folder))
                                    {
                                        usedFolders.Add(folder);
                                    }
                                }

                                break;
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // the folder cannot be written: the next one, and this one is not tried again
                            blockedFolders.Add(folder);
                        }
                    }

                    if (found is not null)
                    {
                        unpacked.Add(found);
                    }
                    else
                    {
                        keptInside++;
                    }
                }
                else if (found is not null && !SameText(found, file.Path) && (file.Relative is null || !SamePath(found, Path.Combine(dir, file.Relative[2..]))))
                {
                    relocated.Add(found);
                }
            }

            if (found is not null)
            {
                map[file.Path] = found;
                if (file.Relative is { } relative)
                {
                    map[Path.GetFullPath(Path.Combine(dir, relative[2..].Replace('/', Path.DirectorySeparatorChar)))] = found;
                }

                citedAs.AddRange(CitedPaths(file, dir).Select(cited => (cited, found)));
            }
        }

        // the other paths the project names a file by, after the files that are really there (R4-1)
        foreach (var (cited, found) in citedAs)
        {
            map.TryAdd(cited, found);
        }

        string Map(string value) => map.TryGetValue(value, out var to) ? to : value;
        project = ProjectSanitizer.Sanitize(ProjectStore.MapPaths(project, Map));
        if (history is not null)
        {
            history = MapHistory(history, Map);
        }

        RestoreResults(zip, manifest, project, cacheDir, guarded);
        if (guarded is null)
        {
            RestoreCover(zip, packagePath);
        }

        var inUse = new List<string>(ProjectStore.Paths(project));
        if (history is not null)
        {
            inUse.AddRange(PathsIn(history));
        }

        TidyAssets(cacheDir, assets, packagePath, unpackedAssets, inUse, orphans: guarded is null);
        return new LoadedPackage(project, history, recoveredFrom, relocated, unpacked, mediaFolder) { IncludedMedia = manifest.IncludesMedia, KeptInside = keptInside, MediaFolders = usedFolders, HasMediaInside = manifest.Files.Any(f => f.Entry?.StartsWith(MediaFolderEntry, StringComparison.Ordinal) == true) };
    }

    /// <summary>
    /// Where a file the package refers to is now: where it was, next to the package (its relative path), beside another file that moved the same way, or
    /// anywhere in the package's folder with the same name (or size) and fingerprint. Null when it is nowhere to be found.
    /// </summary>
    internal static string? Locate(PackageFile file, string packageDir, List<(string From, string To)> moves, FolderIndex? index = null, GuardedOpening? guarded = null)
    {
        bool There(string path) => (guarded is null || guarded.MayLook(path)) && File.Exists(path);
        if (There(file.Path))
        {
            return file.Path;
        }

        if (file.Relative is { Length: > 2 } relative)
        {
            var local = Path.GetFullPath(Path.Combine(packageDir, relative[2..].Replace('/', Path.DirectorySeparatorChar)));
            if (There(local))
            {
                return local;
            }
        }

        var name = Path.GetFileName(file.Path);
        var oldDir = Path.GetDirectoryName(file.Path) ?? "";
        foreach (var (from, to) in moves)
        {
            if (SameText(from, oldDir))
            {
                var candidate = Path.Combine(to, name);
                if (There(candidate) && Matches(candidate, file))
                {
                    return candidate;
                }
            }
        }

        var found = (index ?? new FolderIndex(packageDir)).Find(file, guarded);
        if (found is not null)
        {
            moves.Add((oldDir, Path.GetDirectoryName(found)!));
        }

        return found;
    }

    /// <summary>Whether a file is the one the package remembers: same size and fingerprint.</summary>
    internal static bool Matches(string path, PackageFile file)
    {
        try
        {
            return new FileInfo(path).Length == file.Size && Fingerprint(path) == file.Fingerprint;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Hash of the size and the first and last 64 KiB of a file: quick even for a long video, and enough to tell two photos apart.</summary>
    public static string Fingerprint(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = stream.Length;
        sha.AppendData(BitConverter.GetBytes(length));
        var buffer = new byte[FingerprintChunk];
        var read = stream.ReadAtLeast(buffer, (int)Math.Min(FingerprintChunk, length), throwOnEndOfStream: false);
        sha.AppendData(buffer, 0, read);
        if (length > FingerprintChunk)
        {
            stream.Seek(Math.Max(FingerprintChunk, length - FingerprintChunk), SeekOrigin.Begin);
            read = stream.ReadAtLeast(buffer, (int)Math.Min(FingerprintChunk, length - stream.Position), throwOnEndOfStream: false);
            sha.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant()[..32];
    }

    // ---- pieces ----

    /// <summary>Folder next to the package where the photos and videos of a copy are unpacked (<c>Trip.muninn</c> gives <c>Trip (fotos y vídeos)</c>).</summary>
    public static string MediaFolderName(string packagePath)
    {
        return Path.GetFileNameWithoutExtension(packagePath) + " (" + Localization.Loc.T("server.package.mediaFolder") + ")";
    }

    private static ZipArchive OpenZip(string path)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(path);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("The file is not a Muninn project (damaged package).", ex);
        }

        if (zip.Entries.Count > MaxEntries)
        {
            zip.Dispose();
            throw new InvalidDataException("The file is not a Muninn project (too many entries).");
        }

        return zip;
    }

    private static PackageManifest CheckManifest(ZipArchive zip)
    {
        var text = EntryText(zip, ManifestEntry) ?? throw new InvalidDataException("The file is not a Muninn project (no manifest).");
        var manifest = JsonSerializer.Deserialize<PackageManifest>(text, ManifestOptions) ?? throw new InvalidDataException("Empty manifest.");
        if (manifest.Format != FormatName)
        {
            throw new InvalidDataException("The file is not a Muninn project.");
        }

        if (manifest.Files.Count > MaxEntries || manifest.Results.Count > MaxEntries)
        {
            throw new InvalidDataException("The file is not a Muninn project (too many files).");
        }

        foreach (var result in manifest.Results)
        {
            SafeEntryName(result.Entry, ResultsFolder + VideoEraseKind + "/");
        }

        // a relative path is «./» and a path inside the package's folder; anything else is forgotten (the file is still looked for by its fingerprint)
        if (manifest.Files.Any(f => f.Relative is not null && !PlainRelative(f.Relative)))
        {
            manifest = manifest with { Files = manifest.Files.Select(f => f.Relative is null || PlainRelative(f.Relative) ? f : f with { Relative = null }).ToList() };
        }

        if (manifest.Version > CurrentVersion)
        {
            var newer = new InvalidDataException($"The project was made by a newer version of Muninn (package version {manifest.Version}, this one reads {CurrentVersion}). Update Muninn to open it.");
            newer.Data[ProjectStore.NewerVersionKey] = manifest.Version;
            throw newer;
        }

        return manifest;
    }

    internal static bool PlainRelative(string relative)
    {
        if (!relative.StartsWith("./", StringComparison.Ordinal) || relative.Length <= 2 || relative.IndexOf('\0') >= 0)
        {
            return false;
        }

        var rest = relative[2..];
        return !Path.IsPathRooted(rest) && !(OperatingSystem.IsWindows() && rest.Contains(':')) && rest.Split('/', '\\').All(part => part.Length > 0 && part is not ("." or ".."));
    }

    private static string? EntryText(ZipArchive zip, string name, long limit = MaxTextBytes)
    {
        var entry = zip.GetEntry(name);
        if (entry is null)
        {
            return null;
        }

        if (entry.Length > limit)
        {
            throw new InvalidDataException($"The entry {name} of the package is too big.");
        }

        // the size in the zip is what it says it is; the reader stops at it whatever the data inflates to
        using var bounded = new BoundedStream(entry.Open(), entry.Length);
        using var reader = new StreamReader(bounded, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The package that is about to be replaced, to copy from it what is not on disk any more; null when there is none or it cannot be read.</summary>
    private static ZipArchive? OpenPrevious(string packagePath)
    {
        try
        {
            return File.Exists(packagePath) ? ZipFile.OpenRead(packagePath) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the entry of a file that is missing now from the package being replaced into the new one; its new name, or null when it had none (or it
    /// cannot be read: the record still finds the file again by its fingerprint).
    /// </summary>
    private static string? KeepEntry(ZipArchive? before, ZipArchive zip, PackageFile record, HashSet<string> used, CancellationToken cancellation)
    {
        if (before is null || record.Entry is not { } name)
        {
            return null;
        }

        var folder = name.StartsWith(AssetsFolder, StringComparison.Ordinal) ? AssetsFolder : name.StartsWith(MediaFolderEntry, StringComparison.Ordinal) ? MediaFolderEntry : null;
        try
        {
            if (folder is null || before.GetEntry(name) is not { } source || source.Length != record.Size)
            {
                return null;
            }

            var entry = UniqueEntry(folder, SafeEntryName(name, folder), used);
            CopyEntry(source, zip, entry, cancellation);
            return entry;
        }
        catch (InvalidDataException)
        {
            // a damaged entry is not carried over
            return null;
        }
    }

    /// <summary>Copies a slow result from the package being replaced into the new one; its new name, or null when it is not there or cannot be read.</summary>
    private static string? KeepResult(ZipArchive? before, ZipArchive zip, string name, HashSet<string> used, CancellationToken cancellation)
    {
        var folder = ResultsFolder + VideoEraseKind + "/";
        try
        {
            if (before?.GetEntry(name) is not { } source)
            {
                return null;
            }

            var entry = UniqueEntry(folder, SafeEntryName(name, folder), used);
            CopyEntry(source, zip, entry, cancellation);
            return entry;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void CopyEntry(ZipArchiveEntry source, ZipArchive zip, string entry, CancellationToken cancellation)
    {
        var copy = zip.CreateEntry(entry, CompressionLevel.NoCompression);
        copy.LastWriteTime = source.LastWriteTime;
        using var input = new BoundedStream(source.Open(), source.Length);
        using var output = copy.Open();
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
        }
    }

    /// <summary>Where a relative path of the manifest (<c>./fotos/a.jpg</c>) is next to a package in <paramref name="dir"/>; null for one that is odd.</summary>
    private static string? RelativeTarget(string dir, string relative)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(dir, relative[2..].Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The path of a file next to the package (<c>./fotos/a.jpg</c>), or null when it is not in its folder (<paramref name="dirRoot"/> ends in a separator).</summary>
    private static string? RelativeTo(string dirRoot, string file)
    {
        return file.StartsWith(dirRoot, StringComparison.Ordinal) ? "./" + file[dirRoot.Length..].Replace(Path.DirectorySeparatorChar, '/') : null;
    }

    /// <summary>The other paths the project names a file by (<see cref="PackageFile.Cited"/>), for a package in <paramref name="dir"/>; odd ones are left out.</summary>
    private static IEnumerable<string> CitedPaths(PackageFile file, string dir)
    {
        foreach (var cited in file.Cited ?? [])
        {
            if (string.IsNullOrEmpty(cited))
            {
                continue;
            }

            var path = !cited.StartsWith("./", StringComparison.Ordinal) ? cited : PlainRelative(cited) ? RelativeTarget(dir, cited) : null;
            if (path is not null)
            {
                yield return path;
            }
        }
    }

    /// <summary>The manifest of the package that is about to be replaced (to reuse the fingerprints of files that did not change), or null.</summary>
    private static PackageManifest? ReadPreviousManifest(string packagePath)
    {
        try
        {
            return ReadEntryText(packagePath, ManifestEntry) is { } text ? JsonSerializer.Deserialize<PackageManifest>(text, ManifestOptions) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The manifest of the newest readable backup of a package that is damaged: the film was opened from it, and what it remembers of the files that are
    /// missing now must not be lost with the first save. The copies it lists were in the damaged file, so they are not looked for.
    /// </summary>
    private static PackageManifest? ReadBackupManifest(string packagePath)
    {
        if (!File.Exists(packagePath))
        {
            return null;
        }

        return ProjectStore.Backups(packagePath).Select(ReadPreviousManifest).FirstOrDefault(m => m is not null) is { } manifest
            ? manifest with { Files = manifest.Files.Select(f => f with { Entry = null }).ToList(), Results = [] }
            : null;
    }

    /// <summary>
    /// What a <c>.muninn</c> remembers of the files it names, by each of the paths the opened project can name them by (the place they had, their path
    /// next to the package, the ones an earlier save wrote down). Empty for an old <c>.muninn.json</c> or a package that cannot be read.
    /// </summary>
    public static IReadOnlyDictionary<string, PackageFile> Remembered(string path)
    {
        var records = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
        var full = Path.GetFullPath(path);
        if ((ReadPreviousManifest(full) ?? ReadBackupManifest(full)) is not { } manifest)
        {
            return records;
        }

        var dir = Path.GetDirectoryName(full)!;
        foreach (var file in manifest.Files)
        {
            records.TryAdd(file.Path, file);
        }

        foreach (var file in manifest.Files)
        {
            foreach (var cited in CitedPaths(file, dir))
            {
                records.TryAdd(cited, file);
            }
        }

        foreach (var file in manifest.Files)
        {
            if (file.Relative is { } relative && PlainRelative(relative) && RelativeTarget(dir, relative) is { } there)
            {
                records.TryAdd(there, file);
            }
        }

        return records;
    }

    /// <summary>The text of one entry of an existing package, or null when there is no package, no such entry or it cannot be read.</summary>
    private static string? ReadEntryText(string packagePath, string name)
    {
        if (!File.Exists(packagePath))
        {
            return null;
        }

        try
        {
            using var zip = ZipFile.OpenRead(packagePath);
            return EntryText(zip, name);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The name of a file inside one folder of the package (<c>assets/voz.wav</c> gives <c>voz.wav</c>). The names come from the package itself, which may
    /// have been made by anyone: only one plain name right inside the folder is accepted, never <c>..</c>, a separator, a drive or an absolute path.
    /// </summary>
    internal static string SafeEntryName(string entry, string folder)
    {
        if (!entry.StartsWith(folder, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The package names a file outside {folder}: {entry}");
        }

        var name = entry[folder.Length..];
        if (name.Length is 0 or > 255 || name is "." or ".." || name.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
        {
            throw new InvalidDataException($"The package has an entry with a name that is not allowed: {entry}");
        }

        return name;
    }

    /// <summary>Path of <paramref name="name"/> inside <paramref name="folder"/>; throws if it would land anywhere else.</summary>
    internal static string Inside(string folder, string name)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, name));
        if (!full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || full.Length == root.Length)
        {
            throw new InvalidDataException($"The package names a file outside its folder: {name}");
        }

        return full;
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private static void AddFile(ZipArchive zip, string name, string file, CancellationToken cancellation, Action<long>? progress)
    {
        // photos, videos and sound are compressed already: stored as they are, saving is a plain copy
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        entry.LastWriteTime = File.GetLastWriteTime(file);
        using var target = entry.Open();
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[1024 * 1024];
        long copied = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
            copied += read;
            progress?.Invoke(copied);
        }
    }

    /// <summary>A backup of a package: the same zip without the slow results (they are big and stay in the cache).</summary>
    private static void CopyWithoutResults(string from, string to)
    {
        using var source = ZipFile.OpenRead(from);
        using var stream = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        using var target = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var entry in source.Entries.Where(e => !e.FullName.StartsWith(ResultsFolder, StringComparison.Ordinal) && !e.FullName.StartsWith(MediaFolderEntry, StringComparison.Ordinal)))
        {
            var copy = target.CreateEntry(entry.FullName, entry.FullName.StartsWith(AssetsFolder, StringComparison.Ordinal) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            copy.LastWriteTime = entry.LastWriteTime;
            using var input = entry.Open();
            using var output = copy.Open();
            input.CopyTo(output);
        }
    }

    private static string UniqueEntry(string folder, string name, HashSet<string> used)
    {
        var safe = string.Concat(name.Select(c => c is '/' or '\\' or ':' ? '_' : c));
        var entry = folder + safe;
        for (var n = 2; !used.Add(entry); n++)
        {
            entry = folder + Path.GetFileNameWithoutExtension(safe) + $" ({n})" + Path.GetExtension(safe);
        }

        return entry;
    }

    /// <summary>
    /// Copies an entry to <paramref name="target"/> (unless the same file is there already); null when the entry is missing, is not the size the manifest
    /// says, or does not fit on the disk. <paramref name="target"/> must come from <see cref="Inside"/>.
    /// </summary>
    private static string? Unpack(ZipArchive zip, string entryName, string target, PackageFile? file)
    {
        return Unpack(zip, entryName, target, file, out _);
    }

    /// <summary>As <see cref="Unpack(ZipArchive, string, string, PackageFile?)"/>; <paramref name="noRoom"/> says the null was for want of disk space.</summary>
    private static string? Unpack(ZipArchive zip, string entryName, string target, PackageFile? file, out bool noRoom)
    {
        noRoom = false;
        var entry = zip.GetEntry(entryName);
        if (entry is null || (file is not null && entry.Length != file.Size))
        {
            return null;
        }

        var full = Path.GetFullPath(target);
        if (file is not null && File.Exists(full) && Matches(full, file))
        {
            return full;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (FreeSpace(Path.GetDirectoryName(full)!) is { } free && free - entry.Length < KeepFree)
        {
            // what does not fit stays in the package: the file shows as missing, and the film opens
            noRoom = true;
            return null;
        }

        var temp = full + ".part";
        try
        {
            using (var source = new BoundedStream(entry.Open(), entry.Length))
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(output);
            }

            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        if (file is not null)
        {
            // the date travels too: caches keyed on it (removed objects, analysis) still fit
            File.SetLastWriteTimeUtc(full, file.Modified);
        }

        return full;
    }

    /// <summary>The result of <paramref name="action"/>, or null when the disk refuses it (a read-only or full cache): the file then shows as missing.</summary>
    private static string? Quietly(Func<string?> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Copies a file the package remembers to <paramref name="target"/>, with its date; the target.</summary>
    private static string CopyTo(string from, string target, PackageFile file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(from, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, file.Modified);
        return target;
    }

    /// <summary>Whether <paramref name="path"/> is inside the folder <paramref name="root"/> (given with its trailing separator).</summary>
    private static bool OnPath(string path, string root)
    {
        try
        {
            return Path.GetFullPath(path).StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// The result the last save kept for a clip, made for the removals it has now: that of its own section, or, for a scene that was moved to another
    /// section, the one it had there, when that is the only one it can be and the scene is no longer in that section.
    /// </summary>
    private static PackageResult? ResultOf(List<PackageResult> results, Project project, string film, string clip, string ops)
    {
        var same = results.Where(r => r.Ops == ops).ToList();
        if (same.FirstOrDefault(r => r.ClipId == clip && (r.Film is null || r.Film == film)) is { } own)
        {
            return own;
        }

        var left = same.Where(r => r.Film is { } from && from != film && !project.Films.Any(f => f.Id == from && f.Tracks.Visual.Any(c => c.Id == r.ClipId && VideoEraseResult.OpsKey(VideoEraseResult.Active(c)) == ops))).ToList();
        return left.Count == 1 ? left[0] : null;
    }

    /// <summary>Puts the removed-object videos back in the cache under the key their clip has now (the source may have moved).</summary>
    private static void RestoreResults(ZipArchive zip, PackageManifest manifest, Project project, string cacheDir, GuardedOpening? guarded)
    {
        foreach (var result in manifest.Results.Where(r => r.Kind == VideoEraseKind))
        {
            // a package from before there were sections says no film: it has only one
            var films = result.Film is { } id ? project.Films.Where(f => f.Id == id) : project.Films.Take(1);
            if (films.SelectMany(f => f.Tracks.Visual).FirstOrDefault(c => c.Id == result.ClipId) is not { } clip || !(guarded?.MayLook(clip.Source) ?? true) || !File.Exists(clip.Source))
            {
                continue;
            }

            var ops = VideoEraseResult.Active(clip);
            if (ops.Count == 0 || (result.Ops is { } made && made != VideoEraseResult.OpsKey(ops)))
            {
                // a result made for other removals than the clip has now is not given back under their key
                continue;
            }

            var target = VideoEraseResult.FilePath(cacheDir, VideoEraseResult.Key(clip.Source, ops));
            if (!File.Exists(target))
            {
                try
                {
                    Unpack(zip, result.Entry, Inside(Path.GetDirectoryName(target)!, Path.GetFileName(target)), null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // the result is made again when it is needed
                }
            }
        }
    }

    /// <summary>The cover design goes back next to the package when it is not there (the package was copied alone).</summary>
    private static void RestoreCover(ZipArchive zip, string packagePath)
    {
        var cover = CoverPathFor(packagePath);
        if (File.Exists(cover))
        {
            return;
        }

        try
        {
            // a cover design is a small text: one over the limit is a damaged (or made-up) package, and the film opens without it
            if (EntryText(zip, CoverEntry, MaxCoverBytes) is not { } text)
            {
                return;
            }

            File.WriteAllText(cover, text, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // a read-only folder, or a cover design too big: the film opens without it
        }
    }

    /// <summary>
    /// Keeps the cache of unpacked assets tidy: files of this package's folder the project no longer cites are removed, and so are the folders of packages
    /// that are no longer where they were (moved, renamed or deleted) and have not been opened for a month. They come back from the package if it opens again.
    /// </summary>
    private static void TidyAssets(string cacheDir, string assets, string packagePath, HashSet<string> cited, IReadOnlyCollection<string> inUse, bool orphans)
    {
        try
        {
            if (Directory.Exists(assets))
            {
                foreach (var file in Directory.EnumerateFiles(assets))
                {
                    if (!cited.Contains(Path.GetFullPath(file)) && Path.GetFileName(file) != PackageMarker)
                    {
                        File.Delete(file);
                    }
                }

                if (cited.Count > 0 || Directory.EnumerateFileSystemEntries(assets).Any())
                {
                    File.WriteAllText(Path.Combine(assets, PackageMarker), packagePath, new UTF8Encoding(false));
                }
                else
                {
                    Directory.Delete(assets);
                }
            }

            var all = Path.Combine(cacheDir, CacheFolder);
            if (!orphans || !Directory.Exists(all))
            {
                return;
            }

            foreach (var folder in Directory.EnumerateDirectories(all))
            {
                var marker = Path.Combine(folder, PackageMarker);
                if (SamePath(folder, assets) || !File.Exists(marker) || DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) < OrphanAssetsAfter)
                {
                    continue;
                }

                // never a folder the film just opened points into (a file that could not be brought into this package's own folder)
                var root = folder + Path.DirectorySeparatorChar;
                var owner = File.ReadAllText(marker).Trim();
                if (owner.Length > 0 && !File.Exists(owner) && !inUse.Any(p => OnPath(p, root)))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tidying never stops a film from opening
        }
    }

    /// <summary>
    /// The history with each step checked like the project itself (<see cref="ProjectStore.FromText"/>): a step from another version, or one that is not a
    /// project, is left out, and absurd values are brought into range before «Deshacer» can send them to the server.
    /// </summary>
    internal static string CheckedHistory(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject node)
            {
                return json;
            }

            foreach (var side in new[] { "past", "future" })
            {
                if (node[side] is not JsonArray steps)
                {
                    continue;
                }

                var kept = new JsonArray();
                foreach (var step in steps)
                {
                    if (CheckedStep(step) is { } good)
                    {
                        kept.Add(good);
                    }
                }

                node[side] = kept;
            }

            return node.ToJsonString();
        }
        catch (JsonException)
        {
            // a history that cannot be read is dealt with by the app (the film opens without its undo steps)
            return json;
        }
    }

    private static JsonNode? CheckedStep(JsonNode? step)
    {
        if (step is not JsonObject)
        {
            return null;
        }

        try
        {
            var project = step.Deserialize<Project>(ProjectJson.Options);
            if (project is null || !ProjectStore.Reads(project.Version))
            {
                return null;
            }

            return JsonSerializer.SerializeToNode(ProjectSections.Normalize(ProjectSanitizer.Sanitize(project)), ProjectJson.Options);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>The history with its redo steps dropped.</summary>
    private static string WithoutFuture(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject node && node.ContainsKey("future"))
            {
                node["future"] = new JsonArray();
                return node.ToJsonString();
            }
        }
        catch (JsonException)
        {
            // a history that cannot be read is dealt with by the app
        }

        return json;
    }

    private static long? FreeSpace(string folder)
    {
        // the same probe the exports use (and the tests replace)
        return Processing.DiskSpace.Probe(folder)?.Free;
    }

    private static IEnumerable<string> PathsIn(string json)
    {
        var paths = new List<string>();
        try
        {
            ProjectStore.RewritePaths(JsonNode.Parse(json), value =>
            {
                if (Path.IsPathRooted(value))
                {
                    paths.Add(value);
                }

                return value;
            });
        }
        catch (JsonException)
        {
            // a history that cannot be read keeps no files
        }

        return paths;
    }

    private static string MapHistory(string json, Func<string, string> map)
    {
        try
        {
            var node = JsonNode.Parse(json);
            ProjectStore.RewritePaths(node, map);
            return node?.ToJsonString() ?? json;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static bool SamePath(string a, string b)
    {
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>The same for two paths that are full already. It does not ask the disk, as <see cref="Path.GetFullPath(string)"/> may on Windows (short names).</summary>
    private static bool SameText(string a, string b)
    {
        return string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static string ShortHash(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
    }
}

/// <summary>
/// The files of a package's folder, walked once per opening and grouped by size: every file that moved is then found with a lookup, not a new walk
/// (300 missing photos in a big home folder would otherwise be millions of disk reads).
/// </summary>
internal sealed class FolderIndex
{
    /// <summary>How deep the folder of the package is searched for files that moved.</summary>
    private const int Depth = 4;

    /// <summary>At most this many files are looked at (a package saved in a huge folder must still open quickly).</summary>
    private const int Budget = 20000;
    private readonly string _root;
    private Dictionary<long, List<string>>? _bySize;

    public FolderIndex(string root)
    {
        _root = root;
    }

    /// <summary>A file with the same size and fingerprint, one with the same name first; null when there is none.</summary>
    public string? Find(PackageFile file, GuardedOpening? guarded = null)
    {
        _bySize ??= Walk();
        if (!_bySize.TryGetValue(file.Size, out var candidates))
        {
            return null;
        }

        var name = Path.GetFileName(file.Path);
        foreach (var candidate in candidates.OrderByDescending(c => string.Equals(Path.GetFileName(c), name, StringComparison.OrdinalIgnoreCase)))
        {
            if ((guarded?.MayLook(candidate) ?? true) && ProjectPackage.Matches(candidate, file))
            {
                return candidate;
            }
        }

        return null;
    }

    private Dictionary<long, List<string>> Walk()
    {
        var bySize = new Dictionary<long, List<string>>();
        var budget = Budget;
        var queue = new Queue<(DirectoryInfo Dir, int Depth)>();
        queue.Enqueue((new DirectoryInfo(_root), 0));
        while (queue.Count > 0 && budget > 0)
        {
            var (current, depth) = queue.Dequeue();
            List<FileSystemInfo> entries;
            try
            {
                entries = current.EnumerateFileSystemInfos().ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (--budget <= 0)
                {
                    break;
                }

                if (entry is DirectoryInfo folder)
                {
                    if (depth < Depth && !folder.Name.StartsWith('.') && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        queue.Enqueue((folder, depth + 1));
                    }
                }
                else if (entry is FileInfo info)
                {
                    if (!bySize.TryGetValue(info.Length, out var list))
                    {
                        bySize[info.Length] = list = new List<string>();
                    }

                    list.Add(info.FullName);
                }
            }
        }

        return bySize;
    }
}

/// <summary>Reads at most <c>limit</c> bytes and fails if the stream has more: an entry never inflates past the size its zip header gives.</summary>
internal sealed class BoundedStream : Stream
{
    private readonly Stream _inner;
    private readonly long _limit;
    private long _read;

    public BoundedStream(Stream inner, long limit)
    {
        _inner = inner;
        _limit = limit;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => _limit;

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var n = _inner.Read(buffer, offset, count);
        _read += n;
        if (_read > _limit)
        {
            throw new InvalidDataException("An entry of the package is bigger than its header says.");
        }

        return n;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
