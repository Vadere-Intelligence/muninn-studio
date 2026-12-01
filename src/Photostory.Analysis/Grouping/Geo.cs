namespace Photostory.Analysis.Grouping;

public static class Geo
{
    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0088;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>DBSCAN over (lat, lon) with haversine distance. Returns cluster index per point or -1 for noise.</summary>
    public static int[] Dbscan(IReadOnlyList<(double lat, double lon)> points, double epsKm, int minPts)
    {
        var n = points.Count;
        var labels = Enumerable.Repeat(-2, n).ToArray(); // -2 unvisited, -1 noise
        var cluster = 0;
        List<int> Neighbours(int i)
        {
            var res = new List<int>();
            for (var j = 0; j < n; j++)
            {
                if (HaversineKm(points[i].lat, points[i].lon, points[j].lat, points[j].lon) <= epsKm)
                {
                    res.Add(j);
                }
            }

            return res;
        }

        for (var i = 0; i < n; i++)
        {
            if (labels[i] != -2)
            {
                continue;
            }

            var nb = Neighbours(i);
            if (nb.Count < minPts)
            {
                labels[i] = -1;
                continue;
            }

            labels[i] = cluster;
            var queue = new Queue<int>(nb);
            while (queue.Count > 0)
            {
                var q = queue.Dequeue();
                if (labels[q] == -1)
                {
                    labels[q] = cluster;
                }

                if (labels[q] != -2)
                {
                    continue;
                }

                labels[q] = cluster;
                var nb2 = Neighbours(q);
                if (nb2.Count >= minPts)
                {
                    foreach (var x in nb2)
                    {
                        queue.Enqueue(x);
                    }
                }
            }

            cluster++;
        }

        return labels;
    }
}
