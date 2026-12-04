using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace Muninn.Disc.Burning;

/// <summary>
/// Windows disc burning with IMAPI2, the service Windows already has: no program to install. Drives and their media come from
/// <see cref="WindowsDriveProbe"/>, the burn is <see cref="ImapiBurnRunner"/>, the read-back opens the drive as <c>\\.\E:</c> and the tray opens with <c>EjectMedia</c>.
/// The capacity is real (IMAPI2 reports sectors), so <see cref="ReadMediaInfo"/> has nothing to add.
/// </summary>
public sealed class WindowsDiscBurner : IDiscBurner
{
    public bool Available => OperatingSystem.IsWindows() && Imapi.IsAvailable();

    public string InstallHint => "Windows graba los discos con su propio servicio (IMAPI). Si no aparece ninguna grabadora, comprueba que el servicio «Servicio COM de grabación de discos IMAPI» no está desactivado.";

    public IDriveProbe Drives { get; } = new WindowsDriveProbe();

    public BurnTools DetectTools()
    {
        return new BurnTools(false, false, false, Available);
    }

    public IBurnRunner CreateRunner()
    {
        if (!Available)
        {
            throw new DiscBurningUnavailableException();
        }

        return new ImapiBurnRunner();
    }

    public string? ReadMediaInfo(OpticalDrive drive)
    {
        return null;
    }

    public Task EjectAsync(OpticalDrive drive, CancellationToken ct)
    {
        if (!Available)
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            dynamic? recorder = Imapi.OpenRecorder(drive.Path);
            if (recorder is null)
            {
                return;
            }

            try
            {
                recorder.EjectMedia();
            }
            catch (Exception ex) when (ex is COMException or RuntimeBinderException)
            {
                throw new InvalidOperationException(ex.Message, ex);
            }
            finally
            {
                Imapi.Release(recorder);
            }
        }, ct);
    }

    public Stream OpenForVerify(OpticalDrive drive, long bytes)
    {
        // Reads of a raw device must be whole sectors: the verification reads in 1 MiB blocks and an image is a whole number of sectors.
        return new FileStream(ImapiMapping.DevicePath(drive.Path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
    }
}
