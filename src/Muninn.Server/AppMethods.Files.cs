using System.Text;
using System.Text.Json;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server;

/// <param name="Path">The project file the film is open from: a <c>.muninn</c> remembers what each file was like, so another one with the same name is not taken for it.</param>
/// <param name="Within">Real folders: a file that a link takes out of them is not looked at. Without it every link is followed.</param>
public sealed record RelinkParams(Project Project, string Folder, bool IncludePlan = true, string? Path = null, List<string>? Within = null);

/// <summary>
/// Project files and the files they point at: one window per project (a lock file next to it), finding moved photos again («Buscar archivos») and checking
/// that an export can be written before drawing a single frame.
/// </summary>
public sealed partial class AppMethods
{
    /// <summary>The AppMethods of this process that are alive (a lock written by one of them is held while it lives).</summary>
    private static readonly HashSet<string> LiveInstances = new(StringComparer.Ordinal);

    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly object _lockGate = new();
    private string? _lockedProject;

    private void RegisterFiles(RpcDispatcher rpc)
    {
        lock (LiveInstances)
        {
            LiveInstances.Add(_instance);
        }

        rpc.Register("project.relink", Relink);
        rpc.Register("project.missing", ListMissing);
        rpc.Register("project.close", CloseProject);
    }

    /// <summary>Lock file of a project: <c>.&lt;name&gt;.lock</c> next to it.</summary>
    public static string LockPathFor(string project)
    {
        var full = Path.GetFullPath(project);
        return Path.Combine(Path.GetDirectoryName(full)!, "." + Path.GetFileName(full) + ".lock");
    }

    private sealed record LockOwner(int Pid, string Host, string Instance, DateTimeOffset Since);

    /// <summary>
    /// Takes the project for this window. Another Muninn that holds it (alive) makes this fail with <c>project-locked</c>; a lock left by a Muninn that
    /// crashed is taken over. A folder where nothing can be written (read-only) simply goes without a lock.
    /// </summary>
    internal void AcquireProjectLock(string project)
    {
        var full = Path.GetFullPath(project);
        lock (_lockGate)
        {
            if (_lockedProject == full)
            {
                return;
            }

            var lockPath = LockPathFor(full);
            if (ReadLock(lockPath) is { } owner && owner.Instance != _instance && IsAlive(owner))
            {
                throw ErrorCatalog.Error(ErrorCatalog.ProjectLocked, full, $"Locked by process {owner.Pid} on {owner.Host} since {owner.Since:O}.");
            }

            try
            {
                var temp = lockPath + "." + Environment.ProcessId + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(new LockOwner(Environment.ProcessId, Environment.MachineName, _instance, DateTimeOffset.Now)), new UTF8Encoding(false));
                File.Move(temp, lockPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // read-only folder or disk: the project can still be opened, only without protection against a second window
            }

            ReleaseCurrentLock();
            _lockedProject = full;
        }
    }

    /// <summary>Whether a Muninn that is running has the project open.</summary>
    internal static bool IsProjectLocked(string project)
    {
        return ReadLock(LockPathFor(project)) is { } owner && IsAlive(owner);
    }

    /// <summary>Lets go of every project lock of this server (it is closing).</summary>
    public void ReleaseLocks()
    {
        lock (_lockGate)
        {
            ReleaseCurrentLock();
        }

        lock (LiveInstances)
        {
            LiveInstances.Remove(_instance);
        }
    }

