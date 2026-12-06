using System.Text.Json.Nodes;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class RetouchRpcTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-retouch-rpc-" + Guid.NewGuid().ToString("N"));
    private readonly IPhotoRetoucher? _previous = PhotoRetouchers.Default;

    public RetouchRpcTests()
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
        PhotoRetouchers.Default = new PhotoRetoucher();
    }

    public void Dispose()
    {
        PhotoRetouchers.Default = _previous;
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p };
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

    private string Photo()
    {
        var data = new byte[320 * 200 * 3];
        var rng = new Random(3);
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(120 + rng.Next(-6, 7));
        }

        for (var y = 95; y < 105; y++)
        {
            for (var x = 155; x < 165; x++)
            {
                var i = ((y * 320) + x) * 3;
                data[i] = data[i + 1] = data[i + 2] = 10;
            }
        }

        var path = Path.Combine(_dir, "p.jpg");
        FaceRestorer.SaveJpeg(new RgbImage(320, 200, data), path, 95);
        return path;
    }

    [Fact]
    public async Task InfoSaysSpotsAlwaysWork()
    {
        var reply = await Call("retouch.info", new JsonObject());
        Assert.True(reply["result"]!["spots"]!.GetValue<bool>());
        Assert.NotNull(reply["result"]!["portrait"]);
    }

    [Fact]
    public async Task PreviewHealsTheSpotAndIsCached()
    {
        var photo = Photo();
        var spots = new JsonArray(new JsonObject { ["id"] = "a", ["kind"] = "heal", ["radius"] = 0.03, ["points"] = new JsonArray(new JsonObject { ["x"] = 0.5, ["y"] = 0.5 }) });
        var first = await Call("retouch.preview", new JsonObject { ["source"] = photo, ["spots"] = spots });
        var result = first["result"]!;
        var before = result["before"]!.GetValue<string>();
        var after = result["after"]!.GetValue<string>();
        Assert.True(File.Exists(before));
        Assert.True(File.Exists(after));
        var b = ImageLoader.Load(before, 4000);
        var a = ImageLoader.Load(after, 4000);
        var centre = ((100 * b.Width) + 160) * 3;
        Assert.True(b.Data[centre] < 60, "the speck is in the original");
        Assert.True(a.Data[centre] > 90, "and healed in the result");

        var second = await Call("retouch.preview", new JsonObject { ["source"] = photo, ["spots"] = JsonNode.Parse(spots.ToJsonString()) });
        Assert.Equal(after, second["result"]!["after"]!.GetValue<string>());
        Assert.Equal(0.0, second["result"]!["seconds"]!.GetValue<double>());
    }

    [Fact]
    public async Task FacesAreUnavailableWithoutTheModelsOrListed()
    {
        var reply = await Call("retouch.faces", new JsonObject { ["source"] = Photo() });
        var result = reply["result"]!;
        Assert.NotNull(result["faces"]);
        Assert.NotNull(result["available"]);
    }
}
