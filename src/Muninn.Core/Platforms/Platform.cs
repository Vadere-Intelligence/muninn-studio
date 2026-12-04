using System.Runtime.InteropServices;

namespace Muninn.Core.Platforms;

public enum OsKind
{
    Linux,
    Windows,
    MacOS,
}

/// <summary>Operating system detection. Every other platform decision goes through here so tests can inject another OS.</summary>
public static class Platform
{
    public static OsKind Current { get; } = Detect();

    public static bool IsWindows => Current == OsKind.Windows;

    public static bool IsMac => Current == OsKind.MacOS;

    public static bool IsLinux => Current == OsKind.Linux;

    /// <summary>".exe" on Windows, empty elsewhere.</summary>
    public static string ExeSuffix => ExeSuffixFor(Current);

    public static string ExeSuffixFor(OsKind os)
    {
        return os == OsKind.Windows ? ".exe" : string.Empty;
    }

    /// <summary>Folder name used for bundled binaries: "linux-x64", "win-x64", "mac-arm64"...</summary>
    public static string RuntimeFolder => RuntimeFolderFor(Current, RuntimeInformation.OSArchitecture);

    public static string RuntimeFolderFor(OsKind os, Architecture arch)
    {
        var name = os switch
        {
            OsKind.Windows => "win",
            OsKind.MacOS => "mac",
            _ => "linux",
        };
        var a = arch switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "ia32",
            _ => "x64",
        };
        return name + "-" + a;
    }

    private static OsKind Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return OsKind.Windows;
        }

        return OperatingSystem.IsMacOS() ? OsKind.MacOS : OsKind.Linux;
    }
}
