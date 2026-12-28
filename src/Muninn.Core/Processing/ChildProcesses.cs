using System.Collections.Concurrent;
using System.Diagnostics;

namespace Muninn.Core.Processing;

/// <summary>
/// Every external tool this process has started and that is still running (ffmpeg, ffprobe, the renderer, heif-convert...).
/// When the app server shuts down (its input closes, SIGTERM) it kills them all, so no ffmpeg keeps running without a window.
/// </summary>
public static class ChildProcesses
{
    private static readonly ConcurrentDictionary<int, Process> Live = new();

    /// <summary>Number of tracked children still running.</summary>
    public static int Count => Live.Count(p => !HasExited(p.Value));

    /// <summary>Starts tracking a started process; it is forgotten on its own when it exits.</summary>
    public static Process Track(Process process)
    {
        try
        {
            var id = process.Id;
            Live[id] = process;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Live.TryRemove(new KeyValuePair<int, Process>(id, process));
            if (process.HasExited)
            {
                Live.TryRemove(new KeyValuePair<int, Process>(id, process));
            }
        }
        catch (InvalidOperationException)
        {
            // not started
        }

        return process;
    }

    /// <summary>
    /// <see cref="Process.Start(ProcessStartInfo)"/> plus <see cref="Track"/>. Unless the caller wants to write to the child,
    /// its stdin is redirected and closed at once: a child that inherits ours (the JSON-RPC pipe) eats the requests.
    /// </summary>
    public static Process? Start(ProcessStartInfo info)
    {
        var closeInput = !info.RedirectStandardInput;
        if (closeInput)
        {
            info.RedirectStandardInput = true;
        }

        ProcessRunnerArgs.EnsureNoStdin(info);
        info.FileName = Muninn.Core.Platforms.ToolLocator.Resolve(info.FileName);
        LocalInputs.Limit(info);
        var process = Process.Start(info);
        if (process is null)
        {
            return null;
        }

        if (closeInput)
        {
            CloseInput(process);
        }

        return Track(process);
    }

    /// <summary>Closes the child's stdin (EOF); a child that already exited is fine.</summary>
    internal static void CloseInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    public static void Untrack(Process process)
    {
        try
        {
            Live.TryRemove(process.Id, out _);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>Kills every tracked child with its whole process tree. Returns how many were still running.</summary>
    public static int KillAll()
    {
        var killed = 0;
        foreach (var (id, process) in Live.ToArray())
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    killed++;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }

            Live.TryRemove(id, out _);
        }

        return killed;
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
