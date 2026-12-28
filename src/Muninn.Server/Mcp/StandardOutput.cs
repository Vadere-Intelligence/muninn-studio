using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Muninn.Server.Mcp;

/// <summary>
/// Keeps the standard output for the protocol. Setting <see cref="Console.Out"/> is not enough: a native library (ONNX Runtime, OpenCV) or a child process
/// writes to the descriptor itself. So the protocol gets a private copy of it, that no child inherits, and the number 1 goes to the error output.
/// </summary>
internal static partial class StandardOutput
{
    private const int Out = 1;
    private const int Error = 2;
    private const int StdOutput = -11;
    private const int StdError = -12;
    private const uint SameAccess = 2;

    /// <summary>The stream of the protocol. From here on, whatever else writes to the standard output ends in the error output.</summary>
    public static Stream Take()
    {
        Stream stream;
        if (OperatingSystem.IsWindows())
        {
            var process = GetCurrentProcess();
            if (!DuplicateHandle(process, GetStdHandle(StdOutput), process, out var copy, 0, inheritHandle: false, SameAccess))
            {
                throw new IOException($"The standard output could not be set apart (error {Marshal.GetLastPInvokeError()}).");
            }

            stream = new FileStream(new SafeFileHandle(copy, ownsHandle: true), FileAccess.Write, bufferSize: 0);
            // for what asks Windows, the children among them, and for the C runtime, which asked when it began
            SetStdHandle(StdOutput, GetStdHandle(StdError));
            _ = WindowsDup2(Error, Out);
        }
        else
        {
            var copy = Checked(dup(Out));
            Checked(ioctl(copy, OperatingSystem.IsLinux() ? 0x5451u : 0x20006601u));
            Checked(dup2(Error, Out));
            stream = new FileStream(new SafeFileHandle(copy, ownsHandle: true), FileAccess.Write, bufferSize: 0);
        }

        Console.SetOut(Console.Error);
        return stream;
    }

    /// <summary>Sends both outputs to a file: a job has nobody to talk to, and the client it was born from may be gone.</summary>
    public static void SendToFile(string path)
    {
        Stream log = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        if (!OperatingSystem.IsWindows())
        {
            using (var file = (FileStream)log)
            {
                var descriptor = (int)file.SafeFileHandle.DangerousGetHandle();
                Checked(dup2(descriptor, Out));
                Checked(dup2(descriptor, Error));
            }

            // through the same descriptor as native code and the children: a stream of the file keeps a place of its own, and each would write over the other
            log = Console.OpenStandardError();
        }

        var writer = new StreamWriter(log) { AutoFlush = true };
        var shared = TextWriter.Synchronized(writer);
        Console.SetOut(shared);
        Console.SetError(shared);
    }

    /// <summary>Leaves the process group and the terminal of the client, that takes its own with it when it ends.</summary>
    public static void LeaveTheClient()
    {
        if (!OperatingSystem.IsWindows())
        {
            _ = setsid();
        }
    }

    private static int Checked(int result)
    {
        return result >= 0 ? result : throw new IOException($"The standard output could not be set apart (error {Marshal.GetLastPInvokeError()}).");
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int which, nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateHandle(nint from, nint handle, nint to, out nint copy, uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint options);

    [LibraryImport("ucrtbase.dll", EntryPoint = "_dup2")]
    private static partial int WindowsDup2(int from, int to);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int dup(int descriptor);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int dup2(int from, int to);

    // FIOCLEX: closed in the children. The request takes no third argument, so the variable arguments of ioctl do not matter here.
    [LibraryImport("libc", SetLastError = true)]
    private static partial int ioctl(int descriptor, nuint request);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int setsid();
}
