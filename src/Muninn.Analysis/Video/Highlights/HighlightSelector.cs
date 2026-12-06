namespace Muninn.Analysis.Video.Highlights;

/// <summary>
/// Chooses the best window(s) of a video from its per-second scores and snaps their ends to places where a cut feels natural.
/// <list type="number">
/// <item>Windows of the wanted length slide over the footage every quarter of a second; a window scores its mean second minus a little for uneven
/// quality (0.1 x deviation) and for a hard cut inside it (0.04 each).</item>
/// <item>With 2 or 3 pieces the best window is taken, a margin around it is closed (1.5 s) and the next best is taken, so pieces never overlap or touch.</item>
/// <item>Each end moves up to <see cref="HighlightOptions.SnapReach"/> to a scene change, a pause between sentences, a calm moment or (the end only) a beat
/// of the music, whichever is the nearest and the most natural. An end inside a sentence moves out to its edge (unless the speech runs on for longer
/// than a whole piece, where there is no edge to find).</item>
/// <item>A clip not longer than the wanted length plus a second is left whole.</item>
/// </list>
/// </summary>
public static class HighlightSelector
{
    private const double Grid = 0.25;
    private const double Gap = 1.5;
    private const double CutPenalty = 0.04;
    private const double UnevenPenalty = 0.1;

    public static IReadOnlyList<HighlightSegment> Select(HighlightSignals signals, HighlightScores scores, HighlightOptions options)
    {
        var o = options.Clamped();
        var duration = signals.Duration;
        if (duration <= 0 || scores.Score.Length == 0)
        {
            return Array.Empty<HighlightSegment>();
        }

        if (duration <= o.TargetSeconds + o.SlackSeconds)
        {
            return new[] { new HighlightSegment(0, Math.Round(duration, 2), Math.Round(scores.Score.Average(), 3), Reasons(scores, 0, duration)) };
        }

        // Pieces cannot be shorter than the minimum: ask for fewer of them.
        var count = o.Segments;
        while (count > 1 && o.TargetSeconds / count < HighlightOptions.MinSegmentSeconds)
        {
            count--;
        }

        var length = o.TargetSeconds / count;
        var steps = (int)Math.Floor(duration / Grid) + 1;
        var curve = new double[steps];
        for (var k = 0; k < steps; k++)
        {
            curve[k] = ScoreAt(scores.Score, k * Grid);
        }

        var taken = new List<(double Start, double End)>();
        var windows = (int)Math.Round(length / Grid);
        for (var pick = 0; pick < count; pick++)
        {
            var best = -1;
            var bestScore = double.MinValue;
            for (var k = 0; k < steps; k++)
            {
                var a = k * Grid;
                var b = a + length;
                if (b > duration + 1e-6)
                {
                    break;
                }

                if (taken.Any(t => a < t.End + Gap && b > t.Start - Gap))
                {
                    continue;
                }

                var w = WindowScore(curve, k, windows, signals, a, b);
                if (w > bestScore)
                {
                    bestScore = w;
                    best = k;
                }
            }

            if (best < 0)
            {
                break;
            }

            taken.Add((best * Grid, (best * Grid) + length));
        }

        taken.Sort((x, y) => x.Start.CompareTo(y.Start));
        return Snap(signals, scores, o, taken);
    }

    private static double WindowScore(double[] curve, int k, int windows, HighlightSignals s, double a, double b)
    {
        double sum = 0;
        double sq = 0;
        var n = Math.Max(1, windows);
        for (var i = 0; i < n; i++)
        {
            var v = curve[Math.Min(curve.Length - 1, k + i)];
            sum += v;
            sq += v * v;
        }

        var mean = sum / n;
        var deviation = Math.Sqrt(Math.Max(0, (sq / n) - (mean * mean)));
        var cuts = s.Cuts.Count(c => c > a + 0.5 && c < b - 0.5);
        return mean - (UnevenPenalty * deviation) - (CutPenalty * cuts);
    }

    internal static IReadOnlyList<HighlightSegment> Snap(HighlightSignals s, HighlightScores scores, HighlightOptions o, List<(double Start, double End)> windows)
    {
        var result = new List<HighlightSegment>();
        double played = 0;
        var floor = 0.0;
        foreach (var (rawStart, rawEnd) in windows)
        {
            var start = Math.Clamp(SnapBoundary(s, rawStart, true, o.SnapReach), floor, s.Duration);
            var end = Math.Clamp(SnapBoundary(s, rawEnd, false, o.SnapReach), 0, s.Duration);
            var wanted = rawEnd - rawStart;
            (start, end) = LeaveSentences(s, start, end, wanted, floor);
            if (o.Beats is { Count: > 0 } beats)
            {
                // The end falls on the beat nearest to where the piece would end on the timeline.
                var onTimeline = played + (end - start);
                var beat = beats.Where(x => Math.Abs(x - onTimeline) <= o.BeatReach).OrderBy(x => Math.Abs(x - onTimeline)).Cast<double?>().FirstOrDefault();
                if (beat is { } hit)
                {
                    end = Math.Min(s.Duration, start + (hit - played));
                }
            }

            // Snapping must never make a piece too short or far longer than asked.
            if (end - start < Math.Max(HighlightOptions.MinSegmentSeconds, wanted * 0.5) || end - start > wanted * 1.8)
            {
                start = Math.Max(floor, rawStart);
                end = Math.Min(s.Duration, rawEnd);
            }

            // the fallback can still be short when the piece before ran past this one's start: lengthen it to the minimum, or leave it out
            var minimum = Math.Min(HighlightOptions.MinSegmentSeconds, s.Duration);
            if (end - start < minimum)
            {
                end = Math.Min(s.Duration, start + minimum);
            }

            start = Math.Round(start, 2);
            end = Math.Round(end, 2);
            if (end - start < minimum - 0.01 || end - start < 0.5)
            {
                continue;
            }

            result.Add(new HighlightSegment(start, end, Math.Round(MeanScore(scores.Score, start, end), 3), Reasons(scores, start, end)));
            played += end - start;
            floor = end;
        }

        return result;
    }

