namespace Muninn.Analysis.Music;

/// <summary>
/// The mood space shared by photos and songs: a vector of non-negative weights (summing to 1) over a few moods a family film can have,
/// plus an energy figure (0 = very quiet, 1 = very lively) for each side.
/// </summary>
public static class Moods
{
    public const int Count = 7;

    public static readonly string[] Ids = { "calm", "joyful", "nostalgic", "epic", "romantic", "playful", "festive" };

    /// <summary>Feminine adjective for «música» («Tranquila y nostálgica»).</summary>
    public static readonly string[] AdjectiveEs = { "tranquila", "alegre", "nostálgica", "épica", "romántica", "juguetona", "festiva" };

    /// <summary>How lively each mood usually is.</summary>
    public static readonly double[] Energy = { 0.2, 0.6, 0.3, 0.8, 0.3, 0.7, 0.85 };

    public static int Index(string id)
    {
        var i = Array.IndexOf(Ids, id);
        return i >= 0 ? i : throw new ArgumentException($"Unknown mood '{id}'.", nameof(id));
    }

    /// <summary>Scales so the weights add up to 1 (a uniform vector when everything is zero).</summary>
    public static double[] Normalize(IReadOnlyList<double> v)
    {
        var sum = 0.0;
        for (var i = 0; i < Count; i++)
        {
            sum += Math.Max(0, v[i]);
        }

        var result = new double[Count];
        for (var i = 0; i < Count; i++)
        {
            result[i] = sum > 1e-12 ? Math.Max(0, v[i]) / sum : 1.0 / Count;
        }

        return result;
    }

    public static double Cosine(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < Count; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        return na < 1e-12 || nb < 1e-12 ? 0 : dot / Math.Sqrt(na * nb);
    }

    /// <summary>The energy a mood vector suggests (weighted mean of <see cref="Energy"/>).</summary>
    public static double EnergyOf(IReadOnlyList<double> v)
    {
        var n = Normalize(v);
        var e = 0.0;
        for (var i = 0; i < Count; i++)
        {
            e += n[i] * Energy[i];
        }

        return e;
    }

    /// <summary>Indexes of the heaviest moods, biggest first.</summary>
    public static int[] Top(IReadOnlyList<double> v, int count)
    {
        return Enumerable.Range(0, Count).OrderByDescending(i => v[i]).Take(count).ToArray();
    }

    public static double[] Blend(IReadOnlyList<double> a, IReadOnlyList<double> b, double weightB)
    {
        var r = new double[Count];
        for (var i = 0; i < Count; i++)
        {
            r[i] = a[i] * (1 - weightB) + b[i] * weightB;
        }

        return Normalize(r);
    }

    public static double Clamp01(double x)
    {
        return Math.Min(1, Math.Max(0, x));
    }
}
