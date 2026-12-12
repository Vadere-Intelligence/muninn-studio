using Muninn.Core.Localization;

namespace Muninn.Core.Processing;

/// <summary>A job would not fit on a disk: found before it starts, not hours in when ffmpeg dies with "No space left on device".</summary>
public sealed class NotEnoughSpaceException : IOException
{
    public NotEnoughSpaceException(string volume, long needed, long free)
        : base(Loc.T("core.space.notEnough", ("volume", volume), ("needed", Size(needed)), ("free", Size(free)), ("missing", Size(needed - free))))
    {
        Volume = volume;
        Needed = needed;
        Free = free;
    }

    /// <summary>Root of the disk (mount point or drive) that is short of space.</summary>
    public string Volume { get; }

    /// <summary>Bytes the job needs on that disk, margin included.</summary>
    public long Needed { get; }

    public long Free { get; }

    private static string Size(long bytes)
    {
        return Pipeline.ExportSizeEstimator.Format(Math.Max(0, bytes));
    }
}

/// <summary>Free space of the disks a job writes to, compared with what it will write.</summary>
public static class DiskSpace
{
    /// <summary>Room left on every disk on top of the estimate (the estimate is rough, and a full disk breaks other programs too).</summary>
    public const long Margin = 512L * 1024 * 1024;

    /// <summary>Replaceable by tests: the root of the disk a path is on and its free bytes, or null when it cannot be told (then nothing is checked).</summary>
    public static Func<string, (string Volume, long Free)?> Probe { get; set; } = ProbeDrive;

    /// <summary>
    /// Throws <see cref="NotEnoughSpaceException"/> when the bytes the job will write on a disk (summed over every path on the same disk) plus
    /// <see cref="Margin"/> are more than its free space. Paths whose disk cannot be told are skipped.
    /// </summary>
    public static void Ensure(IEnumerable<(string Path, long Bytes)> needs)
    {
        var byVolume = new Dictionary<string, (long Free, long Needed)>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var (path, bytes) in needs)
        {
            if (bytes <= 0 || Probe(path) is not { } drive)
            {
                continue;
            }

            byVolume[drive.Volume] = byVolume.TryGetValue(drive.Volume, out var known) ? (known.Free, known.Needed + bytes) : (drive.Free, bytes);
        }

        foreach (var (volume, (free, needed)) in byVolume)
        {
            if (needed + Margin > free)
            {
                throw new NotEnoughSpaceException(volume, needed + Margin, free);
            }
        }
    }

    private static (string Volume, long Free)? ProbeDrive(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            DriveInfo? best = null;
            foreach (var drive in DriveInfo.GetDrives())
            {
                var root = drive.RootDirectory.FullName;
                var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
                if ((full.StartsWith(prefix, comparison) || string.Equals(full, root, comparison)) && (best is null || root.Length > best.RootDirectory.FullName.Length) && drive.IsReady)
                {
                    best = drive;
                }
            }

            return best is null ? null : (best.RootDirectory.FullName, best.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
