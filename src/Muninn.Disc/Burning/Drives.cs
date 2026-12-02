using System.Globalization;
using Muninn.Core.Processing;

namespace Muninn.Disc.Burning;

/// <summary>What is in the drive. Read from the udev database, which the kernel keeps up to date: nothing is sent to the drive.</summary>
/// <param name="Kind">"BD-R", "BD-RE", "DVD-R", "DVD+R", "DVD-RW", "DVD+RW", "DVD-ROM", "CD-R", "CD-RW" ... or null when the type is unknown.</param>
/// <param name="State">"blank", "appendable", "complete".</param>
/// <param name="CapacityBytes">Free space for a new disc; nominal for the kind unless a tool reported the real value.</param>
public sealed record DriveMedia(string? Kind, string State, long? CapacityBytes, bool CapacityIsNominal)
{
    public bool IsBlank => State == "blank";

    public bool IsBluRay => Kind is not null && Kind.StartsWith("BD", StringComparison.Ordinal);

    /// <summary>A rewritable disc can take an image even when it holds something (BD-RE, DVD-RW...).</summary>
    public bool IsRewritable => Kind is "BD-RE" or "DVD-RW" or "DVD+RW" or "DVD-RAM" or "CD-RW";
}

public sealed record OpticalDrive(string Path, string Name, bool WritesBluRay, DriveMedia? Media);

/// <summary>Reads the optical drives of the machine. Never writes and never opens a device.</summary>
public interface IDriveProbe
{
    IReadOnlyList<OpticalDrive> List();
}

public static class UdevParser
{
    /// <summary>Capacity of an empty single-layer BD-R/BD-RE (12,219,392 sectors of 2 KiB).</summary>
    public const long NominalBluRay = 25_025_314_816;
    public const long NominalDvd = 4_707_319_808;
    public const long NominalCd = 737_280_000;

    /// <summary>Parses <c>udevadm info --query=property</c> (KEY=value lines).</summary>
    public static Dictionary<string, string> Properties(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
        {
            var i = line.IndexOf('=');
            if (i > 0)
            {
                map[line[..i].Trim()] = line[(i + 1)..].Trim();
            }
        }

        return map;
    }

    public static bool Flag(IReadOnlyDictionary<string, string> p, string key)
    {
        return p.TryGetValue(key, out var v) && v == "1";
    }

    public static OpticalDrive ToDrive(string devicePath, string? sysName, IReadOnlyDictionary<string, string> p)
    {
        var name = !string.IsNullOrWhiteSpace(sysName) ? sysName!.Trim() : (p.GetValueOrDefault("ID_MODEL") ?? devicePath).Replace('_', ' ').Trim();
        return new OpticalDrive(devicePath, name, Flag(p, "ID_CDROM_BD_R") || Flag(p, "ID_CDROM_BD_RE"), ToMedia(p));
    }

    public static DriveMedia? ToMedia(IReadOnlyDictionary<string, string> p)
    {
        if (!Flag(p, "ID_CDROM_MEDIA"))
        {
            return null;
        }

        // Most specific type first: a BD-RE disc also sets nothing for BD-R.
        string? kind = null;
        foreach (var (key, name) in new[]
        {
            ("ID_CDROM_MEDIA_BD_RE", "BD-RE"), ("ID_CDROM_MEDIA_BD_R", "BD-R"), ("ID_CDROM_MEDIA_BD", "BD-ROM"),
            ("ID_CDROM_MEDIA_DVD_RW", "DVD-RW"), ("ID_CDROM_MEDIA_DVD_PLUS_RW", "DVD+RW"), ("ID_CDROM_MEDIA_DVD_R", "DVD-R"), ("ID_CDROM_MEDIA_DVD_PLUS_R", "DVD+R"),
            ("ID_CDROM_MEDIA_DVD_RAM", "DVD-RAM"), ("ID_CDROM_MEDIA_DVD", "DVD-ROM"), ("ID_CDROM_MEDIA_CD_RW", "CD-RW"), ("ID_CDROM_MEDIA_CD_R", "CD-R"), ("ID_CDROM_MEDIA_CD", "CD-ROM"),
        })
        {
            if (Flag(p, key))
            {
                kind = name;
                break;
            }
        }

        var state = p.GetValueOrDefault("ID_CDROM_MEDIA_STATE") ?? "complete";
        long? capacity = kind switch
        {
            null => null,
            _ when kind.StartsWith("BD", StringComparison.Ordinal) => NominalBluRay,
            _ when kind.StartsWith("DVD", StringComparison.Ordinal) => NominalDvd,
            _ => NominalCd,
        };
        return new DriveMedia(kind, state, capacity, true);
    }

