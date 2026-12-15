using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>
/// Plans the animated travel map: turns the GPS places of the clips into an ordered list of stops, decides whether the film deserves a map
/// (at least two distinct places more than <see cref="FarKm"/> apart) and adds or refreshes the automatic map clip. Pure and deterministic.
/// </summary>
public static class MapPlanner
{
    /// <summary>Places closer than this are the same place; a map is only suggested when two stops are further apart than this.</summary>
    public const double FarKm = 30;

    /// <summary>Photos closer than this to the current stop belong to it.</summary>
    public const double StopRadiusKm = 12;

    public const int MaxStops = 10;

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

    private sealed record Geo(Clip Clip, int Index, double Lat, double Lon);

    /// <summary>
    /// The places of the clips in travel order. Clips are ordered by capture time when most of them have one (so a film sorted another way still
    /// draws the real route), otherwise in film order. Consecutive photos within <see cref="StopRadiusKm"/> make one stop; coming back later to
    /// a place makes a new stop, so the route can return. Too many stops are merged by widening the radius.
    /// </summary>
    public static List<MapStop> Stops(IEnumerable<Clip> clips)
    {
        var all = clips.Select((c, i) => (c, i)).Where(x => x.c.Kind != ClipKind.Map).ToList();

        // Photos from another time that are also far from the rest (an old picture with a GPS tag) are not part of the route.
        var far = TripOutliers.ByDateAndPlace(all.Select(x => (x.c.TakenAt, x.c.Place?.Lat, x.c.Place?.Lon)).ToList());
        var geo = all
            .Where((x, k) => !far[k] && x.c.Place is { Lat: not null, Lon: not null })
            .Select(x => new Geo(x.c, x.i, x.c.Place!.Lat!.Value, x.c.Place.Lon!.Value))
            .ToList();
        if (geo.Count == 0)
        {
            return new List<MapStop>();
        }

        if (geo.Count(g => g.Clip.TakenAt.HasValue) * 10 >= geo.Count * 8)
        {
            geo = geo.OrderBy(g => g.Clip.TakenAt ?? DateTimeOffset.MaxValue).ThenBy(g => g.Index).ToList();
        }

        var radius = StopRadiusKm;
        List<MapStop> stops;
        do
        {
            stops = Cluster(geo, radius);
            radius *= 1.7;
        }
        while (stops.Count > MaxStops && radius < 4000);
        return stops;
    }

    private static List<MapStop> Cluster(List<Geo> geo, double radiusKm)
    {
        var groups = new List<List<Geo>>();
        foreach (var g in geo)
        {
            if (groups.Count > 0)
            {
                var last = groups[^1];
                var (cLat, cLon) = Centre(last);
                if (DistanceKm(cLat, cLon, g.Lat, g.Lon) <= radiusKm)
                {
                    last.Add(g);
                    continue;
                }
            }

            groups.Add(new List<Geo> { g });
        }

        // A stop that lies within the radius of the one before it (after the centres moved) is the same stop.
        var merged = new List<List<Geo>>();
        foreach (var group in groups)
        {
            if (merged.Count > 0)
            {
                var (aLat, aLon) = Centre(merged[^1]);
                var (bLat, bLon) = Centre(group);
                if (DistanceKm(aLat, aLon, bLat, bLon) <= radiusKm)
                {
                    merged[^1].AddRange(group);
                    continue;
                }
            }

            merged.Add(group);
        }

        var stops = new List<MapStop>();
        for (var i = 0; i < merged.Count; i++)
        {
            var (lat, lon) = Centre(merged[i]);
            stops.Add(new MapStop { Id = $"s{i + 1}", Label = Label(merged[i]), Lat = Math.Round(lat, 4), Lon = Math.Round(lon, 4), Photos = merged[i].Count });
        }

        return stops;
    }

    private static (double Lat, double Lon) Centre(List<Geo> group)
    {
        return (group.Average(g => g.Lat), group.Average(g => g.Lon));
    }

