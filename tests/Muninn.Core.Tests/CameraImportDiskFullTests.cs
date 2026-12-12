using Muninn.Core.Library;

namespace Muninn.Core.Tests;

/// <summary>A full disk stops a camera import instead of counting every remaining file as failed.</summary>
public sealed class CameraImportDiskFullTests
{
    [Fact]
    public void AFullDiskIsToldApartFromOtherFailures()
    {
        Assert.True(CameraImport.IsDiskFull(new IOException("No space left on device : '/x/a.jpg.part'")));
        Assert.True(CameraImport.IsDiskFull(new IOException("disk full", unchecked((int)0x80070070))));
        Assert.False(CameraImport.IsDiskFull(new IOException("The process cannot access the file because it is being used by another process.")));
    }
}
