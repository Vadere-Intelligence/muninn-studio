using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Timeline;

/// <summary>
/// What a motion photo does in a film: which part of its clip plays, for how long, how it hands over to the still photo and the video scene
/// the normaliser and the mixer see. A scene stays one scene (one clip of the film, one entry of the plan); the renderer draws the clip and the still.
/// </summary>
public static class MotionScenes
{
    /// <summary>Longest part of the clip that plays, in seconds.</summary>
    public const double MaxClipSeconds = 3.0;

    /// <summary>Shortest part of the clip worth playing.</summary>
    public const double MinClipSeconds = 1.0;

    /// <summary>Seconds the scene holds on the still photo after the clip, at the very least.</summary>
    public const double MinStillSeconds = 0.8;

    /// <summary>Length of the blend from the clip to the still when the clip does not end on the still frame.</summary>
    public const double BlendSeconds = 0.4;

    /// <summary>Length of the blend when the clip ends on the very frame of the still (it only hides the change of sharpness).</summary>
    public const double SeamlessBlendSeconds = 0.2;

    /// <summary>The part of the clip that plays: where it starts, how long it is, and the blend into the still (0 when the scene is the clip alone).</summary>
    public sealed record Window(double Start, double Seconds, double Blend);

    /// <summary>Why a photo cannot play its clip (see <see cref="StillReason"/>).</summary>
    public static class StillReasons
    {
        public const string FaceBlur = "faceBlur";
        public const string Erase = "erase";
        public const string Spots = "spots";
        public const string Portrait = "portrait";
        public const string BackgroundBlur = "backgroundBlur";
        public const string AiMask = "aiMask";
    }

    /// <summary>
    /// What keeps a photo with a clip a still, or null when it can play the clip. Hidden faces, removed objects, healed spots and retouched portraits are made on the
    /// still frame and the blur of the background and the AI selections are rasters of it; the clip is the raw video and cannot carry them, and a hidden face must never
    /// show. So a photo with any of them stays a still, in the preview, the export and the plan (the inspector says why; <c>app/src/lib/motion.ts</c> mirrors this).
    /// </summary>
    public static string? StillReason(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Motion is null)
        {
            return null;
        }

        if (clip.FaceBlur is { Enabled: true })
        {
            return StillReasons.FaceBlur;
        }

        if (ErasePolicy.Wants(clip))
        {
            return StillReasons.Erase;
        }

        if (RetouchPolicy.WantsSpots(clip))
        {
            return StillReasons.Spots;
        }

        if (RetouchPolicy.WantsPortrait(clip))
        {
            return StillReasons.Portrait;
        }

        if (clip.Look?.BackgroundBlur is { Enabled: true })
        {
            return StillReasons.BackgroundBlur;
        }

        if (clip.Look?.Masks?.Any(m => m.Enabled != false && m.Raster is not null) == true)
        {
            return StillReasons.AiMask;
        }

