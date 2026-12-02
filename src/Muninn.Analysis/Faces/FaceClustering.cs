namespace Muninn.Analysis.Faces;

/// <summary>Average-linkage agglomerative clustering on cosine similarity of unit-norm embeddings.</summary>
public static class FaceClustering
{
    /// <summary>Returns a cluster index (0..k-1) for every embedding. Cluster ids are ordered by size descending.</summary>
    /// <remarks>
    /// Same merges, in the same order, as <see cref="ClusterReference"/> (which scans the whole matrix for every merge, O(n^3)). Here every row
    /// remembers its best partner, so a merge only re-scans the rows whose best partner was one of the two clusters that merged:
    /// a few thousand faces take a second or two instead of minutes. The similarity matrix is filled on all cores.
    /// </remarks>
    public static int[] Cluster(IReadOnlyList<float[]> embeddings, double minSimilarity = 0.40)
    {
        var n = embeddings.Count;
        if (n == 0)
        {
            return Array.Empty<int>();
        }

        var s = new double[n, n];
        Parallel.For(0, n, i =>
        {
            var a = embeddings[i];
            for (var j = i; j < n; j++)
            {
                double d = 0;
                var b = embeddings[j];
                for (var k = 0; k < a.Length; k++)
                {
                    d += a[k] * b[k];
                }

                s[i, j] = d;
                s[j, i] = d;
            }
        });

        var size = Enumerable.Repeat(1, n).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();
        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToArray();
        var bestSim = new double[n];
        var bestJ = new int[n];

        // best partner j > i of row i among the alive clusters: the highest similarity above the threshold, the lowest j on ties (as the full scan finds it)
        void Rescan(int i)
        {
            var best = minSimilarity;
            var bj = -1;
            for (var j = i + 1; j < n; j++)
            {
                if (!alive[j])
                {
                    continue;
                }

                var sim = s[i, j] / ((double)size[i] * size[j]);
                if (sim > best)
                {
                    best = sim;
                    bj = j;
                }
            }

            bestSim[i] = best;
            bestJ[i] = bj;
        }

        Parallel.For(0, n, Rescan);

        while (true)
        {
            // the global best: the first row (lowest i) holding the highest value, exactly the pair the full scan would pick
            var bi = -1;
            var top = minSimilarity;
            for (var i = 0; i < n; i++)
            {
                if (alive[i] && bestJ[i] >= 0 && bestSim[i] > top)
                {
                    top = bestSim[i];
                    bi = i;
                }
            }

            if (bi < 0)
            {
                break;
            }

            var bj = bestJ[bi];
            for (var m = 0; m < n; m++)
            {
                if (m == bi || m == bj)
                {
                    continue;
                }

                s[bi, m] += s[bj, m];
                s[m, bi] = s[bi, m];
            }

            s[bi, bi] = s[bi, bi] + 2 * s[bi, bj] + s[bj, bj];
            size[bi] += size[bj];
            members[bi].AddRange(members[bj]);
            alive[bj] = false;

            Rescan(bi);
            for (var i = 0; i < n; i++)
            {
                if (!alive[i] || i == bi)
                {
                    continue;
                }

                if (bestJ[i] == bj || bestJ[i] == bi)
                {
                    // its partner changed or is gone: look again (a partner that merged only got a different similarity)
                    Rescan(i);
                }
                else if (i < bi)
                {
                    // the merged cluster is a new candidate for the rows before it
                    var sim = s[i, bi] / ((double)size[i] * size[bi]);
                    if (sim > bestSim[i] || (sim == bestSim[i] && bestJ[i] >= 0 && bi < bestJ[i]))
                    {
                        bestSim[i] = sim;
                        bestJ[i] = bi;
                    }
                }
            }
        }

        var order = Enumerable.Range(0, n).Where(i => alive[i]).OrderByDescending(i => size[i]).ToList();
        var labels = new int[n];
        for (var c = 0; c < order.Count; c++)
        {
            foreach (var m in members[order[c]])
            {
                labels[m] = c;
            }
        }

        return labels;
    }

    /// <summary>The original O(n^3) clustering, kept as the reference the tests compare <see cref="Cluster"/> with.</summary>
    public static int[] ClusterReference(IReadOnlyList<float[]> embeddings, double minSimilarity = 0.40)
    {
        var n = embeddings.Count;
        if (n == 0)
        {
            return Array.Empty<int>();
        }

        // S[i,j] = dot(sum_i, sum_j); average linkage similarity between clusters = S[i,j] / (size_i * size_j).
        var s = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = i; j < n; j++)
            {
                double d = 0;
                var a = embeddings[i];
                var b = embeddings[j];
                for (var k = 0; k < a.Length; k++)
                {
                    d += a[k] * b[k];
                }

                s[i, j] = d;
                s[j, i] = d;
            }
        }

        var size = Enumerable.Repeat(1, n).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();
        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToArray();

        while (true)
        {
            double best = minSimilarity;
            int bi = -1;
            int bj = -1;
            for (var i = 0; i < n; i++)
            {
                if (!alive[i])
                {
                    continue;
                }

                for (var j = i + 1; j < n; j++)
                {
                    if (!alive[j])
                    {
                        continue;
                    }

                    var sim = s[i, j] / ((double)size[i] * size[j]);
                    if (sim > best)
                    {
                        best = sim;
                        bi = i;
                        bj = j;
                    }
                }
            }

            if (bi < 0)
            {
                break;
            }

            // merge bj into bi
            for (var m = 0; m < n; m++)
            {
                if (m == bi || m == bj)
                {
                    continue;
                }

                s[bi, m] += s[bj, m];
                s[m, bi] = s[bi, m];
            }

            s[bi, bi] = s[bi, bi] + 2 * s[bi, bj] + s[bj, bj];
            size[bi] += size[bj];
            members[bi].AddRange(members[bj]);
            alive[bj] = false;
        }

        var order = Enumerable.Range(0, n).Where(i => alive[i]).OrderByDescending(i => size[i]).ToList();
        var labels = new int[n];
        for (var c = 0; c < order.Count; c++)
        {
            foreach (var m in members[order[c]])
            {
                labels[m] = c;
            }
        }

        return labels;
    }
}
