using System.Text.Json.Nodes;
using Muninn.Core.Localization;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>What is asked for when a film is made is in it, or the answer says that it is not.</summary>
[Collection(AgentCollection.Name)]
public sealed class NewFilmTests : IDisposable
{
    private readonly AgentWorld _world;

    public NewFilmTests(RulesBundle bundle)
    {
        _world = new AgentWorld(bundle);
        _world.Media();
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    /// <summary>As in the app, where the name typed at the start goes on the opening slide.</summary>
    [Fact]
    public async Task TheTitleIsOnTheOpeningSlide()
    {
        var made = await Make("Days by the sea", new { });

        Assert.Null(made["notes"]);
        var film = made["film"]!["path"]!.GetValue<string>();
        var opening = (await _world.Run("settings.view", new { film }))["settings"]!["opening"]!;
        Assert.True(opening["shown"]!.GetValue<bool>());
        Assert.Equal("Days by the sea", opening["title"]!["lines"]![0]!.GetValue<string>());
        var open = await _world.Services.Films.OpenAsync(_world.Checked(film), CancellationToken.None);
        Assert.True(open.Project.Films[0].Intro!.Locked);
        // it is what the agent wrote, so a picture of it can be shown
        Assert.True(open.Typed.HasOpening(open.Project.Films[0]));

        await _world.Run("settings.set", new { film, revision = 1, title = "Summer" });
        Assert.Equal("Summer", (await _world.Run("settings.view", new { film }))["settings"]!["opening"]!["title"]!["lines"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task WithoutAnOpeningThereIsNone()
    {
        var made = await Make("Quiet", new { intro = false });

        Assert.Null(made["notes"]);
        Assert.False((await _world.Run("settings.view", new { film = made["film"]!["path"]!.GetValue<string>() }))["settings"]!["opening"]!["shown"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WhatAShortSongLeavesNoRoomForIsSaid()
    {
        var made = await Make("Long", new { duration_seconds = 600, music = new[] { Path.Combine(_world.In, "song1.mp3") } });

        var notes = made["notes"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(2, notes.Count);
        Assert.Contains("scene.opening", notes[0]);
        Assert.Contains("600", notes[1]);
        Assert.Contains("music.fit", notes[1]);
    }

    [Fact]
    public async Task HowBigACopyWouldBeIsToldBeforeItIsMade()
    {
        var film = _world.Film();

        var told = (await _world.Run("film.missing_files", new { film }))["copy_with_media"]!.GetValue<string>();

        var bytes = Enumerable.Range(1, 4).Select(i => $"photo{i}.jpg").Concat(new[] { "song1.mp3", "song2.mp3" }).Sum(f => new FileInfo(Path.Combine(_world.In, f)).Length);
        Assert.Equal(Muninn.Core.Pipeline.ExportSizeEstimator.Format(bytes), told);
    }

    private async Task<JsonNode> Make(string title, object more)
    {
        var args = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(more))!.AsObject();
        args["folders"] = new JsonArray(_world.In);
        args["title"] = title;
        args["out"] = title.Replace(' ', '-');
        args["wait_seconds"] = 45;
        var reply = await _world.Run("film_create", args);
        Assert.True(reply["status"]!.GetValue<string>() == "done", reply.ToJsonString());
        return reply["result"]!;
    }
}
