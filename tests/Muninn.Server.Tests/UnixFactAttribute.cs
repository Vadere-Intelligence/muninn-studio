using Xunit;

namespace Muninn.Server.Tests;

/// <summary>A fact that needs a Unix system; on Windows it is skipped, with why.</summary>
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute(string needs)
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = needs;
        }
    }
}

/// <summary>A theory about what only Windows does.</summary>
public sealed class WindowsTheoryAttribute : TheoryAttribute
{
    public WindowsTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Only Windows does this.";
        }
    }
}

/// <summary>What the tests need of Unix, as the run on Windows says it.</summary>
internal static class Needs
{
    public const string BigFile = "Needs a huge sparse file, which a Windows runner cannot create.";
    public const string Links = "Needs a symbolic link, which Windows only lets some users make.";
    public const string Pipe = "Needs a named pipe in a folder, which Windows does not have.";
    public const string Modes = "Needs a folder nobody can write in, which Windows does not have in its modes.";
    public const string Script = "Needs a program that is a shell script.";
    public const string Paths = "Is about the paths of Unix.";
    public const string CleanExit = "Closes the server as a Unix client does.";
}
