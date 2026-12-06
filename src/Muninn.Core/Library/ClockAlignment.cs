using System.Numerics;
using Muninn.Core.Media;

namespace Muninn.Core.Library;

/// <summary>One photo as the clock estimate sees it: which device took it, when that device says it was, and what it shows (the CLIP embedding).</summary>
public sealed record AlignItem(long Id, string Device, long Taken, double? Lat = null, double? Lon = null, float[]? Embedding = null);

/// <summary>Two photos of two devices that show the same scene: the evidence for an offset.</summary>
/// <param name="ReferenceItem">The photo of the device the offset is measured against.</param>
/// <param name="OtherItem">The photo of the device that was aligned.</param>
/// <param name="DeltaSeconds">How many seconds the other device's clock has to move to agree with the reference.</param>
/// <param name="Similarity">Cosine of the two embeddings.</param>
/// <param name="Metres">Distance between the two shots when both have a position.</param>
public sealed record AlignPair(long ReferenceItem, long OtherItem, long DeltaSeconds, double Similarity, double? Metres);

/// <summary>The estimate for one device. <see cref="Status"/> is <c>reference</c>, <c>aligned</c>, <c>none</c> (no reliable match: left as it is) or <c>few</c> (too few photos to judge).</summary>
public sealed record DeviceAlignment(
    string Key,
    string Name,
    int Items,
    string Status,
    long OffsetSeconds,
    double DriftSecondsPerDay,
    long AnchorUnix,
    double Confidence,
    int Matches,
    bool Snapped,
    string? Via,
    IReadOnlyList<AlignPair> Evidence);

public sealed record AlignmentResult(IReadOnlyList<DeviceAlignment> Devices, string? Reference);

/// <summary>
/// Works out how far the clock of each device of a trip is from one reference clock, from the photos that show the same scene. A scene seen by two
/// phones gives one measurement: the difference of the two capture times. The measurements of a pair of devices are mostly right and partly wrong
/// (two different places that look alike), so the offset is the one most measurements agree on (the biggest cluster, then its median), never an average.
/// <para>A few minutes of agreement between the phones' own shots is normal (two people never shoot the same instant), so the cluster is a window of
/// <see cref="Options.ToleranceSeconds"/>. A wrong time zone shows up as a whole number of half hours: an estimate within <see cref="Options.SnapWithinSeconds"/>
/// of one is moved onto it. A clock that gains or loses time over the days is a straight line through the measurements (Theil-Sen), kept only when it
/// clearly fits better than a constant.</para>
/// </summary>
public static class ClockAlignment
{
    public sealed record Options
    {
        /// <summary>Two measurements closer than this agree (the people did not press the button at the same instant).</summary>
        public double ToleranceSeconds { get; init; } = 90;

        /// <summary>Cosine of two embeddings that show the same scene.</summary>
        public double MinSimilarity { get; init; } = 0.90;

        /// <summary>Lower similarity accepted when both shots were taken within <see cref="NearMetres"/> of each other.</summary>
        public double MinSimilarityNear { get; init; } = 0.86;

        public double NearMetres { get; init; } = 300;

        /// <summary>Two shots further apart than this are never the same scene.</summary>
        public double FarMetres { get; init; } = 5000;

        public int MinMatches { get; init; } = 3;

        public double MinConfidence { get; init; } = 0.45;

        /// <summary>Photos per device used to look for matches (more are thinned evenly): the cost is the product of two devices' photos.</summary>
        public int MaxPerDevice { get; init; } = 2500;

        /// <summary>Devices with fewer photos than this are not judged.</summary>
        public int MinItems { get; init; } = 3;

        public int MaxDevices { get; init; } = 8;

        public long SnapSeconds { get; init; } = 1800;

        public double SnapWithinSeconds { get; init; } = 60;

        /// <summary>The drift is kept when it moves the clock by at least this much over the span of the matches.</summary>
        public double MinDriftSeconds { get; init; } = 90;

        public int EvidencePairs { get; init; } = 6;
    }

    internal sealed record PairEstimate(long Offset, double Drift, long Anchor, double Confidence, int Matches, bool Snapped, IReadOnlyList<AlignPair> Evidence);

