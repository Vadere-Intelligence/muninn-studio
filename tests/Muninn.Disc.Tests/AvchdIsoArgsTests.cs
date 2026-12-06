using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class AvchdIsoArgsTests
{
    [Fact]
    public void GenisoimageGetsUdfIsoLevel3AndLimitedSizeWhenSupported()
    {
        var args = AvchdBuilder.IsoArgs("/usr/bin/genisoimage", true, "VOL", "/o/a.iso", "/w/avchd");
        Assert.Equal(new[] { "-udf", "-iso-level", "3", "-allow-limited-size", "-V", "VOL", "-o", "/o/a.iso", "/w/avchd" }, args);
    }

    [Fact]
    public void CdrtoolsMkisofsDoesNotGetTheUnknownFlag()
    {
        var args = AvchdBuilder.IsoArgs("/usr/bin/mkisofs", false, "VOL", "/o/a.iso", "/w/avchd");
        Assert.DoesNotContain("-allow-limited-size", args);
        Assert.Contains("-udf", args);
        Assert.Equal("3", args[args.IndexOf("-iso-level") + 1]);
    }

    [Fact]
    public void XorrisoHasNoUdfOption()
    {
        var args = AvchdBuilder.IsoArgs("/usr/bin/xorriso", false, "VOL", "/o/a.iso", "/w/avchd");
        Assert.DoesNotContain("-udf", args);
        Assert.Equal(new[] { "-as", "mkisofs", "-iso-level", "3" }, args.Take(4));
        // the Windows build of xorriso is xorriso.exe
        Assert.Equal(args, AvchdBuilder.IsoArgs(@"C:\tools\xorriso.exe", false, "VOL", "/o/a.iso", "/w/avchd"));
    }

    [Fact]
    public void AFolderWithAPercentSignIsNotReadAsAPattern()
    {
        var args = OutputExtras.FramesArgs("film.mp4", Path.Combine("out", "100% fotos"), 1, "jpg");
        Assert.Equal(Path.Combine("out", "100%% fotos", "frame_%05d.jpg"), args[^1]);
    }
}
