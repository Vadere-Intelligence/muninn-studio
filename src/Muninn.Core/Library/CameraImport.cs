using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Muninn.Core.Media;
using Muninn.Core.Localization;

namespace Muninn.Core.Library;

/// <param name="Kind"><c>camera</c>, <c>phone</c> or <c>card</c>.</param>
/// <param name="Path">Folder the files are read from (the DCIM folder of the device, or the whole mount for a camcorder).</param>
public sealed record CameraDevice(string Id, string Name, string Kind, string Path);

public sealed record CameraFile(string Path, string Name, long Size, long Mtime, string Key, bool IsNew);

public sealed record ImportProgress(int Done, int Total, long Bytes, string? Current);

public sealed record ImportResult(string Destination, int Copied, int Skipped, int Duplicates, int Failed, long Bytes, IReadOnlyList<string> Files);

/// <summary>
/// Cameras, phones and memory cards that are mounted as folders (udisks under <c>/run/media</c>, <c>/media</c>, <c>/mnt</c>, and gvfs MTP / PTP under
/// <c>/run/user/UID/gvfs</c>), what is new on them since the last import and the copy into a dated folder. Nothing here needs <c>sudo</c> or
/// <c>gphoto2</c>; a device that only <c>gphoto2</c> could reach is not listed.
/// </summary>
public static class CameraImport
{
    public const string FakeCameraEnv = "MUNINN_FAKE_CAMERA";

    /// <summary>Camera RAW, photos, videos and camcorder streams: what is worth copying off a card.</summary>
    public static bool IsImportable(string path) => MediaProbe.IsPhoto(path) || MediaProbe.IsVideo(path);

    /// <summary>The roots where removable media show up, in the order they are looked at (injectable for tests).</summary>
    public static IReadOnlyList<string> DefaultMountRoots()
    {
        var user = Environment.UserName;
        if (Muninn.Core.Platforms.Platform.IsMac)
        {
            return new List<string> { "/Volumes" };
        }

        if (Muninn.Core.Platforms.Platform.IsWindows)
        {
            // Removable drives: the Windows port lists the ready removable drive letters here.
            return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
        }

        var roots = new List<string> { Path.Combine("/run/media", user), Path.Combine("/media", user), "/media", "/mnt" };
        var uid = Environment.GetEnvironmentVariable("UID");
        if (!int.TryParse(uid, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            uid = TryUid();
        }

        if (uid is not null)
        {
            roots.Add($"/run/user/{uid}/gvfs");
        }

        return roots;
    }

    private static string? TryUid()
    {
        try
        {
            // the runtime directory is /run/user/<uid>: it is how a process without libc calls finds its uid
            var xdg = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (!string.IsNullOrEmpty(xdg) && xdg.StartsWith("/run/user/", StringComparison.Ordinal))
            {
                return xdg["/run/user/".Length..].Trim('/');
            }
        }
        catch (Exception ex) when (ex is ArgumentException)
        {
        }

        return null;
    }

    public static IReadOnlyList<CameraDevice> Detect(IEnumerable<string>? roots = null, string? fake = null)
    {
        var devices = new List<CameraDevice>();
        fake ??= Environment.GetEnvironmentVariable(FakeCameraEnv);
        if (!string.IsNullOrWhiteSpace(fake))
        {
            devices.Add(new CameraDevice("fake", Loc.T("core.camera.test"), "camera", Path.GetFullPath(fake)));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots ?? DefaultMountRoots())
        {
            IEnumerable<string> mounts;
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                // A Windows drive letter is the mount itself (the card), not a folder of mounts.
                mounts = Muninn.Core.Platforms.Platform.IsWindows && string.Equals(System.IO.Path.GetPathRoot(root), root, StringComparison.OrdinalIgnoreCase)
                    ? new List<string> { root }
                    : Directory.EnumerateDirectories(root).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var mount in mounts)
            {
                var found = Inspect(mount, root);
                if (found is not null && seen.Add(found.Path))
                {
                    devices.Add(found);
                }
            }
        }

        return devices;
    }

