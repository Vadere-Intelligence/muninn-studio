namespace Muninn.Disc.Burning;

/// <summary>
/// macOS disc burning. STUB for the macOS port: fill in the drive lister (<see cref="MacDriveProbe"/>), the burn command
/// (for example <c>drutil burn</c> / <c>hdiutil burn</c>, or a bundled <c>xorriso</c> from <c>MUNINN_BIN</c>), the medium read-back, and set <see cref="Available"/> to true.
/// </summary>
public sealed class MacDiscBurner : IDiscBurner
{
    public bool Available => false;

    public string InstallHint => "Aún no hay grabación de discos en macOS.";

    public IDriveProbe Drives { get; } = new MacDriveProbe();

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
