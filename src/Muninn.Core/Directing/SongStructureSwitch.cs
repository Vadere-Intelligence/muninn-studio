using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>
/// The film's setting «Seguir la estructura de la canción» (<see cref="Film.FollowSongStructure"/>). Setting it is cheap; the cuts are placed by the next re-fit
/// (<c>project.retime</c>, which <c>structure.apply</c> runs). Turning it off first gives every free photo the film's plain pace again, because the re-fit keeps the lengths it finds.
/// </summary>
public static class SongStructureSwitch
{
    public static Project Set(Project project, bool enabled)
    {
        return project with { Films = project.Films.Select(f => Set(f, enabled)).ToList() };
    }

    private static Film Set(Film film, bool enabled)
    {
        if (film.FollowSongStructure == enabled)
        {
            return film;
        }

        var result = film with { FollowSongStructure = enabled };
        return enabled ? result : Flatten(result);
    }

    /// <summary>Every photo scene whose length nobody set takes the average length per weight again (a diptych 1.3 times, a panorama its factor).</summary>
    private static Film Flatten(Film film)
    {
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        double Weight(Clip c) => Panoramas.TimeFactor(c.Panorama ?? PanoramaModes.Off, (double)c.SourceWidth / Math.Max(1, c.SourceHeight)) * (c.Pair is null ? 1.0 : PairLayout.TimeFactor);
        bool Free(Clip c) => c.Kind == ClipKind.Photo && !c.DurationLocked && !MotionScenes.IsRigid(film, c);
        var free = Enumerable.Range(0, clips.Count).Where(i => Free(clips[i])).ToList();
        if (free.Count == 0)
        {
            return film;
        }

        var pace = free.Sum(i => visible[i]) / free.Sum(i => Weight(clips[i]));
        var result = clips.Select((c, i) => Free(c) ? c with { Duration = Director.Round(c.Duration - visible[i] + (pace * Weight(c))) } : c).ToList();
        return film with { Tracks = film.Tracks with { Visual = result } };
    }
}
