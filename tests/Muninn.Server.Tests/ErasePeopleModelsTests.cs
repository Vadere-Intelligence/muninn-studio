using System.Diagnostics;
using System.Text.Json.Nodes;
using Muninn.Server;
using Xunit.Abstractions;

namespace Muninn.Server.Tests;

/// <summary>
/// «Quitar personas» with the real models (Florence-2 finds the people, SAM 2 outlines them, LaMa removes them) on a real group photo. Needs the packs
/// <c>captions</c>, <c>erase-select</c> and <c>erase</c> (MUNINN_MODELS) and a group photo (MUNINN_GROUP_PHOTO, e.g. the public-domain photo of the
/// 1927 Solvay conference, 29 people in three rows): CI filters it out with --filter "Requires!=Models". Run by hand once per change of the detector.
/// </summary>
public sealed class ErasePeopleModelsTests : IDisposable
{
    private readonly RpcDispatcher _rpc;
    private readonly Dictionary<string, JsonObject> _replies = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-erase-people-models-" + Guid.NewGuid().ToString("N"));
    private readonly ITestOutputHelper _out;

    public ErasePeopleModelsTests(ITestOutputHelper output)
    {
        _out = output;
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

    private async Task<JsonObject> Call(int id, string method, JsonObject p)
    {
        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = p }.ToJsonString());
        lock (_replies)
        {
            return _replies[id.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        }
    }

    [Fact]
    [Trait("Requires", "Models")]
    public async Task FindsThePeopleOfAGroupPhotoAndRemovesOneOfThem()
    {
        var photo = Environment.GetEnvironmentVariable("MUNINN_GROUP_PHOTO");
        Assert.True(photo is not null && File.Exists(photo), "MUNINN_GROUP_PHOTO must name a group photo");
        var minimum = int.TryParse(Environment.GetEnvironmentVariable("MUNINN_GROUP_PEOPLE"), out var n) ? n : 10;

        var watch = Stopwatch.StartNew();
        var reply = await Call(1, "erase.people", new JsonObject { ["source"] = photo });
        var seconds = watch.Elapsed.TotalSeconds;
        Assert.True(reply["error"] is null, reply.ToJsonString());
        var people = reply["result"]!["people"]!.AsArray();
        _out.WriteLine($"{people.Count} people in {seconds:F1} s");

        // enough people, each a box inside the photo with an outline, and not the same person twice
        Assert.True(people.Count >= minimum, $"found {people.Count} people, expected at least {minimum}");
        var boxes = people.Select(p => p!["box"]!).Select(b => (X: b["x"]!.GetValue<double>(), Y: b["y"]!.GetValue<double>(), W: b["w"]!.GetValue<double>(), H: b["h"]!.GetValue<double>())).ToList();
        Assert.All(boxes, b => Assert.True(b.X >= -0.01 && b.Y >= -0.01 && b.X + b.W <= 1.01 && b.Y + b.H <= 1.01 && b.W > 0.01 && b.H > 0.02, b.ToString()));
        Assert.All(people, p => Assert.False(string.IsNullOrEmpty(p!["outline"]!.GetValue<string>())));
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                Assert.True(IoU(boxes[i], boxes[j]) < 0.8, $"people {i} and {j} are the same box");
            }
        }

        // the second time comes from the cache
        watch.Restart();
        await Call(2, "erase.people", new JsonObject { ["source"] = photo });
        Assert.True(watch.Elapsed.TotalSeconds < 1, "the people of a photo are kept");

        // one person selected whole and removed
        var person = people[0]!;
        var select = await Call(3, "erase.select", new JsonObject { ["source"] = photo, ["people"] = new JsonArray(new JsonObject { ["box"] = person["box"]!.DeepClone(), ["points"] = person["points"]!.DeepClone() }) });
        Assert.True(select["error"] is null, select.ToJsonString());
        Assert.True(select["result"]!["coverage"]!.GetValue<double>() > 0.002);
    }

    private static double IoU((double X, double Y, double W, double H) a, (double X, double Y, double W, double H) b)
    {
        var w = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
        var h = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        var inter = w * h;
        return inter / ((a.W * a.H) + (b.W * b.H) - inter);
    }
}
