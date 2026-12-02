using Muninn.Analysis.Quality;

namespace Muninn.Analysis.Grouping;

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

    /// <summary>
    /// Groups the items. Same result as <see cref="GroupBruteForce"/>, without comparing every pair with the expensive part (the 768-d dot product):
    /// every rule needs either pHash within <see cref="Thresholds.ClipDuplicatePHash"/> bits or capture times within <see cref="Thresholds.SameMomentSeconds"/>,
    /// so only the pairs that pass one of those two cheap tests (an XOR + popcount, or a neighbour in the time-sorted list) go through <see cref="Relation"/>.
    /// </summary>
    public static List<DupGroup> Group(IReadOnlyList<DupItem> items, Thresholds? t = null)
    {
        t ??= new Thresholds();
        var n = items.Count;
        var edges = new System.Collections.Concurrent.ConcurrentBag<(int, int, bool)>();
        var hashRadius = Math.Max(Math.Max(t.HashNearPHash, t.ClipDuplicatePHash), 0);
        var window = Math.Max(t.BurstSeconds, t.SameMomentSeconds);

        // 1. pairs whose pHash is close: blocked XOR + popcount scan, parallel over rows (no allocation, ~1 ns per pair)
        var pHashes = new ulong[n];
        for (var i = 0; i < n; i++)
        {
            pHashes[i] = items[i].PHash;
        }

        var blocks = (n + 63) / 64;
        System.Threading.Tasks.Parallel.For(0, blocks, b =>
        {
            var lo = b * 64;
            var hi = Math.Min(n, lo + 64);
            for (var i = lo; i < hi; i++)
            {
                var hashI = pHashes[i];
                for (var j = i + 1; j < n; j++)
                {
                    if (System.Numerics.BitOperations.PopCount(hashI ^ pHashes[j]) <= hashRadius)
                    {
                        var kind = Relation(items[i], items[j], t);
                        if (kind != null)
                        {
                            edges.Add((i, j, kind == "burst"));
                        }
                    }
                }
            }
        });

        // 2. pairs close in time: sort by capture time and look only at the neighbours inside the window
        var timed = Enumerable.Range(0, n).Where(i => items[i].TakenAt.HasValue).OrderBy(i => items[i].TakenAt!.Value).ToArray();
        for (var a = 0; a < timed.Length; a++)
        {
            var ia = timed[a];
            var ta = items[ia].TakenAt!.Value;
            for (var b = a + 1; b < timed.Length; b++)
            {
                var ib = timed[b];
                if ((items[ib].TakenAt!.Value - ta).TotalSeconds > window)
                {
                    break;
                }

                var (i, j) = ia < ib ? (ia, ib) : (ib, ia);
                // pairs with a close pHash were already evaluated in step 1
                if (System.Numerics.BitOperations.PopCount(pHashes[i] ^ pHashes[j]) <= hashRadius)
                {
                    continue;
                }

                var kind = Relation(items[i], items[j], t);
                if (kind != null)
                {
                    edges.Add((i, j, kind == "burst"));
                }
            }
        }

        return Build(items, edges.ToList(), t);
    }

    /// <summary>The original O(n^2) implementation, kept as the reference the tests compare <see cref="Group"/> with.</summary>
    public static List<DupGroup> GroupBruteForce(IReadOnlyList<DupItem> items, Thresholds? t = null)
    {
        t ??= new Thresholds();
        var n = items.Count;
        var edges = new List<(int, int, bool)>();
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var kind = Relation(items[i], items[j], t);
                if (kind != null)
                {
                    edges.Add((i, j, kind == "burst"));
                }
            }
        }

        return Build(items, edges, t);
    }

    private static List<DupGroup> Build(IReadOnlyList<DupItem> items, List<(int A, int B, bool Burst)> edges, Thresholds t)
    {
        var n = items.Count;
        var parent = Enumerable.Range(0, n).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        // the union order does not change the partition, only which member is the root; sort so the output is deterministic
        foreach (var (a, b, _) in edges.OrderBy(e => e.A).ThenBy(e => e.B))
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[ra] = rb;
            }
        }

        var burstRoots = new HashSet<int>();
        foreach (var (a, _, burst) in edges)
        {
            if (burst)
            {
                burstRoots.Add(Find(a));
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

        return byRoot
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => new DupGroup(kv.Value, KindOf(kv.Value, items, burstRoots.Contains(kv.Key), t)))
            .OrderBy(g => g.Members.Min())
            .ToList();
    }

    private static string KindOf(List<int> members, IReadOnlyList<DupItem> items, bool hasBurstEdge, Thresholds t)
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

        return hasBurstEdge ? "burst" : "duplicate";
    }

    /// <summary>Returns null when the pair is unrelated, otherwise "duplicate" or "burst".</summary>
    public static string? Relation(DupItem a, DupItem b, Thresholds t)
    {
        var ph = PerceptualHash.Hamming(a.PHash, b.PHash);
        var dh = PerceptualHash.Hamming(a.DHash, b.DHash);
        double? dt = a.TakenAt.HasValue && b.TakenAt.HasValue ? Math.Abs((a.TakenAt.Value - b.TakenAt.Value).TotalSeconds) : null;

        // the dot product is the expensive part: only when a rule can still match
        var timeClose = dt.HasValue && dt.Value <= Math.Max(t.BurstSeconds, t.SameMomentSeconds);
        if (ph > Math.Max(t.HashNearPHash, t.ClipDuplicatePHash) && !timeClose)
        {
            return null;
        }

        var cos = Dot(a.Embedding, b.Embedding);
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
