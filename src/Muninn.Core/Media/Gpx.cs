using System.Globalization;
using System.Xml.Linq;
using Muninn.Core.Localization;

namespace Muninn.Core.Media;

/// <summary>One point of a GPS track: position and, when the file has it, the time it was recorded.</summary>
public readonly record struct GpxPoint(double Lat, double Lon, DateTimeOffset? Time);

/// <summary>A GPS track (hiking, driving) read from a GPX file. All maths stay on this machine.</summary>
public sealed record GpxTrack(string? Name, IReadOnlyList<GpxPoint> Points)
{
    /// <summary>True when most points carry a time (photos can be placed on the track by their capture time).</summary>
    public bool HasTimes => Points.Count > 1 && Points.Count(p => p.Time.HasValue) * 10 >= Points.Count * 8;

    public double LengthKm
    {
        get
        {
            var km = 0.0;
            for (var i = 1; i < Points.Count; i++)
            {
                km += Gpx.DistanceKm(Points[i - 1].Lat, Points[i - 1].Lon, Points[i].Lat, Points[i].Lon);
            }

            return km;
        }
    }
}

/// <summary>Reading GPX files, simplifying tracks (Douglas-Peucker) and placing photos on a track by time.</summary>
public static class Gpx
{
    /// <summary>The most points a track keeps when it is stored in the project (the map draws them all; more would only grow the file).</summary>
    public const int MaxStoredPoints = 400;

