using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The maps through the server. That they are what the app's own functions leave is in <c>app/test/agentMap.test.ts</c>.</summary>
[Collection(AgentCollection.Name)]
public sealed class MapAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly PictureWorld _film;

    public MapAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _film = new PictureWorld(bundle);
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    [Fact]
    public async Task TheMapIsMadeChangedAndTakenAway()
    {
        await _film.UndoneInOneStep("map.auto", new { on = true });
        var view = (await _film.Read("map.view", new { }))["view"]!;
        var map = Assert.Single(view["maps"]!.AsArray())!;
        Assert.True(map["refreshed_by_itself"]!.GetValue<bool>());
        Assert.Equal(new[] { "c001" }, map["stops"]![0]!["scenes"]!.AsArray().Select(s => s!.GetValue<string>()));
        // by number, not by name
        Assert.DoesNotContain(PictureWorld.Place, view.ToJsonString());
        Assert.Null(map["stops"]![0]!["label"]);

        await _film.UndoneInOneStep("map.set", new { stops = new[] { new { stop = 3 }, new { stop = 1 } }, legs = new[] { new { leg = 1, vehicle = "boat" } }, title = "El norte", style = "vintage", seconds = 7 });
        var scene = (await _film.Project()).Films[0].Tracks.Visual.Single(c => c.Kind == ClipKind.Map);
        Assert.Equal(new[] { "Oviedo", PictureWorld.Place }, scene.Map!.Stops.Select(s => s.Label));
        Assert.Equal(("El norte", "vintage", "boat", true, false), (scene.Map.Title, scene.Map.Style, scene.Map.Vehicles![0], scene.DurationLocked, scene.Map.Auto));
        // the one left out can come back
        var again = (await _film.Read("map.view", new { }))["view"]!;
        Assert.Equal(7, again["maps"]![0]!["seconds"]!.GetValue<double>(), 0.6);
        var place = Assert.Single(again["maps"]![0]!["can_add"]!.AsArray())!.GetValue<int>();
        await _film.Edit("map.set", new { stops = new object[] { new { stop = 1 }, new { place, label = "El faro" }, new { stop = 2 } } });
        Assert.Equal(new[] { "Oviedo", "El faro", PictureWorld.Place }, (await _film.Project()).Films[0].Tracks.Visual.Single(c => c.Kind == ClipKind.Map).Map!.Stops.Select(s => s.Label));
    }

    [Theory]
    [InlineData("map.set", "no-map", """{ "vehicle": "car" }""")]
    [InlineData("map.set", "map-only", """{ "scene": "c001", "vehicle": "car" }""")]
    [InlineData("map.set", "too-few-values", """{ "stops": [{ "stop": 1 }] }""")]
    [InlineData("map.set", "out-of-range", """{ "seconds": 60 }""")]
    [InlineData("map.set", "wrong-form", """{ "color": "red" }""")]
    [InlineData("map.corner", "no-route", """{ "corner": "top-left" }""")]
    [InlineData("map.corner", "invalid-arguments", """{ "corner": "middle" }""")]
    [InlineData("map.online", "off-by-configuration", """{ }""")]
    [InlineData("map.import_route", "path-not-allowed", """{ "file": "/etc/hostname" }""")]
    public async Task AWrongRequestSaysHowToPutItRight(string action, string code, string args)
    {
        Assert.Equal(code, await _film.Refused(action, JsonNode.Parse(args)!));
        Assert.Equal(1, _film.Revision);
    }

    [Fact]
    public async Task ARouteIsLoadedShownInACornerAndTakenOut()
    {
        var points = string.Concat(Enumerable.Range(0, 20).Select(i => $"<trkpt lat=\"{FormattableString.Invariant($"{43.56 - (i * 0.01)}")}\" lon=\"{FormattableString.Invariant($"{-6.14 + (i * 0.015)}")}\"><time>2026-07-01T{i:00}:00:00Z</time></trkpt>"));
        await File.WriteAllTextAsync(_film.In("walk.gpx"), $"<gpx xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><name>Paseo por Cudillero</name><trkseg>{points}</trkseg></trk></gpx>");
        await File.WriteAllTextAsync(_film.In("walk.txt"), "x");
        Assert.Equal("wrong-kind-of-file", await _film.Refused("map.import_route", new { file = _film.In("walk.txt") }));

        var loaded = await _film.Edit("map.import_route", new { file = _film.In("walk.gpx") });
        Assert.True(loaded["result"]!["has_times"]!.GetValue<bool>());
        Assert.True(loaded["result"]!["km"]!.GetValue<double>() > 20);
        Assert.Null(loaded["result"]!["name"]);
        Assert.True((await _film.Read("map.view", new { }))["view"]!["route_loaded"]!.GetValue<bool>());

        await _film.UndoneInOneStep("map.corner", new { scenes = new[] { "c001", "v001" }, corner = "bottom-left" });
        Assert.Equal("bl", (await _film.Scene("v001")).MiniMap!.Corner);
        Assert.Null((await _film.Scene("c002")).MiniMap);
        await _film.UndoneInOneStep("map.clear_route", new { });
        var film = (await _film.Project()).Films[0];
        Assert.Null(film.Map.Track);
        Assert.All(film.Tracks.Visual, c => Assert.Null(c.MiniMap));
    }

    [Fact]
    public async Task ARouteWithoutANameIsLoadedToo()
    {
        await File.WriteAllTextAsync(_film.In("bare.gpx"), "<gpx xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg><trkpt lat=\"43.56\" lon=\"-6.14\"/><trkpt lat=\"43.36\" lon=\"-5.84\"/></trkseg></trk></gpx>");

        var loaded = await _film.Edit("map.import_route", new { file = _film.In("bare.gpx") });

        Assert.Equal(2, loaded["result"]!["points"]!.GetValue<int>());
        Assert.False(loaded["result"]!["has_times"]!.GetValue<bool>());
    }

    [Fact]
    public async Task TheDetailedMapAndTheNamesAreForWhoeverSwitchedThemOn()
    {
        using var film = new PictureWorld(_bundle, s => s with { OnlineMaps = true, PlaceNames = true });
        await film.UndoneInOneStep("map.online", new { });
        Assert.True((await film.Project()).Films[0].Map.OnlineTiles);
        Assert.True((await film.Read("map.view", new { }))["view"]!["online"]!.GetValue<bool>());
        await film.Edit("map.offline", new { });
        Assert.False((await film.Project()).Films[0].Map.OnlineTiles);
        await film.Edit("map.auto", new { on = true });
        Assert.Equal(PictureWorld.Place, (await film.Read("map.view", new { }))["view"]!["maps"]![0]!["stops"]![0]!["label"]!.GetValue<string>());
        Assert.NotEmpty((await film.World.Run("map.options", new { }))["options"]!["vehicles"]!.AsArray());
    }

    /// <summary>The photos say where they were taken, but nothing here knows the names of the towns: without a word it looks as if they had no place.</summary>
    [Fact]
    public async Task PhotosWhosePlacesWereNotReadSayWhyThereIsNoMap()
    {
        using var world = new AgentWorld(_bundle);
        world.Media(photos: 2);
        var film = world.Film();
        Assert.Null((await world.Run("map.view", new { film }))["note"]);
        TestPhotos.Locate(Path.Combine(world.In, "photo1.jpg"), 43.56, -6.14);

        var note = (await world.Run("map.view", new { film }))["note"]!.GetValue<string>();
        Assert.Contains("extras.download", note);
        Assert.Contains("map.import_route", note);
        Assert.DoesNotContain("43", note);
        Assert.Equal(note, (await world.Run("map.auto", new { film, revision = 1, on = true }))["result"]!["note"]!.GetValue<string>());
        var made = await world.Done(await world.Run("film_create", new { folders = new[] { world.In }, title = "Summer", @out = "made", wait_seconds = 45 }));
        Assert.Contains(note, made["notes"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    /// <summary>The names are not told, and an agent that wrote one would think that it was lost.</summary>
    [Fact]
    public async Task WhatIsNotToldIsSaid()
    {
        Assert.Null((await _film.Read("map.view", new { }))["names_hidden"]);
        await _film.Edit("map.auto", new { on = true });
        Assert.Contains("--place-names", (await _film.Read("map.view", new { }))["names_hidden"]!.GetValue<string>());
        Assert.Contains("--place-names", (await _film.Read("text.view", new { }))["names_hidden"]!.GetValue<string>());
        await _film.Edit("video.chapter_add", new { scene = "v001", at = 1.0, title = "Boat" });
        Assert.Contains("--place-names", (await _film.Read("video.view", new { scene = "v001" }))["names_hidden"]!.GetValue<string>());

        using var told = new PictureWorld(_bundle, s => s with { PlaceNames = true });
        await told.Edit("map.auto", new { on = true });
        Assert.Null((await told.Read("map.view", new { }))["names_hidden"]);
        Assert.Null((await told.Read("text.view", new { }))["names_hidden"]);
    }

    [Fact]
    public async Task AFilmWithoutAJourneySaysWhyItHasNoMap()
    {
        await _film.Edit("map.auto", new { on = false });
        using var near = new AgentWorld(_bundle);
        near.Media(photos: 2);
        var film = near.Film();
        var reply = await near.Run("map.auto", new { film, revision = 1, on = true });
        Assert.Empty(reply["result"]!["map_scenes"]!.AsArray());
        Assert.False(string.IsNullOrEmpty(reply["result"]!["note"]!.GetValue<string>()));
    }
}
