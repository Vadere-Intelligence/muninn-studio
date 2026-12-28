using System.Text.Json;
using Muninn.Core.Processing;

namespace Muninn.Disc;

public sealed record SimulationReport(int States, int Titles, IReadOnlyList<int> TitlesReached, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, IReadOnlyList<string> Hints);

/// <summary>UHD export settings handed to export_project.py through the environment (see bluray/openbdauth/uhd_patch.py).</summary>
/// <param name="TsRateKbps">Read-rate ceiling the muxer holds the transport stream to.</param>
/// <param name="ReportPath">Where uhd_patch.py writes its structure checks (JSON).</param>
public sealed record UhdExport(int TsRateKbps, string ReportPath);

public sealed record ClickResult(string Path, string Outcome)
{
    public bool IsDead => !Outcome.StartsWith("FILM", StringComparison.Ordinal) && !Outcome.StartsWith("menu", StringComparison.Ordinal);
}

/// <summary>Locates and drives OpenBDAuth and tsMuxer headlessly (see bluray/EVALUATION.md).</summary>
public sealed class OpenBdAuthTools
{
    public required string OpenBdAuthDir { get; init; }
    public required string Python { get; init; }

    /// <summary>Folder that holds the tsMuxeR binary (put first on PATH: OpenBDAuth looks it up there).</summary>
    public required string TsMuxerDir { get; init; }

    /// <summary>The repository's bluray/openbdauth folder (export_project.py, simulate.py) and bluray/ (simulate_clicks.py).</summary>
    public required string ScriptsDir { get; init; }

    public string BlurayDir => Path.GetDirectoryName(ScriptsDir)!;

    /// <summary>The Python of the installer, or null: <c>python/bin/python3</c> on macOS, <c>python/python.exe</c> (the embeddable CPython) on Windows, none on Linux.</summary>
    internal static string? BundledPython()
    {
        var bundled = Environment.GetEnvironmentVariable(Muninn.Core.Platforms.ToolLocator.BinEnv);
        return string.IsNullOrEmpty(bundled) ? null : new[] { Path.Combine(bundled, "python", "bin", "python3"), Path.Combine(bundled, "python", "python" + Muninn.Core.Platforms.Platform.ExeSuffix) }.FirstOrDefault(File.Exists);
    }

