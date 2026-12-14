using System.Text.Json.Nodes;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>
/// <c>erase.select</c> with the removals already made in the dialog («Seguir quitando»): the selection is made on the result, which has the
/// photo's size and orientation, so the mask grid does not change; without the fill model the photo itself is used.
/// </summary>
public sealed class EraseChainMethodsTests : IDisposable
{
    private readonly RpcDispatcher _rpc;
    private readonly Dictionary<string, JsonObject> _replies = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-erase-chain-" + Guid.NewGuid().ToString("N"));

    public EraseChainMethodsTests()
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

    private string Photo()
    {
        const int w = 200;
        const int h = 100;
        var data = new byte[w * h * 3];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(i % 251);
        }

        var photo = Path.Combine(_dir, "photo.jpg");
        FaceRestorer.SaveJpeg(new RgbImage(w, h, data), photo, 92);
        return photo;
    }

    private async Task<JsonObject> Select(int id, string photo, JsonArray? removals)
    {
        var p = new JsonObject
        {
            ["source"] = photo,
            ["strokes"] = new JsonArray(new JsonObject
            {
                ["points"] = new JsonArray(new JsonArray(0.2, 0.5), new JsonArray(0.4, 0.5)),
                ["radius"] = 0.05,
                ["add"] = true,
            }),
        };
        if (removals is not null)
        {
            p["removals"] = removals;
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "erase.select", ["params"] = p }.ToJsonString());
        return _replies[id.ToString()];
    }

    [Fact]
    public async Task BrushSelectionAcceptsTheRemovalsAlreadyMade()
    {
        var photo = Photo();
        var plain = await Select(1, photo, null);
        Assert.True(plain["error"] is null, plain.ToJsonString());

        // a removal of the top-left corner, as the dialog keeps it
        var corner = new JsonObject { ["id"] = "a1", ["maskWidth"] = 4, ["maskHeight"] = 2, ["mask"] = "0,1,7" };
        var chained = await Select(2, photo, new JsonArray(corner));
        Assert.True(chained["error"] is null, chained.ToJsonString());

        // the same grid and the same strokes: the same selection, whatever picture it was made on
        Assert.Equal(plain["result"]!["width"]!.GetValue<int>(), chained["result"]!["width"]!.GetValue<int>());
        Assert.Equal(plain["result"]!["height"]!.GetValue<int>(), chained["result"]!["height"]!.GetValue<int>());
        Assert.Equal(plain["result"]!["mask"]!.GetValue<string>(), chained["result"]!["mask"]!.GetValue<string>());
        Assert.True(chained["result"]!["coverage"]!.GetValue<double>() > 0);
    }

    [Fact]
    public async Task AnEmptyListOfRemovalsIsThePhotoItself()
    {
        var photo = Photo();
        var reply = await Select(3, photo, new JsonArray());
        Assert.True(reply["error"] is null, reply.ToJsonString());
        Assert.Equal(200, reply["result"]!["width"]!.GetValue<int>());
    }
}
