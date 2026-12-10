using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class StructureMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-structure-tests-" + Guid.NewGuid().ToString("N"));

    public StructureMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(_rpc);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last())!.AsObject();
        }
    }

    private static Project Film()
    {
        var visual = Enumerable.Range(1, 6).Select(i => new Clip
        {
            Id = $"c{i:D3}",
            Kind = ClipKind.Photo,
            Source = $"/nonexistent/p{i}.jpg",
            SourceWidth = 1920,
            SourceHeight = 1080,
            Duration = 4,
            Fit = FitMode.Cover,
            Transition = i < 6 ? new Transition { Name = "fade", Duration = 1 } : null,
        }).ToList();
        var film = new Film { Id = "f1", Name = "t", Tracks = new FilmTracks { Visual = visual }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return new Project { Name = "t", Output = new OutputSettings { Width = 1920, Height = 1080 }, Films = new List<Film> { film } };
    }

    private static Project Back(JsonObject reply)
    {
        return JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    [Fact]
    public async Task The_setting_is_stored_in_the_film_and_comes_back_off()
    {
        var project = Film();
        Assert.False(project.Films[0].FollowSongStructure);

        var node = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
        var on = Back(await Call("structure.apply", new JsonObject { ["project"] = node, ["enabled"] = true }));
        Assert.True(on.Films[0].FollowSongStructure);
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => c.Source), on.Films[0].Tracks.Visual.Select(c => c.Source));

        var back = JsonNode.Parse(JsonSerializer.Serialize(on, RpcJson.Options))!;
        var off = Back(await Call("structure.apply", new JsonObject { ["project"] = back, ["enabled"] = false }));
        Assert.False(off.Films[0].FollowSongStructure);
    }
}
