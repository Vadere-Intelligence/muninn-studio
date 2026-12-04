using System.Collections.Concurrent;
using System.Text;

namespace Muninn.Core.Platforms;

/// <summary>
/// Finds external executables (ffmpeg, ffprobe, tsMuxeR, xorriso, piper, whisper-cli, nvidia-smi...). Order:
/// 1. the explicit variable <c>MUNINN_&lt;NAME&gt;</c> (<c>MUNINN_FFMPEG</c>, <c>MUNINN_WHISPER_CLI</c>) when it points at a file;
/// 2. the bundled folder <c>MUNINN_BIN</c> (Electron passes <c>&lt;resources&gt;/bin/&lt;os&gt;-&lt;arch&gt;</c>);
/// 3. <c>MUNINN_TOOLS</c> (or <c>PHOTOSTORY_TOOLS</c>, default <c>~/projects/photostory-tools</c>): <c>bin/&lt;name&gt;</c>, then <c>&lt;name&gt;</c>;
/// 4. <c>PATH</c>.
/// <c>.exe</c> is added on Windows. When nothing is found the bare name comes back, so the failure of starting the process is the one it always was.
/// </summary>
public sealed class ToolLocator
{
    public const string BinEnv = "MUNINN_BIN";

    private readonly OsKind _os;
    private readonly Func<string, string?> _env;
    private readonly Func<string, bool> _exists;
    private readonly string _home;
    private readonly ConcurrentDictionary<string, string> _hits = new(StringComparer.Ordinal);

    public ToolLocator(OsKind os, Func<string, string?> env, Func<string, bool> fileExists, string home)
    {
        _os = os;
        _env = env;
        _exists = fileExists;
        _home = home;
    }

    /// <summary>The locator of this process: real OS, real environment, real file system. Only hits are remembered.</summary>
    public static ToolLocator Default { get; } = new(Platform.Current, Environment.GetEnvironmentVariable, File.Exists, PlatformPaths.Home);

    /// <summary>Full path of the tool, or <paramref name="name"/> unchanged when it is already a path or is not found.</summary>
    public static string Resolve(string name)
    {
        return Default.Locate(name);
    }

    /// <summary>The full path when found, else null.</summary>
    public static string? Find(string name)
    {
        return Default.TryLocate(name);
    }

    /// <summary>Environment variable that overrides a tool: <c>whisper-cli</c> gives <c>MUNINN_WHISPER_CLI</c>.</summary>
    public static string EnvName(string tool)
    {
        var sb = new StringBuilder("MUNINN_");
        foreach (var c in tool)
        {
            sb.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
        }

        return sb.ToString();
    }

    public string Locate(string name)
    {
        if (name.Contains('/') || name.Contains('\\'))
        {
            return name;
        }

        return TryLocate(name) ?? name;
    }

    public string? TryLocate(string name)
    {
        if (_hits.TryGetValue(name, out var known))
        {
            return known;
        }

        var found = Search(name);
        if (found is not null)
        {
            _hits[name] = found;
        }

        return found;
    }

    private string? Search(string name)
    {
        var file = FileName(name);
        if (Env(EnvName(name)) is { } explicitPath && _exists(explicitPath))
        {
            return explicitPath;
        }

        if (Env(BinEnv) is { } bin && Candidate(bin, file) is { } bundled)
        {
            return bundled;
        }

        var root = Env("MUNINN_TOOLS") ?? Env("PHOTOSTORY_TOOLS") ?? Path.Combine(_home, "projects", "photostory-tools");
        var inTools = Candidate(Path.Combine(root, "bin"), file) ?? Candidate(root, file);
        if (inTools is not null)
        {
            return inTools;
        }

        foreach (var dir in (Env("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Candidate(dir, file) is { } onPath)
            {
                return onPath;
            }
        }

        return null;
    }

    private string FileName(string name)
    {
        return _os == OsKind.Windows && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name + ".exe" : name;
    }

    private string? Candidate(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        return _exists(path) ? path : null;
    }

    private string? Env(string name)
    {
        var v = _env(name);
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }
}
