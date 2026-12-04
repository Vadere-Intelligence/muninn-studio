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

    public static OpenBdAuthTools Locate(string? openBdAuth = null, string? python = null, string? tsMuxerDir = null)
    {
        var root = (Environment.GetEnvironmentVariable("MUNINN_TOOLS") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_TOOLS"));
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-tools");
        }

        var repo = Pipeline.RepoRoot();
        // Packaged app: the installer bundles OpenBDAuth, its Python (relocatable CPython with Pillow) and tsMuxeR in the bin folder the app passes as MUNINN_BIN (<resources>/bin/<os>-<arch>).
        var bundled = Environment.GetEnvironmentVariable(Muninn.Core.Platforms.ToolLocator.BinEnv);
        var bundledObda = string.IsNullOrEmpty(bundled) ? null : Path.Combine(bundled, "openbdauth");
        if (bundledObda is not null && !File.Exists(Path.Combine(bundledObda, "modules", "disc_export.py")))
        {
            bundledObda = null;
        }

        // python/bin/python3 on macOS, python/python.exe in the Windows embeddable CPython.
        var bundledPython = string.IsNullOrEmpty(bundled) ? null : new[] { Path.Combine(bundled, "python", "bin", "python3"), Path.Combine(bundled, "python", "python" + Muninn.Core.Platforms.Platform.ExeSuffix) }.FirstOrDefault(File.Exists);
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
        tools.Validate();
        return tools;
    }

    public void Validate()
    {
        if (!File.Exists(Path.Combine(OpenBdAuthDir, "modules", "disc_export.py")))
        {
            throw new FileNotFoundException($"OpenBDAuth not found in {OpenBdAuthDir} (set MUNINN_OBDA or --obda).");
        }

        if (!File.Exists(Python))
        {
            throw new FileNotFoundException($"Python for OpenBDAuth not found at {Python} (a venv with only Pillow is enough; set MUNINN_OBDA_PYTHON or --python).");
        }

        if (!File.Exists(Path.Combine(TsMuxerDir, "tsMuxeR" + Muninn.Core.Platforms.Platform.ExeSuffix)))
        {
            throw new FileNotFoundException($"tsMuxeR not found in {TsMuxerDir} (set MUNINN_TSMUXER_DIR or --tsmuxer).");
        }
    }

    public string Version()
    {
        var constants = File.ReadAllText(Path.Combine(OpenBdAuthDir, "core", "constants.py"));
        var marker = "APP_VERSION = \"";
        var i = constants.IndexOf(marker, StringComparison.Ordinal);
        return i < 0 ? "unknown" : constants[(i + marker.Length)..].Split('"')[0];
    }

    /// <summary>
    /// OpenBDAuth writes <c>--demux --blu-ray</c> in the tsMuxer meta of its menu clips and the tsMuxer fork (4.0.0) rejects that pair
    /// (OpenBDAuth then falls back to ffmpeg). The one-word patch removes <c>--demux</c>. Idempotent; returns whether the file was changed.
    /// </summary>
    public bool ApplyDemuxPatch()
    {
        var file = Path.Combine(OpenBdAuthDir, "modules", "menu_author.py");
        var text = File.ReadAllText(file);
        const string Old = "--no-pcr-on-video-pid --new-audio-pes --demux --vbr";
        const string New = "--no-pcr-on-video-pid --new-audio-pes --vbr";
        if (!text.Contains(Old, StringComparison.Ordinal))
        {
            return false;
        }

        File.WriteAllText(file, text.Replace(Old, New, StringComparison.Ordinal));
        return true;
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

    public async Task<SimulationReport> SimulateAsync(string disc, string tempDir, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(Python, new[] { "-I", Path.Combine(ScriptsDir, "simulate.py"), OpenBdAuthDir, disc }, null, null, Environment_(tempDir), cancellationToken: ct).ConfigureAwait(false);
        var json = result.StdOut.Split('\n').LastOrDefault(l => l.TrimStart().StartsWith('{'));
        if (json is null)
        {
            throw new InvalidOperationException($"The disc simulator printed no report (exit {result.ExitCode}):\n{result.StdOut}\n{result.StdErr}");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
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
    /// Plays every film-starting button of the main menu to its end (bluray/simulate_chain.py) and returns the chain of playlists it goes through,
    /// e.g. "Reproducir todo" = pl3 > pl2 > menu while a single film = pl1 > menu.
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
