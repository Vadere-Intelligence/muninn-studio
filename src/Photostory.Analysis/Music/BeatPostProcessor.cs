namespace Photostory.Analysis.Music;

/// <summary>Port of beat_this' "minimal" post-processor: local maxima of logits above 0, de-duplicated, downbeats snapped to beats.</summary>
public static class BeatPostProcessor
{
    public const int Fps = 50;

    public static (double[] beats, double[] downbeats) Process(float[] beatLogits, float[] downbeatLogits)
    {
        var beatFrames = Deduplicate(PickPeaks(beatLogits));
        var downFrames = Deduplicate(PickPeaks(downbeatLogits));
        var beats = beatFrames.Select(f => f / Fps).ToArray();
        var downs = downFrames.Select(f => f / Fps).ToArray();
        if (beats.Length > 0)
        {
            for (var i = 0; i < downs.Length; i++)
            {
                var best = 0;
                var bestD = double.MaxValue;
                for (var b = 0; b < beats.Length; b++)
                {
                    var d = Math.Abs(beats[b] - downs[i]);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = b;
                    }
                }

                downs[i] = beats[best];
            }
        }

        return (beats, downs.Distinct().OrderBy(d => d).ToArray());
    }

    /// <summary>Frames that are the maximum within +/- 3 frames (max-pool 7) and have logit &gt; 0.</summary>
    public static List<int> PickPeaks(float[] logits)
    {
        var peaks = new List<int>();
        for (var i = 0; i < logits.Length; i++)
        {
            if (logits[i] <= 0)
            {
                continue;
            }

            var isMax = true;
            for (var k = Math.Max(0, i - 3); k <= Math.Min(logits.Length - 1, i + 3); k++)
            {
                if (logits[k] > logits[i])
                {
                    isMax = false;
                    break;
                }
            }

            if (isMax)
            {
                peaks.Add(i);
            }
        }

        return peaks;
    }

    /// <summary>Replace runs of adjacent peak frames (distance &lt;= 1) with their running mean, exactly like beat_this.</summary>
    public static List<double> Deduplicate(List<int> peaks)
    {
        var result = new List<double>();
        if (peaks.Count == 0)
        {
            return result;
        }

        double p = peaks[0];
        var c = 1;
        for (var i = 1; i < peaks.Count; i++)
        {
            var p2 = peaks[i];
            if (p2 - p <= 1)
            {
                c++;
                p += (p2 - p) / c;
            }
            else
            {
                result.Add(p);
                p = p2;
                c = 1;
            }
        }

        result.Add(p);
        return result;
    }
}
