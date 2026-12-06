namespace Muninn.Core.Model;

/// <summary>
/// Brings the numbers of a project read from disk (edited by hand, damaged, written by a bug) back into a sane range, so that opening it can never start an
/// endless job: a scene of a billion seconds made the preview mix 27 years of audio. Values that already make sense are left exactly as they are.
/// </summary>
public static class ProjectSanitizer
{
    /// <summary>Longest scene of a photo, a map or a collage.</summary>
    public const double MaxStillSeconds = 600;

    /// <summary>Longest scene of a video (and longest audio piece).</summary>
    public const double MaxVideoSeconds = 4 * 3600;

    /// <summary>Furthest a start point inside a source can be.</summary>
    public const double MaxSourceOffset = 24 * 3600;

    private const double MinSceneSeconds = 0.04;

    public static Project Sanitize(Project project)
    {
        return project with { Films = project.Films.Select(SanitizeFilm).ToList() };
    }

    private static Film SanitizeFilm(Film film)
    {
        return film with
        {
            FadeIn = Range(film.FadeIn, 0, 30, 0.6),
            FadeOut = Range(film.FadeOut, 0, 30, 2.0),
            MusicUnderVideo = Range(film.MusicUnderVideo, 0, 1, 1),
            Intro = film.Intro is { } intro ? intro with { Duration = Range(intro.Duration, 0, 60, 4.5) } : null,
            Tracks = film.Tracks with
            {
                Visual = film.Tracks.Visual.Select(SanitizeClip).ToList(),
                Audio = film.Tracks.Audio.Select(SanitizeTrack).ToList(),
            },
        };
    }

    private static Clip SanitizeClip(Clip clip)
    {
        var max = clip.Kind == ClipKind.Video ? MaxVideoSeconds : MaxStillSeconds;
        var duration = Range(clip.Duration, MinSceneSeconds, max, Math.Min(4, max));
        var transition = clip.Transition is { } t ? t with { Duration = Range(t.Duration, 0, duration, Math.Min(1, duration)) } : null;
        var changed = duration != clip.Duration || !ReferenceEquals(transition, clip.Transition) && transition != clip.Transition;
        var inPoint = Range(clip.In, 0, MaxSourceOffset, 0);
        double? speed = clip.Speed is { } legacy ? Range(legacy, 0.1, 16, 1) : null;
        var video = clip.Video is { } edit && (!double.IsFinite(edit.Speed) || edit.Speed < VideoEdit.MinSpeed || edit.Speed > VideoEdit.MaxSpeed)
            ? edit with { Speed = Range(edit.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed, 1) }
            : clip.Video;
        var volume = Range(clip.Volume, 0, 8, 1);
        double? under = clip.MusicUnderVideo is { } u ? Range(u, 0, 1, 1) : null;
        var separation = clip.Separation is { } sep ? (sep.Clamped() is { IsIdentity: false } clamped ? (clamped == sep ? sep : clamped) : null) : null;
        if (!changed && separation == clip.Separation && under == clip.MusicUnderVideo && inPoint == clip.In && speed == clip.Speed && ReferenceEquals(video, clip.Video) && volume == clip.Volume)
        {
            return clip;
        }

        return clip with { Duration = duration, Transition = transition, In = inPoint, Speed = speed, Video = video, Volume = volume, MusicUnderVideo = under, Separation = separation };
    }

    private static AudioTrack SanitizeTrack(AudioTrack track)
    {
        return track with
        {
            Volume = Range(track.Volume, 0, 8, 1),
            Crossfade = Range(track.Crossfade, 0, 60, 0),
            Songs = track.Songs.Select(s => s with
            {
                In = Range(s.In, 0, MaxSourceOffset, 0),
                Duration = Range(s.Duration, 0, MaxVideoSeconds, Math.Min(s.Duration, MaxVideoSeconds)),
                Volume = Range(s.Volume, 0, 8, 1),
                FadeIn = Range(s.FadeIn, 0, 60, 0),
                FadeOut = Range(s.FadeOut, 0, 60, 0),
            }).ToList(),
            Clips = track.Clips.Select(c => c with
            {
                Start = Range(c.Start, 0, MaxVideoSeconds, 0),
                In = Range(c.In, 0, MaxSourceOffset, 0),
                Duration = Range(c.Duration, 0, MaxVideoSeconds, 0),
                Volume = Range(c.Volume, 0, 8, 1),
                FadeIn = Range(c.FadeIn, 0, 60, 0),
                FadeOut = Range(c.FadeOut, 0, 60, 0),
            }).ToList(),
        };
    }

    /// <summary>The value when it is finite and in [min, max]; the nearest bound when it is out of range; the fallback when it is not a number.</summary>
    private static double Range(double value, double min, double max, double fallback)
    {
        if (!double.IsFinite(value))
        {
            return double.IsFinite(fallback) ? Math.Clamp(fallback, min, max) : min;
        }

        return Math.Clamp(value, min, max);
    }
}
