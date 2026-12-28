using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>A film with the detailed online map on: for the agent it is drawn without the internet, unless the person configured it.</summary>
[Collection(AgentCollection.Name)]
public sealed class OnlineMapsTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private AgentWorld? _world;

    public OnlineMapsTests(RulesBundle bundle)
    {
        _bundle = bundle;
    }

    public void Dispose()
    {
        _world?.Dispose();
    }

    private string WithMap(bool allowed)
    {
        _world = new AgentWorld(_bundle, s => s with { OnlineMaps = allowed });
        _world.Media();
        return _world.Film(change: p => p with
        {
            Films = p.Films.Select(f => f with
            {
                Map = f.Map with { OnlineTiles = true },
                Tracks = f.Tracks with { Visual = f.Tracks.Visual.Append(new Clip { Id = "m1", Kind = ClipKind.Map, Source = string.Empty, Duration = 4, Map = new MapSpec() }).ToList() },
            }).ToList(),
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAnswerSaysItAndTheFilmKeepsItsSetting(bool allowed)
    {
        var film = WithMap(allowed);
        var before = File.ReadAllBytes(film);

        var made = await _world!.Run("disc.menu_preview", new { films = new[] { film } });

        Assert.Equal(!allowed, made["about"]!["maps"]?.GetValue<string>().Contains(McpSettings.OnlineMapsArg) ?? false);
        Assert.Equal(before, File.ReadAllBytes(film));
        var open = await _world.Services.Films.OpenAsync(_world.Checked(film), CancellationToken.None);
        Assert.True(open.Project.Films[0].Map.OnlineTiles);
    }

    [RendererTheory]
    // the map is after the four photos
    [InlineData("export.picture", """{ "out": "map", "at": 13 }""")]
    [InlineData("film_preview", """{ "frames": 2 }""")]
    [InlineData("look.picture", """{ "scenes": ["m1"] }""")]
    public async Task WhatIsPaintedWithoutTheInternetSaysIt(string action, string args)
    {
        var film = WithMap(false);
        var asked = System.Text.Json.Nodes.JsonNode.Parse(args)!;
        (asked["film"], asked["wait_seconds"]) = (film, 45);

        var made = await _world!.Run(action, asked);

        Assert.Equal("done", made["status"]!.GetValue<string>());
        Assert.Contains(McpSettings.OnlineMapsArg, made["result"]!["about"]!["maps"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsDrawnAsksTheInternetOnlyIfItIsConfigured(bool allowed)
    {
        var film = ProjectPackage.Read(WithMap(allowed));

        Assert.Equal(allowed, OnlineMaps.Drawn(_world!.Settings, film).Films[0].Map.OnlineTiles);
        Assert.True(film.Films[0].Map.OnlineTiles);
    }

    [Fact]
    public void AFilmWithoutMapsNeedsNoNotice()
    {
        WithMap(false);
        var film = ProjectPackage.Read(_world!.Film("plain.muninn", p => p with { Films = p.Films.Select(f => f with { Map = f.Map with { OnlineTiles = true } }).ToList() }));

        Assert.Null(OnlineMaps.Note(_world.Settings, new[] { film }));
    }
}
