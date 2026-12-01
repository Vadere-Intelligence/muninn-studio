namespace Photostory.Analysis.Faces;

/// <summary>Average-linkage agglomerative clustering on cosine similarity of unit-norm embeddings.</summary>
public static class FaceClustering
{
    /// <summary>Returns a cluster index (0..k-1) for every embedding. Cluster ids are ordered by size descending.</summary>
    public static int[] Cluster(IReadOnlyList<float[]> embeddings, double minSimilarity = 0.40)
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
