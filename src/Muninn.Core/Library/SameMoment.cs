namespace Muninn.Core.Library;

/// <summary>One photo for the same-moment check: its time on the film's clock (already corrected) and how good it is.</summary>
public sealed record MomentItem(long Id, string Device, long Taken, float[]? Embedding, double Score);

/// <summary>Photos of different devices that show the same scene at the same moment. <see cref="Kept"/> is the one the film uses; the others are the ones it hides.</summary>
public sealed record MomentGroup(IReadOnlyList<long> Members, long Kept);

/// <summary>
/// The cross-device part of the duplicate check. Within one device bursts and copies are the business of the analysis (<c>DuplicateGrouper</c>); two people
/// shooting the same view at the same moment is the same rule with the clocks put right first: close in time on the film's clock and nearly the
/// same picture.
/// </summary>
public static class SameMoment
{
    public sealed record Options
    {
        /// <summary>The same rule as the analysis' «same moment on two devices».</summary>
        public double Seconds { get; init; } = 120;

        public double Similarity { get; init; } = 0.93;
    }

    public static IReadOnlyList<MomentGroup> Group(IReadOnlyList<MomentItem> items, Options? options = null)
    {
        var o = options ?? new Options();
        var usable = items.Where(i => i.Embedding is { Length: > 0 }).OrderBy(i => i.Taken).ThenBy(i => i.Id).ToList();
        var normalised = usable.Select(i => Normalised(i.Embedding!)).ToList();
        var parent = Enumerable.Range(0, usable.Count).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        for (var i = 0; i < usable.Count; i++)
        {
            for (var j = i + 1; j < usable.Count && usable[j].Taken - usable[i].Taken <= o.Seconds; j++)
            {
                if (usable[i].Device != usable[j].Device && Dot(normalised[i], normalised[j]) >= o.Similarity)
                {
                    var (ri, rj) = (Find(i), Find(j));
                    if (ri != rj)
                    {
                        parent[ri] = rj;
                    }
                }
            }
        }

        var byRoot = new Dictionary<int, List<int>>();
        for (var i = 0; i < usable.Count; i++)
        {
            var r = Find(i);
            if (!byRoot.TryGetValue(r, out var list))
            {
                byRoot[r] = list = new List<int>();
            }

            list.Add(i);
        }

        return byRoot.Values
            .Where(m => m.Count > 1 && m.Select(i => usable[i].Device).Distinct().Count() > 1)
            .Select(m =>
            {
                var best = m.OrderByDescending(i => usable[i].Score).ThenBy(i => usable[i].Id).First();
                return new MomentGroup(m.Select(i => usable[i].Id).ToList(), usable[best].Id);
            })
            .OrderBy(g => g.Members.Min())
            .ToList();
    }

    private static float[] Normalised(float[] v)
    {
        double sum = 0;
        foreach (var x in v)
        {
            sum += x * x;
        }

        var norm = (float)Math.Sqrt(sum);
        return norm < 1e-9f ? v : v.Select(x => x / norm).ToArray();
    }

    private static double Dot(float[] a, float[] b)
    {
        double s = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }
}
