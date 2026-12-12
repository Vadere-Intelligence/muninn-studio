using System.Text.Json.Nodes;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary><c>masks.select</c> called several times at once for the same photo (the inspector and the preview ask together).</summary>
public sealed class MasksMethodsTests : IDisposable
{
    private readonly RpcDispatcher _rpc;
    private readonly Dictionary<string, JsonObject> _replies = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-masks-rpc-" + Guid.NewGuid().ToString("N"));

    public MasksMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            var node = JsonNode.Parse(line)!.AsObject();
            if (node["id"] is { } id)
            {
                lock (_replies)
                {
                    _replies[id.ToJsonString()] = node;
                }
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(_rpc);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task IdenticalRequestsInFlightAllSucceed()
    {
        var w = 320;
        var h = 240;
        var data = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 3;
                var sky = y < h / 2;
                data[i] = (byte)(sky ? 120 : 70);
                data[i + 1] = (byte)(sky ? 170 : 90);
                data[i + 2] = (byte)(sky ? 235 : 40);
            }
        }

        var photo = Path.Combine(_dir, "sky.jpg");
        FaceRestorer.SaveJpeg(new RgbImage(w, h, data), photo, 92);
        var calls = Enumerable.Range(1, 8).Select(id => _rpc.HandleLineAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = "masks.select",
            ["params"] = new JsonObject { ["source"] = photo, ["kind"] = "sky" },
        }.ToJsonString())).ToList();
        await Task.WhenAll(calls);

        Assert.Equal(8, _replies.Count);
        Assert.All(_replies.Values, reply => Assert.True(reply["error"] is null, reply.ToJsonString()));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_dir, "cache"), "*.part*", SearchOption.AllDirectories));
    }
}
