using System.Text.Json;
using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>
/// The offline land outlines for the map style: <c>renderer/geo/land.json</c> (Natural Earth, public domain; the same data the film's travel map uses).
/// Never downloads anything. Each polygon is [closed, minX, minY, maxX, maxY, x0, y0, dx1, dy1, ...] in quantised units; two levels of detail.
/// </summary>
public sealed class CoverGeo
{
    public sealed record Polygon(double MinLon, double MinLat, double MaxLon, double MaxLat, double[] Points);

    private readonly Polygon[][] _lods;

    private CoverGeo(Polygon[][] lods)
    {
        _lods = lods;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, CoverGeo?> Loaded = new(StringComparer.Ordinal);

    /// <summary>Finds the data folder: the given one, <c>MUNINN_GEO_DIR</c>, or <c>renderer/geo</c> up from the program or the working folder.</summary>
    public static string? FindDirectory(string? given = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(given))
        {
            candidates.Add(given);
        }

        var env = Environment.GetEnvironmentVariable("MUNINN_GEO_DIR");
        if (!string.IsNullOrWhiteSpace(env))
        {
            candidates.Add(env);
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; i < 9 && dir is not null; i++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "renderer", "geo"));
                candidates.Add(Path.Combine(dir.FullName, "geo"));
                candidates.Add(Path.Combine(dir.FullName, "resources", "renderer", "geo"));
            }
        }

        return candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "land.json")));
    }

    public static CoverGeo? Load(string? directory)
    {
        var dir = FindDirectory(directory);
        if (dir is null)
        {
            return null;
        }

        lock (Gate)
        {
            if (Loaded.TryGetValue(dir, out var cached))
            {
                return cached;
            }

            CoverGeo? geo = null;
            try
            {
                using var stream = File.OpenRead(Path.Combine(dir, "land.json"));
                using var doc = JsonDocument.Parse(stream);
                var q = doc.RootElement.GetProperty("q").EnumerateArray().Select(e => e.GetDouble()).ToArray();
                var lods = new List<Polygon[]>();
                var li = 0;
                foreach (var lod in doc.RootElement.GetProperty("lods").EnumerateArray())
                {
                    var step = q[Math.Min(li, q.Length - 1)];
                    var polygons = new List<Polygon>();
                    foreach (var raw in lod.EnumerateArray())
                    {
                        var v = raw.EnumerateArray().Select(e => e.GetDouble()).ToArray();
                        var n = (v.Length - 5) / 2;
                        if (n < 2)
                        {
                            continue;
                        }

                        var pts = new double[n * 2];
                        var x = v[5];
                        var y = v[6];
                        pts[0] = x * step;
                        pts[1] = y * step;
                        for (var i = 1; i < n; i++)
                        {
                            x += v[5 + (i * 2)];
                            y += v[6 + (i * 2)];
                            pts[i * 2] = x * step;
                            pts[(i * 2) + 1] = y * step;
                        }

                        polygons.Add(new Polygon(v[1] * step, v[2] * step, v[3] * step, v[4] * step, pts));
                    }

                    lods.Add(polygons.ToArray());
                    li++;
                }

                geo = new CoverGeo(lods.ToArray());
            }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                geo = null;
            }

            Loaded[dir] = geo;
            return geo;
        }
    }

    /// <summary>The land inside a box of degrees, as paths in the box's own metres-free plane: lon -> x, lat -> y (not flipped), at the level of detail that suits the span.</summary>
    public SKPath Land(double minLon, double minLat, double maxLon, double maxLat)
    {
        var span = Math.Max(maxLon - minLon, maxLat - minLat);
        var polygons = _lods[span > 45 || _lods.Length == 1 ? 0 : 1];
        var path = new SKPath();
        foreach (var p in polygons)
        {
            if (p.MaxLon < minLon || p.MinLon > maxLon || p.MaxLat < minLat || p.MinLat > maxLat)
            {
                continue;
            }

            path.MoveTo((float)p.Points[0], (float)p.Points[1]);
            for (var i = 1; i < p.Points.Length / 2; i++)
            {
                path.LineTo((float)p.Points[i * 2], (float)p.Points[(i * 2) + 1]);
            }

            path.Close();
        }

        return path;
    }
}