    private static readonly Regex GvfsHost = new(@"^(?<scheme>mtp|gphoto2|afc):host=(?<host>.+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A mount is a device when it has a DCIM folder (one or two levels down for the storage of a phone) or an AVCHD camcorder tree.</summary>
    private static CameraDevice? Inspect(string mount, string root)
    {
        try
        {
            var name = System.IO.Path.GetFileName(mount);
            if (name.Length == 0)
            {
                name = DriveName(mount);
            }

            var gvfs = GvfsHost.Match(name);
            var candidates = new List<string> { mount };
            if (gvfs.Success)
            {
                candidates.AddRange(Directory.EnumerateDirectories(mount));
            }

            foreach (var candidate in candidates)
            {
                var dcim = FindChild(candidate, "DCIM");
                if (dcim is not null)
                {
                    return new CameraDevice(Id(dcim), gvfs.Success ? PrettyHost(gvfs.Groups["host"].Value) : name, KindOf(gvfs, candidate), dcim);
                }

                if (FindChild(candidate, "PRIVATE") is { } priv && FindChild(priv, "AVCHD") is not null)
                {
                    return new CameraDevice(Id(candidate), name, "camera", candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>Volume label of a drive root ("EOS_DIGITAL"), or its letter when it has none.</summary>
    private static string DriveName(string root)
    {
        try
        {
            var label = new DriveInfo(root).VolumeLabel;
            return label.Length > 0 ? label : root.TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return root.TrimEnd('\\', '/');
        }
    }

    private static string KindOf(Match gvfs, string mount)
    {
        if (gvfs.Success)
        {
            return gvfs.Groups["scheme"].Value == "gphoto2" ? "camera" : "phone";
        }

        // a camera card has folders such as 100CANON or 100MSDCF inside DCIM; a card from anything else is just a card
        var dcim = FindChild(mount, "DCIM");
        var cameraFolders = dcim is not null && Directory.EnumerateDirectories(dcim).Any(d => Regex.IsMatch(System.IO.Path.GetFileName(d), @"^\d{3}[A-Z0-9_]{5}$", RegexOptions.CultureInvariant));
        return cameraFolders ? "camera" : "card";
    }

    private static string? FindChild(string folder, string name)
    {
        return Directory.EnumerateDirectories(folder).FirstOrDefault(d => string.Equals(System.IO.Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
    }

    private static string PrettyHost(string host)
    {
        // «SAMSUNG_SAMSUNG_Android_RF8N31» -> «SAMSUNG Android»
        var parts = Uri.UnescapeDataString(host).Trim('[', ']').Split('_', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 2 && string.Equals(parts[0], parts[1], StringComparison.OrdinalIgnoreCase))
        {
            parts.RemoveAt(1);
        }

        if (parts.Count > 2)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        return string.Join(' ', parts);
    }

    private static string Id(string path)
    {
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..12].ToLowerInvariant();
    }

    /// <summary>The key a file is remembered by after it was imported: name, size and modification second.</summary>
    public static string KeyOf(string name, long size, long mtime) => string.Create(CultureInfo.InvariantCulture, $"{name.ToLowerInvariant()}|{size}|{mtime}");

    /// <summary>Every photo and video of the device, with whether it was imported before.</summary>
    public static IReadOnlyList<CameraFile> ListFiles(CameraDevice device, ISet<string> imported, CancellationToken ct = default)
    {
        var list = new List<CameraFile>();
        foreach (var file in Walk(device.Path, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (!IsImportable(file))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(file);
                var mtime = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero).ToUnixTimeSeconds();
                var key = KeyOf(info.Name, info.Length, mtime);
                list.Add(new CameraFile(file, info.Name, info.Length, mtime, key, !imported.Contains(key)));
            }
            catch (IOException)
            {
            }
        }

        return list.OrderBy(f => f.Mtime).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<string> Walk(string folder, CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(dir);
                dirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var f in files)
            {
                yield return f;
            }

            foreach (var d in dirs.OrderByDescending(x => x, StringComparer.Ordinal))
            {
                var leaf = System.IO.Path.GetFileName(d);
                if (!leaf.StartsWith('.') && !leaf.Equals("THMBNL", StringComparison.OrdinalIgnoreCase) && !leaf.Equals(".thumbnails", StringComparison.OrdinalIgnoreCase))
                {
                    stack.Push(d);
                }
            }
        }
    }

    /// <summary>The dated folder of today inside the destination: <c>~/Pictures/Muninn/2026-12-02</c>.</summary>
    public static string DatedFolder(string destination, DateTime today)
    {
        return System.IO.Path.Combine(destination, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Copies the files into <paramref name="folder"/>. A file already imported (same name, size and time) is skipped without being read; a file
    /// whose content (SHA-256) is already known, or already sits in the destination under the same size, is a duplicate and is not copied twice.
    /// The copy goes to a <c>.part</c> file first and keeps the camera's modification time. <paramref name="ledger"/> receives every file that is
    /// now safe in the destination.
    /// </summary>
    public static ImportResult Copy(
        IReadOnlyList<CameraFile> files,
        string folder,
        Func<string, string?, bool> alreadyHave,
        Action<CameraFile, string, string> ledger,
        Action<ImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var copied = new List<string>();
        int skipped = 0, duplicates = 0, failed = 0;
        long bytes = 0;
        var done = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(new ImportProgress(done, files.Count, bytes, file.Name));
            try
            {
                if (alreadyHave(file.Key, null))
                {
                    skipped++;
                    done++;
                    continue;
                }

                var target = System.IO.Path.Combine(folder, file.Name);
                var part = target + ".part";
                string hash;
                using (var input = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[1 << 20];
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        sha.AppendData(buffer, 0, n);
                    }

                    hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                }

                if (alreadyHave(file.Key, hash) || SameContentThere(target, file.Size, hash))
                {
                    File.Delete(part);
                    ledger(file, hash, target);
                    duplicates++;
                    done++;
                    continue;
                }

                target = FreeName(target);
                File.Move(part, target);
                File.SetLastWriteTimeUtc(target, DateTimeOffset.FromUnixTimeSeconds(file.Mtime).UtcDateTime);
                ledger(file, hash, target);
                copied.Add(target);
                bytes += file.Size;
            }
            catch (IOException ex) when (IsDiskFull(ex))
            {
                // every other file would fail the same way: stop, and let the caller say the disk is full
                TryDelete(System.IO.Path.Combine(folder, file.Name + ".part"));
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                TryDelete(System.IO.Path.Combine(folder, file.Name + ".part"));
            }
            catch (OperationCanceledException)
            {
                // a cancelled copy leaves no half-written file in the person's Pictures folder
                TryDelete(System.IO.Path.Combine(folder, file.Name + ".part"));
                throw;
            }

            done++;
        }

        progress?.Invoke(new ImportProgress(done, files.Count, bytes, null));
        return new ImportResult(folder, copied.Count, skipped, duplicates, failed, bytes, copied);
    }

    private static bool SameContentThere(string target, long size, string hash)
    {
        if (!File.Exists(target) || new FileInfo(target).Length != size)
        {
            return false;
        }

        using var fs = File.OpenRead(target);
        return string.Equals(Convert.ToHexString(SHA256.HashData(fs)), hash, StringComparison.OrdinalIgnoreCase);
    }

    private static string FreeName(string target)
    {
        if (!File.Exists(target))
        {
            return target;
        }

        var dir = System.IO.Path.GetDirectoryName(target)!;
        var stem = System.IO.Path.GetFileNameWithoutExtension(target);
        var ext = System.IO.Path.GetExtension(target);
        for (var i = 1; ; i++)
        {
            var candidate = System.IO.Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>No space left on the destination (ENOSPC on Unix, ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL on Windows).</summary>
    internal static bool IsDiskFull(IOException ex)
    {
        return ex.HResult is 28 or unchecked((int)0x80070070) or unchecked((int)0x80070027)
            || ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
