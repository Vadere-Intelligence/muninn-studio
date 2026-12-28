using Muninn.Core.Media;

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

    /// <summary>Widest or tallest picture a project may ask for, in pixels.</summary>
    public const int MaxFrameSide = 16384;

    /// <summary>Fastest frame rate a project may ask for.</summary>
    public const int MaxFps = 240;

    public static Project Sanitize(Project project)
    {
        return project with
        {
            // a list written as null, or with null items (a hand-edited file), is read as what is there
            Films = Items(project.Films).Select(SanitizeFilm).ToList(),
            Output = SanitizeOutput(project.Output),
            // a clock offset of centuries or a NaN drift (hand-edited file) would throw when a capture time is corrected
            Devices = (project.Devices ?? new List<DeviceClock>()).Where(d => d is not null && !string.IsNullOrEmpty(d.Key)).Select(d => d.Sanitized()).ToList(),
            DeviceFiles = (project.DeviceFiles ?? new List<DeviceFile>()).Where(f => f is not null && !string.IsNullOrEmpty(f.Path) && !string.IsNullOrEmpty(f.Key)).ToList(),
        };
    }

    /// <summary>The items of a list that is there, without the null ones.</summary>
    private static List<T> Items<T>(List<T>? list)
        where T : class
    {
        return list is null ? new List<T>() : list.Any(x => x is null) ? list.Where(x => x is not null).ToList() : list;
    }

    /// <summary>A picture size of at least 16 pixels a side (else the default 1920x1080) and at most <see cref="MaxFrameSide"/>; a frame rate with a denominator and a sane numerator.</summary>
    private static OutputSettings SanitizeOutput(OutputSettings? output)
    {
        if (output is null)
        {
            return new OutputSettings();
        }

        var defaults = new OutputSettings();
        var sized = output.Width < 16 || output.Height < 16
            ? (defaults.Width, defaults.Height)
            : (Math.Min(output.Width, MaxFrameSide), Math.Min(output.Height, MaxFrameSide));
        var fps = output.Fps is { Num: >= 1 and <= MaxFps * 1001, Den: >= 1 and <= 1001 } rate && rate.Value <= MaxFps ? rate : defaults.Fps;
        if (sized == (output.Width, output.Height) && ReferenceEquals(fps, output.Fps))
        {
            return output;
        }

        return output with { Width = sized.Item1, Height = sized.Item2, Fps = fps };
    }

    /// <summary>A transition never takes more than half of either neighbour (a longer one put every clip after it at the same start).</summary>
    private static List<Clip> ClampTransitions(List<Clip> clips)
    {
        List<Clip>? result = null;
        for (var i = 0; i < clips.Count - 1; i++)
        {
            if (clips[i].Transition is not { } t)
            {
                continue;
            }

            var most = 0.5 * Math.Min(clips[i].Duration, clips[i + 1].Duration);
            if (t.Duration > most + 1e-9)
            {
                result ??= clips.ToList();
                result[i] = clips[i] with { Transition = t with { Duration = Math.Round(most, 3, MidpointRounding.ToZero) } };
            }
        }

        return result ?? clips;
    }

    private static Film SanitizeFilm(Film film)
    {
        var tracks = film.Tracks ?? new FilmTracks();
        return film with
        {
            Chapters = Items(film.Chapters),
            Titles = Items(film.Titles).Select(t => t with { Hook = Sane(t.Hook) }).ToList(),
            TextItems = Items(film.TextItems).Select(t => t with { Hook = Sane(t.Hook) }).ToList(),
            Overlays = Items(film.Overlays).Select(o => o with { Hook = Sane(o.Hook) }).ToList(),
            Excluded = Items(film.Excluded).Select(e => e.Reasons is null ? e with { Reasons = new List<string>() } : e).ToList(),
            FadeIn = Range(film.FadeIn, 0, 30, 0.6),
            FadeOut = Range(film.FadeOut, 0, 30, 2.0),
            MusicUnderVideo = Range(film.MusicUnderVideo, 0, 1, 1),
            Highlights = SanitizeHighlights(film.Highlights),
            MotionPhotos = film.MotionPhotos is { } film1 && !MotionModes.IsValid(film1) ? null : film.MotionPhotos,
            Intro = film.Intro is { } intro ? intro with { Duration = Range(intro.Duration, 0, 60, 4.5), Own = Sane(intro.Own) } : null,
            TimedTo = film.TimedTo is { Songs: { } timed } && timed.All(t => t is { File: not null })
                ? film.TimedTo with { Scenes = film.TimedTo.Scenes is { Count: > 0 } scenes && scenes.All(s => s is { Id: not null, Seconds: > 0 } && double.IsFinite(s.Start + s.Seconds)) ? scenes : null }
                : null,
            Subtitles = film.Subtitles is { Cues: { } cues } subtitles ? subtitles with { Cues = Items(cues).Select(c => c with { Hook = Sane(c.Hook) }).ToList() } : film.Subtitles,
            Tracks = tracks with
            {
                Visual = ClampTransitions(Items(tracks.Visual).Select(SanitizeClip).ToList()),
                Audio = Items(tracks.Audio).Select(SanitizeTrack).ToList(),
            },
        };
    }

    /// <summary>What the engine remembers of a length or a place; one that cannot be right is dropped, and the thing is where it is and lasts what it lasts.</summary>
    private static OwnLength? Sane(OwnLength? own) => own is { Seconds: > 0 and <= MaxVideoSeconds } && double.IsFinite(own.Now) ? own : null;

    private static SceneHook? Sane(SceneHook? hook) => hook is { To: not null, Of: >= 0 and <= MaxVideoSeconds } && Math.Abs(hook.At) <= MaxVideoSeconds && double.IsFinite(hook.Start) && double.IsFinite(hook.Source ?? 0) ? hook : null;

    private static HighlightSettings SanitizeHighlights(HighlightSettings? settings)
    {
        if (settings is null)
        {
            return new HighlightSettings();
        }

        var seconds = Range(settings.Seconds, HighlightSettings.MinSeconds, HighlightSettings.MaxSeconds, HighlightSettings.DefaultSeconds);
        var pieces = Math.Clamp(settings.Pieces, 1, 3);
        return seconds == settings.Seconds && pieces == settings.Pieces ? settings : settings with { Seconds = seconds, Pieces = pieces };
    }

    private static Clip SanitizeClip(Clip clip)
    {
        if (clip.Own is not null && Sane(clip.Own) is null)
        {
            clip = clip with { Own = null };
        }

        var max = clip.Kind == ClipKind.Video ? MaxVideoSeconds : MaxStillSeconds;
        var duration = Range(clip.Duration, MinSceneSeconds, max, Math.Min(4, max));
        var transition = clip.Transition is { } t ? t with { Duration = Range(t.Duration, 0, duration, Math.Min(1, duration)), Own = Sane(t.Own) } : null;
        var changed = duration != clip.Duration || !ReferenceEquals(transition, clip.Transition) && transition != clip.Transition;
        var inPoint = Range(clip.In, 0, MaxSourceOffset, 0);
        double? speed = clip.Speed is { } legacy ? Range(legacy, 0.1, 16, 1) : null;
        var video = clip.Video is { } edit && (!double.IsFinite(edit.Speed) || edit.Speed < VideoEdit.MinSpeed || edit.Speed > VideoEdit.MaxSpeed)
            ? edit with { Speed = Range(edit.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed, 1) }
            : clip.Video;
        var volume = Range(clip.Volume, 0, 8, 1);
        double? under = clip.MusicUnderVideo is { } u ? Range(u, 0, 1, 1) : null;
        var separation = clip.Separation is { } sep ? (sep.Clamped() is { IsIdentity: false } clamped ? (clamped == sep ? sep : clamped) : null) : null;
        var marks = SanitizeMarks(clip.ChapterMarks);
        if (!ReferenceEquals(marks, clip.ChapterMarks))
        {
            clip = clip with { ChapterMarks = marks };
        }

        var motion = SanitizeMotion(clip.Motion);
        if (!ReferenceEquals(motion, clip.Motion))
        {
            changed = true;
        }

        if (clip.Why is null)
        {
            clip = clip with { Why = new List<string>() };
        }

        if (!changed && separation == clip.Separation && under == clip.MusicUnderVideo && inPoint == clip.In && speed == clip.Speed && ReferenceEquals(video, clip.Video) && volume == clip.Volume)
        {
            return clip;
        }

        return clip with { Duration = duration, Transition = transition, In = inPoint, Speed = speed, Video = video, Volume = volume, MusicUnderVideo = under, Motion = motion, Separation = separation };
    }

    /// <summary>Marks without a sane time are dropped; the same list comes back when there is nothing to change.</summary>
    private static List<ChapterMark>? SanitizeMarks(List<ChapterMark>? marks)
    {
        static bool Sane(ChapterMark? m) => m is { Title: not null } && double.IsFinite(m.Time) && m.Time is >= 0 and <= MaxSourceOffset;
        return marks is null || marks.All(Sane) ? marks : marks.Where(Sane).ToList();
    }

    /// <summary>A mode that does not exist is the film's, a level is a sane one, a time is a number (the clip is measured again from the file when its numbers make no sense).</summary>
    internal static MotionSpec? SanitizeMotion(MotionSpec? motion)
    {
        if (motion is null)
        {
            return null;
        }

        var mode = motion.Mode is { } m && !MotionModes.IsValid(m) ? null : motion.Mode;
        var volume = Range(motion.Volume, 0, 2, 1);
        var seconds = Range(motion.Seconds, 0, 3600, 0);
        var key = double.IsFinite(motion.KeyTime) && motion.KeyTime >= 0 && motion.KeyTime <= seconds + 0.001 ? motion.KeyTime : -1;
        var length = motion.Length < 0 ? 0 : motion.Length;
        var offset = motion.Offset < 0 ? 0 : motion.Offset;
        var hash = MotionPhotos.IsValidHash(motion.Hash) ? motion.Hash : null;
        if (mode == motion.Mode && hash == motion.Hash && volume == motion.Volume && seconds == motion.Seconds && key == motion.KeyTime && length == motion.Length && offset == motion.Offset)
        {
            return motion;
        }

        return motion with { Mode = mode, Volume = volume, Seconds = seconds, KeyTime = key, Length = length, Offset = offset, Hash = hash };
    }

    private static AudioTrack SanitizeTrack(AudioTrack track)
    {
        return track with
        {
            Volume = Range(track.Volume, 0, 8, 1),
            Crossfade = Range(track.Crossfade, 0, 60, 0),
            OwnCrossfade = Sane(track.OwnCrossfade),
            Envelope = Items(track.Envelope).Select(p => p.Hook is null ? p : p with { Hook = Sane(p.Hook) }).ToList(),
            Songs = Items(track.Songs).Select(s => s with
            {
                In = Range(s.In, 0, MaxSourceOffset, 0),
                Duration = Range(s.Duration, 0, MaxVideoSeconds, Math.Min(s.Duration, MaxVideoSeconds)),
                Own = Sane(s.Own),
                Volume = Range(s.Volume, 0, 8, 1),
                FadeIn = Range(s.FadeIn, 0, 60, 0),
                FadeOut = Range(s.FadeOut, 0, 60, 0),
            }).ToList(),
            Clips = Items(track.Clips).Select(c => c with
            {
                Start = Range(c.Start, 0, MaxVideoSeconds, 0),
                Hook = Sane(c.Hook),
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