    /// <summary>Name of the stop: the most frequent town of its photos (ties go to the first).</summary>
    private static string Label(List<Geo> group)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var g in group)
        {
            var name = g.Clip.Place!.Name;
            if (!counts.ContainsKey(name))
            {
                order.Add(name);
            }

            counts[name] = counts.GetValueOrDefault(name) + 1;
        }

        return order.OrderByDescending(n => counts[n]).ThenBy(n => order.IndexOf(n)).First();
    }

    /// <summary>The largest distance between any two stops, in km.</summary>
    public static double Spread(IReadOnlyList<MapStop> stops)
    {
        var max = 0.0;
        for (var i = 0; i < stops.Count; i++)
        {
            for (var j = i + 1; j < stops.Count; j++)
            {
                max = Math.Max(max, DistanceKm(stops[i].Lat, stops[i].Lon, stops[j].Lat, stops[j].Lon));
            }
        }

        return max;
    }

    /// <summary>A map for the film, or null when it has fewer than two distinct places or they are all within <see cref="FarKm"/> of each other.</summary>
    public static MapSpec? Suggest(Film film)
    {
        var stops = Stops(film.Tracks.Visual);
        if (stops.Count < 2 || Spread(stops) <= FarKm)
        {
            return null;
        }

        return new MapSpec { Stops = stops, Style = film.Map.Style, Transport = film.Map.Transport, Online = film.Map.OnlineTiles, Auto = true, Color = film.Map.Color, Track = film.Map.Track, Vehicles = DefaultVehicles(stops, film.Map.Transport) };
    }

    /// <summary>A leg longer than this is flown by default (a car does not do 800 km in a film's worth of map).</summary>
    public const double FlightKm = 800;

    /// <summary>
    /// Default vehicle of each leg: a plane when the leg is longer than <see cref="FlightKm"/> or crosses the sea (different continent or a known island
    /// such as the Balearics or the Canaries), else the film's own transport. Only when the film's transport is the default car; a vehicle chosen on purpose
    /// is kept. Null when no leg needs a plane.
    /// </summary>
    public static List<string?>? DefaultVehicles(IReadOnlyList<MapStop> stops, string transport)
    {
        if (transport != MapTransports.Car || stops.Count < 2)
        {
            return null;
        }

        var vehicles = new List<string?>();
        var any = false;
        for (var i = 0; i < stops.Count - 1; i++)
        {
            var a = stops[i];
            var b = stops[i + 1];
            var fly = DistanceKm(a.Lat, a.Lon, b.Lat, b.Lon) > FlightKm || CrossesSea(a.Lat, a.Lon, b.Lat, b.Lon);
            vehicles.Add(fly ? MapTransports.Plane : null);
            any |= fly;
        }

        return any ? vehicles : null;
    }

    /// <summary>Two points that are in different land masses (continent, or a big island such as Mallorca, Tenerife, Sardinia or Great Britain). A cheap map of boxes, not geography.</summary>
    public static bool CrossesSea(double latA, double lonA, double latB, double lonB)
    {
        var a = LandMass(latA, lonA);
        var b = LandMass(latB, lonB);
        return a is not null && b is not null && a != b;
    }

    private static string? LandMass(double lat, double lon)
    {
        bool In(double latMin, double latMax, double lonMin, double lonMax)
        {
            return lat >= latMin && lat <= latMax && lon >= lonMin && lon <= lonMax;
        }

        if (In(38.5, 40.2, 1.1, 4.5))
        {
            return "balearics";
        }

        if (In(27.4, 29.6, -18.4, -13.2))
        {
            return "canaries";
        }

        if (In(38.8, 41.3, 8.1, 9.9))
        {
            return "sardinia";
        }

        if (In(41.3, 43.1, 8.5, 9.6))
        {
            return "corsica";
        }

        if (In(36.6, 38.4, 12.3, 15.7))
        {
            return "sicily";
        }

        if (In(50.1, 61, -10.8, 1.7))
        {
            return "britain";
        }

        if (In(63, 67, -25, -13))
        {
            return "iceland";
        }

        if (In(18.5, 22.5, -161, -154))
        {
            return "hawaii";
        }

        if (In(-56, 13, -82, -34) && !(lon < -77 && lat > 2))
        {
            return "south america";
        }

        if (In(7, 84, -170, -50))
        {
            return "north america";
        }

        if (In(35.95, 72, -25, 45))
        {
            return "europe";
        }

        if (In(-36, 35.95, -20, 52))
        {
            return "africa";
        }

        if (In(-50, -10, 112, 180))
        {
            return "oceania";
        }

        if (In(-11, 80, 45, 180))
        {
            return "asia";
        }

        return null;
    }

    /// <summary>Seconds the map plays: a short run-in, about two seconds per leg and a short hold at the end.</summary>
    public static double MapSeconds(int stops)
    {
        return Math.Clamp(Math.Round(3.2 + (1.7 * Math.Max(1, stops - 1)), 1), 6, 14);
    }

    public static Clip NewMapClip(string id, MapSpec spec, double? seconds = null)
    {
        return new Clip
        {
            Id = id,
            Kind = ClipKind.Map,
            Source = string.Empty,
            Duration = Director.Round(seconds ?? MapSeconds(spec.Stops.Count)),
            DurationLocked = true,
            Fit = FitMode.Cover,
            Map = spec,
            Why = new List<string> { Loc.T("core.map.tripMap") },
        };
    }

    public static Project Refresh(Project project)
    {
        return project with { Films = project.Films.Select(Refresh).ToList() };
    }

    /// <summary>
    /// Applies <see cref="Film.Map"/>: with mode <c>auto</c> the film gets (or keeps up to date) one automatic map at its start when it has places
    /// far apart; with <c>off</c> the automatic map goes away. Maps the user added or edited by hand are never touched.
    /// </summary>
    public static Film Refresh(Film film)
    {
        var changed = RefreshClips(film);
        return ReferenceEquals(changed, film) ? film : FollowChapters(film, changed);
    }

    /// <summary>
    /// Chapters are placed in seconds. When a map is added or removed the clips after it move, so every chapter is moved to where its first clip now is
    /// (the chapter at the very start stays there).
    /// </summary>
    private static Film FollowChapters(Film before, Film after)
    {
        if (before.Chapters.Count == 0 || before.Tracks.Visual.Count == 0)
        {
            return after;
        }

        var oldStarts = TimelineResolver.ClipStarts(before);
        var newStarts = TimelineResolver.ClipStarts(after);
        var chapters = new List<Chapter>();
        foreach (var chapter in before.Chapters)
        {
            if (chapter.Time <= 0.01)
            {
                chapters.Add(chapter);
                continue;
            }

            var index = 0;
            for (var i = 0; i < oldStarts.Length; i++)
            {
                if (oldStarts[i] <= chapter.Time + 0.01)
                {
                    index = i;
                }
            }

            var id = before.Tracks.Visual[index].Id;
            var now = after.Tracks.Visual.FindIndex(c => c.Id == id);
            chapters.Add(now < 0 ? chapter : chapter with { Time = Director.Round(newStarts[now]) });
        }

        return after with { Chapters = chapters };
    }

    private static Film RefreshClips(Film film)
    {
        var clips = film.Tracks.Visual.ToList();
        var autoIndex = clips.FindIndex(c => c.Kind == ClipKind.Map && c.Map is { Auto: true });
        var suggestion = film.Map.Mode == "auto" ? Suggest(film) : null;
        if (suggestion is null)
        {
            if (autoIndex < 0 || clips.Count <= 1)
            {
                return film;
            }

            clips.RemoveAt(autoIndex);
            return film with { Tracks = film.Tracks with { Visual = clips } };
        }

        if (autoIndex >= 0)
        {
            var old = clips[autoIndex];
            var spec = old.Map! with { Stops = suggestion.Stops, Vehicles = old.Map.Stops.Count == suggestion.Stops.Count && old.Map.Vehicles is not null ? old.Map.Vehicles : suggestion.Vehicles, Style = film.Map.Style, Transport = film.Map.Transport, Online = film.Map.OnlineTiles, Color = film.Map.Color, Track = film.Map.Track };
            var seconds = old.DurationLocked && Math.Abs(old.Duration - MapSeconds(old.Map!.Stops.Count)) > 0.01 ? old.Duration : MapSeconds(spec.Stops.Count);
            clips[autoIndex] = old with { Map = spec, Duration = Director.Round(seconds) };
            return film with { Tracks = film.Tracks with { Visual = clips } };
        }

        if (clips.Any(c => c.Kind == ClipKind.Map))
        {
            return film;
        }

        clips.Insert(0, NewMapClip(ProjectEditor.NextClipId(ProjectEditor.IdsInUse(film).Concat(clips.Select(c => c.Id))), suggestion));
        return film with { Tracks = film.Tracks with { Visual = clips } };
    }
}