    public static AlignmentResult Align(IReadOnlyList<AlignItem> items, IReadOnlyDictionary<string, string>? names = null, string? reference = null, Options? options = null, CancellationToken ct = default)
    {
        var o = options ?? new Options();
        string NameOf(string key) => names is not null && names.TryGetValue(key, out var n) ? n : key;
        var groups = items.GroupBy(i => i.Device).Select(g => (Key: g.Key, Items: g.OrderBy(i => i.Taken).ToList()))
            .OrderByDescending(g => g.Items.Count(i => i.Embedding is not null)).ThenByDescending(g => g.Items.Count).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        var judged = groups.Where(g => g.Items.Count >= o.MinItems).Take(o.MaxDevices).ToList();
        var result = new List<DeviceAlignment>();
        foreach (var g in groups.Where(g => !judged.Contains(g)))
        {
            result.Add(new DeviceAlignment(g.Key, NameOf(g.Key), g.Items.Count, "few", 0, 0, 0, 0, 0, false, null, Array.Empty<AlignPair>()));
        }

        if (judged.Count == 0)
        {
            return new AlignmentResult(result, null);
        }

        var refKey = reference is not null && judged.Any(g => g.Key == reference) ? reference : judged[0].Key;
        var refIndex = judged.FindIndex(g => g.Key == refKey);
        var prepared = judged.Select(g => Thin(g.Items, o.MaxPerDevice)).ToList();

        // every pair of devices, estimated once: Estimate(a, b) is the offset to add to b so that it agrees with a
        var n = judged.Count;
        var pair = new PairEstimate?[n, n];
        for (var a = 0; a < n; a++)
        {
            for (var b = a + 1; b < n; b++)
            {
                pair[a, b] = Estimate(prepared[a], prepared[b], o, ct);
            }
        }

        // the best chain from the reference to each device: highest product of confidences (one hop when the device matched the reference directly)
        var best = new double[n];
        var from = new int[n];
        var done = new bool[n];
        Array.Fill(from, -1);
        best[refIndex] = 1;
        for (var step = 0; step < n; step++)
        {
            var u = -1;
            for (var i = 0; i < n; i++)
            {
                if (!done[i] && best[i] > 0 && (u < 0 || best[i] > best[u]))
                {
                    u = i;
                }
            }

            if (u < 0)
            {
                break;
            }

            done[u] = true;
            for (var v = 0; v < n; v++)
            {
                if (done[v] || (u == v) || Link(pair, u, v) is not { } link)
                {
                    continue;
                }

                var c = best[u] * link.Confidence;
                if (c > best[v])
                {
                    best[v] = c;
                    from[v] = u;
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            var g = judged[i];
            if (i == refIndex)
            {
                result.Add(new DeviceAlignment(g.Key, NameOf(g.Key), g.Items.Count, "reference", 0, 0, 0, 1, 0, false, null, Array.Empty<AlignPair>()));
                continue;
            }

            if (from[i] < 0)
            {
                result.Add(new DeviceAlignment(g.Key, NameOf(g.Key), g.Items.Count, "none", 0, 0, 0, 0, 0, false, null, Array.Empty<AlignPair>()));
                continue;
            }

            // walk back to the reference, adding the offsets (a drift is only kept for a direct link: a chain of drifts is not worth the error it adds)
            long offset = 0;
            var hops = 0;
            var at = i;
            while (from[at] >= 0)
            {
                var link = Link(pair, from[at], at)!;
                offset += link.Offset;
                at = from[at];
                hops++;
            }

            var last = Link(pair, from[i], i)!;
            var direct = hops == 1;
            if (Math.Abs(offset) > DeviceClock.MaxEstimateSeconds || (direct && (!double.IsFinite(last.Drift) || Math.Abs(last.Drift) > DeviceClock.MaxDriftSecondsPerDay)))
            {
                // beyond what a clock can be: never offer an estimate the clocks would refuse to store
                result.Add(new DeviceAlignment(g.Key, NameOf(g.Key), g.Items.Count, "none", 0, 0, 0, 0, 0, false, null, Array.Empty<AlignPair>()));
                continue;
            }

            result.Add(new DeviceAlignment(
                g.Key, NameOf(g.Key), g.Items.Count, "aligned", offset, direct ? last.Drift : 0, direct ? last.Anchor : 0,
                Math.Round(best[i], 3), last.Matches, last.Snapped && direct, direct ? null : judged[from[i]].Key, last.Evidence));
        }

        return new AlignmentResult(result.OrderBy(d => d.Status == "reference" ? 0 : 1).ThenByDescending(d => d.Items).ThenBy(d => d.Key, StringComparer.Ordinal).ToList(), refKey);
    }

    /// <summary>The estimate of the pair as seen from <paramref name="u"/> to <paramref name="v"/>: the offset to add to <paramref name="v"/> (or its opposite when the pair was measured the other way round).</summary>
    private static PairEstimate? Link(PairEstimate?[,] pair, int u, int v)
    {
        if (u < v)
        {
            return pair[u, v];
        }

        var p = pair[v, u];
        // seen from the other side the drift runs on the other device's clock: its anchor moves by the offset
        return p is null ? null : p with
        {
            Offset = -p.Offset,
            Drift = -p.Drift,
            Anchor = p.Drift == 0 ? p.Anchor : p.Anchor + p.Offset,
            Evidence = p.Evidence.Select(e => e with { ReferenceItem = e.OtherItem, OtherItem = e.ReferenceItem, DeltaSeconds = -e.DeltaSeconds }).ToList(),
        };
    }

    private static List<AlignItem> Thin(List<AlignItem> items, int max)
    {
        var withEmbedding = items.Where(i => i.Embedding is { Length: > 0 }).ToList();
        if (withEmbedding.Count <= max)
        {
            return withEmbedding;
        }

        var step = withEmbedding.Count / (double)max;
        return Enumerable.Range(0, max).Select(k => withEmbedding[(int)(k * step)]).ToList();
    }

    /// <summary>The offset to add to the times of <paramref name="b"/> so that they agree with <paramref name="a"/>, or null when the two devices do not share enough scenes.</summary>
    internal static PairEstimate? Estimate(IReadOnlyList<AlignItem> a, IReadOnlyList<AlignItem> b, Options o, CancellationToken ct = default)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return null;
        }

        var matches = FindHits(a, b, o, ct);
        if (matches.Count < o.MinMatches)
        {
            return null;
        }

        return Consensus(matches, a, b, o);
    }

