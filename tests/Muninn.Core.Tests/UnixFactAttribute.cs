using Xunit;

namespace Muninn.Core.Tests;

/// <summary>A fact that needs a Unix system (shell scripts as fake tools, file modes); skipped on Windows.</summary>
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Needs a Unix shell and file modes (fake tools are shell scripts).";
        }
    }
}