    /// <summary>Where the Blu-ray tools are. <paramref name="format"/> decides what must be there: everything for Blu-ray and UHD, only tsMuxeR for AVCHD, nothing for DVD.</summary>
    public static OpenBdAuthTools Locate(string? openBdAuth = null, string? python = null, string? tsMuxerDir = null, DiscFormat format = DiscFormat.Bd)
    {
        var root = Muninn.Core.Platforms.PlatformPaths.ToolsRoot();

        var repo = Pipeline.RepoRoot();
        // Packaged app: the installer bundles OpenBDAuth, its Python (relocatable CPython with Pillow) and tsMuxeR in the bin folder the app passes as MUNINN_BIN (<resources>/bin/<os>-<arch>).
        var bundled = Environment.GetEnvironmentVariable(Muninn.Core.Platforms.ToolLocator.BinEnv);
        var bundledObda = string.IsNullOrEmpty(bundled) ? null : Path.Combine(bundled, "openbdauth");
        if (bundledObda is not null && !File.Exists(Path.Combine(bundledObda, "modules", "disc_export.py")))
        {
            bundledObda = null;
        }

        var bundledPython = BundledPython();
        var bundledMux = !string.IsNullOrEmpty(bundled) && File.Exists(Path.Combine(bundled, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix)) ? bundled : null;
        // A virtual environment keeps python in bin/ on Unix and Scripts/ on Windows.
        var venvPython = OperatingSystem.IsWindows() ? Path.Combine(root, "obda-venv-lite", "Scripts", "python.exe") : Path.Combine(root, "obda-venv-lite", "bin", "python");
        var tools = new OpenBdAuthTools
        {
            OpenBdAuthDir = Path.GetFullPath(openBdAuth ?? (Environment.GetEnvironmentVariable("MUNINN_OBDA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_OBDA")) ?? bundledObda ?? Path.Combine(root, "OpenBDAuth")),
            Python = python ?? (Environment.GetEnvironmentVariable("MUNINN_OBDA_PYTHON") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_OBDA_PYTHON")) ?? bundledPython ?? venvPython,
            TsMuxerDir = Path.GetFullPath(tsMuxerDir ?? (Environment.GetEnvironmentVariable("MUNINN_TSMUXER_DIR") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_TSMUXER_DIR")) ?? bundledMux ?? Path.Combine(root, "tsMuxer", "bin")),
            ScriptsDir = Path.Combine(repo, "bluray", "openbdauth"),
        };
        switch (format)
        {
            case DiscFormat.Dvd:
                break;
            case DiscFormat.Avchd:
                tools.ValidateTsMuxer();
                break;
            default:
                tools.Validate();
                break;
        }

        return tools;
    }

    public void ValidateTsMuxer()
    {
        if (!File.Exists(Path.Combine(TsMuxerDir, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix)))
        {
            throw new FileNotFoundException($"tsMuxeR not found in {TsMuxerDir} (set MUNINN_TSMUXER_DIR, or --tsmuxer in the muninn command).");
        }
    }

    public void Validate()
    {
        if (!File.Exists(Path.Combine(OpenBdAuthDir, "modules", "disc_export.py")))
        {
            throw new FileNotFoundException($"OpenBDAuth not found in {OpenBdAuthDir} (set MUNINN_OBDA, or --obda in the muninn command).");
        }

        if (!File.Exists(Python))
        {
            throw new FileNotFoundException($"Python for OpenBDAuth not found at {Python} (a venv with only Pillow is enough; set MUNINN_OBDA_PYTHON, or --python in the muninn command).");
        }

        ValidateTsMuxer();
    }

    public string Version()
    {
        var constants = File.ReadAllText(Path.Combine(OpenBdAuthDir, "core", "constants.py"));
        var marker = "APP_VERSION = \"";
        var i = constants.IndexOf(marker, StringComparison.Ordinal);
        return i < 0 ? "unknown" : constants[(i + marker.Length)..].Split('"')[0];
    }

    private const string DemuxOld = "--no-pcr-on-video-pid --new-audio-pes --demux --vbr";
    private const string DemuxNew = "--no-pcr-on-video-pid --new-audio-pes --vbr";

    /// <summary>
    /// OpenBDAuth writes <c>--demux --blu-ray</c> in the tsMuxer meta of its menu clips and the tsMuxer fork (4.0.0) rejects that pair
    /// (OpenBDAuth then falls back to ffmpeg). The one-word patch removes <c>--demux</c>; the installers apply it at build time.
    /// When the copy in use still needs it, it is patched in a copy under <paramref name="cacheDir"/>: the installed copy (inside a signed,
    /// perhaps read-only app bundle) is never written. Returns the tools to use: these, or the same ones pointing at the patched copy.
    /// </summary>
    public OpenBdAuthTools WithDemuxPatch(string cacheDir, Action<string>? log = null)
    {
        var file = Path.Combine(OpenBdAuthDir, "modules", "menu_author.py");
        string text;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return this;
        }

        if (!text.Contains(DemuxOld, StringComparison.Ordinal))
        {
            return this;
        }

        var info = new FileInfo(file);
        var stamp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{OpenBdAuthDir}|{info.Length}|{info.LastWriteTimeUtc.Ticks}")))[..16].ToLowerInvariant();
        var copy = Path.Combine(Path.GetFullPath(cacheDir), "openbdauth-patched", stamp);
        try
        {
            if (!File.Exists(Path.Combine(copy, "modules", "menu_author.py")))
            {
                var part = $"{copy}.{Guid.NewGuid():N}.part";
                CopyTree(OpenBdAuthDir, part);
                File.WriteAllText(Path.Combine(part, "modules", "menu_author.py"), text.Replace(DemuxOld, DemuxNew, StringComparison.Ordinal));
                try
                {
                    Directory.Move(part, copy);
                }
                catch (IOException) when (Directory.Exists(copy))
                {
                    // another build made the same copy first
                    Muninn.Core.Pipeline.OutputFiles.TryDeleteDirectory(part);
                }

                log?.Invoke($"patched a copy of OpenBDAuth in {copy} (removed '--demux' from its tsMuxeR meta, see bluray/EVALUATION.md)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no room or no right in the cache: OpenBDAuth still works unpatched (its menus go through ffmpeg)
            log?.Invoke($"warning: could not patch a copy of OpenBDAuth ({ex.Message}); using it unpatched");
            return this;
        }

        return new OpenBdAuthTools { OpenBdAuthDir = copy, Python = Python, TsMuxerDir = TsMuxerDir, ScriptsDir = ScriptsDir };
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        }

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            File.Copy(file, target, overwrite: true);
            // the installed files may be read-only (a signed bundle): the copy must be writable to be patched and cleaned
            File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
        }
    }

    private Dictionary<string, string> Environment_(string tempDir, UhdExport? uhd = null)
    {
        Directory.CreateDirectory(tempDir);
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var env = new Dictionary<string, string>
        {
            ["PATH"] = TsMuxerDir + Path.PathSeparator + path,
            ["QT_QPA_PLATFORM"] = "offscreen",
            ["TMPDIR"] = tempDir,
            ["PYTHONUNBUFFERED"] = "1",
        };
        if (uhd is not null)
        {
            env["MUNINN_UHD"] = "1";
            env["MUNINN_UHD_MAXRATE"] = uhd.TsRateKbps.ToString(System.Globalization.CultureInfo.InvariantCulture);
            env["MUNINN_UHD_REPORT"] = uhd.ReportPath;
            env["MUNINN_TMP"] = tempDir;
        }

        return env;
    }

    public async Task ExportAsync(string projectJson, string outDir, string format, string tempDir, Action<string> log, CancellationToken ct, UhdExport? uhd = null)
    {
        var args = new[] { Path.Combine(ScriptsDir, "export_project.py"), OpenBdAuthDir, projectJson, outDir, format };
        var result = await ProcessRunner.RunAsync(Python, args, log, log, Environment_(tempDir, uhd), cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"OpenBDAuth export ({format}) failed with code {result.ExitCode}:\n{result.StdOut}\n{result.StdErr}");
        }
    }

    /// <summary>
    /// Plays the disc in the simulator (bluray/openbdauth/simulate.py). Null when this computer does not let the program open an ISO (Linux without udisks, or in a
    /// session that may not use it): nothing can be said of the disc then, good or bad, and <paramref name="log"/> gets the reason.
    /// </summary>
    public async Task<SimulationReport?> SimulateAsync(string disc, string tempDir, Action<string> log, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(Python, new[] { "-I", Path.Combine(ScriptsDir, "simulate.py"), OpenBdAuthDir, disc }, null, null, Environment_(tempDir), cancellationToken: ct).ConfigureAwait(false);
        var json = result.StdOut.Split('\n').LastOrDefault(l => l.TrimStart().StartsWith('{'));
        if (json is null)
        {
            throw new InvalidOperationException($"The disc simulator printed no report (exit {result.ExitCode}):\n{result.StdOut}\n{result.StdErr}");
        }

        return ParseSimulation(json, log);
    }

    internal static SimulationReport? ParseSimulation(string json, Action<string> log)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("cannot_open", out var reason))
        {
            log($"[verify] the ISO cannot be opened on this computer, so it is not checked: {reason.GetString()}");
            return null;
        }