    /// <summary>Moves a boundary to the most natural place within reach; the start prefers the beginning of a shot, the end the moment before the next one.</summary>
    internal static double SnapBoundary(HighlightSignals s, double t, bool isStart, double reach)
    {
        var best = t;
        var bestCost = 0.35;
        void Consider(double c, double kind)
        {
            if (c < 0 || c > s.Duration || InsideSentence(s, c))
            {
                return;
            }

            var cost = (Math.Abs(c - t) * 0.4) + kind;
            if (Math.Abs(c - t) <= reach && cost < bestCost)
            {
                bestCost = cost;
                best = c;
            }
        }

        foreach (var cut in s.Cuts)
        {
            Consider(isStart ? cut : cut - 0.04, 0);
        }

        foreach (var range in s.SpeechRanges)
        {
            Consider(isStart ? range.Length > 0 ? range[0] - 0.12 : t : range.Length > 1 ? range[1] + 0.12 : t, 0.05);
        }

        foreach (var calm in s.Calm)
        {
            Consider(calm, 0.15);
        }

        return best;
    }

    /// <summary>
    /// A start or an end inside a sentence moves out to the edge of that sentence (a little before it begins or after it ends): the side that keeps the piece
    /// nearest to the wanted length.
    /// </summary>
    internal static (double Start, double End) LeaveSentences(HighlightSignals s, double start, double end, double wanted, double floor)
    {
        if (SentenceAt(s, start) is { } a)
        {
            var before = Math.Max(floor, a[0] - 0.1);
            var after = Math.Min(s.Duration, a[1] + 0.1);
            start = Math.Abs((end - before) - wanted) <= Math.Abs((end - after) - wanted) || end - after < HighlightOptions.MinSegmentSeconds ? before : after;
        }

        if (SentenceAt(s, end) is { } b)
        {
            var before = Math.Max(start, b[0] - 0.1);
            var after = Math.Min(s.Duration, b[1] + 0.1);
            end = Math.Abs((before - start) - wanted) <= Math.Abs((after - start) - wanted) && before - start >= HighlightOptions.MinSegmentSeconds ? before : after;
        }

        return (start, end);
    }

    private static double[]? SentenceAt(HighlightSignals s, double t)
    {
        return s.SpeechRanges.FirstOrDefault(r => r.Length >= 2 && t > r[0] + 0.15 && t < r[1] - 0.15 && r[1] - r[0] <= MaxSentenceSeconds);
    }

    /// <summary>The time is well inside a spoken passage that is short enough to leave whole (a longer one has no sentence edge worth moving to).</summary>
    internal static bool InsideSentence(HighlightSignals s, double t)
    {
        foreach (var r in s.SpeechRanges)
        {
            if (r.Length >= 2 && t > r[0] + 0.15 && t < r[1] - 0.15 && r[1] - r[0] <= MaxSentenceSeconds)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A voice detector merges speech separated by under 0.4 s; a run longer than this is a whole talk, not a sentence.</summary>
    private const double MaxSentenceSeconds = 8;

    private static double ScoreAt(double[] bins, double t)
    {
        var x = Math.Clamp(t - 0.5, 0, bins.Length - 1);
        var i = (int)Math.Floor(x);
        var j = Math.Min(bins.Length - 1, i + 1);
        return bins[i] + ((bins[j] - bins[i]) * (x - i));
    }

    private static double MeanScore(double[] bins, double a, double b)
    {
        double sum = 0;
        var n = 0;
        for (var t = a + 0.125; t < b; t += 0.25)
        {
            sum += ScoreAt(bins, t);
            n++;
        }

        return n == 0 ? ScoreAt(bins, (a + b) / 2) : sum / n;
    }

    /// <summary>The two terms that contributed most inside the window (above their own average over the whole clip), as codes.</summary>
    private static IReadOnlyList<string> Reasons(HighlightScores scores, double a, double b)
    {
        var terms = new (string Code, double[] Values, double Weight)[]
        {
            ("faces", scores.Faces, HighlightScorer.WFaces),
            ("motion", scores.Motion, HighlightScorer.WMotion),
            ("sound", scores.Sound, HighlightScorer.WSound),
            ("look", scores.Look, HighlightScorer.WLook),
            ("picture", scores.Picture, HighlightScorer.WPicture),
        };
        var gains = new List<(string Code, double Gain)>();
        foreach (var (code, values, weight) in terms)
        {
            if (values.Length == 0 || values.Max() < 0.05)
            {
                continue;
            }

            var inside = MeanScore(values, a, b);
            var overall = values.Average();
            gains.Add((code, (inside - overall) * weight));
        }

        return gains.Where(g => g.Gain > 0.004).OrderByDescending(g => g.Gain).Take(2).Select(g => g.Code).ToList();
    }
}
