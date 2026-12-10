namespace Muninn.Core.Beats;

/// <summary>Names of the section kinds <see cref="SongStructureAnalyzer"/> gives (see BEAT_ANALYSIS.md).</summary>
public static class SectionLabels
{
    public const string Intro = "intro";
    public const string Verse = "verse";
    public const string Chorus = "chorus";
    public const string Bridge = "bridge";
    public const string Outro = "outro";
}

/// <summary>One stretch of a song: where it starts and ends (seconds in the file), how energetic it is and what kind of section it looks like.</summary>
/// <param name="Energy">0..1, relative to the song itself (the quietest bars are near 0, the loudest near 1). A chorus is never below 0.8.</param>
/// <param name="Label">One of <see cref="SectionLabels"/>.</param>
/// <param name="Group">Sections that sound alike (a repeated chorus, the verses) share a group number; a section that is not repeated has a group of its own.</param>
public sealed record SongSection(double Start, double End, double Energy, string Label, int Group);

/// <summary>
/// The structure of one song: sections that tile [0, duration] without gaps. Computed by <see cref="SongStructureAnalyzer"/> on top of the beat analysis
/// and cached next to it; used by the director when a film follows the song's structure.
/// </summary>
public sealed record SongStructure
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Seconds of audio that were analysed.</summary>
    public double Duration { get; init; }

    public List<SongSection> Sections { get; init; } = new();

    /// <summary>The section that is playing at <paramref name="t"/> seconds (the last one past the end, the first one before the start), or null without sections.</summary>
    public SongSection? At(double t)
    {
        if (Sections.Count == 0)
        {
            return null;
        }

        foreach (var section in Sections)
        {
            if (t < section.End)
            {
                return section;
            }
        }

        return Sections[^1];
    }
}
