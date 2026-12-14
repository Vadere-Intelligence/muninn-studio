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
public sealed record PackageFile(string Path, string? Relative, long Size, DateTime Modified, string Fingerprint, string? Entry);

/// <summary>A result that is slow to make again (an object removed from a video), kept in the package with the clip it belongs to.</summary>
public sealed record PackageResult(string Kind, string ClipId, string Entry);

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
}

/// <summary>What <see cref="ProjectPackage.Open"/> read.</summary>
/// <param name="Project">The project, with the paths of moved or unpacked files already pointing at them.</param>
/// <param name="HistoryJson">The undo history saved with it, or null.</param>
/// <param name="RecoveredFrom">The backup it came from when the package itself was damaged.</param>
/// <param name="Relocated">Files that were found again in another place (by their fingerprint).</param>
/// <param name="Unpacked">Files that were taken out of the package (photos and videos of a copy made on another computer).</param>
/// <param name="MediaFolder">Folder the photos and videos were unpacked to, if any.</param>
public sealed record LoadedPackage(Project Project, string? HistoryJson, string? RecoveredFrom, IReadOnlyList<string> Relocated, IReadOnlyList<string> Unpacked, string? MediaFolder);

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
    private const string VideoEraseKind = "video-erase";

    /// <summary>Folder of the cache where the assets of opened packages are unpacked.</summary>
    public const string CacheFolder = "packages";

    private const int FingerprintChunk = 64 * 1024;

    /// <summary>How deep the folder of the package is searched for files that moved.</summary>
    private const int SearchDepth = 4;

    /// <summary>At most this many files are looked at while searching (a package saved in a huge folder must still open quickly).</summary>
    private const int SearchBudget = 20000;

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

    /// <summary>Writes the project (and its history, assets, slow results and, if asked, media) to <paramref name="path"/> atomically.</summary>
    public static void Save(Project project, string path, PackageSaveOptions options)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var cacheDir = Path.GetFullPath(options.CacheDir ?? Platforms.PlatformPaths.CacheRoot());
        var cacheRoot = cacheDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        var history = options.HistoryJson ?? ReadEntryText(full, HistoryEntry);
        var paths = new List<string>(ProjectStore.Paths(project));
        if (history is not null)
        {
            paths.AddRange(PathsIn(history));
        }

        var dirRoot = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var temp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var files = new List<PackageFile>();
                    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in paths.Distinct(StringComparer.Ordinal))
                    {
                        if (!File.Exists(file))
                        {
                            continue;
                        }

                        var info = new FileInfo(file);
                        var inCache = info.FullName.StartsWith(cacheRoot, StringComparison.Ordinal);
                        string? entry = null;
                        if (inCache || options.IncludeMedia)
                        {
                            entry = UniqueEntry(inCache ? AssetsFolder : MediaFolderEntry, info.Name, used);
                            AddFile(zip, entry, info.FullName);
                        }

                        var relative = info.FullName.StartsWith(dirRoot, StringComparison.Ordinal) ? "./" + info.FullName[dirRoot.Length..].Replace(Path.DirectorySeparatorChar, '/') : null;
                        files.Add(new PackageFile(info.FullName, relative, info.Length, info.LastWriteTimeUtc, Fingerprint(info.FullName), entry));
                    }

                    var results = new List<PackageResult>();
                    foreach (var clip in project.Films.SelectMany(f => f.Tracks.Visual))
                    {
                        var ops = VideoEraseResult.Active(clip);
                        if (ops.Count == 0 || !File.Exists(clip.Source))
                        {
                            continue;
                        }

                        var result = VideoEraseResult.FilePath(cacheDir, VideoEraseResult.Key(clip.Source, ops));
                        if (File.Exists(result))
                        {
                            var entry = UniqueEntry(ResultsFolder + VideoEraseKind + "/", Path.GetFileName(result), used);
                            AddFile(zip, entry, result);
                            results.Add(new PackageResult(VideoEraseKind, clip.Id, entry));
                        }
                    }

                    AddText(zip, ProjectEntry, ProjectStore.Serialize(project, dir));
                    if (history is not null)
                    {
                        AddText(zip, HistoryEntry, history);
                    }

                    var cover = CoverPathFor(full);
                    var coverText = File.Exists(cover) ? File.ReadAllText(cover) : ReadEntryText(full, CoverEntry);
                    if (coverText is not null)
                    {
                        AddText(zip, CoverEntry, coverText);
                    }

                    // The manifest goes last: a package cut short before it is plainly damaged and opens from a backup.
                    var manifest = new PackageManifest { SavedAt = DateTimeOffset.Now, IncludesMedia = options.IncludeMedia, Files = files, Results = results };
                    AddText(zip, ManifestEntry, JsonSerializer.Serialize(manifest, ManifestOptions));
                }

                stream.Flush(flushToDisk: true);
            }

            if (!options.IncludeMedia)
            {
                // a copy with the photos and videos is as big as they are: ten backups of it would fill the disk
                ProjectStore.KeepBackup(full);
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
    public static LoadedPackage Open(string path, string cacheDir)
    {
        var full = Path.GetFullPath(path);
        try
        {
            return OpenFrom(full, full, cacheDir, null);
        }
        catch (Exception ex) when (IsDamage(ex) && !ProjectStore.IsNewerVersion(ex))
        {
            foreach (var backup in ProjectStore.Backups(full))
            {
                try
                {
                    return OpenFrom(backup, full, cacheDir, backup);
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

    private static LoadedPackage OpenFrom(string zipPath, string packagePath, string cacheDir, string? recoveredFrom)
    {
        using var zip = OpenZip(zipPath);
        var manifest = CheckManifest(zip);
        var dir = Path.GetDirectoryName(packagePath)!;
        var text = EntryText(zip, ProjectEntry) ?? throw new InvalidDataException("The package has no project.");
        var project = ProjectStore.FromText(text, dir);
        var history = EntryText(zip, HistoryEntry);

        var assets = Path.Combine(cacheDir, CacheFolder, ShortHash(packagePath));
        var mediaFolder = Path.Combine(dir, MediaFolderName(packagePath));
        var relocated = new List<string>();
        var unpacked = new List<string>();
        var moves = new List<(string From, string To)>();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedMediaFolder = false;

        foreach (var file in manifest.Files)
        {
            string? found = null;
            if (file.Entry is { } entry && entry.StartsWith(AssetsFolder, StringComparison.Ordinal))
            {
                // the cache copy, if it is still there and the same, is used as it is
                found = File.Exists(file.Path) && Matches(file.Path, file) ? file.Path : Unpack(zip, entry, Path.Combine(assets, entry[AssetsFolder.Length..]), file);
            }
            else
            {
                found = Locate(file, dir, moves);
                if (found is null && file.Entry is { } media)
                {
                    found = Unpack(zip, media, Path.Combine(mediaFolder, media[MediaFolderEntry.Length..]), file);
                    usedMediaFolder |= found is not null;
                    if (found is not null)
                    {
                        unpacked.Add(found);
                    }
                }
                else if (found is not null && !SamePath(found, file.Path) && (file.Relative is null || !SamePath(found, Path.Combine(dir, file.Relative[2..]))))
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
            }
        }

        string Map(string value) => map.TryGetValue(value, out var to) ? to : value;
        project = ProjectSanitizer.Sanitize(ProjectStore.MapPaths(project, Map));
        if (history is not null)
        {
            history = MapHistory(history, Map);
        }

        RestoreResults(zip, manifest, project, cacheDir);
        RestoreCover(zip, packagePath);
        return new LoadedPackage(project, history, recoveredFrom, relocated, unpacked, usedMediaFolder ? mediaFolder : null);
    }

    /// <summary>
    /// Where a file the package refers to is now: where it was, next to the package (its relative path), beside another file that moved the same way, or
    /// anywhere in the package's folder with the same name (or size) and fingerprint. Null when it is nowhere to be found.
    /// </summary>
    internal static string? Locate(PackageFile file, string packageDir, List<(string From, string To)> moves)
    {
        if (File.Exists(file.Path))
        {
            return file.Path;
        }

        if (file.Relative is { Length: > 2 } relative)
        {
            var local = Path.GetFullPath(Path.Combine(packageDir, relative[2..].Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(local))
            {
                return local;
            }
        }

        var name = Path.GetFileName(file.Path);
        var oldDir = Path.GetDirectoryName(file.Path) ?? "";
        foreach (var (from, to) in moves)
        {
            if (SamePath(from, oldDir))
            {
                var candidate = Path.Combine(to, name);
                if (File.Exists(candidate) && Matches(candidate, file))
                {
                    return candidate;
                }
            }
        }

        var found = Search(packageDir, file);
        if (found is not null)
        {
            moves.Add((oldDir, Path.GetDirectoryName(found)!));
        }

        return found;
    }

    private static string? Search(string root, PackageFile file)
    {
        var name = Path.GetFileName(file.Path);
        var budget = SearchBudget;
        string? bySize = null;
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && budget > 0)
        {
            var (current, depth) = queue.Dequeue();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current).ToList();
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

                if (Directory.Exists(entry))
                {
                    var folder = Path.GetFileName(entry);
                    if (depth < SearchDepth && !folder.StartsWith('.'))
                    {
                        queue.Enqueue((entry, depth + 1));
                    }

                    continue;
                }

                var sameName = string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase);
                if ((sameName || bySize is null) && Matches(entry, file))
                {
                    if (sameName)
                    {
                        return entry;
                    }

                    // a renamed copy: kept in case no file with the old name turns up
                    bySize = entry;
                }
            }
        }

        return bySize;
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
        try
        {
            return ZipFile.OpenRead(path);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("The file is not a Muninn project (damaged package).", ex);
        }
    }

    private static PackageManifest CheckManifest(ZipArchive zip)
    {
        var text = EntryText(zip, ManifestEntry) ?? throw new InvalidDataException("The file is not a Muninn project (no manifest).");
        var manifest = JsonSerializer.Deserialize<PackageManifest>(text, ManifestOptions) ?? throw new InvalidDataException("Empty manifest.");
        if (manifest.Format != FormatName)
        {
            throw new InvalidDataException("The file is not a Muninn project.");
        }

        if (manifest.Version > CurrentVersion)
        {
            var newer = new InvalidDataException($"The project was made by a newer version of Muninn (package version {manifest.Version}, this one reads {CurrentVersion}). Update Muninn to open it.");
            newer.Data[ProjectStore.NewerVersionKey] = manifest.Version;
            throw newer;
        }

        return manifest;
    }

    private static string? EntryText(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry is null)
        {
            return null;
        }

        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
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

    private static void AddText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private static void AddFile(ZipArchive zip, string name, string file)
    {
        // photos, videos and sound are compressed already: stored as they are, saving is a plain copy
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        entry.LastWriteTime = File.GetLastWriteTime(file);
        using var target = entry.Open();
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        source.CopyTo(target);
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

    /// <summary>Copies an entry to <paramref name="target"/> (unless the same file is there already); null when the entry is missing or does not fit.</summary>
    private static string? Unpack(ZipArchive zip, string entryName, string target, PackageFile? file)
    {
        var entry = zip.GetEntry(entryName);
        if (entry is null)
        {
            return null;
        }

        var full = Path.GetFullPath(target);
        if (file is not null && File.Exists(full) && Matches(full, file))
        {
            return full;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".part";
        using (var source = entry.Open())
        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            source.CopyTo(output);
        }

        File.Move(temp, full, overwrite: true);
        if (file is not null)
        {
            // the date travels too: caches keyed on it (removed objects, analysis) still fit
            File.SetLastWriteTimeUtc(full, file.Modified);
        }

        return full;
    }

    /// <summary>Puts the removed-object videos back in the cache under the key their clip has now (the source may have moved).</summary>
    private static void RestoreResults(ZipArchive zip, PackageManifest manifest, Project project, string cacheDir)
    {
        var clips = project.Films.SelectMany(f => f.Tracks.Visual).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var result in manifest.Results.Where(r => r.Kind == VideoEraseKind))
        {
            if (!clips.TryGetValue(result.ClipId, out var clip) || !File.Exists(clip.Source))
            {
                continue;
            }

            var ops = VideoEraseResult.Active(clip);
            if (ops.Count == 0)
            {
                continue;
            }

            var target = VideoEraseResult.FilePath(cacheDir, VideoEraseResult.Key(clip.Source, ops));
            if (!File.Exists(target))
            {
                try
                {
                    Unpack(zip, result.Entry, target, null);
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
        if (File.Exists(cover) || EntryText(zip, CoverEntry) is not { } text)
        {
            return;
        }

        try
        {
            File.WriteAllText(cover, text, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a read-only folder: the film opens without its cover design
        }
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

    private static string ShortHash(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
    }
}
