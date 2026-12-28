using System.Text.Json.Nodes;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The video tools through the server. That they leave what the app's own functions leave is in <c>app/test/agentVideo.test.ts</c>.</summary>
[Collection(AgentCollection.Name)]
public sealed class VideoAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly PictureWorld _film;

    public VideoAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _film = new PictureWorld(bundle);
        Square(_film);
    }

    /// <summary>A white square that crosses a dark picture from left to right.</summary>
    private static void Square(PictureWorld film)
    {
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "color=0x203040:s=320x240:r=25:d=6", "-f", "lavfi", "-i", "color=white:s=40x40:r=25:d=6", "-f", "lavfi", "-i", "sine=frequency=300:duration=6", "-filter_complex", "[0][1]overlay=x='20+40*t':y=100", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-t", "6", film.In("video1.mp4"));
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    [Fact]
    public async Task TheSpeedChangesTheLengthOfTheSceneInOneStep()
    {
        await _film.UndoneInOneStep("video.set", new { scenes = new[] { "v001" }, speed = 2, reverse = true, turn = "left", denoise = "light" });
        var clip = await _film.Scene("v001");
        Assert.Equal(2, VideoFx.SpeedOf(clip));
        Assert.Equal(270, clip.Video!.Rotate);
        Assert.InRange(clip.Duration, 1.7, 2.6);

        var slow = await _film.Edit("video.set", new { scenes = new[] { "v001" }, speed = 0.25 });
        // only 5.5 seconds of the file are left after its beginning
        Assert.InRange(slow["result"]![0]!["seconds"]!.GetValue<double>(), 12, 22.1);
        await _film.Edit("video.set", new { scenes = new[] { "v001" }, reverse = false, ramp_keys = new[] { new { at = 0, speed = 1 }, new { at = 1, speed = 3 } } });

        var view = (await _film.Read("video.view", new { scene = "v001" }))["view"]!;
        Assert.Equal("by-hand", view["ramp"]!.GetValue<string>());
        Assert.False(view["sound"]!["heard"]!.GetValue<bool>());
        Assert.Equal(270, view["turned_degrees"]!.GetValue<int>());
    }

    [Fact]
    public async Task AFilmThatGetsShorterSaysWhatWentWithIt()
    {
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=300:duration=10", "-metadata", "title=Second", _film.In("second.mp3"));
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=400:duration=10", "-metadata", "title=Third", _film.In("third.mp3"));
        await _film.Edit("settings.set", new { photo_seconds = 2.0 });
        await _film.Edit("video.set", new { scenes = new[] { "v001" }, speed = 0.25 });
        await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3"), _film.In("third.mp3") }, wait_seconds = 45 });
        await _film.Edit("layer.add", new { sticker = "heart", at = 20 });
        var sped = await _film.Edit("video.set", new { scenes = new[] { "v001" }, speed = 4 });

        var also = sped["also"]!;
        Assert.InRange(also["seconds_before"]!.GetValue<double>(), 20, 26);
        Assert.Equal(new[] { "Third" }, also["no_longer_there"]!["songs"]!.AsArray().Select(s => s!["title"]!.GetValue<string>()));
        Assert.Equal(new[] { "o001" }, also["moved"]!["layers"]!.AsArray().Select(l => l!.GetValue<string>()));

        // and says nothing when nothing else happened
        Assert.Null((await _film.Edit("video.set", new { scenes = new[] { "v001" }, turn = "left" }))["also"]);
    }

    [Theory]
    [InlineData("video.set", "out-of-range", """{ "scenes": ["v001"], "speed": 20 }""")]
    [InlineData("video.set", "out-of-range", """{ "scenes": ["v001"], "ramp_keys": [{ "at": 0, "speed": 1 }, { "at": 2, "speed": 1 }] }""")]
    [InlineData("video.set", "too-many-values", """{ "scenes": ["v001"], "ramp_keys": [{ "at": 0, "speed": 1 }, { "at": 0.2, "speed": 1 }, { "at": 0.4, "speed": 1 }, { "at": 0.6, "speed": 1 }, { "at": 1, "speed": 1 }] }""")]
    [InlineData("video.set", "video-only", """{ "scenes": ["c001"], "speed": 2 }""")]
    [InlineData("video.set", "one-of", """{ "scenes": ["v001"], "ramp": "end", "ramp_keys": [{ "at": 0, "speed": 1 }, { "at": 1, "speed": 2 }] }""")]
    [InlineData("video.set", "no-scene", """{ "scenes": ["v009"], "speed": 2 }""")]
    [InlineData("video.set", "invalid-arguments", """{ "scenes": ["v001"], "stabilize": "a lot" }""")]
    [InlineData("video.freeze_frame", "outside-scene", """{ "scene": "v001", "at": 30 }""")]
    [InlineData("video.separate_sound", "one-of", """{ "scene": "v001" }""")]
    [InlineData("video.hide_region", "outside-picture", """{ "scene": "v001", "box": { "x": 0.9, "y": 0, "w": 0.2, "h": 0.2 } }""")]
    [InlineData("video.follow", "one-of", """{ "scene": "v001", "at": 1, "box": { "x": 0.1, "y": 0, "w": 0.2, "h": 0.2 } }""")]
    [InlineData("video.follow", "no-text", """{ "scene": "v001", "text": "t001", "at": 1, "box": { "x": 0.1, "y": 0, "w": 0.2, "h": 0.2 } }""")]
    [InlineData("video.erase", "off-by-configuration", """{ "scene": "v001", "marks": [{ "at": 1, "points": [{ "x": 0.5, "y": 0.5 }] }] }""")]
    [InlineData("video.chapter_add", "too-many-values", """{ "scene": "v001", "at": 1, "title": "01234567890123456789012345678901234567890123456789012345678901234567890123456789x" }""")]
    public async Task AWrongRequestSaysHowToPutItRight(string action, string code, string args)
    {
        Assert.Equal(code, await _film.Refused(action, JsonNode.Parse(args)!));
        Assert.Equal(1, _film.Revision);
        Assert.Empty(_film.World.Services.Jobs.All());
    }

    [Fact]
    public async Task AFrameIsFrozenInTheFilmOrSavedAsAPhoto()
    {
        var frozen = await _film.Edit("video.freeze_frame", new { scene = "v001", at = 2, seconds = 3 });
        var added = frozen["result"]!["new_scenes"]!.AsArray();
        Assert.Equal(new[] { "photo", "video" }, added.Select(s => s!["kind"]!.GetValue<string>()).Order());
        var still = (await _film.Project()).Films[0].Tracks.Visual.Single(c => c.Kind == ClipKind.Photo && c.Id == added.Single(s => s!["kind"]!.GetValue<string>() == "photo")!["scene"]!.GetValue<string>());
        Assert.True(File.Exists(still.Source));

        var saved = await _film.Read("video.save_frame", new { scene = "v001", at = 1, @out = "square" });
        Assert.Equal(Path.Combine(_film.World.Out, "square.jpg"), saved["picture"]!.GetValue<string>());
        Assert.Equal(320, saved["about"]!["width"]!.GetValue<int>());
        Assert.True(File.Exists(Path.Combine(_film.World.Out, "square.jpg")));
        Assert.Equal("already-exists", (await _film.World.Refused("video.save_frame", new { film = _film.FilmPath, scene = "v001", at = 1, @out = "square" })).Code);
        Assert.Equal("outside-output", (await _film.World.Refused("video.save_frame", new { film = _film.FilmPath, scene = "v001", at = 1, @out = "../square" })).Code);
    }

    [Fact]
    public async Task APlaceIsHiddenAndFollowed()
    {
        using var searched = new PictureWorld(_bundle, searched: true);
        Square(searched);
        // at 1.5 s of the file (1 s of the scene) the square is at 80
        await searched.UndoneInOneStep("video.hide_region", new { scene = "v001", at = 1, box = new { x = 80 / 320.0, y = 100 / 240.0, w = 0.125, h = 1 / 6.0 } });
        await searched.Edit("video.hide_region", new { scene = "c001", box = new { x = 0.1, y = 0.1, w = 0.2, h = 0.2 } });

        var spec = (await searched.Scene("v001")).FaceBlur!;
        var keys = spec.Manual.Single().Keys;
        // the centre of the square is at (40 + 40 t) / 320
        Assert.All(keys, k => Assert.InRange(k.X - ((40 + (40 * k.T)) / 320), -0.03, 0.03));
        Assert.True(keys[^1].T - keys[0].T > 3);
        var faces = (await searched.Read("video.view", new { scene = "v001" }))["view"]!["faces"]!["faces"]!.AsArray();
        Assert.True(faces.Single()!["by_hand"]!.GetValue<bool>());
        await searched.Edit("video.face_change", new { scene = "v001", items = new[] { 1 }, change = "show" });
        Assert.Equal(new[] { "m1" }, (await searched.Scene("v001")).FaceBlur!.Removed);
        await searched.Edit("video.face_change", new { scene = "v001", items = new[] { 1 }, change = "remove" });
        Assert.Empty((await searched.Scene("v001")).FaceBlur!.Manual);
        Assert.Single((await searched.Scene("c001")).FaceBlur!.Manual);
        Assert.Equal("no-item", await searched.Refused("video.face_change", new { scene = "v001", items = new[] { 1 }, change = "show" }));
    }

    [Fact]
    public async Task WhatNeedsAModelSaysWhichPackBeforeStarting()
    {
        if (ModelFeatures.All().Any(f => f.Available))
        {
            return;
        }

        foreach (var (action, args, pack) in new (string, object, string)[]
        {
            ("video.set", new { scenes = new[] { "v001" }, slow_quality = "rife" }, "slow-motion"),
            ("video.separate_sound", new { scene = "v001", preset = "voices-only" }, "sound-separation"),
            ("video.hide_faces", new { scene = "v001" }, "faces"),
            // the film could not be made afterwards
            ("video.hide_region", new { scene = "v001", box = new { x = 0.1, y = 0.1, w = 0.1, h = 0.1 } }, "faces"),
        })
        {
            Assert.Equal("model-missing", await _film.Refused(action, args));
            var error = await _film.World.Refused(action, Asked(args));
            Assert.Contains(Loc.T("mcp.extra." + pack), error.Message);
        }

        using var allowed = new PictureWorld(_bundle, s => s with { VideoErase = true });
        Assert.Equal("model-missing", await allowed.Refused("video.erase", new { scene = "v001", marks = new[] { new { at = 1, points = new[] { new { x = 0.5, y = 0.5 } } } } }));
        Assert.Equal("one-of", await allowed.Refused("video.erase", new { scene = "v001", marks = new[] { new { at = 1 } } }));
        Assert.Empty(_film.World.Services.Jobs.All());
        // what needs none goes on
        Assert.False((await _film.Edit("video.separate_sound", new { scene = "v001", preset = "original" }))["changed"]!.GetValue<bool>());
        Assert.False((await _film.Edit("video.hide_faces", new { scene = "v001", enabled = false }))["changed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ChaptersOfAVideoAreNamedOnlyToWhoMaySeePlaces()
    {
        await _film.UndoneInOneStep("video.chapter_add", new { scene = "v001", at = 1, title = "Cala secreta" });
        await _film.Edit("video.chapter_add", new { scene = "v001", at = 3 });
        await _film.Edit("video.chapter_change", new { scene = "v001", chapter = 2, title = "El faro" });
        Assert.Equal(new[] { "Cala secreta", "El faro" }, (await _film.Scene("v001")).ChapterMarks!.Select(m => m.Title));

        var chapters = (await _film.Read("video.view", new { scene = "v001" }))["view"]!["chapters"]!;
        Assert.Equal(3, chapters[1]!["at"]!.GetValue<double>());
        Assert.DoesNotContain("Cala", chapters.ToJsonString());
    }

    [Fact]
    public async Task AVideoIsMeasured()
    {
        var check = await _film.Read("video.check", new { scene = "v001" });
        Assert.Equal(6, check["file_seconds"]!.GetValue<double>(), 0.2);
        Assert.False(check["shaky"]!.GetValue<bool>());
        var options = await _film.World.Run("video.options", new { });
        Assert.Equal(new[] { "end", "centre", "smooth" }, options["options"]!["ramps"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        Assert.False(options["removals"]!["switched_on"]!.GetValue<bool>());
    }

    private JsonNode Asked(object args)
    {
        var node = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args))!.AsObject();
        node["film"] = _film.FilmPath;
        node["revision"] = 1;
        return node;
    }
}
