namespace Muninn.Analysis.Video;

/// <summary>
/// How shaky a video is: the same cheap motion pass the analysis uses (global translation of a 96x54 copy at 10 fps), reduced to one number.
/// Used to suggest stabilisation for clips the analysis did not score (added by hand) and to confirm the analysis.
/// </summary>
public static class ShakeMeter
{
    /// <summary>Mean frame-to-frame change of the global translation (fraction of the frame width) that counts as fully shaky; the analysis uses the same value.</summary>
    public const double FullShake = 0.03;

    /// <summary>Score at which the editor suggests stabilising.</summary>
    public const double SuggestFrom = 0.45;

    /// <summary>Shake of one jerk series, 0 (tripod) to 1 (very shaky).</summary>
    public static double Score(IReadOnlyList<double> jerk)
    {
        if (jerk.Count < 3)
        {
            return 0;
        }

        return Math.Clamp(jerk.Skip(1).Average() / FullShake, 0, 1);
    }

    /// <summary>Jerk (translation change between frame pairs, fraction of the width) of a series of global translations.</summary>
    public static List<double> JerkOf(IReadOnlyList<(int dx, int dy)> translations)
    {
        var jerk = new List<double> { 0 };
        for (var i = 1; i < translations.Count; i++)
        {
            var dx = translations[i].dx - translations[i - 1].dx;
            var dy = translations[i].dy - translations[i - 1].dy;
            jerk.Add(Math.Sqrt((dx * dx) + (dy * dy)) / VideoAnalyzer.MotionW);
        }

        return jerk;
    }

    /// <summary>Measures a part of a video (or all of it when <paramref name="seconds"/> is 0) at 10 fps and 96x54: a few hundred milliseconds per clip.</summary>
    public static double Measure(string path, double startSeconds = 0, double seconds = 0)
    {
        var translations = new List<(int dx, int dy)> { (0, 0) };
        float[]? previous = null;
        Ffmpeg.ReadFrames(path, VideoAnalyzer.MotionFps, VideoAnalyzer.MotionW, VideoAnalyzer.MotionH, (_, buf) =>
        {
            var gray = new float[VideoAnalyzer.MotionW * VideoAnalyzer.MotionH];
            for (int p = 0, q = 0; p < gray.Length; p++, q += 3)
            {
                gray[p] = (0.299f * buf[q]) + (0.587f * buf[q + 1]) + (0.114f * buf[q + 2]);
            }

            if (previous is not null)
            {
                translations.Add(VideoAnalyzer.EstimateShift(previous, gray));
            }

            previous = gray;
        }, startSeconds, seconds);
        return Score(JerkOf(translations));
    }
}
