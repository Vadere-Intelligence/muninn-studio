using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The layers and the collages through the server. That they are what the app's own functions leave is in <c>app/test/agentLayer.test.ts</c>.</summary>
[Collection(AgentCollection.Name)]
public sealed class LayerAreaTests : IDisposable
{
    private readonly PictureWorld _film;

    public LayerAreaTests(RulesBundle bundle)
    {
        _film = new PictureWorld(bundle);
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    private async Task<OverlayItem> Layer(string id)
    {
        return (await _film.Project()).Films[0].Overlays.Single(o => o.Id == id);
    }

    [Fact]
    public async Task EveryKindOfLayerIsAdded()
    {
        await _film.UndoneInOneStep("layer.add", new { sticker = "heart", scene = "c001", start = 1, size = 0.2, idle = "bounce" });
        await _film.UndoneInOneStep("layer.add", new { file = _film.In("photo3.jpg"), scene = "c002", split = "right" });
        var video = await _film.Edit("layer.add", new { file = _film.In("video1.mp4"), at = 2, seconds = 3, volume = 0.5, shape = "circle", x = 0.8, y = 0.2 });
        await _film.UndoneInOneStep("layer.add", new { with_particles = true, scene = "c001", particles = new { style = "confetti", density = 0.4 }, whole_film = false });
        await _film.UndoneInOneStep("layer.add", new { blur = true, scene = "v001", blur_style = "mosaic", strength = 0.9 });

        Assert.Equal("o003", video["result"]!["layer"]!.GetValue<string>());
        var layers = (await _film.Project()).Films[0].Overlays;
        Assert.Equal(new[] { OverlayKind.Sticker, OverlayKind.Photo, OverlayKind.Video, OverlayKind.Particles, OverlayKind.Blur }, layers.Select(o => o.Kind));
        Assert.Equal((1.0, 0.2, "bounce"), (layers[0].Start, layers[0].Width, layers[0].Animation.Emphasis));
        Assert.Equal((0.75, 0.5), (layers[1].X, layers[1].Width));
        Assert.Equal((TextAnchor.Time, 2.0, 3.0, 0.5, "circle", 0.8), (layers[2].Anchor, layers[2].Start, layers[2].Duration, layers[2].Volume, layers[2].Mask.Shape, layers[2].X));
        Assert.Equal(("particles:confetti", 0.4), (layers[3].Source, layers[3].Particles!.Density));
        Assert.Equal(("blur:mosaic", 0.9), (layers[4].Source, layers[4].Strength));
        Assert.True(layers[4].Duration > 3);

        var view = (await _film.Read("layer.view", new { }))["view"]!["layers"]!.AsArray();
        Assert.Equal(new[] { "o001", "o002", "o003", "o004", "o005" }, view.Select(l => l!["layer"]!.GetValue<string>()));
        Assert.Equal("right", view[1]!["split"]!.GetValue<string>());
        Assert.Equal("photo3.jpg", view[1]!["file"]!.GetValue<string>());
        Assert.DoesNotContain(_film.World.In, view.ToJsonString());
    }

    [Fact]
    public async Task ALayerIsChangedMovedAndTakenAway()
    {
        await _film.Edit("layer.add", new { file = _film.In("photo3.jpg"), scene = "c001" });
        await _film.Edit("layer.add", new { sticker = "star", scene = "c001" });
        await _film.UndoneInOneStep("layer.set", new { layer = "o001", logo = true, opacity = 0.7 });
        var logo = await Layer("o001");
        Assert.Equal(("logo", 0.7, 0.11), (logo.Role, logo.Opacity, logo.Width));
        await _film.UndoneInOneStep("layer.set", new { layer = "o001", remove_color = "green", color_tolerance = 0.5, fade_side = true, fade_angle = 90, move_to = new { x = 0.2, size = 0.4 } });
        var moved = await Layer("o001");
        Assert.Equal(("chroma", 0.5, 90.0, 0.2, 0.4), (moved.Key.Mode, moved.Key.Tolerance, moved.Mask.Gradient!.Angle, moved.Motion!.X, moved.Motion.Width));
        Assert.False((await _film.Edit("layer.set", new { layer = "o001", opacity = 0.7 }))["changed"]!.GetValue<bool>());

        await _film.UndoneInOneStep("layer.order", new { layer = "o001", to = "front" });
        Assert.Equal("o001", (await _film.Project()).Films[0].Overlays[^1].Id);
        await _film.UndoneInOneStep("layer.remove", new { layers = new[] { "o001", "o002" } });
        Assert.Empty((await _film.Project()).Films[0].Overlays);
    }

    [Theory]
    [InlineData("layer.add", "one-of", """{ "scene": "c001" }""")]
    [InlineData("layer.add", "one-of", """{ "sticker": "heart", "blur": true, "scene": "c001" }""")]
    [InlineData("layer.add", "one-of", """{ "sticker": "heart" }""")]
    [InlineData("layer.add", "unknown-choice", """{ "sticker": "dragon", "scene": "c001" }""")]
    [InlineData("layer.add", "no-scene", """{ "sticker": "heart", "scene": "c009" }""")]
    [InlineData("layer.add", "path-not-allowed", """{ "file": "/etc/hostname", "scene": "c001" }""")]
    [InlineData("layer.add", "not-for-this-layer", """{ "sticker": "heart", "scene": "c001", "split": "left" }""")]
    [InlineData("layer.add", "out-of-range", """{ "sticker": "heart", "scene": "c001", "size": 2 }""")]
    [InlineData("layer.set", "no-layer", """{ "layer": "o001", "size": 0.5 }""")]
    [InlineData("layer.set", "invalid-arguments", """{ "layer": "o001", "in": "explode" }""")]
    [InlineData("layer.set", "wrong-form", """{ "layer": "o001", "particles": { "color": "blue" } }""")]
    [InlineData("layer.blur_faces", "model-missing", """{ "scene": "v001" }""")]
    [InlineData("layer.collage_create", "unknown-choice", """{ "scenes": ["c001"], "template": "none-like-it" }""")]
    [InlineData("layer.collage_set", "collage-only", """{ "scene": "c001", "gap": 0.01 }""")]
    public async Task AWrongRequestSaysHowToPutItRight(string action, string code, string args)
    {
        Assert.Equal(code, await _film.Refused(action, JsonNode.Parse(args)!));
        Assert.Equal(1, _film.Revision);
    }

    [Fact]
    public async Task ACollageIsMadeAndChanged()
    {
        var options = (await _film.World.Run("layer.options", new { }))["collages"]!.AsArray();
        var two = options.First(c => c!["photos"]!.GetValue<int>() == 2)!["id"]!.GetValue<string>();
        var three = options.First(c => c!["photos"]!.GetValue<int>() == 3)!["id"]!.GetValue<string>();
        Assert.Equal("photo-only", await _film.Refused("layer.collage_create", new { scenes = new[] { "v001" }, template = two }));
        // the engine would leave one of them out
        Assert.Equal("too-many-photos", await _film.Refused("layer.collage_create", new { scenes = new[] { "c001", "c002", "c003" }, template = two }));
        Assert.Equal("outside-film", await _film.Refused("layer.add", new { sticker = "heart", at = 9999 }));
        var made = await _film.Edit("layer.collage_create", new { scenes = new[] { "c001", "c002" }, template = two });
        var scene = made["result"]!["scene"]!.GetValue<string>();
        Assert.Equal(new[] { scene, "c003", "v001" }, (await _film.Project()).Films[0].Tracks.Visual.Select(c => c.Id));
        await _film.UndoneInOneStep("layer.collage_set", new { scene, template = three, gap = 0.02, background = "light", entrance = "fade" });
        await _film.Edit("layer.collage_set", new { scene, seconds = 6 });
        var collage = await _film.Scene(scene);
        Assert.Equal((three, 0.02, "#f4f1ea", "fade", 3), (collage.Collage!.Template, collage.Collage.Gap, collage.Collage.Background, collage.Collage.Entrance, collage.Collage.Cells.Count));
        var view = Assert.Single((await _film.Read("layer.view", new { }))["view"]!["collages"]!.AsArray())!;
        Assert.Equal((6.0, "light"), (Math.Round(view["seconds"]!.GetValue<double>()), view["background"]!.GetValue<string>()));
    }
}
