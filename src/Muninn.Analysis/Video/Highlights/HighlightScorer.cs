namespace Muninn.Analysis.Video.Highlights;

/// <summary>
/// Turns the measured signals into one score per second.
/// <code>
/// base   = 0.28 look (aesthetic) + 0.22 motion (subject activity) + 0.18 faces + 0.14 sound + 0.18 picture (sharpness, exposure)
/// score  = base x (1 - 0.6 shake) x blur gate (soft picture, down to 0.7) x edge (the first 2 s and last 1.5 s of a long clip count less)
/// </code>
/// A signal that is not available (no audio track, no faces model, no aesthetic model) drops out and the other weights are scaled up, so scores of
/// clips analysed with different models installed stay comparable.
/// </summary>
public static class HighlightScorer
{
    public const double WLook = 0.28;
    public const double WMotion = 0.22;
    public const double WFaces = 0.18;
    public const double WSound = 0.14;
    public const double WPicture = 0.18;

    public const double ShakePenalty = 0.6;
    public const double StartEdgeSeconds = 2.0;
    public const double EndEdgeSeconds = 1.5;
    public const double StartEdgeFloor = 0.30;
    public const double EndEdgeFloor = 0.40;

    /// <summary>Clips shorter than this are not edge-penalised (a 6 s clip has no «fumbling» seconds to spare).</summary>
    public const double EdgeMinClip = 10;

    public static HighlightScores Score(HighlightSignals s)
    {
        var n = s.Seconds;
        if (n == 0)
        {
            return new HighlightScores();
        }

        var look = new double[n];
        var picture = new double[n];
        var faces = new double[n];
        var motion = new double[n];
        var sound = new double[n];
        var sharp = new double[n];
        var score = new double[n];
        for (var i = 0; i < n; i++)
        {
            var t = i + 0.5;
            var (sh, ex, ae, fa) = SampleAt(s, t);
            sharp[i] = sh;
            picture[i] = (0.6 * sh) + (0.4 * ex);
            look[i] = ae;
            faces[i] = fa;
            motion[i] = Shape(At(s.Activity, i));
            sound[i] = At(s.Audio, i);
        }

        var wLook = s.HasAesthetic ? WLook : 0;
        var wFaces = s.HasFaces ? WFaces : 0;
        var wSound = s.HasAudio ? WSound : 0;
        var total = wLook + WMotion + wFaces + wSound + WPicture;
        for (var i = 0; i < n; i++)
        {
            var b = ((wLook * look[i]) + (WMotion * motion[i]) + (wFaces * faces[i]) + (wSound * sound[i]) + (WPicture * picture[i])) / total;
            var shake = Math.Clamp(At(s.Shake, i), 0, 1);
            var gate = 0.7 + (0.3 * Math.Clamp(sharp[i] / 0.35, 0, 1));
            score[i] = Math.Clamp(b * (1 - (ShakePenalty * shake)) * gate * Edge(s.Duration, i + 0.5), 0, 1);
        }

        return new HighlightScores { Score = score, Look = look, Motion = motion, Faces = faces, Sound = sound, Picture = picture };
    }

    /// <summary>How much a second near the start or the end of a long clip counts (1 in the middle).</summary>
    public static double Edge(double duration, double t)
    {
        if (duration < EdgeMinClip)
        {
            return 1;
        }

        var fromStart = Smooth(t / StartEdgeSeconds);
        var fromEnd = Smooth((duration - t) / EndEdgeSeconds);
        return (StartEdgeFloor + ((1 - StartEdgeFloor) * fromStart)) * (EndEdgeFloor + ((1 - EndEdgeFloor) * fromEnd));
    }

    /// <summary>
    /// Subject activity (0..1, already scaled from the grey-level residual by the analyser) curved so that it rises quickly and then flattens: a lively
    /// moment beats a still one without a chaotic one beating everything.
    /// </summary>
    public static double Shape(double activity)
    {
        return Math.Sqrt(Math.Clamp(activity, 0, 1));
    }

    private static double At(double[] values, int i)
    {
        return i >= 0 && i < values.Length ? values[i] : 0;
    }

    private static double Smooth(double x)
    {
        var c = Math.Clamp(x, 0, 1);
        return c * c * (3 - (2 * c));
    }

    /// <summary>The still-picture measures at time <paramref name="t"/>, interpolated between the two nearest samples.</summary>
    internal static (double Sharp, double Exposure, double Aesthetic, double Face) SampleAt(HighlightSignals s, double t)
    {
        var samples = s.Samples;
        if (samples.Count == 0)
        {
            return (0.5, 0.5, 0.5, 0);
        }

        if (t <= samples[0].T)
        {
            return Of(samples[0]);
        }

        if (t >= samples[^1].T)
        {
            return Of(samples[^1]);
        }

        var hi = 1;
        while (hi < samples.Count - 1 && samples[hi].T < t)
        {
            hi++;
        }

        var a = samples[hi - 1];
        var b = samples[hi];
        var u = (t - a.T) / Math.Max(1e-6, b.T - a.T);
        return (Lerp(a.Sharp, b.Sharp, u), Lerp(a.Exposure, b.Exposure, u), Lerp(a.Aesthetic, b.Aesthetic, u), Lerp(a.Face, b.Face, u));

        static (double, double, double, double) Of(FrameSample f) => (f.Sharp, f.Exposure, f.Aesthetic, f.Face);
        static double Lerp(double x, double y, double u) => x + ((y - x) * u);
    }

    /// <summary>
    /// The best moment for a still picture (a cover, a photobook page): sharp, well exposed, pleasant, with a face when there is one, and held still.
    /// Returns seconds into the video.
    /// </summary>
    public static double BestFrame(HighlightSignals s)
    {
        if (s.Samples.Count == 0)
        {
            return Math.Min(Math.Max(s.Duration, 0) / 3, 1);
        }

        return BestFrame(s, double.NegativeInfinity, double.PositiveInfinity) ?? Math.Round(Math.Clamp(s.Samples[0].T, 0, Math.Max(0, s.Duration - 0.1)), 2);
    }

    /// <summary>The best still between <paramref name="from"/> and <paramref name="to"/> seconds (the part of the video a film uses), or null when no sample falls inside.</summary>
    public static double? BestFrame(HighlightSignals s, double from, double to)
    {
        var best = double.MinValue;
        double? at = null;
        foreach (var f in s.Samples)
        {
            if (f.T < from || f.T > to)
            {
                continue;
            }

            var i = Math.Clamp((int)f.T, 0, Math.Max(0, s.Seconds - 1));
            var still = (0.35 * f.Sharp) + (0.15 * f.Exposure) + ((s.HasAesthetic ? 0.25 : 0) * f.Aesthetic) + ((s.HasFaces ? 0.25 : 0) * f.Face);
            var weight = 0.35 + 0.15 + (s.HasAesthetic ? 0.25 : 0) + (s.HasFaces ? 0.25 : 0);
            var score = still / weight * (1 - (0.5 * Math.Clamp(At(s.Shake, i), 0, 1))) * (1 - (0.3 * Math.Clamp(At(s.Activity, i), 0, 1))) * Edge(s.Duration, f.T);
            if (f.T < 0.5 || (s.Duration > 2 && f.T > s.Duration - 0.5))
            {
                score *= 0.5;
            }

            if (score > best)
            {
                best = score;
                at = f.T;
            }
        }

        return at is { } t ? Math.Round(Math.Clamp(t, 0, Math.Max(0, s.Duration - 0.1)), 2) : null;
    }
}
