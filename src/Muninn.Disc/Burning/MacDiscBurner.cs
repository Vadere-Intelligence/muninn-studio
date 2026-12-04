using Muninn.Core.Platforms;
using Muninn.Core.Processing;

namespace Muninn.Disc.Burning;

/// <summary>
/// macOS: <c>drutil</c> (part of the system) lists the drives, reads the medium, burns an image and opens the tray. Nothing to install.
/// The image itself is made with <c>hdiutil makehybrid</c> (also part of the system) when no genisoimage/xorriso is around, see <see cref="MacIso"/>.
/// Read-back for verification opens the raw device (<c>/dev/rdiskN</c>) of the disc that <c>drutil status</c> reports.
/// </summary>
public sealed class MacDiscBurner : IDiscBurner
{
    public bool Available => true;

    public string InstallHint => "macOS trae drutil de serie; si no lo encuentra, revisa que /usr/bin esté en el PATH.";

    public IDriveProbe Drives { get; } = new MacDriveProbe();

    public BurnTools DetectTools()
    {
        return new BurnTools(false, false, false, Drutil: ToolLocator.Find("drutil") is not null);
    }

    public IBurnRunner CreateRunner()
    {
        return new ProcessBurnRunner();
    }

    /// <summary>drutil reports the real free blocks in <c>status</c>, which the drive lister already used: nothing more to ask.</summary>
    public string? ReadMediaInfo(OpticalDrive drive)
    {
        return null;
    }

    public async Task EjectAsync(OpticalDrive drive, CancellationToken ct)
    {
        await ProcessRunner.RunAsync("drutil", new[] { "-drive", drive.Path, "eject" }, cancellationToken: ct).ConfigureAwait(false);
    }

    public Stream OpenForVerify(OpticalDrive drive, long bytes)
    {
        var bsd = MacDriveProbe.Run("-drive", drive.Path, "status") is { } status ? DrutilParser.BsdName(status) : null;
        if (bsd is null)
        {
            throw new IOException("El disco todavía no está listo.");
        }

        // The raw node ("/dev/rdisk4") reads faster than the buffered one.
        return new FileStream(bsd.Replace("/dev/disk", "/dev/rdisk", StringComparison.Ordinal), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }
}

/// <summary>Disc images on macOS with the system tool <c>hdiutil makehybrid</c> (ISO 9660 + UDF in one image).</summary>
public static class MacIso
{
    public const string Tool = "hdiutil";

    /// <summary>
    /// <c>hdiutil makehybrid -iso -udf -udf-version &lt;v&gt;</c>: UDF 2.50 for AVCHD (what Blu-ray players expect), 1.02 for DVD-Video.
    /// hdiutil may add the extension of the format to the name it is given, so <see cref="Finish"/> fixes the name afterwards.
    /// </summary>
    public static List<string> Args(string folder, string isoPath, string volume, string udfVersion)
    {
        return new List<string> { "makehybrid", "-iso", "-udf", "-udf-version", udfVersion, "-default-volume-name", volume, "-o", isoPath, folder };
    }

    /// <summary>Makes sure the image is at exactly <paramref name="isoPath"/> (hdiutil can write <c>x.iso.iso</c> for <c>x.iso</c>).</summary>
    public static void Finish(string isoPath)
    {
        if (!File.Exists(isoPath) && File.Exists(isoPath + ".iso"))
        {
            File.Move(isoPath + ".iso", isoPath);
        }
    }
}
