using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>text.suggest: titles and captions from the places and dates of the clips (the files do not need to exist, so no model is involved).</summary>
public sealed class SuggestMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-suggest-tests-" + Guid.NewGuid().ToString("N"));

    public SuggestMethodsTests()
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

    private async Task<JsonObject> Call(JsonObject p)
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "text.suggest", ["params"] = p }.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private static Project Trip()
    {
        var clips = Enumerable.Range(0, 6).Select(i => new Clip
        {
            Id = "c" + i,
            Kind = ClipKind.Photo,
            Source = "/nowhere/p" + i + ".jpg",
            SourceWidth = 640,
            SourceHeight = 480,
            Duration = 4,
            Place = new ClipPlace("Gijón", "Asturias", "ES", 43.53, -5.66),
            TakenAt = new DateTimeOffset(2019, 8, 12 + (i / 2), 11 + (i % 2), 0, 0, TimeSpan.Zero),
        }).ToList();
        var film = new Film { Id = "f1", Name = "x", Tracks = new FilmTracks { Visual = clips }, Chapters = new List<Chapter> { new("Uno", 0), new("Dos", 8) } };
        return new Project { Films = new List<Film> { film } };
    }

    private static JsonObject Params(string kind, params string[] ids)
    {
        var p = new JsonObject { ["project"] = JsonNode.Parse(JsonSerializer.Serialize(Trip(), RpcJson.Options)), ["kind"] = kind, ["captions"] = false };
        if (ids.Length > 0)
        {
            p["clipIds"] = new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        }

        return p;
    }

    [Fact]
    public async Task FilmTitlesComeBackWithoutAnyModel()
    {
        var reply = await Call(Params("film"));
        var options = reply["result"]!["options"]!.AsArray();
        Assert.Equal(3, options.Count);
        Assert.Equal("Verano en Gijón · 2019", options[0]!["text"]!.GetValue<string>());
        Assert.False(reply["result"]!["described"]!.GetValue<bool>());
    }

    [Fact]
    public async Task AnotherSeedAndExcludedTextsGiveOtherTitles()
    {
        var first = (await Call(Params("film")))["result"]!["options"]!.AsArray().Select(o => o!["text"]!.GetValue<string>()).ToList();
        var p = Params("film");
        p["exclude"] = new JsonArray(first.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
        p["seed"] = 1;
        var next = (await Call(p))["result"]!["options"]!.AsArray().Select(o => o!["text"]!.GetValue<string>()).ToList();
        Assert.Empty(next.Intersect(first, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ChaptersGetTheirOwnOptions()
    {
        var reply = await Call(Params("chapter"));
        var chapters = reply["result"]!["chapters"]!.AsArray();
        Assert.Equal(2, chapters.Count);
        Assert.NotEmpty(chapters[0]!["options"]!.AsArray());
        Assert.NotEqual(chapters[0]!["options"]![0]!["text"]!.GetValue<string>(), chapters[1]!["options"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task PhotosAreAnsweredByClipId()
    {
        var reply = await Call(Params("photo", "c0", "c1"));
        var photos = reply["result"]!["photos"]!.AsArray();
        Assert.Equal(new[] { "c0", "c1" }, photos.Select(p => p!["clipId"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task BadKindsAndMissingClipIdsAreRefused()
    {
        Assert.Equal(-32602, (await Call(Params("poem")))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call(Params("photo")))["error"]!["code"]!.GetValue<int>());
    }
}
