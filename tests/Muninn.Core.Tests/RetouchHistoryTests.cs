using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>The «Historial de retoques» (clip.retouches) is written and read by the app: the engine keeps it exactly as it came, through every round trip.</summary>
public sealed class RetouchHistoryTests
{
    private const string Stack = """{"steps":[{"id":"legacy","kind":"legacy","label":"Retoques anteriores","params":{"contrast":0.2},"at":""},{"id":"r1","kind":"filter","label":"Filtro: Cálido","params":{"preset":"warm","exposure":null},"at":"2026-12-14T10:00:00.000Z"}],"position":1}""";

    [Fact]
    public void TheStackOfAPhotoSurvivesSavingAndOpening()
    {
        var node = JsonNode.Parse(ProjectJson.Serialize(TestData.Project(2)))!.AsObject();
        node["films"]![0]!["tracks"]!["visual"]![0]!["retouches"] = JsonNode.Parse(Stack);

        var project = ProjectJson.Deserialize<Project>(node.ToJsonString());
        var again = JsonNode.Parse(ProjectJson.Serialize(project!))!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Stack), again["films"]![0]!["tracks"]!["visual"]![0]!["retouches"]));
        Assert.Null(again["films"]![0]!["tracks"]!["visual"]![1]!["retouches"]);
    }

    [Fact]
    public void TheStackOfTheRightPhotoOfADiptychFollowsIt()
    {
        var stack = JsonDocument.Parse(Stack).RootElement.Clone();
        var host = TestData.Project(1).Films[0].Tracks.Visual[0];
        var right = host with { Id = "right", Source = "/photos/right.jpg", Retouches = stack };

        var paired = host with { Pair = PairLayout.ToSpec(right) };
        Assert.Equal(Stack, paired.Pair!.Retouches!.Value.GetRawText());
        Assert.Equal(Stack, PairLayout.CompanionAsClip(paired).Retouches!.Value.GetRawText());
        // the right photo taking the left place brings its history with it
        Assert.Equal(Stack, PairLayout.WithPhoto(host, right).Retouches!.Value.GetRawText());
    }
}
