using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// «Empezar desde cero»: a film the person makes by hand instead of the director. It starts with no scenes (or with the photos of a folder in the order they were
/// taken), no opening slide, no theme and no music; every photo lasts the same and nothing follows the beat. Its film is <see cref="Film.Manual"/>.
/// </summary>
public static class BlankProject
{
    /// <summary>The transition a new scene of a film made by hand gets: a plain fade.</summary>
    public const string Transition = "fade";

    /// <summary>Seconds of that fade.</summary>
    public const double TransitionSeconds = 1.0;

    /// <summary>Seconds every photo lasts until the person changes it.</summary>
    public const double PhotoSeconds = 4.0;

    /// <summary>The timing of a film made by hand: fixed photo and transition lengths, not fitted to the beat.</summary>
    public static Timing Timing => new()
    {
        PhotoSeconds = TimeSetting.Fixed(PhotoSeconds),
        TransitionSeconds = TimeSetting.Fixed(TransitionSeconds),
        SnapToBeat = false,
    };

    /// <summary>An empty project with one film made by hand.</summary>
    public static Project Create(string name, OutputSettings output, long seed = 1)
    {
        var film = new Film
        {
            Id = "film-1",
            Name = name,
            Manual = true,
            Intro = new Intro { Enabled = false },
            Timing = Timing,
            Tracks = new FilmTracks { Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music } } },
        };
        return new Project { Name = name, Seed = seed, Style = "soft", Output = output, Films = new List<Film> { film } };
    }
}
