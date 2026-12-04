using Muninn.Core.Processing;

namespace Muninn.Disc.Burning;

/// <summary>Linux: udev for the drives, growisofs / xorriso / cdrecord to burn, <c>dvd+rw-mediainfo</c> for the capacity and <c>eject</c> for the tray.</summary>
public sealed class LinuxDiscBurner : IDiscBurner
{
    public bool Available => true;

    public string InstallHint => BurnTools.InstallHint;

    public IDriveProbe Drives { get; } = new UdevDriveProbe();

    public BurnTools DetectTools()
    {
        return BurnTools.Detect();
    }

    public IBurnRunner CreateRunner()
    {
        return new ProcessBurnRunner();
    }

    /// <summary>Asks <c>dvd+rw-mediainfo</c> for the real free space of a Blu-ray in the drive (a read-only query); null when the program is missing or fails.</summary>
    public string? ReadMediaInfo(OpticalDrive drive)
    {
        try
        {
            var result = ProcessRunner.RunAsync("dvd+rw-mediainfo", new[] { drive.Path }, cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token).GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.StdOut : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }

    public async Task EjectAsync(OpticalDrive drive, CancellationToken ct)
    {
        await ProcessRunner.RunAsync("eject", new[] { drive.Path }, cancellationToken: ct).ConfigureAwait(false);
    }

    public Stream OpenForVerify(OpticalDrive drive, long bytes)
    {
        return new FileStream(drive.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }
}