    private sealed record Hit(int A, int B, double Similarity, double? Metres, double Weight, long Delta, long TakenB);

    private static List<Hit> FindHits(IReadOnlyList<AlignItem> a, IReadOnlyList<AlignItem> b, Options o, CancellationToken ct)
    {
        var na = a.Count;
        var nb = b.Count;
        var ea = a.Select(i => Normalised(i.Embedding!)).ToArray();
        var eb = b.Select(i => Normalised(i.Embedding!)).ToArray();
        var bestForA = new int[na];
        var bestForASim = new float[na];
        var bestForB = new int[nb];
        var bestForBSim = new float[nb];
        Array.Fill(bestForA, -1);
        Array.Fill(bestForB, -1);
        Array.Fill(bestForASim, float.MinValue);
        Array.Fill(bestForBSim, float.MinValue);
        // every dot product once (the row maxima and the column maxima come from the same products), and the job stops when the request is cancelled
        var parallel = new ParallelOptions { CancellationToken = ct };
        var rowsPerBlock = Math.Max(1, 4096 / Math.Max(1, nb));
        var blocks = (na + rowsPerBlock - 1) / rowsPerBlock;
        var colBest = new float[blocks][];
        var colIndex = new int[blocks][];
        System.Threading.Tasks.Parallel.For(0, blocks, parallel, block =>
        {
            var bestSim = new float[nb];
            var bestIdx = new int[nb];
            Array.Fill(bestSim, float.MinValue);
            Array.Fill(bestIdx, -1);
            var end = Math.Min(na, (block + 1) * rowsPerBlock);
            for (var i = block * rowsPerBlock; i < end; i++)
            {
                for (var j = 0; j < nb; j++)
                {
                    var s = Dot(ea[i], eb[j]);
                    if (s > bestForASim[i])
                    {
                        bestForASim[i] = s;
                        bestForA[i] = j;
                    }

                    if (s > bestSim[j])
                    {
                        bestSim[j] = s;
                        bestIdx[j] = i;
                    }
                }
            }

            colBest[block] = bestSim;
            colIndex[block] = bestIdx;
        });
        for (var block = 0; block < blocks; block++)
        {
            for (var j = 0; j < nb; j++)
            {
                if (colBest[block][j] > bestForBSim[j])
                {
                    bestForBSim[j] = colBest[block][j];
                    bestForB[j] = colIndex[block][j];
                }
            }
        }

        var list = new List<Hit>();
        for (var i = 0; i < na; i++)
        {
            var j = bestForA[i];
            // the two pick each other: a scene one phone shot twice does not count twice
            if (j < 0 || bestForB[j] != i)
            {
                continue;
            }

            var sim = bestForASim[i];
            double? metres = a[i].Lat is { } la && a[i].Lon is { } lo && b[j].Lat is { } lb && b[j].Lon is { } lc ? Haversine(la, lo, lb, lc) : null;
            if (metres is { } m && m > o.FarMetres)
            {
                continue;
            }

            var near = metres is { } d && d <= o.NearMetres;
            if (sim < (near ? o.MinSimilarityNear : o.MinSimilarity))
            {
                continue;
            }

            var weight = Math.Clamp((sim - 0.85) / 0.10, 0.25, 1.0) * (near ? 1.5 : 1.0);
            list.Add(new Hit(i, j, sim, metres, weight, a[i].Taken - b[j].Taken, b[j].Taken));
        }

        return list;
    }

