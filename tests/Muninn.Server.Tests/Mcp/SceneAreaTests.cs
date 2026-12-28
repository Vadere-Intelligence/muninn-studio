using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The sections and the scenes of a film through the agent server: what each action changes, what it refuses and that one step back undoes it.</summary>
[Collection(AgentCollection.Name)]
public sealed class SceneAreaTests : IDisposable
{
    private readonly PictureWorld _film;

    public SceneAreaTests(RulesBundle bundle)
    {
        _film = new PictureWorld(bundle, songSeconds: 60);
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    [Fact]
    public async Task TheFilmIsReadAsAShortListOfScenes()
    {
        var all = await _film.Read("scene.list", new { });
        Assert.Equal(new[] { "c001", "c002", "c003", "v001" }, Ids(all));
        Assert.Equal(4, all["scenes_in_section"]!.GetValue<int>());
        Assert.Null(all["next_position"]);
        var scenes = all["scenes"]!.AsArray();
        Assert.Equal("photo1.jpg", scenes[0]!["file"]!.GetValue<string>());
        Assert.Equal("video", scenes[3]!["kind"]!.GetValue<string>());
        // they come one after the other
        Assert.True(scenes[1]!["start_seconds"]!.GetValue<double>() > scenes[0]!["start_seconds"]!.GetValue<double>());

        var part = await _film.Read("scene.list", new { from_position = 2, most = 1 });
        Assert.Equal(new[] { "c002" }, Ids(part));
        Assert.Equal(3, part["next_position"]!.GetValue<int>());
        Assert.Equal(3, part["scenes_found"]!.GetValue<int>());

        Assert.Equal(new[] { "c001" }, Ids(await _film.Read("scene.list", new { to_seconds = 1.0 })));
        Assert.Equal("v001", Ids(await _film.Read("scene.list", new { from_seconds = all["duration_seconds"]!.GetValue<double>() - 0.5 })).Last());
        Assert.Equal(new[] { "c003" }, Ids(await _film.Read("scene.list", new { scenes = new[] { "c003" } })));
        Assert.Equal("no-scene", await RefusedLook("scene.list", new { film = _film.FilmPath, scenes = new[] { "c999" } }));
        Assert.Equal("no-section", await RefusedLook("scene.list", new { film = _film.FilmPath, section = 2 }));
        Assert.Equal("out-of-range", await RefusedLook("scene.list", new { film = _film.FilmPath, most = 1000 }));
    }

    [Fact]
    public async Task OneSceneIsSeenWhole()
    {
        await _film.Edit("scene.camera", new { scenes = new[] { "c001" }, move = "in" });
        var photo = await _film.Read("scene.view", new { scene = "c001" });
        Assert.Equal("in", photo["camera"]!["move"]!.GetValue<string>());
        Assert.Equal(0.7, photo["camera"]!["points"]![1]!["size"]!.GetValue<double>());
        Assert.False(photo["fixed_length"]!.GetValue<bool>());
        Assert.Null(photo["place"]);

        var video = await _film.Read("scene.view", new { scene = "v001" });
        Assert.Equal(0.5, video["video"]!["from"]!.GetValue<double>());
        Assert.True(video["video"]!["has_sound"]!.GetValue<bool>());

        Assert.Equal(8, (await _film.World.Run("scene.options", new { }))["camera_moves"]!.AsArray().Count);
    }

    [Fact]
    public async Task ScenesMoveGoAwayAndAreCopied()
    {
        await _film.UndoneInOneStep("scene.move", new { scenes = new[] { "v001", "c003" }, before = "c001" });
        Assert.Equal(new[] { "c003", "v001", "c001", "c002" }, await Order());
        await _film.Edit("scene.move", new { scenes = new[] { "c003" } });
        Assert.Equal(new[] { "v001", "c001", "c002", "c003" }, await Order());

        var copied = await _film.Edit("scene.copy", new { scenes = new[] { "c001" }, after = "c003" });
        var copy = copied["new_scenes"]![0]!.GetValue<string>();
        Assert.Equal(new[] { "v001", "c001", "c002", "c003", copy }, await Order());

        await _film.UndoneInOneStep("scene.remove", new { scenes = new[] { copy, "c002" } });
        Assert.Equal(new[] { "v001", "c001", "c003" }, await Order());
        Assert.Contains((await _film.Read("scene.left_out", new { }))["items"]!.AsArray(), i => i!["file"]!.GetValue<string>().EndsWith("photo2.jpg", StringComparison.Ordinal));

        Assert.Equal("needs-a-scene", await _film.Refused("scene.remove", new { scenes = new[] { "v001", "c001", "c003" } }));
        Assert.Equal("no-scene", await _film.Refused("scene.move", new { scenes = new[] { "c002" } }));
        Assert.Equal("too-few-values", await _film.Refused("scene.remove", new { scenes = Array.Empty<string>() }));
    }

    [Fact]
    public async Task APhotoIsSeenForTheSecondsAskedAndAVideoIsTrimmed()
    {
        await _film.UndoneInOneStep("scene.length", new { scenes = new[] { "c002" }, seconds = 5.5 });
        Assert.Equal(5.5, await Seen("c002"), 1);
        Assert.True((await _film.Scene("c002")).DurationLocked);
        await _film.Edit("scene.length", new { scenes = new[] { "c002" } });
        Assert.False((await _film.Scene("c002")).DurationLocked);

        await _film.Edit("scene.trim", new { scene = "v001", from = 1.0, to = 4.5 });
        Assert.Equal(1.0, (await _film.Scene("v001")).In);
        // the music has a word in the transitions, which take a little of every scene
        Assert.InRange(await Seen("v001"), 3.3, 3.7);

        Assert.Equal("trim-a-video", await _film.Refused("scene.length", new { scenes = new[] { "v001" }, seconds = 3.0 }));
        Assert.Equal("out-of-range", await _film.Refused("scene.length", new { scenes = new[] { "c001" }, seconds = 0.2 }));
        Assert.Equal("wrong-part", await _film.Refused("scene.trim", new { scene = "v001", from = 1.0, to = 1.2 }));
        Assert.Equal("wrong-part", await _film.Refused("scene.trim", new { scene = "v001", from = 1.0, to = 60.0 }));
        Assert.Equal("video-only", await _film.Refused("scene.trim", new { scene = "c001", from = 1.0, to = 2.0 }));
    }

    /// <summary>The seconds are kept, but the film goes on being as long as its music: the scene is not seen for what was asked.</summary>
    [Fact]
    public async Task ALengthInAFilmKeptAsLongAsItsMusicSaysSo()
    {
        Assert.Null((await _film.Edit("scene.length", new { scenes = new[] { "c002" }, seconds = 4.0 }))["result"]?["note"]);
        _film.World.Media();
        var fitted = _film.World.Film("fitted.muninn", p => p with { Films = p.Films.Select(f => f with { Timing = f.Timing with { FitToMusic = true } }).ToList() });

        var set = await _film.World.Run("scene.length", new { film = fitted, revision = 1, scenes = new[] { "c002" }, seconds = 5.5 });

        Assert.Equal(Muninn.Core.Localization.Loc.T("mcp.montage.kept-fitted"), set["result"]!["note"]!.GetValue<string>());
        // given back to Muninn, there is nothing to say
        Assert.Null((await _film.World.Run("scene.length", new { film = fitted, revision = 2, scenes = new[] { "c002" } }))["result"]?["note"]);
    }

    /// <summary>They stay in the project without their scene, where nobody sees them.</summary>
    [Fact]
    public async Task TheTextsAndLayersThatGoWithASceneAreTold()
    {
        var text = (await _film.Edit("text.add", new { template = "big-title", scene = "c002", words = "Hello" }))["result"]!["text"]!.GetValue<string>();
        await _film.Edit("layer.add", new { scene = "c002", sticker = "heart" });
        var layer = Assert.Single((await _film.Project()).Films[0].Overlays).Id;

        var removed = await _film.Edit("scene.remove", new { scenes = new[] { "c002" } });

        var gone = removed["also"]!["no_longer_there"]!;
        Assert.Equal(text, Assert.Single(gone["texts"]!.AsArray())!.GetValue<string>());
        Assert.Equal(layer, Assert.Single(gone["layers"]!.AsArray())!.GetValue<string>());
        // nobody sees them any more: they are not among those of the film
        var (texts, layers) = ((await _film.Read("text.view", new { }))["view"]!, (await _film.Read("layer.view", new { }))["view"]!);
        Assert.DoesNotContain(texts["texts"]!.AsArray(), t => t!["id"]!.GetValue<string>() == text);
        Assert.Equal(text, Assert.Single(texts["of_scenes_taken_out"]!.AsArray())!.GetValue<string>());
        Assert.DoesNotContain(layers["layers"]!.AsArray(), l => l!["id"]!.GetValue<string>() == layer);
        Assert.Equal(layer, Assert.Single(layers["of_scenes_taken_out"]!.AsArray())!.GetValue<string>());
        Assert.Null((await _film.Edit("scene.remove", new { scenes = new[] { "c003" } }))["also"]?["no_longer_there"]);
    }

    [Fact]
    public async Task ASceneIsCutInTwo()
    {
        var cut = await _film.Edit("scene.split", new { scene = "v001", at = 1.5 });
        var second = cut["new_scenes"]!.AsArray().Single()!.GetValue<string>();
        Assert.Equal(new[] { "c001", "c002", "c003", "v001", second }, await Order());
        Assert.Equal(2.0, (await _film.Scene(second)).In, 2);
        Assert.Equal(1, (await _film.World.Services.Films.OpenAsync(_film.World.Checked(_film.FilmPath), CancellationToken.None)).UndoSteps);

        Assert.Equal("cannot-split", await _film.Refused("scene.split", new { scene = "c001", at = 0.1 }));
        Assert.Equal("cannot-split", await _film.Refused("scene.split", new { scene = "c001", at = 600.0 }));
    }

    [Fact]
    public async Task TheCameraDoesWhatItIsTold()
    {
        await _film.Edit("scene.camera", new { scenes = new[] { "c001", "c002" }, move = "still" });
        Assert.Null((await _film.Scene("c001")).KenBurns);

        // the picture is not left when the place asked for is too near its edge
        await _film.Edit("scene.camera", new { scenes = new[] { "c001" }, points = new object[] { new { x = 0.5, y = 0.5, size = 1.0 }, new { x = 0.95, y = 0.4, size = 0.4, hold = 1.0, speed = "slow" } } });
        var move = (await _film.Scene("c001")).KenBurns!;
        Assert.Equal((0.6, 0.2, 0.4), (Math.Round(move.To.X, 3), Math.Round(move.To.Y, 3), move.To.W));
        Assert.Equal((1.0, 0.5), (move.Timing![1].Hold, move.Timing[1].Speed));

        var before = await Seen("c001");
        await _film.Edit("scene.camera", new { scenes = new[] { "c001" }, fit_length = true });
        Assert.NotEqual(before, await Seen("c001"));
        Assert.True((await _film.Scene("c001")).DurationLocked);

        await _film.UndoneInOneStep("scene.auto_camera", new { scenes = new[] { "c002" }, to = "automatic", wait_seconds = 45 });
        Assert.NotNull((await _film.Scene("c002")).KenBurns);

        Assert.Equal("one-of", await _film.Refused("scene.camera", new { scenes = new[] { "c001" } }));
        Assert.Equal("one-of", await _film.Refused("scene.camera", new { scenes = new[] { "c001" }, move = "in", points = new[] { new { x = 0.5, y = 0.5, size = 1.0 }, new { x = 0.5, y = 0.5, size = 1.0 } } }));
        Assert.Equal("out-of-range", await _film.Refused("scene.camera", new { scenes = new[] { "c001" }, points = new[] { new { x = 0.5, y = 0.5, size = 1.0 }, new { x = 0.5, y = 0.5, size = 0.05 } } }));
        Assert.Equal("photo-only", await _film.Refused("scene.auto_camera", new { scenes = new[] { "v001" }, to = "automatic" }));
        Assert.Equal("not-wide", await _film.Refused("scene.panorama", new { scene = "c001", show = "pan" }));
    }

    [Theory]
    [InlineData("scene.auto_camera", """{"scenes":["c001"],"to":"faces"}""")]
    [InlineData("scene.depth", """{"scenes":["c001"]}""")]
    public async Task WithoutItsModelAnActionSaysWhatToInstallAndChangesNothing(string action, string args)
    {
        Assert.Equal("model-missing", await _film.Refused(action, JsonNode.Parse(args)!));
        Assert.Equal(0, (await _film.World.Services.Films.OpenAsync(_film.World.Checked(_film.FilmPath), CancellationToken.None)).UndoSteps);
    }

    [Fact]
    public async Task WhatNeedsTheModelsToLookSaysSo()
    {
        Assert.Equal("model-missing", await RefusedLook("scene.prepare_search", new { film = _film.FilmPath }));
        Assert.Equal("model-missing", await RefusedLook("scene.people", new { film = _film.FilmPath }));

        // a date needs none
        var found = await _film.Read("scene.search", new { query = "july 2026" });
        Assert.False(found["by_what_they_show"]!.GetValue<bool>());
        Assert.NotNull(found["needs_extras"]);
        Assert.Equal(3, found["photos_found"]!.GetValue<int>());
        Assert.All(found["photos"]!.AsArray(), p => Assert.Null(p!["place"]));
        Assert.Null(found["note"]);

        // one of its days; and the list tells when each was taken
        var when = (await _film.Read("scene.list", new { }))["scenes"]!.AsArray().Where(s => s!["taken_at"] is not null).ToDictionary(s => s!["id"]!.GetValue<string>(), s => s!["taken_at"]!.GetValue<DateTimeOffset>());
        Assert.NotEmpty(when);
        var day = when.First().Value;
        found = await _film.Read("scene.search", new { query = day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Equal(when.Count(w => w.Value.Date == day.Date), found["photos_found"]!.GetValue<int>());
        Assert.Null(found["note"]);
        found = await _film.Read("scene.search", new { query = $"{(day.Day == 28 ? 27 : 28)} july 2026" });
        Assert.Equal(0, found["photos_found"]!.GetValue<int>());

        // what cannot be searched for is not found, and it is said why
        found = await _film.Read("scene.search", new { query = "zzz" });
        Assert.Equal(0, found["photos_found"]!.GetValue<int>());
        Assert.Empty(found["photos"]!.AsArray());
        Assert.Contains("extras", found["note"]!.GetValue<string>());
        found = await _film.Read("scene.search", new { query = "a dog in july 2026" });
        Assert.Equal(3, found["photos_found"]!.GetValue<int>());
        Assert.NotNull(found["note"]);
    }

    /// <summary>Muninn does not write such a film, and a hand can.</summary>
    [Fact]
    public async Task TwoScenesWithTheSameIdAreListedEachWithItsDate()
    {
        var film = _film.World.Film("twice.muninn", p => p with { Films = new List<Film> { p.Films[0] with { Tracks = p.Films[0].Tracks with { Visual = p.Films[0].Tracks.Visual.Take(2).Select((c, i) => c with { Id = "c001", TakenAt = new DateTime(2024, 6, 10 + i, 12, 0, 0) }).ToList() } } } });

        var scenes = (await _film.World.Run("scene.list", new { film }))["scenes"]!.AsArray();

        Assert.Equal(new[] { 10, 11 }, scenes.Select(s => s!["taken_at"]!.GetValue<DateTimeOffset>().Day));
    }

    /// <summary>A film made without the models has no dates of its own: they are in the photos.</summary>
    [Fact]
    public async Task AFilmMadeWithoutModelsIsSearchedByTheDatesOfItsPhotos()
    {
        var photos = Enumerable.Range(1, 3).Select(i => _film.In($"photo{i}.jpg")).ToList();
        TestPhotos.Date(photos[0], "2024:06:10 10:00:00");
        TestPhotos.Date(photos[1], "2024:06:11 10:00:00");

        var film = _film.World.Film("undated.muninn", p => p with { Films = new List<Film> { p.Films[0] with { Excluded = new List<ExcludedMedia> { new(photos[1], ClipKind.Photo, new List<string>()) }, Tracks = p.Films[0].Tracks with { Visual = p.Films[0].Tracks.Visual.Where(c => c.Source == photos[0] || c.Source == photos[2]).Select(c => c with { TakenAt = null }).ToList() } } } });

        Assert.Equal(2, (await _film.World.Run("scene.search", new { film, query = "june 2024" }))["photos_found"]!.GetValue<int>());
        Assert.Equal(2, (await _film.World.Run("scene.search", new { film, query = "10 to 11 june 2024" }))["photos_found"]!.GetValue<int>());
        var found = Assert.Single((await _film.World.Run("scene.search", new { film, query = "10 june 2024" }))["photos"]!.AsArray())!;
        Assert.Equal("photo1.jpg", found["file"]!.GetValue<string>());
        Assert.Equal("photo2.jpg", Assert.Single((await _film.World.Run("scene.search", new { film, query = "2024-06-11" }))["photos"]!.AsArray())!["file"]!.GetValue<string>());

        var scenes = (await _film.World.Run("scene.list", new { film }))["scenes"]!.AsArray();
        Assert.Equal(new DateTime(2024, 6, 10, 10, 0, 0), scenes[0]!["taken_at"]!.GetValue<DateTimeOffset>().DateTime);
        // the time of its file is no date of a photo
        Assert.Null(scenes[1]!["taken_at"]);
        Assert.Equal(2024, (await _film.World.Run("scene.view", new { film, scene = "c001" }))["taken_at"]!.GetValue<DateTimeOffset>().Year);
    }

    [Fact]
    public async Task ASearchDoesNotTellAPlaceTheAgentMayNotKnow()
    {
        async Task<string> Found(string query)
        {
            return (await _film.Read("scene.search", new { query })).ToJsonString();
        }

        Assert.Equal(await Found("Nowhereland"), await Found("Luarca"));
        Assert.Equal(await Found("Nowhereland july 2026"), await Found("Luarca july 2026"));

        _film.World.Restart();
        _film.World.Settings = _film.World.Settings with { PlaceNames = true };
        Assert.Contains("\"photos_found\":1", await Found("Luarca july 2026"));
    }

    [Fact]
    public async Task OnePhotoDoesNotDoWhatIsForOthers()
    {
        Assert.Equal("no-motion", await _film.Refused("scene.motion", new { scenes = new[] { "c001" }, show = "motion" }));
        Assert.Equal("cannot-pair", await _film.Refused("scene.pair", new { scene = "c001", change = "join" }));
        Assert.Equal("no-pair", await _film.Refused("scene.pair", new { scene = "c001", change = "swap" }));
        Assert.Equal("no-stitcher", await _film.Refused("scene.join_panorama", new { scenes = new[] { "c001", "c002" } }));
    }

    [Fact]
    public async Task TheTransitionsChange()
    {
        // the first edit gives this film, which was written by hand, its transitions
        await _film.Edit("scene.vary_transitions", new { seed = 7 });
        await _film.UndoneInOneStep("scene.transition", new { scenes = new[] { "c001", "c002" }, transition = "fade", seconds = 1.2 });
        var first = (await _film.Scene("c001")).Transition!;
        Assert.Equal(("fade", 1.2, true), (first.Name, first.Duration, first.Locked));

        await _film.Edit("scene.transition", new { scenes = new[] { "c002" }, seconds = 0.0 });
        Assert.Equal(0, (await _film.Scene("c002")).Transition!.Duration);

        await _film.Edit("scene.transition", new { like_scene = "c001" });
        Assert.Equal(1.2, (await _film.Scene("c003")).Transition!.Duration);

        await _film.Edit("scene.transition", new { random = true, never = new[] { "fade" } });
        Assert.All((await _film.Project()).Films[0].Tracks.Visual.Take(3), c => Assert.NotEqual("fade", c.Transition!.Name));

        await _film.Edit("scene.transition", new { automatic = true });
        Assert.False((await _film.Scene("c001")).Transition!.Locked);

        Assert.Equal("no-transition-called", await _film.Refused("scene.transition", new { transition = "nothing-like-it" }));
        Assert.Equal("one-of", await _film.Refused("scene.transition", new { transition = "fade", random = true }));
        Assert.Equal("one-of", await _film.Refused("scene.transition", new { }));
        Assert.Equal("no-transition", await _film.Refused("scene.transition", new { scenes = new[] { "v001" }, seconds = 1.0 }));
        Assert.Equal("out-of-range", await _film.Refused("scene.transition", new { seconds = 9.0 }));
    }

    [Fact]
    public async Task TheVideoAndTheMusicAreHeardAsAsked()
    {
        await _film.UndoneInOneStep("scene.sound", new { scenes = new[] { "v001" }, volume = 0.4, music = 0.2 });
        var video = await _film.Scene("v001");
        Assert.Equal((0.4, 0.2), (video.Volume, video.MusicUnderVideo));
        await _film.Edit("scene.sound", new { scenes = new[] { "v001" }, music_as_the_film = true });
        Assert.Null((await _film.Scene("v001")).MusicUnderVideo);
        Assert.Equal("video-only", await _film.Refused("scene.sound", new { scenes = new[] { "c001" }, volume = 0.4 }));
    }

    [Fact]
    public async Task TheOpeningSaysWhatIsAsked()
    {
        await _film.UndoneInOneStep("scene.opening", new { show = true, title = "Our summer", subtitle = "July 2026" });
        var intro = (await _film.Project()).Films[0].Intro!;
        Assert.Equal(("Our summer", "July 2026", true), (intro.Place, intro.Date, intro.Enabled));
        // it had none: the slide was not there when the film was put together
        await _film.Edit("scene.opening", new { transition = "fade", transition_seconds = 1.5 });
        intro = (await _film.Project()).Films[0].Intro!;
        Assert.Equal(("fade", true), (intro.Transition!.Name, intro.Transition.Locked));
        Assert.InRange(intro.Transition.Duration, 0.5, 1.5);

        await _film.Edit("scene.opening", new { show = false });
        Assert.False((await _film.Project()).Films[0].Intro!.Enabled);
        Assert.Equal("no-transition-called", await _film.Refused("scene.opening", new { transition = "nothing-like-it" }));
    }

    [Fact]
    public async Task PhotosAndVideosAreAddedAndComeBack()
    {
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240,hue=h=200", "-frames:v", "1", _film.In("photo9.jpg"));
        Directory.CreateDirectory(_film.In("more"));
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240,hue=h=250", "-frames:v", "1", _film.In("more/photo10.jpg"));
        await File.WriteAllTextAsync(_film.In("more/broken.jpg"), "not a picture");

        var added = await _film.Edit("scene.add_media", new { files = new[] { _film.In("photo9.jpg"), _film.In("photo1.jpg") }, folders = new[] { _film.In("more") }, wait_seconds = 45 });
        Assert.Equal(2, added["result"]!["scenes_added"]!.GetValue<int>());
        Assert.Equal(1, added["result"]!["already_in_the_film"]!.GetValue<int>());
        Assert.Equal("broken.jpg", added["result"]!["left_out"]![0]!["file"]!.GetValue<string>());
        Assert.Equal(6, (await Order()).Count);

        await _film.Edit("scene.remove", new { scenes = new[] { "c002" } });
        var left = (await _film.Read("scene.left_out", new { }))["items"]!.AsArray();
        var position = left.Single(i => i!["file"]!.GetValue<string>().EndsWith("photo2.jpg", StringComparison.Ordinal))!["position"]!.GetValue<int>();
        var back = await _film.Edit("scene.bring_back", new { items = new[] { position }, wait_seconds = 45 });
        Assert.Equal(1, back["result"]!["scenes_added"]!.GetValue<int>());
        Assert.Equal(6, (await Order()).Count);

        Assert.Equal("nothing-to-add", await _film.Refused("scene.add_media", new { }));
        Assert.Equal("no-left-out", await _film.Refused("scene.bring_back", new { items = new[] { 99 } }));
        Assert.Equal("path-not-allowed", await _film.Refused("scene.add_media", new { files = new[] { Path.Combine(_film.World.Private, "x.jpg") } }));
    }

    [Fact]
    public async Task TheSubtitlesThatStayBehindAreTold()
    {
        await _film.Edit("scene.vary_transitions", new { seed = 7 });
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=300:duration=1", _film.In("hello.wav"));
        await _film.Edit("voice.add", new { files = new[] { _film.In("hello.wav") }, at = 8.0 });
        await _film.Edit("subtitles.write", new { lines = new[] { new { start = 8.0, end = 9.0, text = "Hello" } } });

        var removed = await _film.Edit("scene.remove", new { scenes = new[] { "c001" } });

        Assert.Contains("subtitles.change", removed["result"]!["note"]!.GetValue<string>());
        Assert.Null((await _film.Edit("scene.remove", new { scenes = new[] { "c002" }, keep_the_rest_in_place = true }))["result"]);
    }

    [UnixFact(Needs.Links)]
    public async Task WhatCannotBeReadInAFolderIsNamedAndTheRestGoesIn()
    {
        Directory.CreateDirectory(_film.In("linked"));
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240,hue=h=250", "-frames:v", "1", _film.In("linked/photo10.jpg"));
        var secret = Path.Combine(_film.World.Private, "secret.jpg");
        File.Copy(_film.In("photo1.jpg"), secret);
        File.CreateSymbolicLink(_film.In("linked/elsewhere.jpg"), secret);
        // and a photo whose clip is somewhere else
        File.Copy(_film.In("photo2.jpg"), _film.In("linked/live.jpg"));
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", Path.Combine(_film.World.Private, "live.mov"));
        File.CreateSymbolicLink(_film.In("linked/live.mov"), Path.Combine(_film.World.Private, "live.mov"));

        var added = await _film.Edit("scene.add_media", new { folders = new[] { _film.In("linked") }, wait_seconds = 45 });

        Assert.Equal(1, added["result"]!["scenes_added"]!.GetValue<int>());
        Assert.Equal("live.jpg", Assert.Single(added["result"]!["left_out"]!.AsArray())!["file"]!.GetValue<string>());
        Assert.Equal(2, added["result"]!["links_out_of_the_allowed_folders"]!.GetValue<int>());
        Assert.Equal("clip-outside", await _film.Refused("scene.add_media", new { files = new[] { _film.In("linked/live.jpg") } }));
    }

    [Fact]
    public async Task WhatChangesNothingSaysSo()
    {
        await _film.Edit("scene.vary_transitions", new { seed = 7 });
        for (var i = 0; i < 2; i++)
        {
            Assert.False((await _film.Edit("scene.vary_transitions", new { seed = 7 }))["changed"]!.GetValue<bool>());
        }

        Assert.True((await _film.Edit("scene.vary_transitions", new { seed = 8 }))["changed"]!.GetValue<bool>());
        var again = await _film.Edit("scene.add_media", new { files = new[] { _film.In("photo1.jpg"), _film.In("video1.mp4") }, wait_seconds = 45 });
        Assert.False(again["changed"]!.GetValue<bool>());
        Assert.Equal(2, again["result"]!["already_in_the_film"]!.GetValue<int>());
    }

    [Fact]
    public async Task AVideoStaysWithItsBestMoments()
    {
        var found = await _film.Read("scene.find_moments", new { scene = "v001", seconds = 3.0, wait_seconds = 45 });
        var part = found["parts"]![0]!;
        Assert.InRange(part["end"]!.GetValue<double>() - part["start"]!.GetValue<double>(), 2, 4.5);

        var kept = await _film.Edit("scene.keep_moments", new { scene = "v001", parts = new[] { new { start = 0.5, end = 1.5 }, new { start = 3.0, end = 4.5 } } });
        var second = kept["new_scenes"]!.AsArray().Single()!.GetValue<string>();
        Assert.Equal(3.0, (await _film.Scene(second)).In);
        Assert.Equal("wrong-part", await _film.Refused("scene.keep_moments", new { scene = "v001", parts = new[] { new { start = 0.5, end = 90.0 } } }));
    }

    [Fact]
    public async Task AFilmHasSections()
    {
        var other = _film.World.Film("other.muninn", p => p with { Name = "Winter", Films = new List<Film> { p.Films[0] with { Name = "Winter", Tracks = p.Films[0].Tracks with { Visual = p.Films[0].Tracks.Visual.Take(2).ToList(), Audio = p.Films[0].Tracks.Audio.Select(t => t with { Songs = t.Songs.Take(1).ToList() }).ToList() } } }, Output = p.Output.WithCanvas("1:1") });
        var before = await _film.Project();

        var added = await _film.Edit("section.add", new { from = other, wait_seconds = 45 });
        Assert.Equal(2, added["film"]!["sections"]!.AsArray().Count);
        Assert.Equal("Winter", added["film"]!["sections"]![1]!["title"]!.GetValue<string>());
        // the film keeps its shape, and what it had
        var now = await _film.Project();
        Assert.Equal(before.Output, now.Output);
        Assert.Equal(before.Films[0].Tracks.Visual.Select(c => c.Id), now.Films[0].Tracks.Visual.Select(c => c.Id));

        await _film.Edit("section.rename", new { section = 2, title = "Snow" });
        await _film.Edit("section.move", new { section = 2, position = 1 });
        Assert.Equal(new[] { "Snow", "Summer" }, (await _film.Project()).Films.Select(f => f.Name));

        await _film.UndoneInOneStep("section.move_scenes", new { section = 2, scenes = new[] { "c002", "v001" }, to_section = 1 });
        Assert.Equal(new[] { 4, 2 }, (await _film.Project()).Films.Select(f => f.Tracks.Visual.Count));
        await _film.Edit("scene.copy", new { section = 2, scenes = new[] { "c001" }, to_section = 1 });
        Assert.Equal(new[] { 5, 2 }, (await _film.Project()).Films.Select(f => f.Tracks.Visual.Count));

        Assert.Equal("section-needed", await _film.Refused("section.remove", new { }));
        Assert.Equal("section-needed", await _film.Refused("scene.move", new { scenes = new[] { "c001" } }));
        Assert.Equal("no-section", await _film.Refused("section.rename", new { section = 7, title = "x" }));
        Assert.Equal("bad-position", await _film.Refused("section.move", new { section = 1, position = 3 }));
        Assert.Equal("same-section", await _film.Refused("section.move_scenes", new { section = 2, scenes = new[] { "c001" }, to_section = 2 }));
        Assert.Equal("all-scenes", await _film.Refused("section.move_scenes", new { section = 2, scenes = new[] { "c001", "c003" }, to_section = 1 }));
        Assert.Equal("empty-value", await _film.Refused("section.rename", new { section = 1, title = "  " }));

        await _film.Edit("section.remove", new { section = 1 });
        Assert.Equal("last-section", await _film.Refused("section.remove", new { }));
    }

    [Fact]
    public async Task WhatThereIsNoDateOfIsToldWithoutIt()
    {
        await _film.Edit("scene.remove", new { scenes = new[] { "c002" } });
        File.Delete(_film.In("photo2.jpg"));
        var left = (await _film.Read("scene.left_out", new { }))["items"]!.AsArray().Single();
        Assert.Null(left!["taken_at"]);

        var undated = _film.World.Film("undated.muninn", p => p with { Films = new List<Film> { p.Films[0] with { Tracks = p.Films[0].Tracks with { Visual = p.Films[0].Tracks.Visual.Take(1).Select(c => c with { Place = new ClipPlace("Luarca", "Asturias", "España", 43.5421, -6.5357) }).ToList() } } } });
        _film.World.Restart();
        _film.World.Settings = _film.World.Settings with { PlaceNames = true };
        var found = await _film.World.Run("scene.search", new { film = undated, query = "luarca" });
        Assert.Null(Assert.Single(found["photos"]!.AsArray())!["taken_at"]);
    }

    private async Task<string> RefusedLook(string action, object args)
    {
        return (await _film.World.Refused(action, args)).Code;
    }

    private static IEnumerable<string> Ids(JsonNode list)
    {
        return list["scenes"]!.AsArray().Select(s => s!["id"]!.GetValue<string>());
    }

    private async Task<List<string>> Order()
    {
        return (await _film.Project()).Films[0].Tracks.Visual.Select(c => c.Id).ToList();
    }

    private async Task<double> Seen(string scene)
    {
        return (await _film.Read("scene.list", new { scenes = new[] { scene } }))["scenes"]![0]!["seconds"]!.GetValue<double>();
    }
}