    private void ReleaseCurrentLock()
    {
        if (_lockedProject is null)
        {
            return;
        }

        var lockPath = LockPathFor(_lockedProject);
        try
        {
            if (ReadLock(lockPath) is { } owner && owner.Instance == _instance)
            {
                File.Delete(lockPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        _lockedProject = null;
    }

    private static LockOwner? ReadLock(string lockPath)
    {
        try
        {
            return File.Exists(lockPath) ? JsonSerializer.Deserialize<LockOwner>(File.ReadAllText(lockPath)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether the Muninn that wrote a lock is still running (same process: that instance is alive; another process: it exists and is a Muninn server).</summary>
    private static bool IsAlive(LockOwner owner)
    {
        if (!string.Equals(owner.Host, Environment.MachineName, StringComparison.Ordinal))
        {
            // another computer on a shared folder: trust a recent lock
            return DateTimeOffset.Now - owner.Since < TimeSpan.FromHours(12);
        }

        if (owner.Pid == Environment.ProcessId)
        {
            lock (LiveInstances)
            {
                return LiveInstances.Contains(owner.Instance);
            }
        }

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(owner.Pid);
            if (process.HasExited)
            {
                return false;
            }

            if (StartedAfter(process, owner.Since))
            {
                // the number was reused after a crash: a process that started after the lock was written cannot have written it
                return false;
            }

            if (!Muninn.Core.Platforms.Platform.IsLinux)
            {
                // No /proc: a live process that is not ours is taken as the other instance.
                return true;
            }

            var cmdline = $"/proc/{owner.Pid}/cmdline";
            return !File.Exists(cmdline) || File.ReadAllText(cmdline).Contains("muninn", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool StartedAfter(System.Diagnostics.Process process, DateTimeOffset since)
    {
        try
        {
            // a little slack for clocks and for the time between starting and writing the lock
            return new DateTimeOffset(process.StartTime) > since + TimeSpan.FromSeconds(5);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private Task<object?> CloseProject(RpcContext ctx)
    {
        lock (_lockGate)
        {
            ReleaseCurrentLock();
        }

        return Task.FromResult<object?>(new { closed = true });
    }

    private static Task<object?> ListMissing(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        return Task.FromResult<object?>(new { missing = MediaGuard.Missing(p.Project) });
    }

    /// <summary>
    /// <c>project.relink</c> {project, folder, path?}: looks for every missing file of the project inside the folder (and its subfolders) and points the
    /// project at what it finds (see <see cref="MediaRelinker"/>). Replies with the project, what was found (old path → new path), what is still missing
    /// and why a file with the same name was not taken.
    /// </summary>
    private async Task<object?> Relink(RpcContext ctx)
    {
        var p = ctx.Get<RelinkParams>();
        if (!Directory.Exists(p.Folder))
        {
            throw ErrorCatalog.Error(ErrorCatalog.MissingFolder, p.Folder, rpcCode: -32602);
        }

        var remembered = p.Path is { Length: > 0 } path ? ProjectPackage.Remembered(path) : new Dictionary<string, PackageFile>();
        var inUse = p.Project.Films.SelectMany(MediaGuard.Files).Where(File.Exists).ToHashSet(StringComparer.Ordinal);
        var result = await MediaRelinker.FindAsync(MediaRelinker.Wanted(p.Project, remembered), p.Folder, inUse, _cacheDir, p.Within is { } roots ? file => Mcp.PathGate.LeadsInto(file, roots) : null, ctx.Cancellation).ConfigureAwait(false);
        var project = result.Found.Count == 0 ? p.Project : ProjectStore.MapPaths(p.Project, old => result.Found.TryGetValue(old, out var moved) ? moved : old);
        return new
        {
            project,
            plan = p.IncludePlan ? PreviewBuilder.SourcePlan(FirstFilm(project), project.Output) : null,
            relinked = result.Found.Count,
            found = result.Found,
            missing = MediaGuard.Missing(project),
            mediaTotal = MediaGuard.Count(project),
            doubts = result.Doubts,
            leftOut = result.LeftOut,
        };
    }

    /// <summary>
    /// Where each missing file was when the film was saved, for those the project names by another path now (a <c>.muninn</c> that was moved names the
    /// files of its folder by their place next to it).
    /// </summary>
    private static Dictionary<string, string> LastPlaces(string projectFile, IReadOnlyList<string> missing)
    {
        if (missing.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        var remembered = ProjectPackage.Remembered(projectFile);
        return missing.Where(m => remembered.TryGetValue(m, out var file) && file.Path != m).ToDictionary(m => m, m => remembered[m].Path, StringComparer.Ordinal);
    }

    /// <summary>Removes a work folder of the cache, ignoring what cannot be removed.</summary>
    internal static void DeleteQuietly(string? dir)
    {
        if (dir is null || !Directory.Exists(dir))
        {
            return;
        }

        if (!Muninn.Core.Pipeline.OutputFiles.TryDeleteDirectory(dir))
        {
            Console.Error.WriteLine($"could not remove {dir}; it is removed at a later start");
        }
    }

    /// <summary>
    /// Before an export starts: the folder exists and can be written, and the name fits the file system (255 bytes). A long render that fails at the very end
    /// because of the name or the permissions wastes the whole render.
    /// </summary>
    internal static void CheckWritable(string output)
    {
        var full = Path.GetFullPath(output);
        var name = Path.GetFileName(full);
        if (Encoding.UTF8.GetByteCount(name) > 255)
        {
            throw ErrorCatalog.Error(ErrorCatalog.NameTooLong, full);
        }

        var dir = Path.GetDirectoryName(full)!;
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".muninn-write-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw ErrorCatalog.Error(ErrorCatalog.CannotWrite, dir, ex.Message);
        }
        catch (IOException ex) when (ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase))
        {
            throw ErrorCatalog.Error(ErrorCatalog.DiskFull, dir, ex.Message);
        }
        catch (IOException ex) when (ex.Message.Contains("Read-only", StringComparison.OrdinalIgnoreCase))
        {
            throw ErrorCatalog.Error(ErrorCatalog.CannotWrite, dir, ex.Message);
        }

        // An earlier export with the same name that is open in a player (Windows locks it) cannot be replaced: say so now, not after the render.
        if (File.Exists(full))
        {
            try
            {
                using var held = new FileStream(full, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw ErrorCatalog.Error(ErrorCatalog.CannotWrite, full, ex.Message);
            }
            catch (IOException ex)
            {
                throw ErrorCatalog.Error(ErrorCatalog.OutputInUse, full, ex.Message);
            }
        }
    }
}

