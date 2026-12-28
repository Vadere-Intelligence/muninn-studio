using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Muninn.Core.Model;

/// <summary>What <see cref="ProjectStore.LoadWithRecovery"/> read: the project and, when the file itself was damaged, the backup it came from.</summary>
public sealed record LoadedProject(Project Project, string? RecoveredFrom);

/// <summary>
/// Reading and writing project files safely.
/// <list type="bullet">
/// <item>Saves are atomic: the new text goes to a temporary file next to the project, is flushed to the disk and then renamed over it, so a power cut or a full
/// disk leaves the old project, never half of the new one.</item>
/// <item>The previous version is copied to <c>.muninn-backups/</c> next to the project (at most one copy every two minutes, the last ten kept); when the
/// project does not open, the newest backup that does is used.</item>
/// <item>Paths to files inside the project's folder are written relative to it (<c>./fotos/a.jpg</c>), so the project and its photos can move together to
/// another folder, disk or computer. The folder it was saved in is remembered too, to find files that were left behind when only the project moved.</item>
/// <item>Values that make no sense (a scene of a billion seconds, a start beyond any video, infinities) are brought back into range on loading.</item>
/// </list>
/// </summary>
public static class ProjectStore
{
    public const string BackupFolder = ".muninn-backups";
    public const int BackupsKept = 10;
    public static readonly TimeSpan BackupEvery = TimeSpan.FromMinutes(2);

    /// <summary>Properties that hold file paths (camelCase JSON names).</summary>
    private static readonly HashSet<string> PathProperties = new(StringComparer.Ordinal) { "source", "file", "backdrop", "lut", "track", "gpx", "path", "companion", "video", "song" };

    private const string SavedInProperty = "savedIn";

    /// <summary>Key in <see cref="Exception.Data"/> of the error a project made by a newer version gives (the value is its version).</summary>
    public const string NewerVersionKey = "muninn.newerProjectVersion";

    /// <summary>Whether <paramref name="ex"/> says the project was made by a newer version of Muninn (not damaged, so no backup is opened instead).</summary>
    public static bool IsNewerVersion(Exception ex)
    {
        return ex is InvalidDataException && ex.Data.Contains(NewerVersionKey);
    }

    private const string RelativePrefix = "./";

    public static Project Load(string path)
    {
        if (ProjectPackage.OpensAsPackage(path))
        {
            return ProjectPackage.Read(path);
        }

        var full = Path.GetFullPath(path);
        return FromText(File.ReadAllText(full), Path.GetDirectoryName(full)!);
    }

    /// <summary>
    /// A project from its JSON text (a <c>.muninn.json</c> file, or the one inside a <c>.muninn</c> package): a newer version is refused before anything else
    /// is read, relative paths are resolved against <paramref name="projectDir"/> and absurd values brought into range.
    /// </summary>
    public static Project FromText(string text, string projectDir, GuardedOpening? guarded = null)
    {
        if (VersionOf(text) is { } version && version > Project.NewestVersion)
        {
            // checked before reading the rest: a newer project may have fields or kinds this version does not know
            var newer = new InvalidDataException($"The project was made by a newer version of Muninn (project version {version}, this one reads {Project.NewestVersion}). Update Muninn to open it.");
            newer.Data[NewerVersionKey] = version;
            throw newer;
        }

        var project = Parse(text, projectDir, guarded);
        if (!Reads(project.Version))
        {
            throw new InvalidDataException($"Unsupported project version {project.Version} (expected {Project.CurrentVersion} to {Project.NewestVersion}).");
        }

        return ProjectSections.Normalize(ProjectSanitizer.Sanitize(project));
    }

    /// <summary>Whether this Muninn reads projects of a version.</summary>
    internal static bool Reads(int version)
    {
        return version is >= Project.CurrentVersion and <= Project.NewestVersion;
    }

    /// <summary>The <c>version</c> field of a project text, or null when it cannot be read (the full parse then says what is wrong).</summary>
    private static int? VersionOf(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out var number)
                ? number
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Loads the project, or its newest readable backup when the file is damaged (truncated by a power cut, emptied by a full disk). A project made by a newer
    /// version is not damaged: it throws an <see cref="InvalidDataException"/> that <see cref="IsNewerVersion"/> recognises, and no backup is opened in its place
    /// (the next save of an older backup would overwrite the newer project).
    /// </summary>
    public static LoadedProject LoadWithRecovery(string path, GuardedOpening? guarded = null)
    {
        if (ProjectPackage.OpensAsPackage(path))
        {
            var package = ProjectPackage.Open(path, Muninn.Core.Platforms.PlatformPaths.CacheRoot(), guarded: guarded);
            return new LoadedProject(package.Project, package.RecoveredFrom);
        }

        var here = Path.GetDirectoryName(Path.GetFullPath(path))!;
        try
        {
            return new LoadedProject(FromText(File.ReadAllText(path), here, guarded), null);
        }
        catch (Exception ex) when (ex is (JsonException or InvalidDataException or ArgumentException or NullReferenceException) && !IsNewerVersion(ex))
        {
            foreach (var backup in Backups(path).Where(b => guarded?.MayLook(b) ?? true))
            {
                try
                {
                    var project = ProjectSanitizer.Sanitize(Parse(File.ReadAllText(backup), here, guarded));
                    if (Reads(project.Version))
                    {
                        return new LoadedProject(ProjectSections.Normalize(project), backup);
                    }
                }
                catch (Exception bad) when (bad is JsonException or InvalidDataException or IOException or ArgumentException or NullReferenceException)
                {
                    // try the one before
                }
            }

            throw;
        }
    }

