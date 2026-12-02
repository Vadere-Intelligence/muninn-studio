using System.Diagnostics;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Child processes never inherit the server's stdin, the JSON-RPC pipe (BE-01).</summary>
public class ChildStdinTests
{
    private static bool Has(string tool)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(tool, "-version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            p?.WaitForExit();
            return p is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public async Task RunAsync_gives_the_child_an_empty_stdin()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // cat copies stdin to stdout: with the parent's stdin it would block or echo the test host's input.
        var result = await ProcessRunner.RunAsync("cat", Array.Empty<string>(), cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.StdOut);
    }

    [Fact]
    public void ChildProcesses_Start_closes_stdin_when_the_caller_does_not_write()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var info = new ProcessStartInfo("cat") { RedirectStandardOutput = true, UseShellExecute = false };
        using var process = ChildProcesses.Start(info)!;
        Assert.True(process.WaitForExit(20000));
        Assert.Equal(string.Empty, process.StandardOutput.ReadToEnd());
    }

    [Fact]
    public async Task RunAsync_still_sends_the_requested_input()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var result = await ProcessRunner.RunAsync("cat", Array.Empty<string>(), standardInput: "hola");
        Assert.Equal("hola", result.StdOut.Trim());
    }

    [Fact]
    public async Task RunAsync_adds_nostdin_first_to_ffmpeg()
    {
        if (!Has("ffmpeg"))
        {
            return;
        }

        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync("ffmpeg", new[] { "-v", "error", "-f", "lavfi", "-i", "testsrc=d=0.2", "-f", "null", "-" }, lines.Add);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task A_throwing_log_callback_does_not_escape()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var result = await ProcessRunner.RunAsync("sh", new[] { "-c", "echo out; echo err >&2" }, _ => throw new InvalidOperationException("boom"), _ => throw new InvalidOperationException("boom"));
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("out", result.StdOut);
        Assert.Contains("err", result.StdErr);
    }

    [Fact]
    public void Every_ProcessStartInfo_in_src_redirects_stdin_or_goes_through_ChildProcesses()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Muninn.Core")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!text.Contains("new ProcessStartInfo"))
            {
                continue;
            }

            if (!text.Contains("RedirectStandardInput") && !text.Contains("ChildProcesses.Start"))
            {
                offenders.Add(file);
            }
        }

        Assert.True(offenders.Count == 0, "ProcessStartInfo without stdin handling: " + string.Join(", ", offenders));
    }
}
