using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class TripOutlierTests
{
    private static Clip Photo(string id, string town, double lat, double lon, string taken)
    {
        return new Clip
        {
            Id = id,
            Kind = ClipKind.Photo,
            Source = $"/p/{id}.jpg",
            Duration = 3,
            Place = new ClipPlace(town, null, "ES", lat, lon),
            TakenAt = DateTimeOffset.Parse(taken, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Ten photos of a trip in Spain in August 2026 and one from 2011 taken in Maracaibo.</summary>
    private static List<Clip> TripWithOldPhoto()
    {
        var clips = new List<Clip>();
        for (var i = 0; i < 5; i++)
        {
            clips.Add(Photo($"g{i}", "Gijón", 43.5322, -5.6611, $"2026-08-1{i}T10:00:00Z"));
        }

        for (var i = 0; i < 5; i++)
        {
            clips.Add(Photo($"b{i}", "Barcelona", 41.3874, 2.1686, $"2026-08-1{i + 5}T10:00:00Z"));
        }

        clips.Insert(0, Photo("old", "Maracaibo", 10.6427, -71.6125, "2011-03-02T10:00:00Z"));
        return clips;
    }

    [Fact]
    public void AnOldFarPhotoIsNotAStopOfTheRoute()
    {
        var stops = MapPlanner.Stops(TripWithOldPhoto());
        Assert.Equal(new[] { "Gijón", "Barcelona" }, stops.Select(s => s.Label).ToArray());
    }

    [Fact]
    public void AnOldPhotoDoesNotStretchTheYearRange()
    {
        var clips = TripWithOldPhoto();
        var late = TripOutliers.ByDate(clips.Select(c => c.TakenAt).ToList());
        Assert.Equal(1, late.Count(l => l));
        Assert.True(late[0]);
    }

    [Fact]
    public void ATripThatReallySpansYearsHasNoOutliers()
    {
        var times = Enumerable.Range(0, 12).Select(i => (DateTimeOffset?)new DateTimeOffset(2010 + i, 6, 1, 0, 0, 0, TimeSpan.Zero)).ToList();
        Assert.DoesNotContain(true, TripOutliers.ByDate(times));
    }

    [Fact]
    public void AnOldPhotoTakenNearTheTripIsKeptAsAStop()
    {
        var clips = TripWithOldPhoto();
        clips[0] = Photo("old", "Gijón", 43.54, -5.66, "2011-03-02T10:00:00Z");
        var far = TripOutliers.ByDateAndPlace(clips.Select(c => (c.TakenAt, c.Place?.Lat, c.Place?.Lon)).ToList());
        Assert.DoesNotContain(true, far);
    }

    [Fact]
    public void LongLegsAndSeaCrossingsAreFlown()
    {
        MapStop Stop(string name, double lat, double lon)
        {
            return new MapStop { Id = name, Label = name, Lat = lat, Lon = lon };
        }

        var stops = new List<MapStop>
        {
            Stop("Gijón", 43.5322, -5.6611),
            Stop("Madrid", 40.4168, -3.7038),
            Stop("Palma", 39.5696, 2.6502),
            Stop("Barcelona", 41.3874, 2.1686),
            Stop("Maracaibo", 10.6427, -71.6125),
        };
        var vehicles = MapPlanner.DefaultVehicles(stops, MapTransports.Car);
        Assert.NotNull(vehicles);
        Assert.Equal(new string?[] { null, MapTransports.Plane, MapTransports.Plane, MapTransports.Plane }, vehicles!.ToArray());
        Assert.Null(MapPlanner.DefaultVehicles(stops, MapTransports.Walk));
        Assert.Null(MapPlanner.DefaultVehicles(stops.Take(2).ToList(), MapTransports.Car));
    }

    [Fact]
    public void SuggestedMapUsesThePlaneForTheLongLeg()
    {
        var film = new Film
        {
            Id = "f",
            Name = "f",
            Tracks = new FilmTracks { Visual = new List<Clip> { Photo("a", "Maracaibo", 10.6427, -71.6125, "2026-08-10T10:00:00Z"), Photo("b", "Gijón", 43.5322, -5.6611, "2026-08-11T10:00:00Z") } },
            Chapters = new List<Chapter> { new("Uno", 0) },
        };
        var spec = MapPlanner.Suggest(film);
        Assert.NotNull(spec);
        Assert.Equal(MapTransports.Plane, spec!.VehicleOf(0));
    }

    [Fact]
    public void UndatedAndUnlocatedPhotosDoNotHideAnOldFarPhoto()
    {
        // 16 located photos of the trip, an old one in Maracaibo, one in Derry three months before, and three pictures of people without GPS (one dated years ago).
        var items = new List<(DateTimeOffset? Time, double? Lat, double? Lon)>();
        for (var i = 0; i < 16; i++)
        {
            items.Add((new DateTimeOffset(2026, 8, 1 + i, 10, 0, 0, TimeSpan.Zero), 43.5322, -5.6611));
        }

        items.Add((new DateTimeOffset(2013, 3, 2, 10, 0, 0, TimeSpan.Zero), 10.6427, -71.6125));
        items.Add((new DateTimeOffset(2026, 5, 3, 10, 0, 0, TimeSpan.Zero), 54.9966, -7.3086));
        items.Add((null, null, null));
        items.Add((new DateTimeOffset(2010, 1, 1, 0, 0, 0, TimeSpan.Zero), null, null));
        items.Add((null, null, null));

        var far = TripOutliers.ByDateAndPlace(items);
        Assert.Equal(new[] { 16 }, Enumerable.Range(0, far.Length).Where(i => far[i]).ToArray());
    }
}
