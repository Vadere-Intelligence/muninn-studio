using System.Diagnostics;
using System.Text;

namespace Muninn.Core.Processing;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);

/// <summary>Runs external tools (ffmpeg, ffprobe, heif-convert, the renderer) as child processes.</summary>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        Action<string>? onStdErrLine = null,
        Action<string>? onStdOutLine = null,
        IDictionary<string, string>? environment = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default,
        string? standardInput = null)
    {
        var resolved = Muninn.Core.Platforms.ToolLocator.Resolve(fileName);
        var info = new ProcessStartInfo(resolved)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Always redirected: a child that inherits the server's stdin (the JSON-RPC pipe) eats the requests.
            RedirectStandardInput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (workingDirectory is not null)
        {
            info.WorkingDirectory = workingDirectory;
        }

        var argList = arguments.ToList();
        var scripts = new List<string>();
        if (IsFfmpeg(fileName))
        {
            if (!argList.Contains("-nostdin"))
            {
                info.ArgumentList.Add("-nostdin");
            }

            // Long filter graphs (the audio mix of a long film) go through a file: the Windows command line ends at 32,767 characters.
            scripts = FfmpegFilterScripts.Externalise(argList, resolved);
        }

        try
        {
            return await RunCoreAsync(info, fileName, argList, onStdErrLine, onStdOutLine, environment, cancellationToken, standardInput).ConfigureAwait(false);
        }
        finally
        {
            foreach (var script in scripts)
            {
                try
                {
                    File.Delete(script);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a temporary graph file left behind is harmless
                }
            }
        }
    }

    private static async Task<ProcessResult> RunCoreAsync(
        ProcessStartInfo info,
        string fileName,
        List<string> argList,
        Action<string>? onStdErrLine,
        Action<string>? onStdOutLine,
        IDictionary<string, string>? environment,
        CancellationToken cancellationToken,
        string? standardInput)
    {
        foreach (var arg in argList)
        {
            info.ArgumentList.Add(arg);
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                info.Environment[key] = value;
            }
        }

        LocalInputs.Limit(info);
        using var process = new Process { StartInfo = info };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stdout.AppendLine(e.Data);
                SafeInvoke(onStdOutLine, e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stderr.AppendLine(e.Data);
                SafeInvoke(onStdErrLine, e.Data);
            }
        };

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex) when (IsNotFound(ex))
        {
            throw new FileNotFoundException($"Cannot start '{fileName}': {ex.Message}", fileName, ex);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // The tool is there but could not start (command line too long, no permission, out of resources): say so, never "missing".
            throw new ToolFailedException(Path.GetFileName(fileName), ex.NativeErrorCode, $"{fileName} ({argList.Sum(a => a.Length + 1)} characters of arguments)", $"Cannot start: {ex.Message}", null);
        }

        ChildProcesses.Track(process);

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // the tool exited before reading everything: its exit code says what happened
        }

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        });
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            ChildProcesses.Untrack(process);
        }

        // A tool killed because the caller cancelled is a cancellation, not a failure ("exit code 137" must never reach the person).
        cancellationToken.ThrowIfCancellationRequested();
        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>ENOENT / ERROR_FILE_NOT_FOUND (2) and ERROR_PATH_NOT_FOUND (3): the program really is not there.</summary>
    internal static bool IsNotFound(System.ComponentModel.Win32Exception ex)
    {
        return ex.NativeErrorCode is 2 or 3;
    }

    private static bool IsFfmpeg(string fileName)
    {
        return ProcessRunnerArgs.IsFfmpeg(fileName);
    }

    /// <summary>A log callback must never throw on a thread-pool thread (it would take the whole server down).</summary>
    private static void SafeInvoke(Action<string>? callback, string line)
    {
        if (callback is null)
        {
            return;
        }

        try
        {
            callback(line);
        }
        catch (Exception)
        {
            // logging is best effort
        }
    }

    /// <summary>Runs a tool and throws with its stderr tail when it fails.</summary>
    public static async Task<ProcessResult> RunCheckedAsync(
        string fileName,
        IEnumerable<string> arguments,
        Action<string>? onStdErrLine = null,
        CancellationToken cancellationToken = default)
    {
        var args = arguments.ToList();
        var result = await RunAsync(fileName, args, onStdErrLine, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var tail = string.Join('\n', result.StdErr.Split('\n').TakeLast(15)).Trim();
            throw new ToolFailedException(Path.GetFileName(fileName), result.ExitCode, $"{fileName} {string.Join(' ', args)}", tail, InputOf(args));
        }

        return result;
    }

    /// <summary>The input file of a command line: the argument after the first <c>-i</c>, else the first argument that is an existing file.</summary>
    internal static string? InputOf(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "-i")
            {
                return args[i + 1];
            }
        }

        return args.FirstOrDefault(a => a.Length > 1 && Path.IsPathRooted(a) && File.Exists(a));
    }
}

/// <summary>Helpers that keep ffmpeg away from the parent's stdin.</summary>
internal static class ProcessRunnerArgs
{
    internal static bool IsFfmpeg(string fileName)
    {
        return string.Equals(Path.GetFileNameWithoutExtension(fileName), "ffmpeg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Puts <c>-nostdin</c> first in an ffmpeg command line when it is missing.</summary>
    internal static void EnsureNoStdin(ProcessStartInfo info)
    {
        if (IsFfmpeg(info.FileName) && !info.ArgumentList.Contains("-nostdin"))
        {
            info.ArgumentList.Insert(0, "-nostdin");
        }
    }
}
