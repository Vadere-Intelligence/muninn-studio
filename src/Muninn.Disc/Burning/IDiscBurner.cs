using Muninn.Core.Platforms;

namespace Muninn.Disc.Burning;

/// <summary>Burning on this system is not implemented (yet). Muninn.Server turns it into the catalogue error <c>disc-burning-unavailable</c>.</summary>
public sealed class DiscBurningUnavailableException : NotSupportedException
{
    public const string DefaultMessage = "La grabación de discos aún no está disponible en este sistema. Puedes crear la imagen del disco y grabarla con otro programa.";

    public DiscBurningUnavailableException(string? message = null)
        : base(message ?? DefaultMessage)
    {
    }
}

/// <summary>
/// Everything about burning that depends on the operating system: which drives exist (<see cref="Drives"/>, the drive lister), which burning
/// programs are installed, how an image is written, how the medium is read back for verification and how the tray is opened.
/// One implementation per OS in its own file: <c>LinuxDiscBurner</c>, <c>WindowsDiscBurner</c>, <c>MacDiscBurner</c>. Picked by <see cref="DiscPlatform"/>.
/// </summary>
public interface IDiscBurner
{
    /// <summary>False while the port has not been written: the device list is empty and burning (other than a simulation) fails with <see cref="DiscBurningUnavailableException"/>.</summary>
    bool Available { get; }

    /// <summary>How to get the burning programs on this system (shown when none is installed).</summary>
    string InstallHint { get; }

    /// <summary>The drive lister: read-only, never opens a device for writing.</summary>
    IDriveProbe Drives { get; }

    BurnTools DetectTools();

    /// <summary>Runs the real burn command.</summary>
    IBurnRunner CreateRunner();

    /// <summary>Free-space report of the medium (<c>dvd+rw-mediainfo</c> text on Linux); null when unknown.</summary>
    string? ReadMediaInfo(OpticalDrive drive);

    Task EjectAsync(OpticalDrive drive, CancellationToken ct);

    /// <summary>Opens what was written, read-only, to compare it with the image.</summary>
    Stream OpenForVerify(OpticalDrive drive, long bytes);
}

/// <summary>Picks the burner of an OS.</summary>
public static class DiscPlatform
{
    public static IDiscBurner Create()
    {
        return Create(Platform.Current);
    }

    public static IDiscBurner Create(OsKind os)
    {
        return os switch
        {
            OsKind.Windows => new WindowsDiscBurner(),
            OsKind.MacOS => new MacDiscBurner(),
            _ => new LinuxDiscBurner(),
        };
    }
}
