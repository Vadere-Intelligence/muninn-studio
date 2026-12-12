using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>
/// The film's setting «Seguir la estructura de la canción» (<see cref="Film.FollowSongStructure"/>). Setting it is cheap; the cuts are placed by the next re-fit
/// (<c>project.retime</c>, which <c>structure.apply</c> runs). Turning it off first gives every free photo the film's plain pace again, because the re-fit keeps the lengths it finds.
/// It only works with the automatic photo time: a fixed photo time and a film fitted to its music keep their own lengths (see <see cref="WhyNot"/>).
/// </summary>
public static class SongStructureSwitch
{
    /// <summary>The film's photo time is fixed: every photo lasts what the person chose.</summary>
    public const string FixedTime = "fixed";

    /// <summary>The film is fitted to its music (kept fitted, or fitted once and not changed since): the fit decides the lengths.</summary>
    public const string Fitted = "fitted";

    /// <summary>Why the setting would do nothing on film 0 (<see cref="FixedTime"/> or <see cref="Fitted"/>), or null when the cuts can follow the structure.</summary>
    public static string? WhyNot(Project project)
    {
        if (project.Films.FirstOrDefault() is not { } film)
        {
            return null;
        }

        if (film.Timing.FixedPhoto is not null)
        {
            return FixedTime;
        }

        return IsFitted(film) ? Fitted : null;
    }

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
        // A fixed or fitted film never had its cuts shaped: turning the setting off leaves its lengths alone.
        return enabled || film.Timing.FixedPhoto is not null || IsFitted(film) ? result : Flatten(result);
    }

    /// <summary>What the retimer treats as fitted: the mode is on, or the stamp of the last fit still matches the film.</summary>
    private static bool IsFitted(Film film)
    {
        return film.Timing.FitToMusic || (film.Timing.FitStamp is { } stamp && string.Equals(stamp, Retimer.FitSignature(film, film.Timing), StringComparison.Ordinal));
    }

    /// <summary>Every photo scene whose length nobody set takes the average length per weight again (a diptych 1.3 times, a panorama its factor).</summary>
    private static Film Flatten(Film film)
    {
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        double Weight(Clip c) => SceneWeight.Of(c);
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
