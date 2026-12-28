namespace Muninn.Core.Platforms;

/// <summary>The command that installs a program on the Linux of this computer, for whoever reads a hint: each family has its own, and its own names.</summary>
public static class InstallCommand
{
    /// <param name="pacman">The package on Arch, which is also what is said when the family is not known.</param>
    /// <param name="apt">On Debian and Ubuntu.</param>
    /// <param name="dnf">On Fedora.</param>
    public static string For(string pacman, string apt, string dnf)
    {
        return For(pacman, apt, dnf, tool => ToolLocator.Find(tool) is not null);
    }

    internal static string For(string pacman, string apt, string dnf, Func<string, bool> has)
    {
        return has("pacman") ? $"sudo pacman -S {pacman}" : has("apt") ? $"sudo apt install {apt}" : has("dnf") ? $"sudo dnf install {dnf}" : $"sudo pacman -S {pacman}";
    }
}
