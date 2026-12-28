using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Muninn.Server.Mcp;

/// <summary>
/// While a job works the computer does not go to sleep, as while the queue of the app works. Where it cannot be done
/// the job goes on all the same. Every way of doing it ends with this process, also when it is killed.
/// </summary>
internal sealed partial class KeepAwake : IDisposable
{
    private readonly Process? _helper;
    private readonly ManualResetEventSlim? _over;

    private KeepAwake(Process? helper, ManualResetEventSlim? over)
    {
        _helper = helper;
        _over = over;
    }

    public static KeepAwake Start()
    {
        if (OperatingSystem.IsWindows())
        {
            return OnWindows();
        }

        var me = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var command = OperatingSystem.IsMacOS()
            ? new[] { "caffeinate", "-i", "-w", me }
            // «tail --pid» ends when this process does, and the inhibitor with it
            : new[] { "systemd-inhibit", "--what=sleep:idle", "--who=Muninn", "--why=Muninn is working", "--mode=block", "tail", "--pid=" + me, "-f", "/dev/null" };
        try
        {
            var helper = Process.Start(new ProcessStartInfo(command[0], command[1..]) { RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false });
            helper?.StandardInput.Close();
            return new KeepAwake(helper, null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new KeepAwake(null, null);
        }
    }

    public void Dispose()
    {
        _over?.Set();
        try
        {
            _helper?.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // it had already ended
        }

        _helper?.Dispose();
    }

    /// <summary>Windows ties the request to a thread: this one keeps it until the end.</summary>
    [SupportedOSPlatform("windows")]
    private static KeepAwake OnWindows()
    {
        const uint Continuous = 0x80000000;
        const uint SystemRequired = 0x00000001;
        var over = new ManualResetEventSlim();
        new Thread(() =>
        {
            SetThreadExecutionState(Continuous | SystemRequired);
            over.Wait();
            SetThreadExecutionState(Continuous);
        })
        { IsBackground = true, Name = "keep-awake" }.Start();
        return new KeepAwake(null, over);
    }

    [LibraryImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static partial uint SetThreadExecutionState(uint state);
}