    private static PairEstimate? Consensus(List<Hit> matches, IReadOnlyList<AlignItem> a, IReadOnlyList<AlignItem> b, Options o)
    {
        var tol = o.ToleranceSeconds;
        var sorted = matches.OrderBy(m => m.Delta).ToList();
        var n = sorted.Count;
        var anchor = (long)Median(matches.Select(m => (double)m.TakenB).ToList());

        // the constant model: the window of measurements that holds the most weight, refined to its weighted median
        var inliers = Window(sorted, tol);
        var centre = inliers.Count == 0 ? 0 : WeightedMedian(inliers);
        inliers = sorted.Where(m => Math.Abs(m.Delta - centre) <= tol).ToList();
        if (inliers.Count > 0)
        {
            centre = WeightedMedian(inliers);
        }

        double drift = 0;
        double intercept = centre;

        // the line model: a clock that gains or loses time makes the measurements climb or fall with the day. Only when it holds clearly more of them
        var span = matches.Max(m => m.TakenB) - matches.Min(m => m.TakenB);
        if (n >= 8 && span >= 6 * 3600)
        {
            var line = LineModel(matches, anchor, tol, o);
            if (line is { } l && Math.Abs(l.Slope * span) >= o.MinDriftSeconds && l.Inliers.Count >= 1.25 * inliers.Count && l.Inliers.Count >= o.MinMatches)
            {
                inliers = l.Inliers;
                drift = l.Slope * 86400;
                intercept = l.Intercept;
            }
        }

        if (inliers.Count < o.MinMatches)
        {
            return null;
        }

        var ratio = inliers.Count / (double)n;
        var confidence = ratio * inliers.Count / (inliers.Count + 2.0);
        if (confidence < o.MinConfidence)
        {
            return null;
        }

        var offset = (long)Math.Round(intercept);
        var snapped = false;
        if (drift == 0 && o.SnapSeconds > 0)
        {
            var whole = (long)Math.Round(offset / (double)o.SnapSeconds) * o.SnapSeconds;
            if (Math.Abs(offset - whole) <= o.SnapWithinSeconds)
            {
                snapped = whole != 0;
                offset = whole;
            }
        }

        var evidence = inliers.OrderByDescending(m => m.Similarity * (m.Metres is { } d && d <= o.NearMetres ? 1.05 : 1)).Take(o.EvidencePairs)
            .Select(m => new AlignPair(a[m.A].Id, b[m.B].Id, m.Delta, Math.Round(m.Similarity, 3), m.Metres is { } d ? Math.Round(d) : null)).ToList();
        return new PairEstimate(offset, drift, drift == 0 ? 0 : anchor, Math.Round(confidence, 3), inliers.Count, snapped, evidence);
    }

    /// <summary>The measurements inside the window of <c>2 * tol</c> that holds the most weight.</summary>
    private static List<Hit> Window(List<Hit> sorted, double tol)
    {
        var bestLo = 0;
        var bestHi = -1;
        var bestWeight = -1.0;
        var lo = 0;
        var weight = 0.0;
        for (var hi = 0; hi < sorted.Count; hi++)
        {
            weight += sorted[hi].Weight;
            while (sorted[hi].Delta - sorted[lo].Delta > 2 * tol)
            {
                weight -= sorted[lo].Weight;
                lo++;
            }

            if (weight > bestWeight)
            {
                bestWeight = weight;
                bestLo = lo;
                bestHi = hi;
            }
        }

        return bestHi < 0 ? new List<Hit>() : sorted.GetRange(bestLo, bestHi - bestLo + 1);
    }

    private sealed record Line(double Slope, double Intercept, List<Hit> Inliers);

