using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Server.Mcp;
using Muninn.Server.Mcp.Areas;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The photo editor through the server: what each action leaves in the film, what it refuses and how it is undone. That it is what the app's own functions leave is in <c>app/test/agentLook.test.ts</c>.</summary>
[Collection(AgentCollection.Name)]
public sealed class LookAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly PictureWorld _film;

    public LookAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _film = new PictureWorld(bundle);
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    [Fact]
    public async Task ALookIsSetSeenAndUndoneInOneStep()
    {
        await _film.UndoneInOneStep("look.set", new { scenes = new[] { "c001", "v001" }, filter = "cine", exposure = 0.4, saturation = -0.2, frame = new { style = "polaroid", color = "#f1e8d4" } });
        await _film.Edit("look.set", new { scenes = new[] { "c001" }, turn = "right", crop_ratio = "1:1", curve = new { master = new[] { new { x = 0.0, y = 0.0 }, new { x = 0.5, y = 0.6 }, new { x = 1.0, y = 1.0 } } } });

        var photo = await _film.Scene("c001");
        Assert.Equal("cine", photo.Look!.Preset);
        Assert.Equal(0.4, photo.Look.Exposure);
        Assert.Equal(90, photo.Look.Rotate);
        Assert.Equal(0.75, photo.Look.Crop!.H, 3);
        Assert.Equal("cine", (await _film.Scene("v001")).Look!.Preset);

        var view = (await _film.Read("look.view", new { scene = "c001" }))["view"]!;
        Assert.Equal("cine", view["look"]!["filter"]!.GetValue<string>());
        Assert.Equal(2, view["history"]!["applied"]!.GetValue<int>());

        await _film.Edit("look.history", new { scene = "c001", go_to = 0 });
        Assert.Null((await _film.Scene("c001")).Look);
        await _film.Edit("look.history", new { scene = "c001", go_to = 2 });
        Assert.Equal(photo.Look, (await _film.Scene("c001")).Look! with { Curve = photo.Look.Curve });
    }

    [Theory]
    [InlineData("out-of-range", """{ "scenes": ["c001"], "exposure": 2.5 }""")]
    [InlineData("out-of-range", """{ "scenes": ["c001"], "mixer": { "red": { "hue": 2 } } }""")]
    [InlineData("out-of-range", """{ "scenes": ["c001"], "crop": { "x": 0, "y": 0, "w": 0.01, "h": 1 } }""")]
    [InlineData("wrong-form", """{ "scenes": ["c001"], "frame": { "style": "thin", "color": "red" } }""")]
    [InlineData("too-few-values", """{ "scenes": ["c001"], "curve": { "red": [{ "x": 0, "y": 1 }] } }""")]
    [InlineData("unknown-choice", """{ "scenes": ["c001"], "filter": "nice" }""")]
    [InlineData("unknown-choice", """{ "scenes": ["c001"], "image_effect": "user:nobody" }""")]
    [InlineData("invalid-arguments", """{ "scenes": ["c001"], "leak": "blue" }""")]
    [InlineData("invalid-arguments", """{ "scenes": ["c001"], "brightnes": 1 }""")]
    [InlineData("invalid-arguments", """{ "scenes": ["c001"], "exposure": "high" }""")]
    [InlineData("no-scene", """{ "scenes": ["c009"], "exposure": 1 }""")]
    [InlineData("scenes-or-film", """{ "exposure": 1 }""")]
    [InlineData("not-for-a-video", """{ "scenes": ["v001"], "straighten": 2 }""")]
    [InlineData("one-of", """{ "scenes": ["c001"], "crop_ratio": "1:1", "crop": { "x": 0, "y": 0, "w": 0.5, "h": 0.5 } }""")]
    [InlineData("revision-changed", """{ "scenes": ["c001"], "exposure": 1, "revision": 7 }""")]
    public async Task AWrongRequestSaysHowToPutItRightAndChangesNothing(string code, string args)
    {
        Assert.Equal(code, await _film.Refused("look.set", JsonNode.Parse(args)!));
        Assert.Null((await _film.Scene("c001")).Look);
    }

    [Fact]
    public async Task WhatNeedsAModelSaysWhichPackBeforeStarting()
    {
        // nothing of this can be tried where the models are
        if (ModelFeatures.All().Any(f => f.Available))
        {
            return;
        }

        var scenes = new[] { "c001" };
        foreach (var (action, args, pack) in new (string, object, string)[]
        {
            ("look.set", new { scenes, colorize = true }, "colorize"),
            ("look.set", new { scenes, restore = "old" }, "restore"),
            ("look.set", new { scenes, art_style = "candy" }, "style"),
            ("look.set", new { scenes, upscale = "on" }, "upscale"),
            ("look.mask_select", new { scene = "c001", kind = "subject" }, "select"),
            ("look.background_blur", new { scene = "c001" }, "select"),
            ("look.red_eye", new { scene = "c001", auto = true }, "faces"),
            ("look.portrait", new { scene = "c001", amount = 0.5 }, "faces"),
            ("look.people", new { scene = "c001" }, "erase-select"),
            ("look.erase", new { scene = "c001", strokes = new[] { new { points = new[] { new { x = 0.5, y = 0.5 } } } } }, "erase"),
        })
        {
            var node = JsonNode.Parse(JsonSerializer.Serialize(args))!.AsObject();
            node["film"] = _film.FilmPath;
            if (action != "look.people")
            {
                node["revision"] = 1;
            }

            var error = await _film.World.Refused(action, node);
            Assert.Equal("model-missing", error.Code);
            Assert.Contains(Loc.T("mcp.extra." + pack), error.Message);
        }

        Assert.Empty(_film.World.Services.Jobs.All());
    }

    [Fact]
    public async Task TheSkyIsFoundWithoutModelsAndChangedByNumbers()
    {
        await _film.UndoneInOneStep("look.mask_select", new { scene = "c003", kind = "sky", adjust = new { saturation = 0.6 } });
        await _film.Edit("look.mask_add", new { scene = "c003", kind = "linear", from = new { x = 0.5, y = 1.0 }, to = new { x = 0.5, y = 0.6 }, adjust = new { exposure = -1 } });
        await _film.Edit("look.mask_set", new { scene = "c003", mask = 2, invert = true });

        var masks = (await _film.Scene("c003")).Look!.Masks!;
        Assert.Equal(new[] { "sky", "linear" }, masks.Select(m => m.Kind));
        Assert.NotNull(masks[0].Raster);
        Assert.Equal(0.6, masks[0].Adjust!.Saturation);
        Assert.Null(masks[0].Adjust!.Exposure);
        Assert.True(masks[1].Invert);
        // the silhouette is thousands of characters
        Assert.True((await _film.Read("look.view", new { scene = "c003" })).ToJsonString().Length < 4000);
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "color=0x5a3a20:s=320x240", "-frames:v", "1", _film.In("photo2.jpg"));
        Assert.Equal("nothing-found", await _film.Refused("look.mask_select", new { scene = "c002", kind = "sky" }));
        Assert.Equal("no-item", await _film.Refused("look.mask_remove", new { scene = "c003", mask = 3 }));
    }

    [Fact]
    public async Task TheEngineImprovesAndMatchesAsTheAppAsksIt()
    {
        var view = (await _film.World.Services.Films.OpenAsync(_film.World.Checked(_film.FilmPath), CancellationToken.None)).View(null);
        var app = await _film.World.Services.Engine.CallAsync("look.autoAll", new { project = view, clipIds = new[] { "c001", "c002" } }, null, CancellationToken.None);

        await _film.UndoneInOneStep("look.auto", new { scenes = new[] { "c001", "c002" } });

        var visual = app.GetProperty("project").GetProperty("films")[0].GetProperty("tracks").GetProperty("visual");
        foreach (var i in new[] { 0, 1 })
        {
            var mine = await _film.Scene($"c00{i + 1}");
            Assert.Equal(JsonSerializer.Deserialize<Muninn.Core.Model.Look>(visual[i].GetProperty("look").GetRawText(), RpcJson.Options), mine.Look);
            Assert.NotNull(mine.Retouches);
        }

        Assert.Null((await _film.Scene("c003")).Look);
        Assert.True((await _film.Edit("look.match", new { scenes = new[] { "c001", "c003" }, strength = 0.8 }))["changed"]!.GetValue<bool>());
        Assert.Equal("two-photos", await _film.Refused("look.match", new { scenes = new[] { "c001" } }));
        Assert.Equal("photo-only", await _film.Refused("look.auto", new { scenes = new[] { "v001" } }));
    }

    [Fact]
    public async Task ALutComesOnlyFromAnAllowedFolder()
    {
        const string Lut = "LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n";
        var cube = _film.World.File(_film.World.In, "warm.cube", Lut);

        Assert.Equal("path-not-allowed", await _film.Refused("look.import_lut", new { scenes = new[] { "c001" }, file = _film.World.File(_film.World.Private, "warm.cube", Lut) }));
        Assert.Equal("wrong-kind-of-file", await _film.Refused("look.import_lut", new { scenes = new[] { "c001" }, file = _film.In("photo1.jpg") }));
        await _film.Edit("look.import_lut", new { whole_film = true, file = cube, intensity = 0.5 });

        var film = (await _film.Project()).Films[0];
        Assert.Equal(0.5, film.Look!.LutIntensity);
        Assert.EndsWith("warm.cube", film.Look.Lut, StringComparison.Ordinal);
        Assert.Equal("warm.cube", (await _film.Read("look.view", new { }))["view"]!["film"]!["lut"]!.GetValue<string>());
        await _film.Edit("look.set", new { scenes = new[] { "c001" }, remove_lut = true });
        Assert.Equal(string.Empty, (await _film.Scene("c001")).Look!.Lut);
    }

    [Fact]
    public async Task APhotoIsLookedAtAndRetouched()
    {
        var check = await _film.Read("look.check", new { scene = "c003" });
        Assert.Equal("color", check["colour"]!.GetValue<string>());
        Assert.NotNull(check["too_small_for_the_film"]);

        await _film.Edit("look.red_eye", new { scene = "c001", marks = new[] { new { x = 0.4, y = 0.4 } } });
        await _film.Edit("look.retouch_add", new { scene = "c001", strokes = new[] { new { points = new[] { new { x = 0.2, y = 0.2 }, new { x = 0.3, y = 0.2 } } } } });
        await _film.Edit("look.retouch_change", new { scene = "c001", items = new[] { 1 }, change = "off" });
        await _film.Edit("look.straighten_auto", new { scenes = new[] { "c001" } });
        await _film.Edit("look.paste", new { from = "c001", to = new[] { "c002" } });

        var look = (await _film.Scene("c001")).Look!;
        Assert.Equal(0.012, look.RedEye!.Single().R);
        Assert.False(look.Spots!.Single().Enabled);
        // spots and red eyes belong to their photo
        Assert.Null((await _film.Scene("c002")).Look?.Spots);
        Assert.Equal("one-of", await _film.Refused("look.red_eye", new { scene = "c001" }));
        Assert.Equal("photo-only", await _film.Refused("look.retouch_add", new { scene = "v001", strokes = new[] { new { points = new[] { new { x = 0.2, y = 0.2 } } } } }));
    }

    [Fact]
    public async Task ACrookedPhotoIsPutStraightAndTheAnswerSaysSo()
    {
        // walls and floors, leaning three degrees
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "color=c=0xd0d0d0:s=900x700:d=1", "-vf", "drawgrid=w=90:h=90:t=6:c=0x202020,rotate=3*PI/180:c=0xd0d0d0,crop=640:480", "-frames:v", "1", _film.In("photo3.jpg"));
        Assert.True((await _film.Read("look.check", new { scene = "c003" }))["crooked"]!.GetValue<bool>());

        var edited = await _film.Edit("look.straighten_auto", new { scenes = new[] { "c003" } });

        Assert.True(edited["changed"]!.GetValue<bool>());
        Assert.True(edited["result"]![0]!["straightened"]!.GetValue<bool>());
        Assert.Null(edited["result"]![0]!["why_not"]);
        Assert.NotNull((await _film.Scene("c003")).Look);
    }

    [Fact]
    public async Task AMomentOutsideTheSceneIsRefused()
    {
        Assert.Equal("out-of-range", (await _film.World.Refused("look.picture", new { film = _film.FilmPath, scenes = new[] { "c001" }, moments = new[] { 7 } })).Code);
    }

    [Fact]
    public async Task WhatIsSoAlreadyIsNoEdit()
    {
        await _film.Edit("look.set", new { scenes = new[] { "c001" }, filter = "cine", exposure = 0.4 });
        await _film.IsNoEdit("look.set", new { scenes = new[] { "c001" }, filter = "cine", exposure = 0.4 });
        await _film.IsNoEdit("look.set", new { scenes = new[] { "c002" } });
        await _film.IsNoEdit("video.set", new { scenes = new[] { "v001" }, reverse = false });
        await _film.Edit("map.auto", new { on = true });
        await _film.Edit("map.set", new { seconds = 7, title = "Norte" });
        await _film.IsNoEdit("map.set", new { seconds = 7, title = "Norte" });
        await _film.Edit("text.add", new { template = "big-title", scene = "c002", words = "Hola" });
        await _film.IsNoEdit("text.set", new { text = "t001", words = "Hola" });
    }

    [Fact]
    public async Task TheFilmSaysWhichScenesAreDiptychs()
    {
        using var film = new PictureWorld(_bundle, diptych: true);
        var scenes = (await film.World.Run("scene.list", new { film = film.FilmPath }))["scenes"]!.AsArray();
        Assert.Equal("c001#pair", scenes[0]!["right_photo"]!["id"]!.GetValue<string>());
        Assert.Null(scenes[1]!["right_photo"]);

        await film.Edit("look.set", new { scenes = new[] { "c001#pair" }, filter = "cine" });
        Assert.Equal("cine", (await film.Scene("c001")).Pair!.Look!.Preset);
        Assert.Equal("not-for-the-right-photo", await film.Refused("look.match", new { scenes = new[] { "c001#pair", "c002" } }));
        await film.Edit("text.add", new { template = "big-title", scene = "c001#pair", words = "Hola" });
        Assert.Equal("c001", (await film.Project()).Films[0].TextItems.Single().ClipId);
    }

    [Fact]
    public async Task TheListsAreWhatTheActionsTake()
    {
        var options = await _film.World.Run("look.options", new { });

        Assert.Contains("cine", options["options"]!["filters"]!.AsArray().Select(f => f!["id"]!.GetValue<string>()));
        Assert.True(options["options"]!["image_effects"]!.AsArray().Count > 20);
        Assert.Equal(new[] { "mosaic", "candy", "udnie", "rain-princess", "pointilism" }, options["art_styles"]!.AsArray().Select(s => s!["id"]!.GetValue<string>()));
        Assert.All(options["extras"]!.AsArray(), p => Assert.False(string.IsNullOrEmpty(p!["name"]!.GetValue<string>())));
    }

    /// <summary>A field of a look that the answers do not know would be an error only on the day a film has it: here one has them all.</summary>
    [Fact]
    public async Task EveryFieldOfALookHasItsPlaceInTheAnswer()
    {
        var film = _film.World.Services.Films;
        var open = await film.OpenAsync(_film.World.Checked(_film.FilmPath), CancellationToken.None);
        var json = JsonNode.Parse(open.Json.GetRawText())!;
        var look = JsonNode.Parse("""
            { "preset": "cine", "intensity": 0.5, "lut": "/x/a.cube", "lutIntensity": 0.4, "leak": "warm", "leakAmount": 0.2, "fx": "comic", "fxAmount": 0.3, "crop": { "x": 0, "y": 0, "w": 0.5, "h": 0.5 }, "rotate": 90, "straighten": 2,
              "perspective": { "vertical": 0.1, "horizontal": 0.1, "distortion": 0.1 }, "upscale": "on", "restore": "old", "restoreAmount": 0.5, "colorize": true, "colorizeAmount": 0.5, "artStyle": "candy", "artStyleAmount": 0.5, "frame": { "style": "thin", "color": "#ffffff", "size": 0.1 },
              "curve": { "master": [{ "x": 0, "y": 0 }], "red": [{ "x": 0, "y": 0 }], "green": [{ "x": 0, "y": 0 }], "blue": [{ "x": 0, "y": 0 }] },
              "grading": { "shadows": { "hue": 1, "sat": 0.1, "lum": 0.1 }, "midtones": { "hue": 1 }, "highlights": { "hue": 1 }, "global": { "hue": 1 }, "blending": 0.5, "balance": 0.1 },
              "masks": [{ "id": "m", "kind": "linear", "x0": 0, "y0": 0, "x1": 1, "y1": 1, "enabled": false, "invert": true, "adjust": { "exposure": 1, "contrast": 0.1, "highlights": 0.1, "shadows": 0.1, "warmth": 0.1, "tint": 0.1, "saturation": 0.1, "clarity": 0.1, "sharpen": 0.1, "dehaze": 0.1 } },
                        { "id": "n", "kind": "radial", "cx": 0.5, "cy": 0.5, "rx": 0.1, "ry": 0.1, "angle": 10, "feather": 0.5, "adjust": {} }, { "id": "b", "kind": "brush", "strokes": [], "adjust": {} }],
              "redEye": [{ "x": 0.1, "y": 0.1, "r": 0.01 }], "spots": [{ "id": "s", "kind": "clone", "points": [{ "x": 0.1, "y": 0.1 }], "radius": 0.01, "source": { "x": 0.2, "y": 0.2 } }],
              "erase": [{ "id": "e", "maskWidth": 1, "maskHeight": 1, "mask": "1", "box": { "x": 0, "y": 0, "w": 0.1, "h": 0.1 }, "points": [{ "x": 0.1, "y": 0.1, "add": true }], "quality": "high", "seed": 1 }],
              "portrait": { "enabled": true, "amount": 0.5, "skin": 1, "eyes": 1, "teeth": 1, "centers": [{ "x": 0.1, "y": 0.1 }] }, "backgroundBlur": { "enabled": true, "amount": 0.5, "softness": 0.5, "bloom": 0.5 } }
            """)!.AsObject();
        foreach (var slider in "exposure brightness contrast highlights shadows saturation vibrance warmth tint clarity texture sharpen dehaze denoise vignette grain glow blur".Split(' '))
        {
            look[slider] = 0.1;
        }

        look["hsl"] = new JsonObject("red orange yellow green aqua blue purple magenta".Split(' ').Select(c => KeyValuePair.Create(c, (JsonNode?)new JsonObject { ["h"] = 0.1, ["s"] = 0.1, ["l"] = 0.1 })));
        json["films"]![0]!["tracks"]!["visual"]![0]!["look"] = look;

        using var rules = new RulesHost(_bundle.Command);
        var read = await rules.ReadAsync("look.view", JsonSerializer.SerializeToElement(json), open.Section(null).Id, JsonSerializer.SerializeToElement(new { scene = "c001" }), CancellationToken.None);
        var view = ReadViews.To<SceneLookView>(read);
        Assert.Equal(("a.cube", 0.1, 3), (view.Look!.Lut, view.Look.Mixer!.Magenta!.Luminance, view.Look.Masks!.Count));
        Assert.All(typeof(LookView).GetProperties(), p => Assert.NotNull(p.GetValue(view.Look)));

        Assert.Throws<JsonException>(() => ReadViews.To<PointView>(JsonSerializer.SerializeToElement(new { x = 1, y = 1, note = "new" })));
    }
}
