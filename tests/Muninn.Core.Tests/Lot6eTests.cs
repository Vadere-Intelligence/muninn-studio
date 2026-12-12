using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Core.Tracking;

namespace Muninn.Core.Tests;

/// <summary>Lot 6e: panorama timing and the tiny planet, film themes and disc menus, blur patches and face tracks.</summary>
public class Lot6eTests
{
    private static Project ProjectOf(params Clip[] clips)
    {
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = clips.ToList() }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return new Project { Style = "soft", Films = new List<Film> { film } };
    }

    private static Clip Video(string id = "c001")
    {
        return new Clip { Id = id, Kind = ClipKind.Video, Source = "/media/v.mp4", SourceWidth = 1920, SourceHeight = 1080, Duration = 10, Fit = FitMode.Cover };
    }

    // ---- panorama timing ----

    [Theory]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(4400, 2000, 1.0)]
    [InlineData(4800, 2000, 1.6 + ((2.4 - 2.2) * 0.3))]
    [InlineData(6000, 2000, 1.6 + ((3.0 - 2.2) * 0.3))]
    [InlineData(20000, 2000, 2.5)]
    public void PanoramasStayLongerInProportionToTheirWidth(int w, int h, double expected)
    {
        Assert.Equal(expected, Panoramas.TimeFactor(new MediaItem("/missing.jpg", ClipKind.Photo, w, h, 0, false, null, DateTimeOffset.UnixEpoch, false)), 3);
    }

    [Fact]
    public void ThreeSixtyPicturesAlwaysStayTwiceAsLong()
    {
        Assert.Equal(2.0, Panoramas.TimeFactor(PanoramaModes.Sweep, 2.0));
        Assert.Equal(2.0, Panoramas.TimeFactor(PanoramaModes.Planet, 2.0));
        Assert.Equal(2.0, Panoramas.TimeFactor(PanoramaModes.Unfold, 2.0));
        Assert.Equal(1.0, Panoramas.TimeFactor(PanoramaModes.Off, 6.0));
    }

    [Fact]
    public void TheDirectorGivesAPanoramaMoreTimeThanTheOrdinaryPhotosAndStaysOnTheBeat()
    {
        var media = TestData.Media(12, 0).Append(new MediaItem("/media/pano.jpg", ClipKind.Photo, 12000, 2000, 0, false, new DateTimeOffset(2026, 7, 1, 11, 0, 0, TimeSpan.Zero), DateTimeOffset.UnixEpoch, false)).ToList();
        var project = Director.Generate(media, TestData.Songs(), TestData.Options(5, "soft"));
        var clips = project.Films[0].Tracks.Visual;
        var pano = clips.First(c => c.Source == "/media/pano.jpg");
        var ordinary = clips.Where(c => c.Source != "/media/pano.jpg" && c.Kind == ClipKind.Photo).Select(c => c.Duration).ToList();
        Assert.True(pano.Duration >= ordinary.Average() * 1.4, $"panorama {pano.Duration} s against an average of {ordinary.Average():F2} s");
        Assert.True(pano.Duration <= ordinary.Max() * 3.2);
    }

    [Fact]
    public void TheTinyPlanetHasNoCameraMoveAndReachesTheRenderPlan()
    {
        var output = new OutputSettings { Width = 1920, Height = 1080 };
        Assert.Null(Panoramas.Move(PanoramaModes.Planet, 4000, 2000, output, false));
        Assert.Null(Panoramas.Move(PanoramaModes.Unfold, 4000, 2000, output, false));
        Assert.NotNull(Panoramas.Move(PanoramaModes.Sweep, 4000, 2000, output, false));
        var photo = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 4000, SourceHeight = 2000, Duration = 4, Fit = FitMode.Cover, Panorama = PanoramaModes.Unfold };
        var flat = photo with { Id = "c002", Panorama = PanoramaModes.Sweep };
        var film = ProjectOf(photo, flat).Films[0];
        var plan = TimelineResolver.Resolve(film, output, c => new ResolvedAsset(c.Source, 4000, 2000));
        Assert.Equal("unfold", plan.Clips[0].Planet);
        Assert.Null(plan.Clips[1].Planet);
    }

    // ---- themes and disc menus ----

    [Fact]
    public void EveryThemeNamesADiscMenuTemplate()
    {
        var expected = new Dictionary<string, string>
        {
            ["viaje"] = "viaje", ["boda"] = "boda", ["navidad"] = "navidad", ["familia"] = "familia", ["elegante"] = "elegante", ["retro"] = "cine", ["cumpleanos"] = "verano", ["aventura"] = "viaje",
        };
        Assert.Equal(expected.Count, FilmThemes.All.Count);
        foreach (var theme in FilmThemes.All)
        {
            Assert.Equal(expected[theme.Id], theme.MenuTemplate);
        }
    }

    // ---- blur patches ----

    [Fact]
    public void ABlurOverlayHasNoMediaAndStartsOnItsOwnShape()
    {
        var item = OverlayFactory.Create("o001", OverlayKind.Blur, OverlayFactory.BlurSource("mosaic"), 0, 0, "blur", new OutputSettings());
        Assert.Equal("blur:mosaic", item.Source);
        Assert.Equal("circle", item.Mask.Shape);
        Assert.Equal("none", item.Animation.In);
        Assert.Equal("blur:soft", OverlayFactory.BlurSource(null));
        var json = JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"strength\":0.6", json);
    }

    [Fact]
    public void ABlurOverlayReachesTheRenderPlanWithoutAnAsset()
    {
        var item = OverlayFactory.Create("o001", OverlayKind.Blur, "blur:soft", 0, 0, "blur", new OutputSettings()) with { Anchor = TextAnchor.Clip, ClipId = "c001" };
        var project = ProjectOf(Video());
        var film = project.Films[0] with { Overlays = new List<OverlayItem> { item } };
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset(c.Source, 1920, 1080));
        var overlay = Assert.Single(plan.Overlays);
        Assert.Equal(OverlayKind.Blur, overlay.Item.Kind);
        Assert.Equal(string.Empty, overlay.Asset);
    }

    // ---- face tracks ----

    private static (double T, IReadOnlyList<FaceBox> Faces) Frame(double t, params (double X, double Y)[] faces)
    {
        return (t, faces.Select(f => new FaceBox(t, f.X, f.Y, 0.08, 0.14)).ToList());
    }

    [Fact]
    public void FacesAreLinkedIntoOneTrackPerPerson()
    {
        var frames = new List<(double T, IReadOnlyList<FaceBox> Faces)>();
        for (var i = 0; i < 10; i++)
        {
            // One face moves slowly to the right, another stays on the left and only shows in the first half.
            frames.Add(i < 5 ? Frame(i * 0.2, (0.3 + (i * 0.01), 0.4), (0.8, 0.5)) : Frame(i * 0.2, (0.3 + (i * 0.01), 0.4)));
        }

        var tracks = FaceTracks.Link(frames, 16.0 / 9);
        Assert.Equal(2, tracks.Count);
        Assert.Equal(10, tracks[0].Boxes.Count);
        Assert.Equal(5, tracks[1].Boxes.Count);
        Assert.Equal(0, tracks[0].First, 3);
        Assert.Equal(1.8, tracks[0].Last, 3);
        Assert.All(tracks[0].Keyframes(), k => Assert.InRange(k.X, 0.29, 0.4));
    }

    [Fact]
    public void ALoneSightingIsNotATrackAndAShortGapDoesNotSplitOne()
    {
        var lone = FaceTracks.Link(new List<(double, IReadOnlyList<FaceBox>)> { Frame(0, (0.5, 0.5)) }, 1.78);
        Assert.Empty(lone);
        var gap = FaceTracks.Link(new List<(double, IReadOnlyList<FaceBox>)> { Frame(0, (0.5, 0.5)), Frame(0.2, (0.5, 0.5)), Frame(0.4), Frame(0.6), Frame(0.8, (0.51, 0.5)) }, 1.78);
        Assert.Single(gap);
        Assert.Equal(3, gap[0].Boxes.Count);
        var far = FaceTracks.Link(new List<(double, IReadOnlyList<FaceBox>)> { Frame(0, (0.5, 0.5)), Frame(0.2, (0.5, 0.5)), Frame(3, (0.5, 0.5)), Frame(3.2, (0.5, 0.5)) }, 1.78);
        Assert.Equal(2, far.Count);
    }

    [Fact]
    public void FaceBlursSitOnTheirFacesAndFollowThem()
    {
        var clip = Video() with { Speed = 2 };
        var frames = Enumerable.Range(0, 8).Select(i => Frame(1 + (i * 0.2), (0.4 + (i * 0.02), 0.35))).ToList();
        var tracks = FaceTracks.Link(frames, 16.0 / 9);
        var items = OverlayFactory.FaceBlurs(clip, tracks, "mosaic", 0.8, new OutputSettings { Width = 1920, Height = 1080 }, new[] { "o001" });
        var blur = Assert.Single(items);
        Assert.Equal("o002", blur.Id);
        Assert.Equal(OverlayKind.Blur, blur.Kind);
        Assert.Equal("blur:mosaic", blur.Source);
        Assert.Equal(TextAnchor.Clip, blur.Anchor);
        Assert.Equal("c001", blur.ClipId);
        Assert.Equal("c001", blur.Track!.ClipId);
        Assert.Equal(8, blur.Track.Keyframes.Count);
        // The scene plays at double speed: the face shows after 0.5 s of film, and the patch starts a moment earlier.
        Assert.InRange(blur.Start, 0.3, 0.5);
        Assert.InRange(blur.Width, 0.05, 0.3);
        Assert.Equal(0.8, blur.Strength, 3);
    }

    [Fact]
    public void AFaceBlurFollowsItsFaceWhenTheSceneIsResolved()
    {
        var clip = Video();
        var tracks = FaceTracks.Link(Enumerable.Range(0, 20).Select(i => Frame(i * 0.2, (0.2 + (i * 0.03), 0.5))).ToList(), 16.0 / 9);
        var item = OverlayFactory.FaceBlurs(clip, tracks, null, 0.7, new OutputSettings(), Array.Empty<string>())[0];
        var film = ProjectOf(clip).Films[0] with { Overlays = new List<OverlayItem> { item } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
        var path = Assert.Single(plan.Overlays).Item.Path!;
        Assert.True(path.Count > 10);
        Assert.True(path[^1].X > path[0].X + 0.2);
    }
}