    /// <summary>
    /// The straight line (delta = intercept + slope * (time - anchor)) most measurements lie on, found from lines through pairs of measurements at least
    /// three hours apart (RANSAC over a bounded number of pairs), then refined over its inliers with a Theil-Sen slope. The slope is capped: clocks do not gain minutes per hour.
    /// </summary>
    private static Line? LineModel(List<Hit> matches, long anchor, double tol, Options o)
    {
        var ordered = matches.OrderBy(m => m.TakenB).ToList();
        var n = ordered.Count;
        var step = Math.Max(1, n / 30);
        Line? best = null;
        var bestWeight = -1.0;
        for (var i = 0; i < n; i += step)
        {
            for (var j = i + 1; j < n; j += step)
            {
                var dt = ordered[j].TakenB - ordered[i].TakenB;
                if (dt < 3 * 3600)
                {
                    continue;
                }

                var slope = (ordered[j].Delta - ordered[i].Delta) / (double)dt;
                if (Math.Abs(slope) > MaxSlope)
                {
                    continue;
                }

                var intercept = ordered[i].Delta - slope * (ordered[i].TakenB - anchor);
                var inside = ordered.Where(m => Math.Abs(m.Delta - (intercept + slope * (m.TakenB - anchor))) <= tol).ToList();
                var weight = inside.Sum(m => m.Weight);
                if (weight > bestWeight)
                {
                    bestWeight = weight;
                    best = new Line(slope, intercept, inside);
                }
            }
        }

        if (best is null || best.Inliers.Count < 4)
        {
            return null;
        }

        // refine
        var refined = TheilSen(best.Inliers);
        if (Math.Abs(refined) <= MaxSlope)
        {
            var c = Median(best.Inliers.Select(m => m.Delta - refined * (m.TakenB - anchor)).ToList());
            var again = ordered.Where(m => Math.Abs(m.Delta - (c + refined * (m.TakenB - anchor))) <= tol).ToList();
            if (again.Count >= best.Inliers.Count)
            {
                return new Line(refined, Median(again.Select(m => m.Delta - refined * (m.TakenB - anchor)).ToList()), again);
            }
        }

        return best;
    }

    /// <summary>The fastest drift taken as a clock rather than as two different moments: 0.5 % (7 minutes a day).</summary>
    private const double MaxSlope = 0.005;

    private static long WeightedMedian(List<Hit> items)
    {
        var sorted = items.OrderBy(m => m.Delta).ToList();
        var half = sorted.Sum(m => m.Weight) / 2;
        var run = 0.0;
        foreach (var m in sorted)
        {
            run += m.Weight;
            if (run >= half)
            {
                return m.Delta;
            }
        }

        return sorted[^1].Delta;
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        var n = values.Count;
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }

    /// <summary>Median of the slopes between pairs of measurements: one wrong match in ten does not bend it.</summary>
    private static double TheilSen(List<Hit> inliers)
    {
        var ordered = inliers.OrderBy(m => m.TakenB).ToList();
        var slopes = new List<double>();
        var step = Math.Max(1, ordered.Count / 40);
        for (var i = 0; i < ordered.Count; i += step)
        {
            for (var j = i + 1; j < ordered.Count; j += step)
            {
                var dt = ordered[j].TakenB - ordered[i].TakenB;
                if (dt > 3600)
                {
                    slopes.Add((ordered[j].Delta - ordered[i].Delta) / (double)dt);
                }
            }
        }

        return slopes.Count == 0 ? 0 : Median(slopes);
    }

    private static float[] Normalised(float[] v)
    {
        double sum = 0;
        foreach (var x in v)
        {
            sum += x * x;
        }

        var norm = (float)Math.Sqrt(sum);
        if (norm < 1e-9f)
        {
            return v;
        }

        var r = new float[v.Length];
        for (var i = 0; i < v.Length; i++)
        {
            r[i] = v[i] / norm;
        }

        return r;
    }

    private static float Dot(float[] x, float[] y)
    {
        var n = Math.Min(x.Length, y.Length);
        var acc = Vector<float>.Zero;
        var i = 0;
        var width = Vector<float>.Count;
        for (; i <= n - width; i += width)
        {
            acc += new Vector<float>(x, i) * new Vector<float>(y, i);
        }

        var s = Vector.Sum(acc);
        for (; i < n; i++)
        {
            s += x[i] * y[i];
        }

        return s;
    }

    internal static double Haversine(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        var p1 = lat1 * Math.PI / 180;
        var p2 = lat2 * Math.PI / 180;
        var dp = (lat2 - lat1) * Math.PI / 180;
        var dl = (lon2 - lon1) * Math.PI / 180;
        var h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
