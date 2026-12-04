using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace Muninn.Disc.Burning;

/// <summary>
/// Windows drive lister: every IMAPI2 recorder, addressed by its drive letter ("E:"), with the disc in it (type, state, capacity).
/// Read-only: no recorder is locked and nothing is written. Empty (never an error) when IMAPI2 is not there.
/// </summary>
public sealed class WindowsDriveProbe : IDriveProbe
{
    public IReadOnlyList<OpticalDrive> List()
    {
        var drives = new List<OpticalDrive>();
        if (!OperatingSystem.IsWindows() || !Imapi.IsAvailable())
        {
            return drives;
        }

        try
        {
            foreach (var id in Imapi.RecorderIds())
            {
                if (Describe(id) is { } drive)
                {
                    drives.Add(drive);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or RuntimeBinderException or InvalidOperationException)
        {
            // the service is stopped or disabled: no drives to offer
        }

        return drives;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static OpticalDrive? Describe(string id)
    {
        dynamic recorder = Imapi.Create("IMAPI2.MsftDiscRecorder2");
        dynamic? format = null;
        try
        {
            recorder.InitializeDiscRecorder(id);
            var volume = Imapi.VolumePaths((object)recorder).FirstOrDefault(v => v.Length > 0);
            if (volume is null)
            {
                return null;
            }

            var name = $"{(string)recorder.VendorId} {(string)recorder.ProductId}".Trim();
            DriveMedia? media = null;
            try
            {
                format = Imapi.Create("IMAPI2.MsftDiscFormat2Data");
                format.Recorder = recorder;
                int physical = format.CurrentPhysicalMediaType;
                int state = 0;
                long free = 0;
                long total = 0;
                try
                {
                    state = (int)format.CurrentMediaStatus;
                    free = format.FreeSectorsOnMedia;
                    total = format.TotalSectorsOnMedia;
                }
                catch (COMException)
                {
                    // a disc the format cannot use (a pressed BD-ROM): the type alone is still worth showing
                }

                media = ImapiMapping.ToMedia(physical, state, free, total);
            }
            catch (COMException)
            {
                // no disc in the drive
            }

            return new OpticalDrive(ImapiMapping.DrivePath(volume), name.Length > 0 ? name : volume, ImapiMapping.WritesBluRay(Imapi.Profiles((object)recorder)), media);
        }
        finally
        {
            Imapi.Release(format, recorder);
        }
    }
}