    public static void Save(Project project, string path)
    {
        if (ProjectPackage.IsPackage(path))
        {
            ProjectPackage.Save(project, path, new PackageSaveOptions());
            return;
        }

        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var text = Serialize(project, dir);
        var temp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(text);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            KeepBackup(full);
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

    /// <summary>Backups of a project, newest first.</summary>
    public static IReadOnlyList<string> Backups(string path)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.Combine(Path.GetDirectoryName(full)!, BackupFolder);
        if (!Directory.Exists(dir))
        {
            return Array.Empty<string>();
        }

        var prefix = Path.GetFileName(full) + ".";
        return Directory.EnumerateFiles(dir, prefix + "*.bak")
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
            .ThenByDescending(f => f, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The project as it is written to disk: paths inside <paramref name="projectDir"/> made relative, and the folder remembered.</summary>
    public static string Serialize(Project project, string projectDir)
    {
        var node = JsonSerializer.SerializeToNode(ProjectSections.Normalize(project), ProjectJson.Options)!.AsObject();
        var root = Path.GetFullPath(projectDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Rewrite(node, value => Path.IsPathRooted(value) && value.StartsWith(root, StringComparison.Ordinal) ? RelativePrefix + value[root.Length..].Replace(Path.DirectorySeparatorChar, '/') : value);
        node[SavedInProperty] = root.TrimEnd(Path.DirectorySeparatorChar);
        return node.ToJsonString(ProjectJson.Options) + "\n";
    }

    /// <summary>Reads project JSON written by <see cref="Serialize"/> (or by hand, or by older versions with absolute paths).</summary>
    public static Project Parse(string json, string projectDir, GuardedOpening? guarded = null)
    {
        var parsed = JsonNode.Parse(json.TrimStart('﻿'), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (parsed is not JsonObject node)
        {
            throw new InvalidDataException("The file is not a Muninn project.");
        }

        var savedIn = node[SavedInProperty] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        node.Remove(SavedInProperty);
        var here = Path.GetFullPath(projectDir);
        Rewrite(node, value =>
        {
            if (!value.StartsWith(RelativePrefix, StringComparison.Ordinal))
            {
                return value;
            }

            var relative = value[RelativePrefix.Length..].Replace('/', Path.DirectorySeparatorChar);
            var beside = Path.Combine(here, relative);
            if (guarded is not null && !guarded.MayLook(beside))
            {
                // as it is written: working a path out may already look at the disk
                return beside;
            }

            var local = Path.GetFullPath(beside);
            if (File.Exists(local) || Directory.Exists(local) || savedIn is null)
            {
                return local;
            }

            // Only the project file moved: the photos are still where it was saved.
            var before = Path.Combine(savedIn, relative);
            if (guarded is not null && !guarded.MayLook(before))
            {
                return local;
            }

            var original = Path.GetFullPath(before);
            return File.Exists(original) || Directory.Exists(original) ? original : local;
        });
        return node.Deserialize<Project>(ProjectJson.Options) ?? throw new InvalidDataException("Empty JSON document.");
    }

    /// <summary>The project with every file path passed through <paramref name="map"/> (photos, videos, songs, overlays, collage cells, the intro backdrop...).</summary>
    public static Project MapPaths(Project project, Func<string, string> map)
    {
        var node = JsonSerializer.SerializeToNode(project, ProjectJson.Options)!.AsObject();
        Rewrite(node, map);
        return node.Deserialize<Project>(ProjectJson.Options)!;
    }

    /// <summary>Every absolute file path the project refers to (distinct).</summary>
    public static IReadOnlyList<string> Paths(Project project)
    {
        var paths = new List<string>();
        var node = JsonSerializer.SerializeToNode(project, ProjectJson.Options)!.AsObject();
        Rewrite(node, value =>
        {
            if (Path.IsPathRooted(value))
            {
                paths.Add(value);
            }

            return value;
        });
        return paths.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Passes every file path in <paramref name="node"/> (a project, or any JSON holding projects) through <paramref name="map"/>, in place.</summary>
    public static void RewritePaths(JsonNode? node, Func<string, string> map)
    {
        Rewrite(node, map);
    }

    private static void Rewrite(JsonNode? node, Func<string, string> map)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj.ToList())
                {
                    if (child is JsonValue value && PathProperties.Contains(key) && value.TryGetValue<string>(out var text) && text.Length > 0)
                    {
                        var mapped = map(text);
                        if (!ReferenceEquals(mapped, text) && mapped != text)
                        {
                            obj[key] = mapped;
                        }
                    }
                    else
                    {
                        Rewrite(child, map);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    Rewrite(item, map);
                }

                break;
        }
    }

    /// <param name="always">Also when the last backup is newer than <see cref="BackupEvery"/>: what is about to be written leaves something out for good.</param>
    internal static void KeepBackup(string full, Action<string, string>? copy = null, bool always = false)
    {
        if (!File.Exists(full))
        {
            return;
        }

        try
        {
            var dir = Path.Combine(Path.GetDirectoryName(full)!, BackupFolder);
            var existing = Backups(full);
            if (!always && existing.Count > 0 && DateTime.UtcNow - File.GetLastWriteTimeUtc(existing[0]) < BackupEvery)
            {
                return;
            }

            var length = new FileInfo(full).Length;
            if (length == 0)
            {
                return;
            }

            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var backup = Path.Combine(dir, $"{Path.GetFileName(full)}.{stamp}.bak");
            if (copy is null)
            {
                File.Copy(full, backup, overwrite: true);
            }
            else
            {
                try
                {
                    copy(full, backup);
                }
                catch (InvalidDataException)
                {
                    // a package that cannot be read is kept as it is
                    File.Copy(full, backup, overwrite: true);
                }
            }

            foreach (var old in Backups(full).Skip(BackupsKept))
            {
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a backup that cannot be written never stops the save itself
        }
    }
}
