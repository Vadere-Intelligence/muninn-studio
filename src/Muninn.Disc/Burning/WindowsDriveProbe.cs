namespace Muninn.Disc.Burning;

/// <summary>Windows drive lister. STUB for the Windows port: list the optical drives (for example <c>DriveInfo</c> with <c>DriveType.CDRom</c>, or WMI <c>Win32_CDROMDrive</c>) with their media.</summary>
public sealed class WindowsDriveProbe : IDriveProbe
{
    public IReadOnlyList<OpticalDrive> List()
    {
        return Array.Empty<OpticalDrive>();
    }
}
