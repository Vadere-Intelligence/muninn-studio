using Photostory.Core.Model;

namespace Photostory.Core.Timeline;

public sealed record ResolvedAsset(string Path, int Width, int Height);

/// <summary>Turns a film into a frame-accurate render plan and answers "what is visible at frame N".</summary>
public static class TimelineResolver
{
    /// <summary>Start time in seconds of every clip: clip i+1 starts when clip i ends minus the transition overlap.</summary>
    public static double[] ClipStarts(Film film)
    {
        var clips = film.Tracks.Visual;
        var starts = new double[clips.Count];
        for (var i = 1; i < clips.Count; i++)
        {
            var overlap = clips[i - 1].Transition?.Duration ?? 0;
            starts[i] = starts[i - 1] + clips[i - 1].Duration - overlap;
        }

        return starts;
    }

    public static double TotalDuration(Film film)
    {
        var clips = film.Tracks.Visual;
        if (clips.Count == 0)
        {
            return 0;
        }

        var starts = ClipStarts(film);
        return starts[^1] + clips[^1].Duration;
    }

    public static RenderPlan Resolve(Film film, OutputSettings output, Func<Clip, ResolvedAsset> assetFor)
    {
        var clips = film.Tracks.Visual;
        var fps = output.Fps.Value;
        var starts = ClipStarts(film);
        var duration = TotalDuration(film);
        var total = (int)Math.Round(duration * fps);

        var startFrames = new int[clips.Count];
        var endFrames = new int[clips.Count];
        for (var i = 0; i < clips.Count; i++)
        {
            startFrames[i] = (int)Math.Round(starts[i] * fps);
            endFrames[i] = i == clips.Count - 1 ? total : (int)Math.Round((starts[i] + clips[i].Duration) * fps);
        }

        var plan = new RenderPlan
        {
            FilmId = film.Id,
            Width = output.Width,
            Height = output.Height,
            Fps = output.Fps,
            TotalFrames = total,
            Duration = Math.Round(total / fps, 4),
            FadeInFrames = (int)Math.Round(film.FadeIn * fps),
            FadeOutFrames = (int)Math.Round(film.FadeOut * fps),
        };

        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            var asset = assetFor(clip);
            plan.Clips.Add(new PlanClip
            {
                Id = clip.Id,
                Kind = clip.Kind,
                Asset = asset.Path,
                AssetWidth = asset.Width,
                AssetHeight = asset.Height,
                StartFrame = startFrames[i],
                Frames = Math.Max(1, endFrames[i] - startFrames[i]),
                Fit = clip.Fit,
                KenBurns = clip.KenBurns,
            });

            if (i < clips.Count - 1 && clip.Transition is { } transition)
            {
                var frames = endFrames[i] - startFrames[i + 1];
                if (frames >= 1)
                {
                    plan.Transitions.Add(new PlanTransition
                    {
                        FromClip = clip.Id,
                        ToClip = clips[i + 1].Id,
                        StartFrame = startFrames[i + 1],
                        Frames = frames,
                        Name = transition.Name,
                        Params = transition.Params,
                    });
                }
            }
        }

        foreach (var title in film.Titles)
        {
            plan.Titles.Add(new PlanTitle
            {
                Text = title.Text,
                StartFrame = (int)Math.Round(title.Start * fps),
                Frames = Math.Max(1, (int)Math.Round(title.Duration * fps)),
                FadeFrames = (int)Math.Round(0.6 * fps),
            });
        }

        return plan;
    }

    /// <summary>Which layers are visible at <paramref name="frame"/>, with the transition progress and the fade-from/to-black factor.</summary>
    public static FrameState Describe(RenderPlan plan, int frame)
    {
        var transition = plan.Transitions.FirstOrDefault(t => frame >= t.StartFrame && frame < t.StartFrame + t.Frames);
        var layers = new List<LayerState>();
        double progress = 0;

        if (transition is not null)
        {
            var from = plan.Clips.First(c => c.Id == transition.FromClip);
            var to = plan.Clips.First(c => c.Id == transition.ToClip);
            layers.Add(new LayerState(from.Id, frame - from.StartFrame));
            layers.Add(new LayerState(to.Id, frame - to.StartFrame));
            progress = (frame - transition.StartFrame + 0.5) / transition.Frames;
        }
        else
        {
            var clip = plan.Clips.LastOrDefault(c => frame >= c.StartFrame && frame < c.StartFrame + c.Frames)
                ?? plan.Clips[^1];
            layers.Add(new LayerState(clip.Id, frame - clip.StartFrame));
        }

        var fade = 1.0;
        if (plan.FadeInFrames > 0 && frame < plan.FadeInFrames)
        {
            fade = Math.Min(fade, (frame + 0.5) / plan.FadeInFrames);
        }

        var framesFromEnd = plan.TotalFrames - frame;
        if (plan.FadeOutFrames > 0 && framesFromEnd <= plan.FadeOutFrames)
        {
            fade = Math.Min(fade, (framesFromEnd - 0.5) / plan.FadeOutFrames);
        }

        return new FrameState(layers, transition, progress, Math.Clamp(fade, 0, 1));
    }

    /// <summary>Ken Burns window at a given local frame (same maths as the renderer).</summary>
    public static Rect KenBurnsAt(KenBurns kb, int localFrame, int frames)
    {
        var t = frames <= 1 ? 1.0 : Math.Clamp((double)localFrame / (frames - 1), 0, 1);
        var e = Ease(kb.Easing, t);
        return new Rect(
            kb.From.X + ((kb.To.X - kb.From.X) * e),
            kb.From.Y + ((kb.To.Y - kb.From.Y) * e),
            kb.From.W + ((kb.To.W - kb.From.W) * e),
            kb.From.H + ((kb.To.H - kb.From.H) * e));
    }

    public static double Ease(Easing easing, double t)
    {
        return easing switch
        {
            Easing.EaseIn => t * t,
            Easing.EaseOut => 1 - ((1 - t) * (1 - t)),
            Easing.EaseInOut => 0.5 - (0.5 * Math.Cos(Math.PI * t)),
            _ => t,
        };
    }
}