        List<string> Strings(string name)
        {
            return root.GetProperty(name).EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
        }

        return new SimulationReport(
            root.GetProperty("states").GetInt32(),
            root.GetProperty("titles").GetInt32(),
            root.GetProperty("titles_reached").EnumerateArray().Select(e => e.GetInt32()).ToList(),
            Strings("errors"),
            Strings("warnings"),
            Strings("hints"));
    }

    /// <summary>Presses every button of every menu page in the simulator (bluray/simulate_clicks.py).</summary>
    public async Task<List<ClickResult>> ClickThroughAsync(string disc, string tempDir, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(Python, new[] { "-I", Path.Combine(BlurayDir, "simulate_clicks.py"), OpenBdAuthDir, disc }, null, null, Environment_(tempDir), cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"simulate_clicks.py failed with code {result.ExitCode}:\n{result.StdOut}\n{result.StdErr}");
        }

        var list = new List<ClickResult>();
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = line.IndexOf(" -> ", StringComparison.Ordinal);
            if (i > 0)
            {
                list.Add(new ClickResult(line[..i].Trim(), line[(i + 4)..].Trim()));
            }
        }

        return list;
    }

    /// <summary>
    /// Plays every film-starting button of the main menu to its end (bluray/simulate_chain.py) and returns the chain of playlists it goes through, each with
    /// its clips, e.g. "Reproducir todo" = <c>btn1: pl3[00000 00003] > menu</c> while a single film = <c>btn2: pl1[00000] > menu</c>.
    /// </summary>
    public async Task<List<string>> ChainsAsync(string disc, string tempDir, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(Python, new[] { "-I", Path.Combine(BlurayDir, "simulate_chain.py"), OpenBdAuthDir, disc }, null, null, Environment_(tempDir), cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"simulate_chain.py failed with code {result.ExitCode}:\n{result.StdOut}\n{result.StdErr}");
        }

        return result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToList();
    }
}

internal static class Pipeline
{
    public static string RepoRoot()
    {
        return Core.Pipeline.RendererLocator.FindRepoRoot();
    }
}
