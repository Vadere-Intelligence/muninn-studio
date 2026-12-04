namespace Muninn.Core.Platforms;

/// <summary>
/// Per-OS folders. Linux keeps the XDG layout (<c>~/.cache</c>, <c>~/.local/share</c>); Windows uses <c>%LOCALAPPDATA%\Muninn</c> (cache) and
/// <c>%APPDATA%\Muninn</c> (data); macOS uses <c>~/Library/Caches/Muninn</c> and <c>~/Library/Application Support/Muninn</c>.
/// Every method has an overload that takes the OS, an environment reader and the home folder, so it is testable anywhere.
/// </summary>
public static class PlatformPaths
{
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Root of the caches of all Muninn parts; <c>Combine(CacheRoot(), "lumas")</c> and so on.</summary>
    public static string CacheRoot()
    {
        return CacheRoot(Platform.Current, Env, Home);
    }

    public static string CacheRoot(OsKind os, Func<string, string?> env, string home)
    {
        switch (os)
        {
            case OsKind.Windows:
                return Path.Combine(NonEmpty(env("LOCALAPPDATA")) ?? Path.Combine(home, "AppData", "Local"), "Muninn");
            case OsKind.MacOS:
                return Path.Combine(home, "Library", "Caches", "Muninn");
            default:
                return Path.Combine(NonEmpty(env("XDG_CACHE_HOME")) ?? Path.Combine(home, ".cache"), "muninn");
        }
    }

    /// <summary>Root of persistent user data (library, shaders, stills).</summary>
    public static string DataRoot()
    {
        return DataRoot(Platform.Current, Env, Home);
    }

    public static string DataRoot(OsKind os, Func<string, string?> env, string home)
    {
        switch (os)
        {
            case OsKind.Windows:
                return Path.Combine(NonEmpty(env("APPDATA")) ?? Path.Combine(home, "AppData", "Roaming"), "Muninn");
            case OsKind.MacOS:
                return Path.Combine(home, "Library", "Application Support", "Muninn");
            default:
                return Path.Combine(NonEmpty(env("XDG_DATA_HOME")) ?? Path.Combine(home, ".local", "share"), "muninn");
        }
    }

    /// <summary>The server's app cache: <c>MUNINN_APP_CACHE</c>, else <c>CacheRoot/app</c>.</summary>
    public static string AppCache()
    {
        return Env("MUNINN_APP_CACHE") is { Length: > 0 } v ? v : Path.Combine(CacheRoot(), "app");
    }

    /// <summary>
    /// The analysis cache folder. Linux keeps its historical name (<c>~/.cache/photostory/analysis</c>); the other systems use <c>CacheRoot/analysis</c>.
    /// </summary>
    public static string AnalysisCache(OsKind os, Func<string, string?> env, string home)
    {
        return LegacyCache(os, env, home, "analysis");
    }

    /// <summary>A cache folder that lived under <c>~/.cache/photostory/&lt;name&gt;</c> on Linux (kept there); <c>CacheRoot/&lt;name&gt;</c> elsewhere.</summary>
    public static string LegacyCache(OsKind os, Func<string, string?> env, string home, string name)
    {
        return os == OsKind.Linux
            ? Path.Combine(NonEmpty(env("XDG_CACHE_HOME")) ?? Path.Combine(home, ".cache"), "photostory", name)
            : Path.Combine(CacheRoot(os, env, home), name);
    }

    public static string LegacyCache(string name)
    {
        return LegacyCache(Platform.Current, Env, Home, name);
    }

    public static string AnalysisCache()
    {
        return AnalysisCache(Platform.Current, Env, Home);
    }

    /// <summary>Folder for runtime mount points of the camera import: <c>XDG_RUNTIME_DIR</c> on Linux, else the system temp folder.</summary>
    public static string RuntimeDir(OsKind os, Func<string, string?> env)
    {
        return os == OsKind.Linux && NonEmpty(env("XDG_RUNTIME_DIR")) is { } x ? x : Path.GetTempPath();
    }

    private static string? Env(string name)
    {
        return Environment.GetEnvironmentVariable(name);
    }

    private static string? NonEmpty(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
