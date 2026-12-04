namespace Muninn.Disc.Burning;

/// <summary>
/// Windows disc burning. STUB for the Windows port: fill in the drive lister (<see cref="WindowsDriveProbe"/>), the burn command
/// (for example IMAPI2 through PowerShell, or a bundled <c>xorriso</c>/<c>cdrecord</c> from <c>MUNINN_BIN</c>), the medium read-back, and set <see cref="Available"/> to true.
/// </summary>
public sealed class WindowsDiscBurner : IDiscBurner
{
    public bool Available => false;

    public string InstallHint => "Aún no hay grabación de discos en Windows.";

    public IDriveProbe Drives { get; } = new WindowsDriveProbe();

    public BurnTools DetectTools()
    {
        return new BurnTools(false, false, false);
    }

    public IBurnRunner CreateRunner()
    {
        throw new DiscBurningUnavailableException();
    }

    public string? ReadMediaInfo(OpticalDrive drive)
    {
        return null;
    }

    public Task EjectAsync(OpticalDrive drive, CancellationToken ct)
    {
        return Task.CompletedTask;
    }

    public Stream OpenForVerify(OpticalDrive drive, long bytes)
    {
        throw new DiscBurningUnavailableException();
    }
}
