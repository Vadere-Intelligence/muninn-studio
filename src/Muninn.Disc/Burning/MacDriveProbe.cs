namespace Muninn.Disc.Burning;

/// <summary>macOS drive lister. STUB for the macOS port: list the optical drives (for example <c>drutil status</c> or <c>diskutil list -plist</c>) with their media.</summary>
public sealed class MacDriveProbe : IDriveProbe
{
    public IReadOnlyList<OpticalDrive> List()
    {
        return Array.Empty<OpticalDrive>();
    }
}
