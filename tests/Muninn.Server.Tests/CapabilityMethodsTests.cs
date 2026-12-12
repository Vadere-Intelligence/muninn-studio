using System.Text.Json.Nodes;
using Muninn.Core.Localization;
using Muninn.Core.Processing;
using Muninn.Server;

namespace Muninn.Server.Tests;

[CollectionDefinition("FfmpegCapabilities", DisableParallelization = true)]
public sealed class FfmpegCapabilitiesCollection
{
}

/// <summary>The app learns what the bundled ffmpeg can do, and «Limpiar un archivo» refuses what it cannot.</summary>
[Collection("FfmpegCapabilities")]
public sealed class CapabilityMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-caps-" + Guid.NewGuid().ToString("N"));
    private readonly Func<IReadOnlyCollection<string>?> _previous = FfmpegCapabilities.ListFilters;

    public CapabilityMethodsTests()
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
        FfmpegCapabilities.ListFilters = _previous;
        FfmpegCapabilities.Reset();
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

    [Fact]
    public async Task ServerInfoSaysWhetherStabilisingIsAvailable()
    {
        FfmpegCapabilities.ListFilters = () => new[] { "scale", "zscale", "tonemap", "arnndn" };
        FfmpegCapabilities.Reset();
        var info = await Call("server.info", null);
        var caps = info["result"]!["capabilities"]!;
        Assert.False(caps["stabilize"]!.GetValue<bool>());
        Assert.True(caps["hdr"]!.GetValue<bool>());
        Assert.True(caps["voiceDenoise"]!.GetValue<bool>());
    }

    [Fact]
    public async Task CleaningWithStabiliseIsRefusedWithASentenceWhenVidStabIsMissing()
    {
        var source = Path.Combine(_dir, "a.mp4");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=160x90:r=25:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", source });
        FfmpegCapabilities.ListFilters = () => new[] { "scale" };
        FfmpegCapabilities.Reset();
        var reply = await Call("media.clean", new JsonObject { ["path"] = source, ["options"] = new JsonObject { ["stabilize"] = "normal" } });
        var error = reply["error"]!;
        Assert.Equal(Loc.T("core.clean.noStabilize"), error["message"]!.GetValue<string>());
        Assert.True(error["data"]!["localized"]!.GetValue<bool>());
    }
}
