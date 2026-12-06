using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>The methods of «Separar sonido»: what they report and how they refuse, with a fake separator (the real model has its own tests).</summary>
[Collection("SoundStems")]
public sealed class SoundSeparationMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-sep-rpc-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly ISoundSeparator? _previous = SoundSeparators.Default;
    private readonly string? _previousRoot = SoundStems.CacheRoot;

    private sealed class FakeSeparator : ISoundSeparator
    {
        public int Runs;

        public bool Available => true;

        public string DeviceDescription => "CPU";

        public Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct)
        {
            Runs++;
            foreach (var name in new[] { SoundStems.VoicesFile, SoundStems.MusicFile, SoundStems.NoiseFile })
            {
                File.WriteAllBytes(Path.Combine(outputDir, name), new byte[] { 0 });
            }

            progress?.Invoke(0.5);
            progress?.Invoke(1);
            return Task.FromResult(new SoundSeparationOutcome(end - start, 0.2, "CPU"));
        }
    }

    public SoundSeparationMethodsTests()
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
        SoundSeparators.Default = _previous;
        SoundStems.CacheRoot = _previousRoot;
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
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private string VideoFile()
    {
        var path = Path.Combine(_dir, "scene.mp4");
        var bytes = new byte[4000];
        new Random(5).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static JsonNode ClipNode(string source, bool hasAudio = true, VideoEdit? video = null)
    {
        var clip = new Clip { Id = "v1", Kind = ClipKind.Video, Source = source, SourceWidth = 1920, SourceHeight = 1080, Duration = 3, In = 1, HasAudio = hasAudio, Video = video, Separation = new SoundSeparation { Music = 0 } };
        return new JsonObject { ["clip"] = JsonSerializer.SerializeToNode(clip, RpcJson.Options) };
    }

    [Fact]
    public async Task TheMethodsAreRegistered()
    {
        var info = await Call("server.info", null);
        var methods = info["result"]!["methods"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Contains("sound.separate", methods);
        Assert.Contains("sound.separateInfo", methods);
    }

    [Fact]
    public async Task TheInfoSaysWhatIsInstalledAndWhereItRuns()
    {
        SoundSeparators.Default = new FakeSeparator();
        var reply = await Call("sound.separateInfo", new JsonObject());
        var result = reply["result"]!;
        Assert.True(result["available"]!.GetValue<bool>());
        Assert.False(result["gpu"]!.GetValue<bool>());
        Assert.Equal("CPU", result["device"]!.GetValue<string>());
        Assert.Equal(1.5, result["maxGain"]!.GetValue<double>());
        Assert.Equal(new[] { "voices-only", "no-music", "no-noise", "original" }, result["presets"]!.AsArray().Select(p => p!["id"]!.GetValue<string>()));

        SoundSeparators.Default = null;
        var none = await Call("sound.separateInfo", new JsonObject());
        Assert.False(none["result"]!["available"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WithoutTheModelItAnswersWithAnErrorThatPointsToTheDownloader()
    {
        SoundSeparators.Default = null;
        var reply = await Call("sound.separate", ClipNode(VideoFile()));
        Assert.Equal(-32000, reply["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ASceneWithoutSoundOfItsOwnIsRefused()
    {
        SoundSeparators.Default = new FakeSeparator();
        Assert.Equal(-32602, (await Call("sound.separate", ClipNode(VideoFile(), hasAudio: false)))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call("sound.separate", ClipNode(VideoFile(), video: new VideoEdit { Freeze = true })))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call("sound.separate", ClipNode(Path.Combine(_dir, "missing.mp4"))))["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ItSeparatesOnceAndTheSecondCallIsServedFromTheCache()
    {
        var fake = new FakeSeparator();
        SoundSeparators.Default = fake;
        var file = VideoFile();
        var first = await Call("sound.separate", ClipNode(file));
        Assert.False(first["result"]!["cached"]!.GetValue<bool>());
        lock (_lines)
        {
            Assert.Contains(_lines, l => l.Contains("\"task\":\"separate\"", StringComparison.Ordinal));
        }

        var second = await Call("sound.separate", ClipNode(file));
        Assert.True(second["result"]!["cached"]!.GetValue<bool>());
        Assert.Equal(1, fake.Runs);
        Assert.Equal("CPU", second["result"]!["device"]!.GetValue<string>());
    }
}
