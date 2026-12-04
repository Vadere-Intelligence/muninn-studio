using Xunit;

namespace Muninn.Server.Tests;

/// <summary>A fact that needs a Unix system (here: a 40 GB sparse file); skipped on Windows, where NTFS would really allocate it.</summary>
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Needs a huge sparse file, which a Windows runner cannot create.";
        }
    }
}
