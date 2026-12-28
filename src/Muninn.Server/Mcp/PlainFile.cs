using System.Runtime.InteropServices;

namespace Muninn.Server.Mcp;

/// <summary>Tells a file from what only looks like one.</summary>
internal static partial class PlainFile
{
    private const int FromHere = 1;

    /// <summary>Whether it is a pipe or something of the kind: there is no end to read, and opening it waits until somebody writes in it.</summary>
    public static bool IsEndless(string path)
    {
        // Windows keeps its pipes apart, where no folder of the person is; and nothing of this has a size
        if (OperatingSystem.IsWindows() || new FileInfo(path) is not { Exists: true, Length: 0 })
        {
            return false;
        }

        const int readOnly = 0;
        var descriptor = open(path, readOnly | (OperatingSystem.IsLinux() ? 0x800 : 0x4));
        if (descriptor < 0)
        {
            // whoever reads it says why it cannot be read
            return false;
        }

        var endless = lseek(descriptor, 0, FromHere) < 0;
        _ = close(descriptor);
        return endless;
    }

    // without waiting for the other end (O_NONBLOCK)
    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int open(string path, int flags);

    [LibraryImport("libc")]
    private static partial long lseek(int descriptor, long offset, int from);

    [LibraryImport("libc")]
    private static partial int close(int descriptor);
}
