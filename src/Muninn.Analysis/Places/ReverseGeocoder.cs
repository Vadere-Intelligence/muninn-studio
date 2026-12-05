using System.Globalization;
using Muninn.Analysis.Grouping;

namespace Muninn.Analysis.Places;

/// <summary>A populated place found for a coordinate.</summary>
public sealed record GeoPlace(string Name, string? Region, string CountryCode, string? Country, double DistanceKm);

/// <summary>
/// Offline reverse geocoder over the GeoNames <c>cities1000</c> dump (CC-BY 4.0, https://www.geonames.org). Nothing leaves the machine.
/// Cities are bucketed in a lat/lon grid; a query looks at the buckets around the point and takes the nearest populated place,
/// unless a clearly bigger town is almost as close (a photo taken in the centre of a city must not resolve to a suburb).
/// </summary>
public sealed class ReverseGeocoder
{
    public const string DirectoryEnv = "MUNINN_GEONAMES";
    private const double CellDegrees = 0.25;

    private readonly Dictionary<(int, int), List<City>> _grid = new();
    private readonly Dictionary<string, string> _admin1;
    private readonly Dictionary<string, string> _countries;

    private sealed record City(string Name, double Lat, double Lon, string Country, string Admin1, int Population);

    private ReverseGeocoder(IEnumerable<string> cityLines, IEnumerable<string> admin1Lines, IEnumerable<string> countryLines)
    {
        _admin1 = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in admin1Lines)
        {
            var f = line.Split('\t');
            if (f.Length >= 2)
            {
                _admin1[f[0]] = f[1];
            }
        }

        _countries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in countryLines)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var f = line.Split('\t');
            if (f.Length > 4)
            {
                _countries[f[0]] = f[4];
            }
        }

        foreach (var line in cityLines)
        {
            var f = line.Split('\t');
            if (f.Length < 15 || f[6] != "P" || f[7] == "PPLX")
            {
                continue; // PPLX = a section of a populated place (neighbourhood)
            }

            if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
            {
                continue;
            }

            _ = int.TryParse(f[14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var population);
            var city = new City(f[1], lat, lon, f[8], f[8] + "." + f[10], population);
            var key = Cell(lat, lon);
            if (!_grid.TryGetValue(key, out var list))
            {
                list = new List<City>();
                _grid[key] = list;
            }

            list.Add(city);
        }
    }

    public int Count => _grid.Values.Sum(l => l.Count);

    /// <summary>Folder with the GeoNames files: <c>MUNINN_GEONAMES</c>, <c>$MUNINN_TOOLS/geonames</c>, or <c>~/projects/photostory-tools/geonames</c>.</summary>
    public static string DataDirectory()
    {
        var env = (Environment.GetEnvironmentVariable(DirectoryEnv) ?? Environment.GetEnvironmentVariable(DirectoryEnv.Replace("MUNINN_", "PHOTOSTORY_")));
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        var tools = Environment.GetEnvironmentVariable("MUNINN_TOOLS");
        if (!string.IsNullOrWhiteSpace(tools))
        {
            return Path.Combine(tools, "geonames");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(home, ".local", "share", "photostory", "geonames"),
            Path.Combine(home, "projects", "photostory-tools", "geonames"),
        };
        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }

    /// <summary>Loads the dump from <paramref name="directory"/> (default: <see cref="DataDirectory"/>). Null when cities1000.txt is missing.</summary>
    public static ReverseGeocoder? TryLoad(string? directory = null)
    {
        var dir = directory ?? DataDirectory();
        var cities = Path.Combine(dir, "cities1000.txt");
        if (!File.Exists(cities))
        {
            return null;
        }

        var admin1 = Path.Combine(dir, "admin1CodesASCII.txt");
        var countries = Path.Combine(dir, "countryInfo.txt");
        return new ReverseGeocoder(
            File.ReadLines(cities),
            File.Exists(admin1) ? File.ReadLines(admin1) : Array.Empty<string>(),
            File.Exists(countries) ? File.ReadLines(countries) : Array.Empty<string>());
    }

    /// <summary>Builds a geocoder from dump lines (tests).</summary>
    public static ReverseGeocoder FromLines(IEnumerable<string> cityLines, IEnumerable<string>? admin1Lines = null, IEnumerable<string>? countryLines = null)
    {
        return new ReverseGeocoder(cityLines, admin1Lines ?? Array.Empty<string>(), countryLines ?? Array.Empty<string>());
    }

    /// <summary>Nearest populated place within <paramref name="maxKm"/>, or null.</summary>
    public GeoPlace? Find(double lat, double lon, double maxKm = 25)
    {
        if (double.IsNaN(lat) || double.IsNaN(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
        {
            return null;
        }

        var dLat = maxKm / 111.0;
        var dLon = maxKm / (111.0 * Math.Max(0.05, Math.Cos(lat * Math.PI / 180)));
        var candidates = new List<(City City, double Km)>();
        var latFrom = (int)Math.Floor((lat - dLat) / CellDegrees);
        var latTo = (int)Math.Floor((lat + dLat) / CellDegrees);
        var lonFrom = (int)Math.Floor((lon - dLon) / CellDegrees);
        var lonTo = (int)Math.Floor((lon + dLon) / CellDegrees);
        var lonCells = (int)Math.Round(360 / CellDegrees);
        for (var la = latFrom; la <= latTo; la++)
        {
            for (var lo = lonFrom; lo <= lonTo; lo++)
            {
                var wrapped = ((lo % lonCells) + lonCells) % lonCells;
                var key = (la, wrapped > lonCells / 2 ? wrapped - lonCells : wrapped);
                if (!_grid.TryGetValue(key, out var list))
                {
                    continue;
                }

                foreach (var c in list)
                {
                    var km = Geo.HaversineKm(lat, lon, c.Lat, c.Lon);
                    if (km <= maxKm)
                    {
                        candidates.Add((c, km));
                    }
                }
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var nearest = candidates.OrderBy(c => c.Km).ThenByDescending(c => c.City.Population).ThenBy(c => c.City.Name, StringComparer.Ordinal).First();
        var best = nearest;
        // A much bigger town within a few km is the better name for the picture (city centre vs. suburb).
        foreach (var c in candidates)
        {
            if (c.Km <= 6 && c.City.Population >= 5 * Math.Max(1, best.City.Population) && c.City.Population > 20000)
            {
                best = c;
            }
        }

        var region = _admin1.GetValueOrDefault(best.City.Admin1);
        return new GeoPlace(best.City.Name, region, best.City.Country, _countries.GetValueOrDefault(best.City.Country), Math.Round(best.Km, 1));
    }

    private static (int, int) Cell(double lat, double lon)
    {
        var lo = (int)Math.Floor(lon / CellDegrees);
        var lonCells = (int)Math.Round(360 / CellDegrees);
        var wrapped = ((lo % lonCells) + lonCells) % lonCells;
        return ((int)Math.Floor(lat / CellDegrees), wrapped > lonCells / 2 ? wrapped - lonCells : wrapped);
    }
}
