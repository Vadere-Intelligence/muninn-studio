using Muninn.Core.Platforms;
using Muninn.Disc.Burning;
using Xunit;

namespace Muninn.Disc.Tests;

public class DiscPlatformTests
{
    [Fact]
    public void EveryOsHasADiscBurnerAndOnlyLinuxIsReady()
    {
        Assert.True(DiscPlatform.Create(OsKind.Linux).Available);
        foreach (var os in new[] { OsKind.MacOS })
        {
            var burner = DiscPlatform.Create(os);
            Assert.False(burner.Available);
            Assert.Empty(burner.Drives.List());
            Assert.Throws<DiscBurningUnavailableException>(() => burner.CreateRunner());
        }
    }

    [Fact]
    public void WindowsBurnsThroughImapiOnlyOnWindows()
    {
        var burner = DiscPlatform.Create(OsKind.Windows);
        if (!OperatingSystem.IsWindows())
        {
            Assert.False(burner.Available);
            Assert.Empty(burner.Drives.List());
            Assert.Throws<DiscBurningUnavailableException>(() => burner.CreateRunner());
            return;
        }

        // On a runner with no optical drive IMAPI2 answers with an empty list, never an error.
        Assert.NotNull(burner.Drives.List());
        Assert.Equal(burner.Available, burner.DetectTools().Preferred == "imapi");
    }

    [Theory]
    [InlineData(18, "BD-R")]
    [InlineData(19, "BD-RE")]
    [InlineData(17, "BD-ROM")]
    [InlineData(6, "DVD+R")]
    [InlineData(10, "DVD-RW")]
    [InlineData(2, "CD-R")]
    public void ImapiMediaTypesMapToTheNamesTheAppUses(int type, string kind)
    {
        Assert.Equal(kind, ImapiMapping.KindOf(type));
    }

    [Fact]
    public void ImapiMediaGetsItsRealCapacityAndState()
    {
        Assert.Null(ImapiMapping.ToMedia(0, 0, 0, 0));
        var blank = ImapiMapping.ToMedia(18, ImapiMapping.StateBlank, 12_219_392, 12_219_392)!;
        Assert.True(blank.IsBlank);
        Assert.False(blank.CapacityIsNominal);
        Assert.Equal(12_219_392L * 2048, blank.CapacityBytes);
        var written = ImapiMapping.ToMedia(18, ImapiMapping.StateFinalized, 0, 12_219_392)!;
        Assert.Equal("complete", written.State);
        // A rewritable disc offers its whole size even when it holds something.
        var re = ImapiMapping.ToMedia(19, ImapiMapping.StateFinalized, 0, 12_219_392)!;
        Assert.Equal(12_219_392L * 2048, re.CapacityBytes);
        Assert.Equal("appendable", ImapiMapping.StateOf(ImapiMapping.StateAppendable));
    }

    [Fact]
    public void ImapiDrivesAndSpeedsAndPathsAreMapped()
    {
        Assert.True(ImapiMapping.WritesBluRay(new[] { 0x1B, 0x41 }));
        Assert.False(ImapiMapping.WritesBluRay(new[] { 0x1B, 0x16 }));
        Assert.Equal(-1, ImapiMapping.WriteSpeed(0));
        Assert.Equal(4 * 2197, ImapiMapping.WriteSpeed(4));
        Assert.Equal("E:", ImapiMapping.DrivePath(@"E:\"));
        Assert.Equal(@"\\.\E:", ImapiMapping.DevicePath("E:"));
    }

    [Fact]
    public void ImapiErrorsComeAsPlainSpanish()
    {
        Assert.Contains("ningún disco", ImapiMapping.Describe(unchecked((int)ImapiMapping.NoMedia)), StringComparison.Ordinal);
        Assert.Contains("protegido", ImapiMapping.Describe(unchecked((int)ImapiMapping.WriteProtected)), StringComparison.Ordinal);
        Assert.Contains("0xC0AA9999", ImapiMapping.Describe(unchecked((int)0xC0AA9999)), StringComparison.Ordinal);
        Assert.True(ImapiMapping.IsCancelled(unchecked((int)ImapiMapping.RequestCancelled)));
    }

    [Fact]
    public void ImapiBurnCommandCarriesDeviceSpeedAndImage()
    {
        var command = BurnCommands.Build("imapi", "E:", @"C:\x\film.iso", 4);
        Assert.Equal(new[] { "--device", "E:", "--speed", "4", "--image", @"C:\x\film.iso" }, command.Arguments);
        Assert.Equal("imapi", new BurnTools(false, false, false, true).Preferred);
    }
}