    /// <summary>The disc with the real free space read from <c>dvd+rw-mediainfo</c> output; unchanged when the output has no usable figure.</summary>
    public static DriveMedia WithRealCapacity(DriveMedia media, string? mediaInfo)
    {
        if (mediaInfo is not null && FreeBytesFromMediaInfo(mediaInfo) is { } free && free > 0)
        {
            return media with { CapacityBytes = free, CapacityIsNominal = false };
        }

        return media;
    }

    /// <summary>
    /// Free space from the output of <c>dvd+rw-mediainfo</c> ("Free Blocks: 12219392*2KB"). Read-only; null when the line is missing.
    /// </summary>
    public static long? FreeBytesFromMediaInfo(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Free Blocks:", StringComparison.Ordinal))
            {
                continue;
            }

            var value = trimmed["Free Blocks:".Length..].Trim();
            var star = value.IndexOf('*');
            if (star > 0 && long.TryParse(value[..star], NumberStyles.Integer, CultureInfo.InvariantCulture, out var blocks) && value[(star + 1)..].StartsWith("2KB", StringComparison.Ordinal))
            {
                return blocks * 2048;
            }
        }

        return null;
    }
}

/// <summary>Real probe: lists /sys/class/block/sr* and asks udev for each one (<c>udevadm info --query=property</c>, a read of the udev database).</summary>
public sealed class UdevDriveProbe : IDriveProbe
{
    public IReadOnlyList<OpticalDrive> List()
    {
        var drives = new List<OpticalDrive>();
        if (!Directory.Exists("/sys/class/block"))
        {
            return drives;
        }

        foreach (var dir in Directory.EnumerateDirectories("/sys/class/block", "sr*").OrderBy(d => d, StringComparer.Ordinal))
        {
            var node = System.IO.Path.GetFileName(dir);
            var device = "/dev/" + node;
            var vendor = Read(System.IO.Path.Combine(dir, "device", "vendor"));
            var model = Read(System.IO.Path.Combine(dir, "device", "model"));
            var sysName = string.Join(' ', new[] { vendor, model }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
            var result = ProcessRunner.RunAsync("udevadm", new[] { "info", "--query=property", "--name=" + device }).GetAwaiter().GetResult();
            var props = result.ExitCode == 0 ? UdevParser.Properties(result.StdOut) : new Dictionary<string, string>();
            drives.Add(UdevParser.ToDrive(device, sysName, props));
        }

        return drives;
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}

/// <summary>A pretend drive for development and the review of the app: never touches hardware.</summary>
public sealed class FakeDriveProbe : IDriveProbe
{
    private readonly IReadOnlyList<OpticalDrive> _drives;

    public FakeDriveProbe(params OpticalDrive[] drives)
    {
        _drives = drives;
    }

    public static OpticalDrive BlankBluRay(string path = "/dev/sr0", long? capacity = null)
    {
        return new OpticalDrive(path, "ASUS BW-16D1HT (simulada)", true, new DriveMedia("BD-R", "blank", capacity ?? UdevParser.NominalBluRay, true));
    }

    public IReadOnlyList<OpticalDrive> List()
    {
        return _drives;
    }
}
