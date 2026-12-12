using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary><c>faceblur.analyze</c> with ids from a project someone else made.</summary>
public sealed class FaceBlurMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-faceblur-rpc-" + Guid.NewGuid().ToString("N"));

    public FaceBlurMethodsTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "a", "b"));
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "a", "b", "cache")).Register(_rpc);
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

    [Fact]
    public async Task TrackIdsCannotWriteOutsideTheCache()
    {
        if (!Muninn.Analysis.Runtime.ModelLocator.HasModel("yunet.onnx") || !Muninn.Analysis.Runtime.ModelLocator.HasModel("sface.onnx"))
        {
            return;
        }

        var photo = Path.Combine(_dir, "face.jpg");
        var data = new byte[200 * 160 * 3];
        Array.Fill(data, (byte)128);
        FaceRestorer.SaveJpeg(new RgbImage(200, 160, data), photo, 90);
        var key = new FaceKey(0, 0.5, 0.5, 0.3, 0.3);
        var spec = new FaceBlurSpec
        {
            Enabled = true,
            Analysis = new FaceAnalysisData { From = 0, Seconds = 0 },
            Manual = new List<FaceTrackData> { new() { Id = "/../../../ESCAPED", PersonId = "m1", Manual = true, Keys = new List<FaceKey> { key } } },
        };
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = photo, SourceWidth = 200, SourceHeight = 160, Duration = 4, FaceBlur = spec };
        var project = new Project { Name = "t", Films = new List<Film> { new() { Id = "f1", Name = "t", Tracks = new FilmTracks { Visual = new List<Clip> { clip } }, Chapters = new List<Chapter> { new("Uno", 0) } } } };

        var reply = await Call("faceblur.analyze", new JsonObject { ["project"] = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options)), ["clipId"] = "c001", ["search"] = false });

        Assert.True(reply["error"] is null, reply.ToJsonString());
        var people = reply["result"]!["people"]!.AsArray();
        Assert.Single(people);
        Assert.StartsWith("data:image/jpeg;base64,", people[0]!["thumb"]!.GetValue<string>());
        var stray = Directory.EnumerateFiles(_dir, "*ESCAPED*", SearchOption.AllDirectories).ToList();
        Assert.Empty(stray);
        var thumbs = Directory.EnumerateFiles(Path.Combine(_dir, "a", "b", "cache", "face-thumbs")).ToList();
        Assert.Single(thumbs);
    }
}
