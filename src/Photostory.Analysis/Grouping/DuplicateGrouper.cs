using Photostory.Analysis.Quality;

namespace Photostory.Analysis.Grouping;

public sealed record DupItem(string Id, ulong PHash, ulong DHash, float[] Embedding, DateTimeOffset? TakenAt);

public sealed record DupGroup(List<int> Members, string Kind);

/// <summary>Groups near-identical photos (re-encodes, resizes, crops, bursts) with union-find over pairwise evidence.</summary>
public static class DuplicateGrouper
{
    public sealed record Thresholds
    {
        /// <summary>pHash and dHash both this close: same picture (re-encode, resize).</summary>
        public int HashNearPHash { get; init; } = 8;

        public int HashNearDHash { get; init; } = 10;

        /// <summary>CLIP cosine for a visually-identical picture with moderate hash drift (crop, brightness, filter).</summary>
        public double ClipDuplicate { get; init; } = 0.93;

        public int ClipDuplicatePHash { get; init; } = 20;

        /// <summary>Burst: taken within this many seconds and CLIP similar.</summary>
        public double BurstSeconds { get; init; } = 6;

        public double BurstClip { get; init; } = 0.90;

        /// <summary>Same moment on two devices: within this many seconds with a little more similarity required.</summary>
        public double SameMomentSeconds { get; init; } = 120;

        public double SameMomentClip { get; init; } = 0.93;
    }

    public static List<DupGroup> Group(IReadOnlyList<DupItem> items, Thresholds? t = null)
    {
        t ??= new Thresholds();
        var n = items.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        var burstEdge = new HashSet<(int, int)>();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[ra] = rb;
            }
        }

        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var kind = Relation(items[i], items[j], t);
                if (kind != null)
                {
                    Union(i, j);
                    if (kind == "burst")
                    {
                        burstEdge.Add((i, j));
                    }
                }
            }
        }

        var byRoot = new Dictionary<int, List<int>>();
        for (var i = 0; i < n; i++)
        {
            var r = Find(i);
            if (!byRoot.TryGetValue(r, out var list))
            {
                list = new List<int>();
                byRoot[r] = list;
            }

            list.Add(i);
        }

        return byRoot.Values
            .Where(l => l.Count > 1)
            .Select(l => new DupGroup(l, KindOf(l, items, burstEdge, t)))
            .OrderBy(g => g.Members.Min())
            .ToList();
    }

    private static string KindOf(List<int> members, IReadOnlyList<DupItem> items, HashSet<(int, int)> burstEdges, Thresholds t)
    {
        var times = members.Select(m => items[m].TakenAt).ToList();
        if (times.All(x => x.HasValue))
        {
            var span = (times.Max()!.Value - times.Min()!.Value).TotalSeconds;
            if (span <= t.SameMomentSeconds)
            {
                return "burst";
            }
        }

        return members.Any(a => members.Any(b => burstEdges.Contains((a, b)))) ? "burst" : "duplicate";
    }

    /// <summary>Returns null when the pair is unrelated, otherwise "duplicate" or "burst".</summary>
    public static string? Relation(DupItem a, DupItem b, Thresholds t)
    {
        var ph = PerceptualHash.Hamming(a.PHash, b.PHash);
        var dh = PerceptualHash.Hamming(a.DHash, b.DHash);
        var cos = Dot(a.Embedding, b.Embedding);
        double? dt = a.TakenAt.HasValue && b.TakenAt.HasValue ? Math.Abs((a.TakenAt.Value - b.TakenAt.Value).TotalSeconds) : null;

        if (ph <= t.HashNearPHash && dh <= t.HashNearDHash && cos >= 0.85)
        {
            return "duplicate";
        }

        if (cos >= t.ClipDuplicate && ph <= t.ClipDuplicatePHash)
        {
            return "duplicate";
        }

        if (dt.HasValue && dt.Value <= t.BurstSeconds && cos >= t.BurstClip)
        {
            return "burst";
        }

        if (dt.HasValue && dt.Value <= t.SameMomentSeconds && cos >= t.SameMomentClip)
        {
            return "burst";
        }

        return null;
    }

    private static double Dot(float[] a, float[] b)
    {
        double s = 0;
        for (var i = 0; i < a.Length; i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }
}
