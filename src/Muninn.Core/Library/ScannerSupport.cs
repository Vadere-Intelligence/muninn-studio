using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Muninn.Core.Localization;

namespace Muninn.Core.Library;

public sealed record ScannerDevice(string Id, string Name);

/// <summary>A scan that failed for a reason already written for people (in the language in use).</summary>
public sealed class ScannerException : IOException
{
    public ScannerException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Flatbed scanners through SANE (<c>scanimage</c>). Without <c>scanimage</c> on the machine scanners are simply «not supported» and nothing else
/// changes. A scan is written to a file in the destination folder and the library picks it up like any other photo.
/// </summary>
public static class ScannerSupport
{
    public const string FakeScannerEnv = "MUNINN_FAKE_SCANNER";

    public static bool Available => FindTool("scanimage") is not null;

    /// <summary>The tool as every other one is found (its MUNINN_ variable, the bundled tools, then PATH): a packaged ffmpeg converts scans too.</summary>
    public static string? FindTool(string name)
    {
        return Muninn.Core.Platforms.ToolLocator.Find(name);
    }

    private static readonly Regex Line = new(@"^device `(?<id>[^']+)' is a (?<name>.+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Parses the output of <c>scanimage -L</c>: <c>device `epson2:net:192.168.1.5' is a Epson ET-2850 flatbed scanner</c>.</summary>
    public static IReadOnlyList<ScannerDevice> ParseList(string output)
    {
        var list = new List<ScannerDevice>();
        foreach (var raw in output.Split('\n'))
        {
            var m = Line.Match(raw.Trim());
            // SANE also lists webcams (v4l) and other virtual devices: they are not scanners
            if (m.Success && !m.Groups["id"].Value.StartsWith("v4l:", StringComparison.Ordinal) && !m.Groups["name"].Value.Contains("virtual device", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new ScannerDevice(m.Groups["id"].Value, m.Groups["name"].Value.Trim()));
            }
        }

        return list;
    }

    public static async Task<IReadOnlyList<ScannerDevice>> ListAsync(CancellationToken ct = default)
    {
        var fake = Environment.GetEnvironmentVariable(FakeScannerEnv);
        if (!string.IsNullOrWhiteSpace(fake))
        {
            return new[] { new ScannerDevice("fake:0", Loc.T("core.scanner.test")) };
        }

        if (!Available)
        {
            return Array.Empty<ScannerDevice>();
        }

        var (_, output) = await RunAsync("scanimage", new[] { "-L" }, null, 20, ct).ConfigureAwait(false);
        return ParseList(output);
    }

    /// <summary>Scans one page at 300 dpi into <paramref name="folder"/> and returns the file (a JPEG when ffmpeg can convert the TIFF, else the TIFF).</summary>
    public static async Task<string> ScanAsync(string deviceId, string folder, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var stem = Loc.T("core.scanner.fileName") + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        var tiff = Path.Combine(folder, stem + ".tiff");
        var fake = Environment.GetEnvironmentVariable(FakeScannerEnv);
        if (!string.IsNullOrWhiteSpace(fake) && deviceId == "fake:0")
        {
            var jpg = Path.Combine(folder, stem + ".jpg");
            File.Copy(fake, jpg, true);
            return jpg;
        }

        var (code, _) = await RunAsync("scanimage", new[] { "--device-name", deviceId, "--format=tiff", "--resolution", "300", "--mode", "Color", "-o", tiff }, tiff, 300, ct).ConfigureAwait(false);
        if (code != 0 || !File.Exists(tiff) || new FileInfo(tiff).Length == 0)
        {
            TryDelete(tiff);
            throw new ScannerException(Loc.T("core.scanner.nothing"));
        }

        if (FindTool("ffmpeg") is not null)
        {
            var jpg = Path.Combine(folder, stem + ".jpg");
            var (ffCode, _) = await RunAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", tiff, "-q:v", "2", jpg }, null, 120, ct).ConfigureAwait(false);
            if (ffCode == 0 && File.Exists(jpg))
            {
                File.Delete(tiff);
                return jpg;
            }
        }

        return tiff;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<(int Code, string Output)> RunAsync(string tool, IEnumerable<string> args, string? ignored, int timeoutSeconds, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(FindTool(tool) ?? tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new ScannerException(Loc.T("core.scanner.start", ("tool", tool)));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }

            if (!ct.IsCancellationRequested)
            {
                // our own time limit, not the person's cancel: say so instead of ending in silence
                throw new TimeoutException(Loc.T("core.scanner.timeout", ("tool", tool), ("seconds", timeoutSeconds)));
            }

            throw;
        }

        return (process.ExitCode, await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false));
    }
}
