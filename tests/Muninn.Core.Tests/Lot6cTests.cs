using System.Globalization;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 6c: map vehicles, GPX tracks and the mini-map, film themes, panoramas.</summary>
public class Lot6cTests
{
    private const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gpx version="1.1" creator="test" xmlns="http://www.topografix.com/GPX/1/1">
          <trk><name>Ruta del Cares</name><trkseg>
            <trkpt lat="43.2500" lon="-4.8000"><ele>10</ele><time>2026-08-10T08:00:00Z</time></trkpt>
            <trkpt lat="43.2510" lon="-4.8010"><time>2026-08-10T08:10:00Z</time></trkpt>
            <trkpt lat="43.2520" lon="-4.8020"><time>2026-08-10T08:20:00Z</time></trkpt>
            <trkpt lat="43.2600" lon="-4.8100"><time>2026-08-10T09:00:00Z</time></trkpt>
            <trkpt lat="43.2700" lon="-4.8300"><time>2026-08-10T10:00:00Z</time></trkpt>
            <trkpt lat="999" lon="-4.8300"><time>2026-08-10T10:10:00Z</time></trkpt>
          </trkseg></trk>
        </gpx>
        """;

    private static Clip Photo(string id, string? taken = null, double? lat = null, double? lon = null, string? town = null, int w = 1920, int h = 1080)
    {
        return new Clip
        {
            Id = id,
            Kind = ClipKind.Photo,
            Source = $"/p/{id}.jpg",
            SourceWidth = w,
            SourceHeight = h,
            Duration = 4,
            Place = town is null ? null : new ClipPlace(town, null, "ES", lat, lon),
            TakenAt = taken is null ? null : DateTimeOffset.Parse(taken, CultureInfo.InvariantCulture),
        };
    }

    /// <summary>A UTC instant as a clip's capture time: clips are dated on the wall clock (this machine's zone when nothing better is known).</summary>
    private static string WallOf(string utc)
    {
        return CaptureClock.FromUtc(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture)).ToString("o", CultureInfo.InvariantCulture);
    }

    private static Project ProjectOf(params Clip[] clips)
    {
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = clips.ToList() }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return new Project { Style = "soft", Films = new List<Film> { film } };
    }

    // ---- GPX ----

    [Fact]
    public void GpxIsReadWithNamespaceNameAndTimes()
    {
        var track = Gpx.Parse(Sample);
        Assert.Equal("Ruta del Cares", track.Name);
        Assert.Equal(5, track.Points.Count); // the point with latitude 999 is dropped
        Assert.True(track.HasTimes);
        Assert.Equal(new DateTimeOffset(2026, 8, 10, 8, 0, 0, TimeSpan.Zero), track.Points[0].Time);
        Assert.InRange(track.LengthKm, 3, 6);
    }

    [Fact]
    public void GpxRoutesAreAcceptedAndNonGpxIsRejected()
    {
        var route = Gpx.Parse("<gpx><rte><rtept lat=\"1\" lon=\"1\"/><rtept lat=\"1.1\" lon=\"1.1\"/></rte></gpx>");
        Assert.Equal(2, route.Points.Count);
        Assert.False(route.HasTimes);
        Assert.Throws<InvalidDataException>(() => Gpx.Parse("<kml/>"));
        Assert.Throws<InvalidDataException>(() => Gpx.Parse("not xml at all"));
        Assert.Throws<InvalidDataException>(() => Gpx.Parse("<gpx><trk><trkseg><trkpt lat=\"1\" lon=\"1\"/></trkseg></trk></gpx>"));
    }

    [Fact]
    public void DouglasPeuckerKeepsCornersAndDropsStraightRuns()
    {
        // An L: 50 points along the north side, then 50 along the east one.
        var points = new List<GpxPoint>();
        for (var i = 0; i <= 50; i++)
        {
            points.Add(new GpxPoint(40 + (i * 0.0002), -3, null));
        }

        for (var i = 1; i <= 50; i++)
        {
            points.Add(new GpxPoint(40.01, -3 + (i * 0.0002), null));
        }

        var simple = Gpx.Simplify(points, 5);
        Assert.Equal(3, simple.Count);
        Assert.Equal(points[0], simple[0]);
        Assert.Equal(points[50], simple[1]);
        Assert.Equal(points[^1], simple[2]);
    }

    [Fact]
    public void SimplifyToRespectsTheLimitAndTheEnds()
    {
        var points = Enumerable.Range(0, 5000).Select(i => new GpxPoint(40 + (Math.Sin(i / 80.0) * 0.02) + (i * 0.00001), -3 + (i * 0.0001), null)).ToList();
        var simple = Gpx.SimplifyTo(points, 300);
        Assert.InRange(simple.Count, 20, 300);
        Assert.Equal(points[0], simple[0]);
        Assert.Equal(points[^1], simple[^1]);
        Assert.Equal(points.Count, Gpx.SimplifyTo(points.Take(100).ToList(), 300).Count == 100 ? points.Count : -1);
    }

    [Fact]
    public void PositionAtInterpolatesByTimeAndRespectsTheSlack()
    {
        var track = Gpx.Parse(Sample);
        var mid = Gpx.PositionAt(track.Points, new DateTimeOffset(2026, 8, 10, 8, 5, 0, TimeSpan.Zero));
        Assert.NotNull(mid);
        Assert.Equal(43.2505, mid!.Value.Lat, 4);
        Assert.Equal(-4.8005, mid.Value.Lon, 4);
        // Just before the start (within the slack) sits on the first point; far away is not on the walk.
        Assert.Equal(43.25, Gpx.PositionAt(track.Points, new DateTimeOffset(2026, 8, 10, 7, 50, 0, TimeSpan.Zero))!.Value.Lat, 4);
        Assert.Null(Gpx.PositionAt(track.Points, new DateTimeOffset(2026, 8, 10, 6, 0, 0, TimeSpan.Zero)));
        Assert.Null(Gpx.PositionAt(track.Points, new DateTimeOffset(2026, 8, 11, 10, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void StoredPairsKeepTheTimes()
    {
        var track = Gpx.Parse(Sample);
        var back = Gpx.FromPairs(Gpx.ToPairs(track.Points));
        Assert.Equal(track.Points.Count, back.Count);
        Assert.Equal(track.Points[2].Time, back[2].Time);
        Assert.Equal(track.Points[2].Lat, back[2].Lat, 5);
    }

    [Fact]
    public void LoadingATrackPlacesPhotosWithoutGpsByTimeAndKeepsOthers()
    {
        var project = ProjectOf(
            Photo("a", WallOf("2026-08-10T08:30:00Z")),
            Photo("b", WallOf("2026-08-10T09:30:00Z")),
            Photo("c", WallOf("2026-09-01T09:30:00Z")),
            Photo("d", WallOf("2026-08-10T09:00:00Z"), 10.0, 10.0, "Antes"));
        var result = GpxMap.Apply(project, Gpx.Parse(Sample), (_, _) => new ClipPlace("Poncebos", "Asturias", "ES"));
        var clips = result.Project.Films[0].Tracks.Visual;
        Assert.Equal(2, result.Placed);
        Assert.Equal(3, result.Timed);
        Assert.Equal("Poncebos", clips.First(c => c.Id == "a").Place!.Name);
        Assert.InRange(clips.First(c => c.Id == "a").Place!.Lat!.Value, 43.25, 43.27);
        Assert.Null(clips.First(c => c.Id == "c").Place);
        Assert.Equal(10.0, clips.First(c => c.Id == "d").Place!.Lat);
        Assert.NotNull(result.Project.Films[0].Map.Track);
        Assert.Equal("auto", result.Project.Films[0].Map.Mode);
        Assert.Null(GpxMap.Clear(result.Project).Films[0].Map.Track);
    }

    [Fact]
    public void GpxTimesInUtcAreComparedWithTheWallClockOfThePhotos()
    {
        // A summer hike in Spain (UTC+2): the GPX says 08:00-10:00 UTC, the camera says 10:30 local. That is 08:30 UTC, on the track.
        var spain = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");
        var project = ProjectOf(Photo("a", "2026-08-10T10:30:00Z"), Photo("late", "2026-08-10T12:30:00Z"));
        var result = GpxMap.Apply(project, Gpx.Parse(Sample), (_, _) => new ClipPlace("Poncebos", "Asturias", "ES"), spain);
        var a = result.Project.Films[0].Tracks.Visual.First(c => c.Id == "a");
        Assert.Equal(1, result.Placed);
        Assert.InRange(a.Place!.Lat!.Value, 43.2520, 43.2600);
        // 12:30 local is 10:30 UTC: past the end of the walk by more than the slack, not placed at the last point
        Assert.Null(result.Project.Films[0].Tracks.Visual.First(c => c.Id == "late").Place);
    }

    [Fact]
    public void TheMiniMapFollowsTheClipAlongTheTrack()
    {
        var project = ProjectOf(Photo("a", WallOf("2026-08-10T08:05:00Z")), Photo("b", WallOf("2026-08-11T08:05:00Z"), 43.255, -4.805, "Poncebos"), Photo("c"));
        var applied = GpxMap.Apply(project, Gpx.Parse(Sample)).Project;
        var withInset = GpxMap.SetMiniMap(applied, null, MiniMapCorners.TopLeft);
        var film = withInset.Films[0];
        var a = TimelineResolver.MiniMapFor(film, film.Tracks.Visual.First(c => c.Id == "a"));
        Assert.NotNull(a);
        Assert.Equal("tl", a!.Corner);
        Assert.Equal(43.2505, a.From[0], 3);
        Assert.Equal(a.From, a.To); // a photo does not move
        // No capture time on the track's day: the GPS places it on the nearest vertex of the track.
        var b = TimelineResolver.MiniMapFor(film, film.Tracks.Visual.First(c => c.Id == "b"));
        Assert.NotNull(b);
        Assert.InRange(b!.From[0], 43.25, 43.26);
        // Nothing to place it with: no inset.
        Assert.Null(TimelineResolver.MiniMapFor(film, film.Tracks.Visual.First(c => c.Id == "c")));
        // Without the inset flag or without a track there is nothing either.
        Assert.Null(TimelineResolver.MiniMapFor(applied.Films[0], applied.Films[0].Tracks.Visual[0]));
        Assert.Null(TimelineResolver.MiniMapFor(GpxMap.Clear(withInset).Films[0], GpxMap.Clear(withInset).Films[0].Tracks.Visual[0]));
        Assert.Equal(applied.Films[0].Tracks.Visual.Count, GpxMap.SetMiniMap(applied, new[] { "a" }, "bl").Films[0].Tracks.Visual.Count);
        Assert.Equal("bl", GpxMap.SetMiniMap(applied, new[] { "a" }, "bl").Films[0].Tracks.Visual[0].MiniMap!.Corner);
        Assert.Null(GpxMap.SetMiniMap(applied, new[] { "a" }, "bl").Films[0].Tracks.Visual[1].MiniMap);
    }

    // ---- vehicles ----

    [Fact]
    public void EveryLegHasItsVehicleAndFallsBackToTheFilmsOne()
    {
        var spec = new MapSpec { Transport = MapTransports.Car, Vehicles = new List<string?> { MapTransports.Plane, null, "" } };
        Assert.Equal("plane", spec.VehicleOf(0));
        Assert.Equal("car", spec.VehicleOf(1));
        Assert.Equal("car", spec.VehicleOf(2));
        Assert.Equal("car", spec.VehicleOf(9));
        Assert.True(MapTransports.LeavesTheTrack("helicopter"));
        Assert.False(MapTransports.LeavesTheTrack("bike"));
        Assert.Contains("motorhome", MapTransports.All);
        Assert.Equal(15, MapTransports.All.Length);
    }

    [Fact]
    public void VehiclesColourAndTrackSurviveJson()
    {
        var spec = new MapSpec { Transport = MapTransports.Van, Color = "#2b6fd6", Vehicles = new List<string?> { "plane", null }, Track = new List<double[]> { new[] { 43.1, -5.2 }, new[] { 43.2, -5.3, 1786000000.0 } } };
        var json = ProjectJson.Serialize(spec);
        Assert.Contains("\"color\": \"#2b6fd6\"", json);
        var back = ProjectJson.Deserialize<MapSpec>(json);
        Assert.Equal("plane", back.Vehicles![0]);
        Assert.Null(back.Vehicles[1]);
        Assert.Equal(2, back.Track!.Count);
        Assert.Equal(3, back.Track[1].Length);
        // Old projects without any of this still open.
        var old = ProjectJson.Deserialize<MapSpec>("{\"stops\":[],\"style\":\"classic\",\"transport\":\"car\"}");
        Assert.Null(old.Color);
        Assert.Null(old.Track);
    }

    // ---- themes ----

    [Fact]
    public void ThereAreEightThemesWithSpanishNamesAndKnownParts()
    {
        Assert.Equal(8, FilmThemes.All.Count);
        Assert.Equal(new[] { "Viaje", "Familia", "Boda", "Cumpleaños", "Navidad", "Aventura", "Elegante", "Retro" }, FilmThemes.All.Select(t => t.Name));
        var templates = TextTemplates.Default;
        foreach (var t in FilmThemes.All)
        {
            Assert.NotNull(templates.Find(t.CaptionTemplate));
            Assert.NotNull(templates.Find(t.CreditsTemplate));
            Assert.Contains(t.Style, StyleProfile.Names);
            Assert.Contains(t.IntroStyle, IntroStyles.All);
            Assert.Contains(t.MapStyle, MapStyles.All);
            Assert.Contains(t.MapTransport, MapTransports.All);
            Assert.Equal(3, t.Swatch.Length);
        }

        Assert.Equal(FilmThemes.All.Count, FilmThemes.All.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void ApplyingAThemeSetsStyleFilterTextsIntroAndMapAndClearTakesItOff()
    {
        var project = TestData.Project(3, "soft");
        project = project with { Films = new List<Film> { project.Films[0] with { Intro = new Intro { Enabled = true, Place = "Gijón" } } } };
        var boda = FilmThemes.Find("boda")!;
        var themed = FilmThemes.Apply(project, boda);
        var film = themed.Films[0];
        Assert.Equal("boda", film.Theme);
        Assert.Equal("soft", themed.Style);
        Assert.Equal("suave", film.Look!.Preset);
        Assert.Equal(0.7, film.Look.Intensity);
        Assert.Equal("minimal-line", film.AutoText.CaptionTemplate);
        Assert.Equal("credits-cinema", film.AutoText.Credits.Template);
        Assert.True(film.AutoText.Credits.Enabled);
        Assert.Equal("Gracias por estar", film.AutoText.Credits.Closing);
        Assert.Equal("vintage", film.Map.Style);
        Assert.Equal("serif", film.Intro!.Style);

        var cleared = FilmThemes.Clear(themed);
        Assert.Null(cleared.Films[0].Theme);
        Assert.Null(cleared.Films[0].Look);
    }

    [Fact]
    public void AThemeKeepsTheUsersOwnColourAdjustments()
    {
        var project = TestData.Project(3, "soft");
        project = project with { Films = new List<Film> { project.Films[0] with { Look = new Look { Brightness = 0.2, Preset = "sepia" } } } };
        var themed = FilmThemes.Apply(project, FilmThemes.Find("viaje")!);
        Assert.Equal(0.2, themed.Films[0].Look!.Brightness);
        Assert.Equal("vivido", themed.Films[0].Look!.Preset);
        Assert.Equal(0.2, FilmThemes.Clear(themed).Films[0].Look!.Brightness);
    }

    [Fact]
    public void ThemesChangeThePaceAndTheTransitionFamilies()
    {
        var soft = StyleProfile.Soft;
        var boda = FilmThemes.Tune(soft, "boda");
        Assert.True(boda.PaceSeconds > soft.PaceSeconds);
        Assert.Equal("soft", boda.Name);
        Assert.Equal(5, boda.TagWeights["fade"]);
        Assert.Equal(0.2, boda.TagWeights["slide"]);
        Assert.Equal(3, soft.TagWeights["fade"]); // the base profile is not touched
        Assert.Same(soft, FilmThemes.Tune(soft, null));
        Assert.Same(soft, FilmThemes.Tune(soft, "nope"));
        // Retro favours a family the soft style bans.
        Assert.Equal(0, soft.TagWeights["retro"]);
        Assert.True(FilmThemes.Tune(soft, "retro").TagWeights["retro"] > 0);
    }

    [Fact]
    public void TheDirectorBuildsADifferentFilmForDifferentThemes()
    {
        var media = TestData.Media();
        var songs = TestData.Songs();
        var plain = Director.Generate(media, songs, TestData.Options(7, "soft"));
        var fast = Director.Generate(media, songs, TestData.Options(7, "energetic") with { Theme = "cumpleanos" });
        var calm = Director.Generate(media, songs, TestData.Options(7, "soft") with { Theme = "boda" });
        Assert.NotEqual(plain.Films[0].Tracks.Visual.Select(c => c.Transition?.Name), fast.Films[0].Tracks.Visual.Select(c => c.Transition?.Name));
        // Slower pace means fewer photos for the same music.
        Assert.True(calm.Films[0].Tracks.Visual.Count <= plain.Films[0].Tracks.Visual.Count);
    }

    // ---- panoramas ----

    [Theory]
    [InlineData(6000, 2000, true)]
    [InlineData(4800, 2000, true)]
    [InlineData(4700, 2000, false)]
    [InlineData(4000, 1800, false)]
    [InlineData(3840, 1644, false)]
    [InlineData(1920, 1080, false)]
    [InlineData(3000, 3000, false)]
    [InlineData(2000, 6000, false)]
    public void WidePhotosArePanoramas(int w, int h, bool expected)
    {
        Assert.Equal(expected, Panoramas.IsWide(w, h));
    }

    [Fact]
    public void ThreeSixtyPicturesNeedTheMetadata()
    {
        var dir = Directory.CreateTempSubdirectory("muninn-pano-");
        try
        {
            var plain = Path.Combine(dir.FullName, "plain.jpg");
            var sphere = Path.Combine(dir.FullName, "sphere.jpg");
            File.WriteAllBytes(plain, new byte[] { 0xFF, 0xD8, 1, 2, 3 });
            File.WriteAllText(sphere, "ÿØ<x:xmpmeta><GPano:ProjectionType>equirectangular</GPano:ProjectionType></x:xmpmeta>", System.Text.Encoding.Latin1);
            Assert.Equal(PanoramaModes.Off, Panoramas.Detect(plain, 4000, 2000));
            Assert.Equal(PanoramaModes.Sweep, Panoramas.Detect(sphere, 4000, 2000));
            Assert.Equal(PanoramaModes.Off, Panoramas.Detect(sphere, 4000, 3000)); // not 2:1: not a sphere
            Assert.Equal(PanoramaModes.Pan, Panoramas.Detect(plain, 9000, 2000));
            Assert.Equal(PanoramaModes.Off, Panoramas.Detect("/missing/file.jpg", 4000, 2000));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ThePanGoesFromOneEndToTheOtherAtFullFrameHeight()
    {
        var output = new OutputSettings { Width = 1920, Height = 1080 };
        var move = Panoramas.Move(PanoramaModes.Pan, 8000, 2000, output, false)!;
        var image = FocusKenBurns.ImageRect(FitMode.Cover, 8000, 2000, 1920, 1080);
        Assert.Equal(1.0, move.From.W);
        Assert.Equal(1.0, move.From.H);
        Assert.Equal(0, move.From.Y);
        Assert.Equal(image.X, move.From.X, 3); // the left edge of the picture at the left of the frame
        Assert.Equal(image.X + image.W - 1, move.To.X, 3); // the right edge at the right of the frame
        Assert.True(move.To.X > move.From.X);
        var reverse = Panoramas.Move(PanoramaModes.Pan, 8000, 2000, output, true)!;
        Assert.Equal(move.To, reverse.From);
        Assert.Equal(move.From, reverse.To);
        // A picture that is not wider than the frame has nothing to pan.
        Assert.Null(Panoramas.Move(PanoramaModes.Pan, 1920, 1080, output, false));
        Assert.Null(Panoramas.Move(PanoramaModes.Off, 8000, 2000, output, false));
        // The window never leaves the picture.
        Assert.True(move.From.X >= image.X - 1e-3 && move.To.X + 1.0 <= image.X + image.W + 1e-3);
    }

    [Fact]
    public void TheDirectorFillsTheFrameWithPanoramasAndPansThem()
    {
        var media = TestData.Media(6, 0).Append(new MediaItem("/media/pano.jpg", ClipKind.Photo, 9000, 2000, 0, false, new DateTimeOffset(2026, 7, 1, 11, 0, 0, TimeSpan.Zero), DateTimeOffset.UnixEpoch, false)).ToList();
        var project = Director.Generate(media, TestData.Songs(), TestData.Options(5, "soft"));
        var pano = project.Films[0].Tracks.Visual.FirstOrDefault(c => c.Source == "/media/pano.jpg");
        Assert.NotNull(pano);
        Assert.Equal(FitMode.Cover, pano!.Fit);
        Assert.NotNull(pano.KenBurns);
        Assert.Equal(1.0, pano.KenBurns!.From.W);
        Assert.NotEqual(pano.KenBurns.From.X, pano.KenBurns.To.X);
        Assert.Contains(pano.Why, w => w.Contains("Panoramic"));
        // An ordinary photo keeps its usual framing.
        Assert.All(project.Films[0].Tracks.Visual.Where(c => c.Source != "/media/pano.jpg" && c.Kind == ClipKind.Photo), c => Assert.DoesNotContain(c.Why, w => w.Contains("Panoramic")));
    }

    [Fact]
    public void ReframingKeepsPanoramasPannedAndRespectsTheUsersChoice()
    {
        var media = new MediaItem("/media/pano.jpg", ClipKind.Photo, 9000, 2000, 0, false, null, DateTimeOffset.UnixEpoch, false);
        var clip = ProjectEditor.CreateClip(media, "c1", "soft", new OutputSettings(), 1);
        var project = ProjectOf(clip);
        var vertical = OutputReframer.Reframe(project, new OutputSettings { Width = 1080, Height = 1920 }).Films[0].Tracks.Visual[0];
        Assert.Equal(FitMode.Cover, vertical.Fit);
        Assert.NotNull(vertical.KenBurns);
        var off = OutputReframer.Reframe(ProjectOf(clip with { Panorama = PanoramaModes.Off }), new OutputSettings()).Films[0].Tracks.Visual[0];
        Assert.Equal(FitMode.ContainBlur, off.Fit);
    }
}