        return null;
    }

    /// <summary>How the scene shows its motion: <c>still</c> for a plain photo, a photo without a clip, a photo with edits the clip cannot carry (<see cref="StillReason"/>), or when the person chose so.</summary>
    public static string ModeOf(Film film, Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Motion is null || StillReason(clip) is not null)
        {
            return MotionModes.Still;
        }

        return MotionModes.Normalize(clip.Motion.Mode ?? film.MotionPhotos);
    }

    /// <summary>The scene plays a clip (a photo with a clip and a mode other than still).</summary>
    public static bool IsActive(Film film, Clip clip)
    {
        return ModeOf(film, clip) != MotionModes.Still;
    }

    /// <summary>The slow push in the still of a <c>motion-still</c> scene that has no camera move of its own.</summary>
    public static readonly KenBurns GentleKenBurns = new()
    {
        From = new Rect(0, 0, 1, 1),
        To = new Rect(0.02, 0.02, 0.96, 0.96),
        Easing = Easing.EaseInOut,
    };

    /// <summary>The part of the clip that plays in a mode. Without a key moment it starts at the beginning; with one, <c>motion-still</c> ends on it so the hold continues without a jump.</summary>
    public static Window WindowFor(MotionSpec spec, string mode)
    {
        var total = Math.Max(0, spec.Seconds);
        var key = spec.KeyTime;
        var keyKnown = key >= 0 && key <= total + 0.001;
        if (mode == MotionModes.MotionStill)
        {
            if (keyKnown && key >= MinClipSeconds)
            {
                var seconds = Math.Min(key, MaxClipSeconds);
                return new Window(Round(key - seconds), Round(seconds), SeamlessBlendSeconds);
            }

            var play = Math.Min(total, MaxClipSeconds);
            return new Window(0, Round(play), Math.Min(BlendSeconds, play / 2));
        }

        // motion alone: the whole clip, or the part of it around the key moment when it is longer than the cap
        var length = Math.Min(total, MaxClipSeconds);
        var start = keyKnown ? Math.Clamp(key - (length / 2), 0, Math.Max(0, total - length)) : 0;
        return new Window(Round(start), Round(length), 0);
    }

    /// <summary>How a scene plays its clip on the timeline: the mode, the frames the clip is on screen and the frames of blend into the still.</summary>
    public sealed record Timing(string Mode, int Frames, int Blend);

    /// <summary>
    /// The clip of a scene of <paramref name="sceneFrames"/> frames, or null when the scene stays a still (no clip, the person's choice, or a scene too short to play the
    /// clip and hold the photo). In <c>motion</c> the clip fills the scene (the last frame is held if the scene is longer); in <c>motion-still</c> it plays at the start
    /// and leaves at least <see cref="MinStillSeconds"/> for the still.
    /// </summary>
    public static Timing? TimingFor(Film film, Clip clip, int sceneFrames, double fps)
    {
        var mode = ModeOf(film, clip);
        if (mode == MotionModes.Still || clip.Motion is not { } spec)
        {
            return null;
        }

        var window = WindowFor(spec, mode);
        if (mode == MotionModes.Motion)
        {
            return new Timing(mode, Math.Max(1, sceneFrames), 0);
        }

        var stillFrames = (int)Math.Round(MinStillSeconds * fps);
        var playFrames = Math.Min(Math.Max(1, (int)Math.Round(window.Seconds * fps)), sceneFrames - stillFrames);
        if (playFrames < (int)Math.Round(0.5 * fps))
        {
            return null;
        }

        return new Timing(mode, playFrames, Math.Min((int)Math.Round(window.Blend * fps), playFrames / 2));
    }

    /// <summary>Seconds of the clip the scene plays in its mode (0 for a still).</summary>
    public static double ClipSeconds(Film film, Clip clip)
    {
        var mode = ModeOf(film, clip);
        return mode == MotionModes.Still || clip.Motion is null ? 0 : WindowFor(clip.Motion, mode).Seconds;
    }

    /// <summary>
    /// The shortest visible time the scene can have: the clip in <c>motion</c>, the clip and a short hold in <c>motion-still</c>, nothing for a still.
    /// </summary>
    public static double MinVisible(Film film, Clip clip)
    {
        return ModeOf(film, clip) switch
        {
            MotionModes.Motion => ClipSeconds(film, clip),
            MotionModes.MotionStill => ClipSeconds(film, clip) + MinStillSeconds,
            _ => 0,
        };
    }

    /// <summary>
    /// Seconds of a scene that do not stretch with the music: the clip of <c>motion-still</c> (the hold on the still does). For <c>motion</c> the whole scene is
    /// fixed like a video, which <see cref="IsRigid"/> says.
    /// </summary>
    public static double FixedSeconds(Film film, Clip clip)
    {
        return ModeOf(film, clip) == MotionModes.MotionStill ? ClipSeconds(film, clip) : 0;
    }

    /// <summary>The scene is the clip alone: it keeps its length like a video does.</summary>
    public static bool IsRigid(Film film, Clip clip)
    {
        return ModeOf(film, clip) == MotionModes.Motion;
    }

    /// <summary>The scene is a still that follows a clip: the part after the clip stretches like a photo.</summary>
    public static bool IsHybrid(Film film, Clip clip)
    {
        return ModeOf(film, clip) == MotionModes.MotionStill;
    }

    /// <summary>
    /// The clip as a video scene, which is what the normaliser, the proxy builder and the mixer know how to handle. <paramref name="seconds"/> is the length it has
    /// on the timeline (the clip's own length for <c>motion-still</c>, the whole scene for <c>motion</c>, where the last frame is held if the scene is longer).
    /// Null when the clip file cannot be had.
    /// </summary>
    public static Clip? VideoClip(Film film, Clip photo, double seconds, string? cacheDir)
    {
        if (photo.Motion is not { } spec || !IsActive(film, photo))
        {
            return null;
        }

        var video = MotionPhotos.EnsureVideo(photo.Source, spec, cacheDir);
        if (video is null)
        {
            return null;
        }

        var window = WindowFor(spec, ModeOf(film, photo));
        return new Clip
        {
            Id = photo.Id,
            Kind = ClipKind.Video,
            Source = video,
            SourceWidth = spec.Width > 0 ? spec.Width : photo.SourceWidth,
            SourceHeight = spec.Height > 0 ? spec.Height : photo.SourceHeight,
            In = window.Start,
            Duration = Math.Max(0.1, seconds),
            Fit = photo.Fit,
            Reframe = photo.Reframe,
            HasAudio = spec.HasAudio && spec.Sound,
            Volume = spec.Sound ? Math.Clamp(spec.Volume, 0, 2) : 0,
            Video = spec.Stabilize ? new VideoEdit { Stabilize = StabilizeLevel.Normal } : null,
        };
    }

    /// <summary>The key of the clip of a scene in the media lookups of <see cref="TimelineResolver.Resolve"/>.</summary>
    public static string Key(string clipId)
    {
        return "mo:" + clipId;
    }

    /// <summary>
    /// The film and the plan as the mixer needs them: every scene whose clip has its sound on becomes a video scene that lasts as long as the clip,
    /// so it follows the rules of the «original» track (volume, ducking, music under video). Scenes that stay photos are untouched.
    /// </summary>
    public static (Film Film, RenderPlan Plan) ForAudio(Film film, RenderPlan plan)
    {
        if (!film.Tracks.Visual.Any(c => c.Motion is { Sound: true, HasAudio: true } && IsActive(film, c)))
        {
            return (film, plan);
        }

        var planned = plan.Clips.Where(c => c.Intro is null).ToList();
        var clips = new List<Clip>(film.Tracks.Visual.Count);
        var planClips = new List<PlanClip>(plan.Clips.Count);
        planClips.AddRange(plan.Clips.Where(c => c.Intro is not null));
        for (var i = 0; i < film.Tracks.Visual.Count; i++)
        {
            var clip = film.Tracks.Visual[i];
            var step = i < planned.Count ? planned[i] : null;
            if (step is not null && clip.Motion is { Sound: true, HasAudio: true } spec && IsActive(film, clip)
                && TimingFor(film, clip, step.Frames, plan.Fps.Value) is { } timing
                && (step.Motion?.Source is { Length: > 0 } known && File.Exists(known) ? known : MotionPhotos.EnsureVideo(clip.Source, spec, MotionPhotos.DefaultCacheDir())) is { } source)
            {
                // the clip is a video scene as long as it plays; its sound is the original sound of the film
                clips.Add(clip with
                {
                    Kind = ClipKind.Video,
                    Source = source,
                    In = WindowFor(spec, timing.Mode).Start,
                    Duration = timing.Frames / plan.Fps.Value,
                    HasAudio = true,
                    Volume = Math.Clamp(spec.Volume, 0, 2),
                    Video = spec.Stabilize ? new VideoEdit { Stabilize = StabilizeLevel.Normal } : null,
                    Motion = null,
                });
                planClips.Add(step with { Frames = timing.Frames });
                continue;
            }

            clips.Add(clip);
            if (step is not null)
            {
                planClips.Add(step);
            }
        }

        return (film with { Tracks = film.Tracks with { Visual = clips } }, plan with { Clips = planClips });
    }

    private static double Round(double value)
    {
        return Math.Round(value, 3);
    }
}
