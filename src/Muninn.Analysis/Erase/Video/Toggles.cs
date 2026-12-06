namespace Muninn.Analysis.Erase.Video;

/// <summary>Switches single steps of the video removal off for comparisons (<c>MUNINN_OFF=tile,speck,...</c>); never set in normal use.</summary>
internal static class Toggles
{
    private static readonly HashSet<string> Names = new((Environment.GetEnvironmentVariable("MUNINN_OFF") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static bool Off(string name)
    {
        return Names.Contains(name);
    }
}
