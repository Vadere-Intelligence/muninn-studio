using Muninn.Disc;

namespace Muninn.Disc.Tests;

/// <summary>The OpenBDAuth patch never writes the installed copy (inside a signed, maybe read-only app bundle on macOS).</summary>
public sealed class OpenBdAuthPatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-obda-" + Guid.NewGuid().ToString("N"));

    public OpenBdAuthPatchTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        TestFiles.DeleteDirectory(_dir);
    }

    private OpenBdAuthTools Installed(string menuAuthor)
    {
        var obda = Path.Combine(_dir, "bundle", "openbdauth");
        Directory.CreateDirectory(Path.Combine(obda, "modules"));
        Directory.CreateDirectory(Path.Combine(obda, "core"));
        File.WriteAllText(Path.Combine(obda, "modules", "menu_author.py"), menuAuthor);
        File.WriteAllText(Path.Combine(obda, "core", "constants.py"), "APP_VERSION = \"1.2.3\"\n");
        foreach (var file in Directory.EnumerateFiles(obda, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.ReadOnly);
        }

        return new OpenBdAuthTools { OpenBdAuthDir = obda, Python = "python3", TsMuxerDir = _dir, ScriptsDir = Path.Combine(_dir, "scripts") };
    }

    [Fact]
    public void ThePatchGoesIntoACopyInTheCacheAndTheInstalledCopyIsUntouched()
    {
        const string Meta = "MUXOPT --no-pcr-on-video-pid --new-audio-pes --demux --vbr";
        var tools = Installed(Meta);
        var cache = Path.Combine(_dir, "cache");
        var patched = tools.WithDemuxPatch(cache);
        Assert.StartsWith(cache, patched.OpenBdAuthDir);
        Assert.Equal("MUXOPT --no-pcr-on-video-pid --new-audio-pes --vbr", File.ReadAllText(Path.Combine(patched.OpenBdAuthDir, "modules", "menu_author.py")));
        Assert.Equal("1.2.3", patched.Version());
        Assert.Equal(Meta, File.ReadAllText(Path.Combine(tools.OpenBdAuthDir, "modules", "menu_author.py")));
        Assert.Equal(tools.Python, patched.Python);

        // the next build reuses the copy
        Assert.Equal(patched.OpenBdAuthDir, tools.WithDemuxPatch(cache).OpenBdAuthDir);
    }

    [Fact]
    public void AnInstalledCopyThatIsAlreadyPatchedIsUsedAsItIs()
    {
        var tools = Installed("MUXOPT --no-pcr-on-video-pid --new-audio-pes --vbr");
        Assert.Same(tools, tools.WithDemuxPatch(Path.Combine(_dir, "cache")));
    }

    [Fact]
    public void EachDiscFormatRequiresOnlyTheToolsItUses()
    {
        var nowhere = Path.Combine(_dir, "nowhere");
        var mux = Path.Combine(_dir, "mux");
        Directory.CreateDirectory(mux);
        File.WriteAllText(Path.Combine(mux, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix), string.Empty);

        // a DVD needs neither OpenBDAuth, nor its Python, nor tsMuxeR
        OpenBdAuthTools.Locate(nowhere, Path.Combine(nowhere, "python"), nowhere, DiscFormat.Dvd);
        // AVCHD needs tsMuxeR only
        OpenBdAuthTools.Locate(nowhere, Path.Combine(nowhere, "python"), mux, DiscFormat.Avchd);
        Assert.Throws<FileNotFoundException>(() => OpenBdAuthTools.Locate(nowhere, Path.Combine(nowhere, "python"), nowhere, DiscFormat.Avchd));
        // Blu-ray and UHD need everything
        Assert.Throws<FileNotFoundException>(() => OpenBdAuthTools.Locate(nowhere, Path.Combine(nowhere, "python"), mux, DiscFormat.Bd));
        Assert.Throws<FileNotFoundException>(() => OpenBdAuthTools.Locate(nowhere, Path.Combine(nowhere, "python"), mux, DiscFormat.Uhd));
    }
}
