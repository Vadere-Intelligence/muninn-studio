using System.Text.Json;
using Muninn.Core.Platforms;

namespace Muninn.Server.Mcp;

/// <summary>The recent films of the app (<c>recent.json</c>, that <c>app/electron/main.ts</c> writes). They are only read: the app may be open.</summary>
internal static class RecentFilms
{
    /// <summary>The app keeps eight films.</summary>
    private const long MostBytes = 1 << 20;

    /// <summary>As the app saves it (<c>RecentProject</c> of <c>app/shared/api.ts</c>), without the cover.</summary>
    public sealed record Entry(string? Path, string? Name, double OpenedAt, double? Seconds);

    public sealed record Film(string Path, string? Name, long OpenedAt, double? Seconds);

    /// <summary>The films the agent may know, and how many of the rest there are. One whose file is gone is not in the list of the app either.</summary>
    public static (IReadOnlyList<Film> Seen, int Others) Read(PathGate gate)
    {
        var entries = Load(System.IO.Path.Combine(PlatformPaths.AppSettings(), "recent.json")).Where(e => !string.IsNullOrEmpty(e?.Path)).ToList();
        // the disk is not asked about the rest: it may be a folder of another computer
        var allowed = entries.Where(e => gate.IsAllowed(e.Path!)).ToList();
        return (allowed.Where(e => File.Exists(e.Path)).Select(e => new Film(e.Path!, e.Name, (long)Math.Clamp(e.OpenedAt, 0, MostTime), e.Seconds)).ToList(), entries.Count - allowed.Count);
    }

    /// <summary>31 December 9999: the file may have any number.</summary>
    private const double MostTime = 253_402_214_400_000;

    private static IReadOnlyList<Entry> Load(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true, Length: <= MostBytes } && StateFiles.Read<List<Entry>>(path) is { } list ? list : Array.Empty<Entry>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no list is no films, as in the app
            return Array.Empty<Entry>();
        }
    }
}