    /// <summary>A photo is placed on the track by time only when it was taken within this long of the track's span.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromMinutes(20);

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0088;
        var p1 = lat1 * Math.PI / 180;
        var p2 = lat2 * Math.PI / 180;
        var dp = p2 - p1;
        var dl = (lon2 - lon1) * Math.PI / 180;
        var a = (Math.Sin(dp / 2) * Math.Sin(dp / 2)) + (Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2));
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>
    /// Reads the points of a GPX document: every track segment in order (several tracks become one), or the route points when there is no track.
    /// Points without valid coordinates are skipped. Throws <see cref="InvalidDataException"/> when the text is not GPX or has no usable point.
    /// </summary>
    public static GpxTrack Parse(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new InvalidDataException(Loc.T("core.gpx.invalid", ("detail", ex.Message)), ex);
        }

        var root = doc.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "gpx", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(Loc.T("core.gpx.notGpx"));
        }

        var name = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "trk")?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim();
        var raw = root.Descendants().Where(e => e.Name.LocalName == "trkpt").ToList();
        if (raw.Count == 0)
        {
            raw = root.Descendants().Where(e => e.Name.LocalName == "rtept").ToList();
        }

        var points = new List<GpxPoint>();
        foreach (var e in raw)
        {
            if (!double.TryParse((string?)e.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                || !double.TryParse((string?)e.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                || lat is < -90 or > 90 || lon is < -180 or > 180)
            {
                continue;
            }

            DateTimeOffset? time = null;
            var text = e.Elements().FirstOrDefault(x => x.Name.LocalName == "time")?.Value;
            if (text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                time = parsed;
            }

            points.Add(new GpxPoint(lat, lon, time));
        }

        if (points.Count < 2)
        {
            throw new InvalidDataException(Loc.T("core.gpx.noRoute"));
        }

        return new GpxTrack(string.IsNullOrWhiteSpace(name) ? null : name, points);
    }

    /// <summary>Distance in metres from a point to the segment a-b (flat approximation, good for the short segments of a track).</summary>
    private static double SegmentDistanceMeters(GpxPoint p, GpxPoint a, GpxPoint b)
    {
        var k = Math.Cos(p.Lat * Math.PI / 180);
        const double M = 111320.0;
        var ax = a.Lon * k * M;
        var ay = a.Lat * M;
        var bx = b.Lon * k * M;
        var by = b.Lat * M;
        var px = p.Lon * k * M;
        var py = p.Lat * M;
        var dx = bx - ax;
        var dy = by - ay;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 <= 1e-9 ? 0 : Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / len2, 0, 1);
        var cx = ax + (t * dx);
        var cy = ay + (t * dy);
        return Math.Sqrt(((px - cx) * (px - cx)) + ((py - cy) * (py - cy)));
    }

    /// <summary>Douglas-Peucker: keeps the points that stray more than <paramref name="toleranceMeters"/> from the line between the kept ones. Iterative, so a long track cannot overflow the stack.</summary>
    public static List<GpxPoint> Simplify(IReadOnlyList<GpxPoint> points, double toleranceMeters)
    {
        if (points.Count <= 2)
        {
            return points.ToList();
        }

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        var stack = new Stack<(int From, int To)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            var worst = -1.0;
            var index = -1;
            for (var i = from + 1; i < to; i++)
            {
                var d = SegmentDistanceMeters(points[i], points[from], points[to]);
                if (d > worst)
                {
                    worst = d;
                    index = i;
                }
            }

            if (index >= 0 && worst > toleranceMeters)
            {
                keep[index] = true;
                stack.Push((from, index));
                stack.Push((index, to));
            }
        }

        var result = new List<GpxPoint>();
        for (var i = 0; i < points.Count; i++)
        {
            if (keep[i])
            {
                result.Add(points[i]);
            }
        }

        return result;
    }

    /// <summary>Simplifies with the smallest tolerance that leaves at most <paramref name="maxPoints"/> points.</summary>
    public static List<GpxPoint> SimplifyTo(IReadOnlyList<GpxPoint> points, int maxPoints = MaxStoredPoints)
    {
        if (points.Count <= maxPoints)
        {
            return points.ToList();
        }

        var low = 0.5;
        var high = 50000.0;
        var best = Simplify(points, high);
        for (var i = 0; i < 24; i++)
        {
            var mid = (low + high) / 2;
            var attempt = Simplify(points, mid);
            if (attempt.Count > maxPoints)
            {
                low = mid;
            }
            else
            {
                high = mid;
                best = attempt;
            }
        }

        return best;
    }

    /// <summary>
    /// Where the track was at <paramref name="time"/>, interpolated between its two nearest timed points. Null when the track has no times or the time
    /// is more than <see cref="Slack"/> outside its span (the photo was not taken on this walk).
    /// </summary>
    public static (double Lat, double Lon)? PositionAt(IReadOnlyList<GpxPoint> points, DateTimeOffset time)
    {
        var timed = points.Where(p => p.Time.HasValue).ToList();
        if (timed.Count < 2)
        {
            return null;
        }

        var first = timed[0].Time!.Value;
        var last = timed[^1].Time!.Value;
        if (time < first - Slack || time > last + Slack)
        {
            return null;
        }

        if (time <= first)
        {
            return (timed[0].Lat, timed[0].Lon);
        }

        if (time >= last)
        {
            return (timed[^1].Lat, timed[^1].Lon);
        }

        var lo = 0;
        var hi = timed.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (timed[mid].Time!.Value <= time)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var a = timed[lo];
        var b = timed[hi];
        var span = (b.Time!.Value - a.Time!.Value).TotalSeconds;
        var k = span <= 0 ? 0 : (time - a.Time!.Value).TotalSeconds / span;
        return (a.Lat + ((b.Lat - a.Lat) * k), a.Lon + ((b.Lon - a.Lon) * k));
    }

    /// <summary>Index of the track point nearest to a position.</summary>
    public static int NearestIndex(IReadOnlyList<(double Lat, double Lon)> points, double lat, double lon)
    {
        var best = 0;
        var bestKm = double.MaxValue;
        for (var i = 0; i < points.Count; i++)
        {
            var d = DistanceKm(lat, lon, points[i].Lat, points[i].Lon);
            if (d < bestKm)
            {
                bestKm = d;
                best = i;
            }
        }

        return best;
    }

    /// <summary>The track as the compact <c>[lat, lon]</c> or <c>[lat, lon, unixSeconds]</c> points the project stores (5 decimals, about a metre).</summary>
    public static List<double[]> ToPairs(IReadOnlyList<GpxPoint> points)
    {
        return points.Select(p => p.Time.HasValue
            ? new[] { Math.Round(p.Lat, 5), Math.Round(p.Lon, 5), p.Time.Value.ToUnixTimeSeconds() }
            : new[] { Math.Round(p.Lat, 5), Math.Round(p.Lon, 5) }).ToList();
    }

    /// <summary>
    /// The track with its times (UTC in GPX) moved to Muninn's capture clock, the wall clock clips are dated with (see <see cref="CaptureClock"/>):
    /// each point gets this machine's time zone at its own date, or <paramref name="zone"/>. Compare clip times only with these.
    /// </summary>
    public static List<GpxPoint> OnCaptureClock(IReadOnlyList<GpxPoint> points, TimeZoneInfo? zone = null)
    {
        return points.Select(p => p.Time is { } t ? p with { Time = CaptureClock.FromUtc(t, null, zone) } : p).ToList();
    }

    /// <summary>The stored points back as track points (a missing time stays missing).</summary>
    public static List<GpxPoint> FromPairs(IReadOnlyList<double[]> pairs)
    {
        return pairs.Where(p => p.Length >= 2).Select(p => new GpxPoint(p[0], p[1], p.Length >= 3 ? DateTimeOffset.FromUnixTimeSeconds((long)p[2]) : null)).ToList();
    }
}
