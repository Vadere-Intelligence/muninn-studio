using System.Text.Json.Nodes;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class PerspectiveRpcTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-perspective-rpc-" + Guid.NewGuid().ToString("N"));

    public PerspectiveRpcTests()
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

    private async Task<JsonObject> Call(JsonNode? p)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "perspective.detect", ["params"] = p };
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(request.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last())!.AsObject();
        }
    }

    /// <summary>A sea and sky photo whose horizon runs 3 degrees down to the right.</summary>
    private string Horizon()
    {
        const int w = 800;
        const int h = 600;
        var data = new byte[w * h * 3];
        var tilt = Math.Tan(3 * Math.PI / 180);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var edge = (h * 0.45) + ((x - (w / 2.0)) * tilt);
                var v = (byte)(y > edge ? 60 : 200);
                var i = ((y * w) + x) * 3;
                data[i] = data[i + 1] = data[i + 2] = v;
            }
        }

        var path = Path.Combine(_dir, "horizon.jpg");
        FaceRestorer.SaveJpeg(new RgbImage(w, h, data), path, 95);
        return path;
    }

    [Fact]
    public async Task ALevelHorizonIsProposedWithTheRightSign()
    {
        var reply = await Call(new JsonObject { ["source"] = Horizon() });
        var result = reply["result"]!;
        Assert.True(result["applicable"]!.GetValue<bool>());
        Assert.True(result["horizonFound"]!.GetValue<bool>());
        Assert.Equal(0, result["vertical"]!.GetValue<double>());
        Assert.InRange(result["straighten"]!.GetValue<double>(), -3.6, -2.4);
    }

    [Fact]
    public async Task AMissingFileIsAnInvalidParamsError()
    {
        var reply = await Call(new JsonObject { ["source"] = Path.Combine(_dir, "nope.jpg") });
        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
    }
}
