using System.Diagnostics;
using System.Text.Json.Nodes;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>«Mejores momentos» through the JSON-RPC server: scores, ranges, the cache and the best still.</summary>
public sealed class HighlightsMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-highlights-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _cache;

    public HighlightsMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _cache = Path.Combine(_dir, "cache");
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(_cache).Register(_rpc);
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

    private static void Ffmpeg(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y" }.Concat(args))
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
    }

    /// <summary>40 s: dull and still, except 18 s to 26 s where a lot happens (moving test pattern) and a loud tone plays.</summary>
    private string LongVideo()
    {
        var path = Path.Combine(_dir, "long.mp4");
        Ffmpeg(
            "-f", "lavfi", "-i", "color=c=0x303030:size=320x180:rate=10:duration=18",
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=10:duration=8",
            "-f", "lavfi", "-i", "color=c=0x303030:size=320x180:rate=10:duration=14",
            "-f", "lavfi", "-i", "anoisesrc=d=18:c=white:a=0.002:r=16000",
            "-f", "lavfi", "-i", "anoisesrc=d=8:c=white:a=0.5:r=16000",
            "-f", "lavfi", "-i", "anoisesrc=d=14:c=white:a=0.002:r=16000",
            "-filter_complex", "[0:v][1:v][2:v]concat=n=3:v=1:a=0[v];[3:a][4:a][5:a]concat=n=3:v=0:a=1[a]",
            "-map", "[v]", "-map", "[a]", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-c:a", "aac", path);
        return path;
    }

    [Fact]
    public async Task TheBestMomentIsFoundAndTheSecondCallComesFromTheCache()
    {
        var video = LongVideo();
        var first = await Call("video.highlights", new JsonObject { ["path"] = video, ["seconds"] = 6 });
        Assert.True(first["error"] is null, first.ToJsonString());
        var result = first["result"]!;
        Assert.False(result["cached"]!.GetValue<bool>());
        Assert.InRange(result["duration"]!.GetValue<double>(), 39, 41);
        Assert.Equal(40, result["scores"]!.AsArray().Count);
        var segment = Assert.Single(result["segments"]!.AsArray())!;
        var start = segment["start"]!.GetValue<double>();
        var end = segment["end"]!.GetValue<double>();
        Assert.InRange(start, 16, 21);
        Assert.InRange(end - start, 4, 8);
        Assert.True(start < 26 && end > 18);
        Assert.True(Directory.GetFiles(Path.Combine(_cache, "analysis"), "*.highlights.json").Length == 1);

        // another length and two pieces: no new measures
        var again = await Call("video.highlights", new JsonObject { ["path"] = video, ["seconds"] = 8, ["pieces"] = 2 });
        Assert.True(again["result"]!["cached"]!.GetValue<bool>());
        Assert.Equal(2, again["result"]!["segments"]!.AsArray().Count);
        Assert.Single(Directory.GetFiles(Path.Combine(_cache, "analysis"), "*.highlights.json"));
    }

    [Fact]
    public async Task TheBestStillIsInsideTheVideo()
    {
        var video = LongVideo();
        var reply = await Call("video.bestFrame", new JsonObject { ["path"] = video });
        Assert.True(reply["error"] is null, reply.ToJsonString());
        var at = reply["result"]!["at"]!.GetValue<double>();
        Assert.InRange(at, 0.5, 39.5);
    }

    [Fact]
    public async Task AMissingFileIsAnErrorNotACrash()
    {
        var reply = await Call("video.highlights", new JsonObject { ["path"] = Path.Combine(_dir, "nope.mp4") });
        Assert.NotNull(reply["error"]);
        var still = await Call("video.bestFrame", new JsonObject { ["path"] = Path.Combine(_dir, "nope.mp4") });
        Assert.NotNull(still["error"]);
    }

    [Fact]
    public async Task TheMethodsAreListed()
    {
        var reply = await Call("server.info", null);
        var methods = reply["result"]!["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        Assert.Contains("video.highlights", methods);
        Assert.Contains("video.bestFrame", methods);
    }
}
