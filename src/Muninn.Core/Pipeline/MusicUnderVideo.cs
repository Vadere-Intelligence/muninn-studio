using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>
/// Lowers the music while a video scene of the main track is on screen. The result is a volume curve in film seconds that the mixer
/// applies to every music track after the track's own envelope (it never touches the saved envelope), so it multiplies with the track
/// volume, the user's envelope and the automatic ducking.
/// </summary>
public static class MusicUnderVideo
{
    /// <summary>Length of every ramp, in seconds.</summary>
    public const double RampSeconds = 0.5;

    /// <summary>A level at or above this one means "unchanged".</summary>
    private const double Unity = 0.999;

    private sealed record Dip(double DownStart, double UpStart, double Level)
    {
        public double DownEnd => DownStart + RampSeconds;
        public double UpEnd => UpStart + RampSeconds;
    }

    /// <summary>The level of a scene: its own override when it has one, else the film's. Clamped to 0..1.</summary>
    public static double LevelOf(Film film, Clip clip)
    {
        var level = clip.MusicUnderVideo ?? film.MusicUnderVideo;
        return double.IsFinite(level) ? Math.Clamp(level, 0, 1) : 1;
    }

    /// <summary>
    /// The gain keyframes (film seconds) that follow the screen time of the video scenes, or null when no scene lowers the music
    /// (the default: the mix is then built exactly as before).
    /// </summary>
    public static List<VolumePoint>? Curve(Film film, RenderPlan plan)
    {
        var fps = plan.Fps.Value;
        var dips = new List<Dip>();
        foreach (var (clip, planned) in film.Tracks.Visual.Zip(plan.Clips.Where(c => c.Intro is null)))
        {
            if (clip.Kind != ClipKind.Video)
            {
                continue;
            }

            var level = LevelOf(film, clip);
            if (level >= Unity)
            {
                continue;
            }

            var start = planned.StartFrame / fps;
            var end = (planned.StartFrame + planned.Frames) / fps;
            var fadeIn = plan.Transitions.Where(t => t.ToClip == planned.Id).Select(t => t.Frames / fps).DefaultIfEmpty(0).Max();
            var fadeOut = plan.Transitions.Where(t => t.FromClip == planned.Id).Select(t => t.Frames / fps).DefaultIfEmpty(0).Max();

            // Down: finished by the time the picture is fully in (centred on the middle of the transition when it is long enough).
            var downStart = Math.Min(start + fadeIn / 2 - RampSeconds / 2, start + fadeIn - RampSeconds);

            // Up: starts only once the picture begins to leave (mirror image of the way down).
            var upStart = Math.Max(end - fadeOut / 2 - RampSeconds / 2, end - fadeOut);
            dips.Add(new Dip(downStart, Math.Max(upStart, downStart + RampSeconds), level));
        }

        if (dips.Count == 0)
        {
            return null;
        }

        dips.Sort((a, b) => a.DownStart.CompareTo(b.DownStart));
        var points = new List<VolumePoint>();
        void Add(double time, double gain)
        {
            var t = Math.Max(0, time);
            if (points.Count > 0 && t < points[^1].Time)
            {
                t = points[^1].Time;
            }

            points.Add(new VolumePoint(Math.Round(t, 3), gain));
        }

        Dip? previous = null;
        foreach (var dip in dips)
        {
            // Back-to-back (or nearly): stay down between the scenes instead of bouncing up.
            if (previous is not null && dip.DownStart <= previous.UpEnd)
            {
                if (Math.Abs(dip.Level - previous.Level) > 0.001)
                {
                    Add(dip.DownStart, previous.Level);
                    Add(dip.DownEnd, dip.Level);
                }
            }
            else
            {
                if (previous is not null)
                {
                    Add(previous.UpStart, previous.Level);
                    Add(previous.UpEnd, 1);
                }

                if (dip.DownStart <= 0)
                {
                    Add(0, dip.Level);
                }
                else
                {
                    Add(dip.DownStart, 1);
                    Add(dip.DownEnd, dip.Level);
                }
            }

            previous = dip;
        }

        Add(previous!.UpStart, previous.Level);
        Add(previous.UpEnd, 1);
        return points;
    }

    /// <summary>
    /// The <c>volume</c> filter of the curve for the mixer, or null when no video lowers the music. The curve is written flat, as the sum of one
    /// clamped ramp per change of level (<c>g0 + d1*clip((t-t1)/s1,0,1) + d2*clip(...) + ...</c>), never as nested <c>if()</c>s, so a film with hundreds
    /// of videos neither runs into the expression parser's depth nor grows as fast; the terms are grouped in small brackets to keep the tree shallow.
    /// </summary>
    public static string? Filter(Film film, RenderPlan plan)
    {
        return Filter(Curve(film, plan));
    }

    internal static string? Filter(IReadOnlyList<VolumePoint>? points)
    {
        if (points is null || points.Count == 0)
        {
            return null;
        }

        static string N(double v)
        {
            return v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        }

        var gains = points.Select(p => Math.Round(p.Gain, 4)).ToList();
        var terms = new List<string>();
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var delta = Math.Round(gains[i + 1] - gains[i], 4);
            if (delta == 0)
            {
                continue;
            }

            var from = points[i].Time;
            var span = Math.Max(0.001, points[i + 1].Time - from);
            var ramp = Math.Abs(span - RampSeconds) < 0.0005 ? $"clip(2*(t-{N(from)}),0,1)" : $"clip((t-{N(from)})/{N(span)},0,1)";
            terms.Add($"{N(delta)}*{ramp}");
        }

        if (terms.Count == 0 && Math.Abs(gains[0] - 1) < 0.0005)
        {
            return null;
        }

        // Group the terms 16 at a time, then the groups, until one is left: a tree a few levels deep instead of one chain.
        while (terms.Count > 16)
        {
            terms = terms.Chunk(16).Select(c => "(" + string.Join('+', c).Replace("+-", "-", StringComparison.Ordinal) + ")").ToList();
        }

        var expression = string.Join('+', new[] { N(gains[0]) }.Concat(terms)).Replace("+-", "-", StringComparison.Ordinal);
        return $"volume=volume='{expression}':eval=frame";
    }
}
