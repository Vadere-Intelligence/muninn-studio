using Muninn.Disc;

namespace Muninn.Disc.Tests;

/// <summary>Which programs make a DVD: what cannot write its image must not be found, so the user is told before the film is encoded (#53).</summary>
public sealed class DvdToolsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("muninn-dvdtools-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private DvdTools? Pick(params string[] installed)
    {
        foreach (var name in installed)
        {
            File.WriteAllText(Path.Combine(_folder, name), string.Empty);
        }

        return Find();
    }

    private DvdTools? Find()
    {
        return DvdTools.Pick(name => Path.Combine(_folder, name) is var path && File.Exists(path) ? path : null);
    }

    [Fact]
    public void XorrisoDoesNotMakeADvd()
    {
        Assert.Null(Pick("dvdauthor", "spumux", "xorriso"));
    }

    [Theory]
    [InlineData("genisoimage")]
    [InlineData("mkisofs")]
    public void AToolThatWritesDvdVideoIsUsedEvenWithXorrisoAround(string tool)
    {
        var tools = Pick("dvdauthor", "spumux", "xorriso", tool);
        Assert.Equal(Path.Combine(_folder, tool), tools?.IsoTool);
        Assert.Equal(new[] { "-dvd-video", "-V", "VIAJE", "-o", "/o/d.iso", "/w/dvd" }, tools!.IsoArgs("/w/dvd", "/o/d.iso", "Viaje"));
    }

    [Fact]
    public void AnMkisofsThatIsXorrisoDoesNotCount()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // a link needs administrator rights there
        }

        Pick("dvdauthor", "spumux", "xorrisofs");
        var alternative = Path.Combine(_folder, "alternative");
        File.CreateSymbolicLink(alternative, Path.Combine(_folder, "xorrisofs"));
        File.CreateSymbolicLink(Path.Combine(_folder, "mkisofs"), alternative);
        Assert.Null(Find());
    }
}
