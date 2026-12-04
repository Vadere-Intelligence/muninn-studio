using System.Runtime.InteropServices;
using Muninn.Core.Platforms;
using Xunit;

namespace Muninn.Core.Tests;

public class PlatformTests
{
    private static Func<string, string?> Env(params (string, string)[] pairs)
    {
        var map = pairs.ToDictionary(p => p.Item1, p => p.Item2);
        return name => map.GetValueOrDefault(name);
    }

    [Fact]
    public void LinuxKeepsTheXdgLayout()
    {
        Assert.Equal(Path.Combine("/h", ".cache", "muninn"), PlatformPaths.CacheRoot(OsKind.Linux, Env(), "/h"));
        Assert.Equal(Path.Combine("/x", "muninn"), PlatformPaths.CacheRoot(OsKind.Linux, Env(("XDG_CACHE_HOME", "/x")), "/h"));
        Assert.Equal(Path.Combine("/h", ".local", "share", "muninn"), PlatformPaths.DataRoot(OsKind.Linux, Env(), "/h"));
        Assert.Equal(Path.Combine("/d", "muninn"), PlatformPaths.DataRoot(OsKind.Linux, Env(("XDG_DATA_HOME", "/d")), "/h"));
        Assert.Equal(Path.Combine("/h", ".cache", "photostory", "analysis"), PlatformPaths.AnalysisCache(OsKind.Linux, Env(), "/h"));
        Assert.Equal(Path.Combine("/h", ".cache", "photostory", "heif"), PlatformPaths.LegacyCache(OsKind.Linux, Env(), "/h", "heif"));
    }

    [Fact]
    public void WindowsUsesLocalAndRoamingAppData()
    {
        Assert.Equal(Path.Combine("C:/L", "Muninn"), PlatformPaths.CacheRoot(OsKind.Windows, Env(("LOCALAPPDATA", "C:/L")), "C:/u"));
        Assert.Equal(Path.Combine("C:/R", "Muninn"), PlatformPaths.DataRoot(OsKind.Windows, Env(("APPDATA", "C:/R")), "C:/u"));
        Assert.Equal(Path.Combine("C:/u", "AppData", "Local", "Muninn"), PlatformPaths.CacheRoot(OsKind.Windows, Env(), "C:/u"));
        Assert.Equal(Path.Combine("C:/L", "Muninn", "analysis"), PlatformPaths.AnalysisCache(OsKind.Windows, Env(("LOCALAPPDATA", "C:/L")), "C:/u"));
    }

    [Fact]
    public void MacUsesLibraryFolders()
    {
        Assert.Equal(Path.Combine("/Users/a", "Library", "Caches", "Muninn"), PlatformPaths.CacheRoot(OsKind.MacOS, Env(("XDG_CACHE_HOME", "/ignored")), "/Users/a"));
        Assert.Equal(Path.Combine("/Users/a", "Library", "Application Support", "Muninn"), PlatformPaths.DataRoot(OsKind.MacOS, Env(), "/Users/a"));
    }

    [Fact]
    public void SuffixAndRuntimeFolderFollowTheOs()
    {
        Assert.Equal(".exe", Platform.ExeSuffixFor(OsKind.Windows));
        Assert.Equal(string.Empty, Platform.ExeSuffixFor(OsKind.Linux));
        Assert.Equal("win-x64", Platform.RuntimeFolderFor(OsKind.Windows, Architecture.X64));
        Assert.Equal("mac-arm64", Platform.RuntimeFolderFor(OsKind.MacOS, Architecture.Arm64));
        Assert.Equal("linux-x64", Platform.RuntimeFolderFor(OsKind.Linux, Architecture.X64));
    }

    [Fact]
    public void ToolLocatorOrderIsEnvironmentBundledToolsFolderThenPath()
    {
        var files = new HashSet<string>
        {
            Path.Combine("/env", "myffmpeg"), Path.Combine("/bin-dir", "ffmpeg"), Path.Combine("/tools", "bin", "ffmpeg"), Path.Combine("/usr/bin", "ffmpeg"),
        };
        ToolLocator Make(params (string, string)[] env)
        {
            return new ToolLocator(OsKind.Linux, Env(env), files.Contains, "/h");
        }

        var path = ("PATH", "/usr/bin");
        var tools = ("MUNINN_TOOLS", "/tools");
        Assert.Equal(Path.Combine("/env", "myffmpeg"), Make(("MUNINN_FFMPEG", Path.Combine("/env", "myffmpeg")), ("MUNINN_BIN", "/bin-dir"), tools, path).Locate("ffmpeg"));
        Assert.Equal(Path.Combine("/bin-dir", "ffmpeg"), Make(("MUNINN_BIN", "/bin-dir"), tools, path).Locate("ffmpeg"));
        Assert.Equal(Path.Combine("/tools", "bin", "ffmpeg"), Make(tools, path).Locate("ffmpeg"));
        Assert.Equal(Path.Combine("/usr/bin", "ffmpeg"), Make(("MUNINN_TOOLS", "/nothing"), path).Locate("ffmpeg"));
    }

    [Fact]
    public void AnExplicitVariableThatPointsNowhereIsIgnored()
    {
        var locator = new ToolLocator(OsKind.Linux, Env(("MUNINN_FFMPEG", "/missing/ffmpeg"), ("PATH", "/usr/bin")), p => p == Path.Combine("/usr/bin", "ffmpeg"), "/h");
        Assert.Equal(Path.Combine("/usr/bin", "ffmpeg"), locator.Locate("ffmpeg"));
    }

    [Fact]
    public void ANameThatIsNotFoundOrAlreadyAPathComesBackUnchanged()
    {
        var locator = new ToolLocator(OsKind.Linux, Env(("PATH", "/usr/bin")), _ => false, "/h");
        Assert.Equal("ffmpeg", locator.Locate("ffmpeg"));
        Assert.Null(locator.TryLocate("ffmpeg"));
        Assert.Equal("/opt/x/ffmpeg", locator.Locate("/opt/x/ffmpeg"));
    }

    [Fact]
    public void WindowsAddsExeAndSkipsItWhenPresent()
    {
        var exe = Path.Combine("C:/app/bin", "tsMuxeR.exe");
        var locator = new ToolLocator(OsKind.Windows, Env(("MUNINN_BIN", "C:/app/bin")), p => p == exe, "C:/u");
        Assert.Equal(exe, locator.Locate("tsMuxeR"));
        Assert.Equal(exe, locator.Locate("tsMuxeR.exe"));
    }

    [Fact]
    public void EnvironmentVariableNamesAreNormalised()
    {
        Assert.Equal("MUNINN_FFMPEG", ToolLocator.EnvName("ffmpeg"));
        Assert.Equal("MUNINN_WHISPER_CLI", ToolLocator.EnvName("whisper-cli"));
        Assert.Equal("MUNINN_DVD_RW_MEDIAINFO", ToolLocator.EnvName("dvd+rw-mediainfo"));
    }
}
