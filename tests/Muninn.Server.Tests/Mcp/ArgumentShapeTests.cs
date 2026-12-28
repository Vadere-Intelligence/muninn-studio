using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>What the arguments of an action can be. Each shape here that is refused let a path through unchecked before.</summary>
[Collection(AgentCollection.Name)]
public sealed class ArgumentShapeTests
{
    public sealed record Holds<T>
    {
        public T? Value { get; init; }
    }

    public sealed record MarkedText<T>
    {
        [AgentText]
        public T? Value { get; init; }
    }

    public sealed record MarkedPath<T>
    {
        [AgentPath(PathRole.Song)]
        public T? Value { get; init; }
    }

    public record struct Spot(string Path);

    public sealed record Undeclared
    {
        public string? Target { get; init; }
    }

    public sealed record Extra
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? More { get; init; }
    }

    public sealed class Included
    {
        [JsonInclude]
        public string? Target;
    }

    public static TheoryData<Type> Refused()
    {
        return new TheoryData<Type>
        {
            typeof(Holds<string>), typeof(Holds<List<string>>), typeof(Holds<CheckedPath>), typeof(Holds<IReadOnlyList<CheckedPath>>), typeof(Holds<Undeclared>), typeof(Holds<List<Undeclared>>),
            typeof(Holds<Spot>), typeof(Holds<List<Spot>>), typeof(Holds<Muninn.Disc.MenuCustomization>), typeof(Holds<List<Clip>>), typeof(Holds<Rect>), typeof(Holds<List<List<int>>>), typeof(Holds<Dictionary<int, Inner>>),
            typeof(Holds<List<List<Inner>>>), typeof(Holds<JsonNode>), typeof(Holds<JsonObject>), typeof(Holds<JsonElement>), typeof(Holds<object>), typeof(Holds<Uri>), typeof(Holds<byte[]>), typeof(Holds<HashSet<int>>),
            typeof(MarkedText<List<List<string>>>), typeof(MarkedText<int>), typeof(MarkedText<CheckedPath>), typeof(MarkedText<Uri>), typeof(MarkedPath<string>), typeof(MarkedPath<List<string>>), typeof(MarkedPath<int>),
            typeof(Extra), typeof(Included), typeof(List<int>), typeof(string),
        };
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void AShapeNobodyHasLookedAtStopsTheServer(Type args)
    {
        Assert.Throws<InvalidOperationException>(() => ArgumentShape.Of("test.x", args));
    }

    public sealed record Inner
    {
        [AgentPath(PathRole.Song)]
        public CheckedPath? Song { get; init; }

        [Range(0.0, 1.0)]
        public double? Level { get; init; }

        public Inner? Next { get; init; }
    }

    public sealed record Deep
    {
        public IReadOnlyList<Inner>? Items { get; init; }

        public Inner[]? Others { get; init; }

        [AgentPath(PathRole.Song)]
        public List<CheckedPath>? Songs { get; init; }

        [Range(1, 9)]
        public IReadOnlyList<int>? Numbers { get; init; }

        [AgentText]
        public IReadOnlyList<string>? Words { get; init; }

        public AgentEffect? Known { get; init; }
    }

    [Fact]
    public async Task APathIsCheckedWhereverItIs()
    {
        Deep? got = null;
        using var world = new AgentWorld(actions: new[]
        {
            AgentAction.Create<Deep>("test.deep", "x", AgentEffect.Reads, (_, args, _) =>
            {
                got = args;
                return Task.FromResult(new AgentReply(new { ok = true }));
            }),
        });
        var good = world.File(world.In, "good.mp3");
        var bad = world.File(world.Private, "bad.mp3");

        foreach (var args in new object[]
        {
            new { items = new[] { new { song = bad } } }, new { others = new[] { new { song = bad } } }, new { songs = new[] { good, bad } }, new { items = new[] { new { next = new { next = new { song = bad } } } } },
        })
        {
            Assert.Equal("path-not-allowed", (await world.Refused("test.deep", args)).Code);
        }

        Assert.Equal("out-of-range", (await world.Refused("test.deep", new { items = new[] { new { next = new { level = 2.0 } } } })).Code);
        Assert.Equal("out-of-range", (await world.Refused("test.deep", new { numbers = new[] { 1, 10 } })).Code);
        Assert.Equal("empty-value", (await world.Refused("test.deep", new { items = new object?[] { null } })).Code);
        Assert.Equal("invalid-arguments", (await world.Refused("test.deep", new { songs = new[] { 1 } })).Code);
        Assert.Null(got);

        await world.Run("test.deep", new { items = new[] { new { song = Path.Combine(world.In, "x", "..", "good.mp3") } }, songs = new[] { good }, words = new[] { bad } });
        Assert.Equal(good, got!.Items![0].Song!.Value);
        Assert.Equal(PathRole.Song, got.Songs![0].Role);
    }

    [Fact]
    public void OnlyTheGateMakesACheckedPath()
    {
        Assert.Empty(typeof(CheckedPath).GetConstructors());
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<CheckedPath>("\"/etc/hostname\"", AgentJson.Options));
    }

    [Fact]
    public void TheAgentIsToldThatAPathIsAText()
    {
        var properties = AgentJson.SchemaOf(typeof(Deep)).GetProperty("properties");
        Assert.Contains("string", properties.GetProperty("songs").GetProperty("items").GetRawText());
        Assert.Contains("string", AgentRegistry.Default().Find("film_view").Schema.GetProperty("properties").GetProperty("film").GetProperty("type").GetRawText());
    }
}
