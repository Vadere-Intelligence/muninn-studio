using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

[Collection("Depth3dDefault")]
public sealed class Depth3dMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claude-depth3d-tests-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly IPhotoDepth3d? _saved = PhotoDepth3ds.Default;

    public Depth3dMethodsTests()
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
        PhotoDepth3ds.Default = _saved;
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

    private static JsonNode Node(Project project) => JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;

    private static Project Back(JsonObject reply) => JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;

    private Project Film(int photos)
    {
        var visual = Enumerable.Range(1, photos).Select(i =>
        {
            var path = Path.Combine(_dir, $"p{i}.jpg");
            File.WriteAllText(path, "x");
            return new Clip { Id = $"c{i:D3}", Kind = ClipKind.Photo, Source = path, SourceWidth = 4000, SourceHeight = 3000, Duration = 4 };
        }).ToList();
        return new Project { Name = "p", Output = new OutputSettings { Width = 1920, Height = 1080 }, Films = new List<Film> { new() { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = visual } } } };
    }

    private sealed class FakeDepth : IPhotoDepth3d
    {
        public bool Available => true;

        public bool FillAvailable => false;

        public Task<Depth3dBake> BakeAsync(string sourcePath, string cacheDir, CancellationToken ct) =>
            Task.FromResult(new Depth3dBake(new NormalizedAsset("bg.png", 4, 4), new NormalizedAsset("depth.png", 4, 4), "stretch", Subject));

        public Task<Depth3dFacts?> AnalyseAsync(string sourcePath, string cacheDir, CancellationToken ct) => Task.FromResult<Depth3dFacts?>(Subject);

        public static readonly Depth3dFacts Subject = new(0.3, 0.05, 0.92, 0.65, 0.95, 0.9);
    }

    [Fact]
    public async Task InfoSaysWhichModelsAreThere()
    {
        var reply = await Call("depth3d.info", new JsonObject());
        var result = reply["result"]!;
        Assert.NotNull(result["depth"]);
        Assert.NotNull(result["fill"]);
        Assert.Equal(new[] { "orbit", "slide", "dolly" }, result["motions"]!.AsArray().Select(m => m!.GetValue<string>()));
        Assert.Contains("depth_anything_v2_small.onnx", result["files"]!.AsArray().Select(m => m!.GetValue<string>()));
    }

    [Fact]
    public async Task SettingASceneNormalisesItAndTakingItAwayRemovesIt()
    {
        var project = Film(2);
        var on = Back(await Call("depth3d.set", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001", ["depth3d"] = new JsonObject { ["enabled"] = true, ["amount"] = 7, ["motion"] = "DOLLY", ["auto"] = true } }));
        var spec = on.Films[0].Tracks.Visual[0].Depth3d!;
        Assert.Equal(1.0, spec.Amount);
        Assert.Equal("dolly", spec.Motion);
        Assert.Null(spec.Auto);
        Assert.Null(on.Films[0].Tracks.Visual[1].Depth3d);
        var off = Back(await Call("depth3d.set", new JsonObject { ["project"] = Node(on), ["clipId"] = "c001", ["depth3d"] = null }));
        Assert.Null(off.Films[0].Tracks.Visual[0].Depth3d);
    }

    [Fact]
    public async Task AVideoACollageOrADiptychCannotHaveIt()
    {
        var project = Film(3);
        var clips = project.Films[0].Tracks.Visual.ToList();
        clips[0] = clips[0] with { Kind = ClipKind.Video };
        clips[1] = clips[1] with { Pair = new PairSpec { Source = clips[1].Source } };
        project = project with { Films = new List<Film> { project.Films[0] with { Tracks = new FilmTracks { Visual = clips } } } };
        foreach (var id in new[] { "c001", "c002" })
        {
            var reply = await Call("depth3d.set", new JsonObject { ["project"] = Node(project), ["clipId"] = id, ["depth3d"] = new JsonObject { ["enabled"] = true } });
            Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        }

        Assert.Equal(-32602, (await Call("depth3d.set", new JsonObject { ["project"] = Node(project), ["clipId"] = "nope", ["depth3d"] = new JsonObject { ["enabled"] = true } }))["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task TheFilmSettingProposesSomeScenesAndTakingItOffPutsThemBack()
    {
        PhotoDepth3ds.Default = new FakeDepth();
        var project = Film(12);
        var on = Back(await Call("depth3d.apply", new JsonObject { ["project"] = Node(project), ["enabled"] = true }));
        Assert.True(on.Films[0].Depth3dAuto);
        var chosen = on.Films[0].Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Depth3d is { Auto: true }).Select(x => x.i).ToList();
        Assert.NotEmpty(chosen);
        Assert.True(chosen.Zip(chosen.Skip(1)).All(p => p.Second - p.First >= 4));
        var off = Back(await Call("depth3d.apply", new JsonObject { ["project"] = Node(on), ["enabled"] = false }));
        Assert.Null(off.Films[0].Depth3dAuto);
        Assert.All(off.Films[0].Tracks.Visual, c => Assert.Null(c.Depth3d));
    }

    [Fact]
    public async Task BakingNeedsTheModel()
    {
        PhotoDepth3ds.Default = null;
        var path = Path.Combine(_dir, "photo.jpg");
        File.WriteAllText(path, "x");
        var reply = await Call("depth3d.bake", new JsonObject { ["source"] = path });
        Assert.Equal(-32000, reply["error"]!["code"]!.GetValue<int>());
        PhotoDepth3ds.Default = new FakeDepth();
        var ok = await Call("depth3d.bake", new JsonObject { ["source"] = path });
        Assert.Equal("stretch", ok["result"]!["fill"]!.GetValue<string>());
        Assert.True(ok["result"]!["good"]!.GetValue<bool>());
    }

    [Fact]
    public async Task TheMethodsAreListed()
    {
        var reply = await Call("server.info", new JsonObject());
        var methods = reply["result"]!["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        Assert.Contains("depth3d.info", methods);
        Assert.Contains("depth3d.bake", methods);
        Assert.Contains("depth3d.set", methods);
        Assert.Contains("depth3d.apply", methods);
    }
}
