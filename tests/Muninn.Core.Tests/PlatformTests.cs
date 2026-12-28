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

    [Fact]
    public void ToolsAndModelsGoToTheAppDataFolderOfEachSystem()
    {
        Assert.Equal(Path.Combine("/h", ".local", "share", "muninn", "tools"), PlatformPaths.ToolsRoot(OsKind.Linux, Env(), "/h"));
        Assert.Equal(Path.Combine("/d", "muninn", "models"), PlatformPaths.DefaultModelsDirectory(OsKind.Linux, Env(("XDG_DATA_HOME", "/d")), "/h"));
        Assert.Equal(Path.Combine("/h", "Library", "Application Support", "Muninn", "tools"), PlatformPaths.ToolsRoot(OsKind.MacOS, Env(), "/h"));
        Assert.Equal(Path.Combine("/h", "Library", "Application Support", "Muninn", "models"), PlatformPaths.DefaultModelsDirectory(OsKind.MacOS, Env(), "/h"));
        Assert.Equal(Path.Combine("L", "Muninn", "tools"), PlatformPaths.ToolsRoot(OsKind.Windows, Env(("LOCALAPPDATA", "L")), "C:/u"));
        Assert.Equal(Path.Combine("L", "Muninn", "models"), PlatformPaths.DefaultModelsDirectory(OsKind.Windows, Env(("LOCALAPPDATA", "L")), "C:/u"));
    }

    [Fact]
    public void TheSettingsOfTheAppAreWhereElectronPutsThem()
    {
        Assert.Equal(Path.Combine("/h", ".config", "muninn-app"), PlatformPaths.AppSettings(OsKind.Linux, Env(), "/h"));
        Assert.Equal(Path.Combine("/c", "muninn-app"), PlatformPaths.AppSettings(OsKind.Linux, Env(("XDG_CONFIG_HOME", "/c")), "/h"));
        Assert.Equal(Path.Combine("/h", "Library", "Application Support", "muninn-app"), PlatformPaths.AppSettings(OsKind.MacOS, Env(), "/h"));
        Assert.Equal(Path.Combine("R", "muninn-app"), PlatformPaths.AppSettings(OsKind.Windows, Env(("APPDATA", "R")), "C:/u"));
        Assert.Equal("/u", PlatformPaths.AppSettings(OsKind.MacOS, Env(("MUNINN_USER_DATA", "/u")), "/h"));

        // Electron calls the folder as productName, or as name when there is none
        using var package = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Muninn.Core.Pipeline.RendererLocator.FindRepoRoot(), "app", "package.json")));
        Assert.Equal("muninn-app", package.RootElement.GetProperty("name").GetString());
        Assert.False(package.RootElement.TryGetProperty("productName", out _));
    }

    [Fact]
    public void TheEnvironmentOverridesWin()
    {
        Assert.Equal("/t", PlatformPaths.ToolsRoot(OsKind.Linux, Env(("MUNINN_TOOLS", "/t"), ("PHOTOSTORY_TOOLS", "/old")), "/h"));
        Assert.Equal("/old", PlatformPaths.ToolsRoot(OsKind.Linux, Env(("PHOTOSTORY_TOOLS", "/old")), "/h"));
        Assert.Equal("/m", PlatformPaths.DefaultModelsDirectory(OsKind.Linux, Env(("MUNINN_MODELS", "/m")), "/h"));
    }

    [Fact]
    public void TheToolLocatorLooksInTheAppToolsFolderAndNotInADeveloperFolder()
    {
        var own = Path.Combine("/h", ".local", "share", "muninn", "tools", "bin", "ffmpeg");
        var dev = Path.Combine("/h", "projects", "photostory-tools", "bin", "ffmpeg");
        Assert.Equal(own, new ToolLocator(OsKind.Linux, Env(("PATH", "")), p => p == own, "/h").TryLocate("ffmpeg"));
        Assert.Null(new ToolLocator(OsKind.Linux, Env(("PATH", "")), p => p == dev, "/h").TryLocate("ffmpeg"));
    }

    [Fact]
    public void ShippedSourceNeverNamesTheDeveloperToolsFolder()
    {
        var root = Muninn.Core.Pipeline.RendererLocator.FindRepoRoot();
        var folders = new[] { "src", Path.Combine("app", "src"), Path.Combine("app", "electron"), Path.Combine("app", "shared"), Path.Combine("renderer", "src") };
        var found = new List<string>();
        foreach (var folder in folders)
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var sep = Path.DirectorySeparatorChar;
                if (file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}node_modules{sep}"))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains("photostory-tools", StringComparison.Ordinal))
                {
                    found.Add(Path.GetRelativePath(root, file));
                }
            }
        }

        Assert.True(found.Count == 0, "These shipped files name the developer's tools folder: " + string.Join(", ", found));
    }
}
