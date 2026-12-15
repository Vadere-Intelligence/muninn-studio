using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 6b: overlays (picture in picture, stickers, logos), collage scenes, masks and colour keys.</summary>
public class OverlayTests
{
    private static Clip Photo(string id, double seconds)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = $"/p/{id}.jpg", SourceWidth = 4000, SourceHeight = 3000, Duration = seconds };
    }

    private static Film FilmOf(params Clip[] clips)
    {
        return new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = clips.ToList() }, Chapters = new List<Chapter> { new("Uno", 0) } };
    }

    private static OverlayItem Item(string id, OverlayKind kind = OverlayKind.Photo, string source = "/p/ov.png")
    {
        return OverlayFactory.Create(id, kind, source, 800, 600, null, new OutputSettings());
    }

    private static RenderPlan Plan(Film film)
    {
        return TimelineResolver.Resolve(film, new OutputSettings { Fps = new Fps(25) }, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
    }

    // ---- model ----

    [Fact]
    public void OverlaysAndCollagesSurviveJson()
    {
        var overlay = Item("o001") with
        {
            Mask = new OverlayMask { Shape = "heart", Feather = 0.2, Gradient = new GradientMask { Angle = 45, From = 0.2, To = 0.8 } },
            Key = new OverlayKey { Mode = "chroma", Color = "#00ff00", Tolerance = 0.4, Softness = 0.2, Spill = 0.7 },
            Blend = OverlayBlend.Screen,
            Motion = new OverlayMotion { X = 0.2, Y = 0.3, Width = 0.5, Rotation = 10, Easing = Easing.EaseOutBack },
            Animation = new OverlayAnimation { In = "pop", Emphasis = "bounce" },
        };
        var collage = new Clip
        {
            Id = "c002",
            Kind = ClipKind.Collage,
            Source = string.Empty,
            Duration = 6,
            Collage = new CollageSpec { Template = "polaroid-4", Cells = new List<CollageCell> { new() { Source = "/a.jpg", SourceWidth = 10, SourceHeight = 20 } }, Background = "#101418", Entrance = "slide" },
        };
        var film = FilmOf(Photo("c001", 4), collage) with { Overlays = new List<OverlayItem> { overlay } };
        var json = ProjectJson.Serialize(new Project { Films = new List<Film> { film } });

        Assert.Contains("\"kind\": \"collage\"", json, StringComparison.Ordinal);
        Assert.Contains("\"blend\": \"screen\"", json, StringComparison.Ordinal);
        Assert.Contains("\"shape\": \"heart\"", json, StringComparison.Ordinal);
        var back = ProjectJson.Deserialize<Project>(json).Films[0];
        Assert.Equal(overlay with { }, back.Overlays[0]);
        Assert.Equal("chroma", back.Overlays[0].Key.Mode);
        Assert.Equal(Easing.EaseOutBack, back.Overlays[0].Motion!.Easing);
        Assert.Equal(ClipKind.Collage, back.Tracks.Visual[1].Kind);
        Assert.Equal("polaroid-4", back.Tracks.Visual[1].Collage!.Template);
        Assert.Equal("slide", back.Tracks.Visual[1].Collage!.Entrance);
    }

    [Fact]
    public void ProjectsFromBeforeLot6bStillOpen()
    {
        var json = "{\"version\":1,\"name\":\"x\",\"films\":[{\"id\":\"f\",\"name\":\"f\",\"tracks\":{\"visual\":[{\"id\":\"c001\",\"kind\":\"photo\",\"source\":\"/a.jpg\",\"duration\":3}],\"audio\":[]}}]}";
        Assert.Empty(ProjectJson.Deserialize<Project>(json).Films[0].Overlays);
    }

    // ---- plan ----

    [Fact]
    public void OverlayFramesFollowTheClipTheyHangOn()
    {
        var film = FilmOf(Photo("a", 4), Photo("b", 4)) with
        {
            Overlays = new List<OverlayItem> { Item("o1") with { Anchor = TextAnchor.Clip, ClipId = "b", Start = 1, Duration = 2 } },
        };
        var plan = Plan(film);
        var overlay = Assert.Single(plan.Overlays);
        Assert.Equal(125, overlay.StartFrame);
        Assert.Equal(50, overlay.Frames);
        Assert.Equal("/p/ov.png", overlay.Asset);

        // Move the scene: the overlay goes with it.
        var moved = film with { Tracks = film.Tracks with { Visual = new List<Clip> { film.Tracks.Visual[1], film.Tracks.Visual[0] } } };
        Assert.Equal(25, Plan(moved).Overlays[0].StartFrame);
    }

    [Fact]
    public void AnOverlayOfARemovedClipIsLeftOut()
    {
        var film = FilmOf(Photo("a", 4)) with { Overlays = new List<OverlayItem> { Item("o1") with { ClipId = "gone" } } };
        Assert.Empty(Plan(film).Overlays);
    }

    [Fact]
    public void OverlayAnchorsOnTimeAndEndAndIsClippedToTheFilm()
    {
        var film = FilmOf(Photo("a", 4), Photo("b", 4)) with
        {
            Overlays = new List<OverlayItem>
            {
                Item("t") with { Anchor = TextAnchor.Time, Start = 2.6, Duration = 1 },
                Item("e") with { Anchor = TextAnchor.End, Start = 0, Duration = 3 },
                Item("long") with { Anchor = TextAnchor.Time, Start = 6, Duration = 10 },
            },
        };
        var plan = Plan(film);
        Assert.Equal(65, plan.Overlays[0].StartFrame);
        Assert.Equal(125, plan.Overlays[1].StartFrame);
        Assert.Equal(75, plan.Overlays[1].Frames);
        Assert.Equal(50, plan.Overlays[2].Frames);
    }

    [Fact]
    public void StickersNeedNoFileAndMissingMediaIsSkipped()
    {
        var sticker = OverlayFactory.Create("s", OverlayKind.Sticker, "sticker:heart", 512, 512, null, new OutputSettings());
        var empty = Item("x", OverlayKind.Photo, string.Empty);
        var film = FilmOf(Photo("a", 4)) with { Overlays = new List<OverlayItem> { sticker with { Anchor = TextAnchor.Time }, empty with { Anchor = TextAnchor.Time } } };
        var plan = Plan(film);
        var only = Assert.Single(plan.Overlays);
        Assert.Equal(string.Empty, only.Asset);
        Assert.Equal("sticker:heart", only.Item.Source);
    }

    [Fact]
    public void NormalisedAssetsReplaceTheSourcesThroughTheLookup()
    {
        var film = FilmOf(Photo("a", 4)) with { Overlays = new List<OverlayItem> { Item("o1") with { Anchor = TextAnchor.Time } } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1, 1), key => key == TimelineResolver.OverlayKey("o1") ? new ResolvedAsset("/cache/x.png", 640, 480) : null);
        Assert.Equal("/cache/x.png", plan.Overlays[0].Asset);
        Assert.Equal(640, plan.Overlays[0].AssetWidth);
    }

    [Fact]
    public void ACollageIsOneSceneWithItsCellsResolved()
    {
        var collage = new Clip
        {
            Id = "c2",
            Kind = ClipKind.Collage,
            Source = string.Empty,
            Duration = 6,
            Collage = new CollageSpec { Template = "grid-2", Cells = new List<CollageCell> { new() { Source = "/a.jpg", SourceWidth = 100, SourceHeight = 50 }, new() { Source = "/b.jpg", SourceWidth = 30, SourceHeight = 40 } } },
        };
        var film = FilmOf(Photo("a", 4), collage);
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Fps = new Fps(25) }, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight), key => key == TimelineResolver.CellKey("c2", 1) ? new ResolvedAsset("/cache/b.png", 60, 80) : null);
        var clip = plan.Clips[1];
        Assert.Equal(string.Empty, clip.Asset);
        Assert.Equal(150, clip.Frames);
        Assert.Equal("/a.jpg", clip.Collage!.Cells[0].Asset);
        Assert.Equal("/cache/b.png", clip.Collage.Cells[1].Asset);
        Assert.Equal(60, clip.Collage.Cells[1].AssetWidth);
        Assert.Equal("grid-2", clip.Collage.Spec.Template);
    }

    [Fact]
    public void PlanJsonUsesTheNamesTheRendererReads()
    {
        var film = FilmOf(Photo("a", 4)) with { Overlays = new List<OverlayItem> { Item("o1") with { Anchor = TextAnchor.Time } } };
        var json = ProjectJson.Serialize(Plan(film));
        Assert.Contains("\"overlays\"", json, StringComparison.Ordinal);
        Assert.Contains("\"startFrame\"", json, StringComparison.Ordinal);
        Assert.Contains("\"borderColor\"", json, StringComparison.Ordinal);
    }

    // ---- factory ----

    [Fact]
    public void CataloguesAreBundled()
    {
        Assert.True(OverlayFactory.Stickers.Count >= 40);
        Assert.Equal(OverlayFactory.Stickers.Count, OverlayFactory.Stickers.Select(s => s.Id).Distinct().Count());
        Assert.Contains(OverlayFactory.Stickers, s => s.Id == "heart" && s.Group == "Corazones y estrellas");
        Assert.Equal(new[] { 2, 3, 4, 6 }, OverlayFactory.CollageTemplates.Select(t => t.Count).Distinct().OrderBy(n => n).ToArray());
        Assert.All(OverlayFactory.CollageTemplates, t =>
        {
            Assert.Equal(t.Count, t.Landscape.Count);
            Assert.Equal(t.Count, t.Portrait.Count);
        });
    }

    [Fact]
    public void RolesGetSensibleDefaultsAndPortraitGetsBiggerPictures()
    {
        var landscape = new OutputSettings();
        var portrait = new OutputSettings { Width = 1080, Height = 1920 };
        var pip = OverlayFactory.Create("o", OverlayKind.Video, "/v.mp4", 1920, 1080, null, landscape, 12);
        Assert.Equal("pip", pip.Role);
        Assert.Equal(8, pip.Duration);
        Assert.True(pip.Radius > 0 && pip.Border > 0 && pip.Shadow > 0);
        Assert.Equal("pop", pip.Animation.In);
        var logo = OverlayFactory.Create("o", OverlayKind.Photo, "/logo.png", 400, 200, "logo", landscape);
        Assert.Equal(0.85, logo.Opacity);
        Assert.True(logo.X > 0.8 && logo.Y < 0.2);
        Assert.True(OverlayFactory.Create("o", OverlayKind.Photo, "/logo.png", 400, 200, "pip", portrait).Width > OverlayFactory.Create("o", OverlayKind.Photo, "/logo.png", 400, 200, "pip", landscape).Width);
        var sticker = OverlayFactory.Create("o", OverlayKind.Sticker, "sticker:star", 512, 512, null, landscape);
        Assert.Equal("float", sticker.Animation.Emphasis);
    }

    [Fact]
    public void NextOverlayIdSkipsTheOnesInUse()
    {
        Assert.Equal("o003", OverlayFactory.NextOverlayId(new[] { "o001", "o002" }));
        Assert.Equal("o001", OverlayFactory.NextOverlayId(Array.Empty<string>()));
    }

    // ---- collage creation ----

    private static Project ProjectOf(Film film)
    {
        return new Project { Films = new List<Film> { film } };
    }

    [Fact]
    public void MakeCollageReplacesThePickedScenesWithOneAtTheFirstOnesPlace()
    {
        var film = FilmOf(Photo("c001", 3), Photo("c002", 3), Photo("c003", 3), Photo("c004", 3), Photo("c005", 3));
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => c with { Transition = new Transition { Name = "fade", Duration = 1 } }).ToList() } };
        var result = OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c002", "c003", "c004" }, "hero-3", "c006").Films[0].Tracks.Visual;
        Assert.Equal(new[] { "c001", "c006", "c005" }, result.Select(c => c.Id).ToArray());
        var collage = result[1];
        Assert.Equal(ClipKind.Collage, collage.Kind);
        Assert.Equal(new[] { "/p/c002.jpg", "/p/c003.jpg", "/p/c004.jpg" }, collage.Collage!.Cells.Select(c => c.Source).ToArray());
        Assert.True(collage.Duration >= 5);
        Assert.True(collage.DurationLocked);
        Assert.NotNull(collage.Transition);
    }

    [Fact]
    public void MakeCollageKeepsTheTextsAndLayersOfThePhotosItTakes()
    {
        var film = FilmOf(Photo("c001", 3), Photo("c002", 3), Photo("c003", 3), Photo("c004", 3), Photo("c005", 3)) with
        {
            TextItems = new List<TextItem> { new() { Id = "t1", Text = "Hola", Anchor = TextAnchor.Clip, ClipId = "c003", Start = 0.5, Duration = 1 } },
            Overlays = new List<OverlayItem>
            {
                new() { Id = "o001", Anchor = TextAnchor.Clip, ClipId = "c004", Start = 0.5, Duration = 4 },
                new() { Id = "o002", Anchor = TextAnchor.Clip, ClipId = "c005", Start = 1, Duration = 2 },
                new() { Id = "o003", Anchor = TextAnchor.Time, Start = 7, Duration = 2 },
            },
        };
        var before = TimelineResolver.ClipStarts(film);
        var result = OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c002", "c003", "c004" }, "hero-3", "c006").Films[0];

        var text = result.TextItems.Single();
        Assert.Equal("c006", text.ClipId);
        Assert.Equal(before[2] - before[1] + 0.5, text.Start, 2);
        // the collage lasts 5 s and the photo of this layer started 6 s after the first one: the layer plays at its end instead of after it
        Assert.Equal(("c006", 1.0), (result.Overlays[0].ClipId, result.Overlays[0].Start));
        Assert.Equal(("c005", 1.0), (result.Overlays[1].ClipId, result.Overlays[1].Start));
        Assert.Equal(7.0, result.Overlays[2].Start);
    }

    [Fact]
    public void MakeCollageTakesTheNextPhotosWhenTooFewArePicked()
    {
        var film = FilmOf(Photo("c001", 3), Photo("c002", 3), Photo("c003", 3), Photo("c004", 3));
        var result = OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c002" }, "grid-4", "c005").Films[0].Tracks.Visual;
        Assert.Equal(new[] { "c005" }, result.Select(c => c.Id).ToArray());
        Assert.Equal(4, result[0].Collage!.Cells.Count);
        Assert.Equal("/p/c001.jpg", result[0].Collage!.Cells[0].Source);
    }

    [Fact]
    public void MakeCollageRepeatsPhotosWhenTheFilmHasFewerThanTheTemplate()
    {
        var film = FilmOf(Photo("c001", 3), Photo("c002", 3));
        var result = OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c001" }, "grid-6", "c003").Films[0].Tracks.Visual;
        var cells = result[0].Collage!.Cells;
        Assert.Equal(6, cells.Count);
        Assert.Equal(new[] { "/p/c001.jpg", "/p/c002.jpg" }, cells.Select(c => c.Source).Distinct().OrderBy(s => s).ToArray());
    }

    [Fact]
    public void MakeCollageRejectsUnknownTemplatesAndNonPhotos()
    {
        var film = FilmOf(Photo("c001", 3), Photo("c002", 3) with { Kind = ClipKind.Video });
        Assert.Throws<ArgumentException>(() => OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c001" }, "nope", "c003"));
        Assert.Throws<ArgumentException>(() => OverlayFactory.MakeCollage(ProjectOf(film), new[] { "c002" }, "grid-2", "c003"));
    }

    // ---- assets ----

    [Fact]
    public void ImagesWithTransparencyAreReadAsTheyAre()
    {
        Assert.True(OverlayAssets.IsAlphaFormat("/x/logo.PNG"));
        Assert.True(OverlayAssets.IsAlphaFormat("/x/a.webp"));
        Assert.False(OverlayAssets.IsAlphaFormat("/x/photo.jpg"));
        Assert.False(OverlayAssets.IsAlphaFormat("/x/photo.heic"));
    }
}
