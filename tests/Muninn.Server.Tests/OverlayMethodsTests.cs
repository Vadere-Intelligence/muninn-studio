using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class OverlayMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-overlay-tests-" + Guid.NewGuid().ToString("N"));

    public OverlayMethodsTests()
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

    private static JsonNode Node(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    private string Picture(string name, string size = "320x240")
    {
        var path = Path.Combine(_dir, name);
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc=size={size}:rate=1", "-frames:v", "1", path })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    private Project Film(int photos)
    {
        var visual = Enumerable.Range(1, photos).Select(i => new Clip
        {
            Id = $"c{i:D3}",
            Kind = ClipKind.Photo,
            Source = Picture($"p{i}.png"),
            SourceWidth = 320,
            SourceHeight = 240,
            Duration = 3,
            Fit = FitMode.Cover,
            Transition = i < photos ? new Transition { Name = "fade", Duration = 1 } : null,
        }).ToList();
        return new Project { Name = "t", Films = new List<Film> { new() { Id = "f1", Name = "t", Tracks = new FilmTracks { Visual = visual }, Chapters = new List<Chapter> { new("Uno", 0) } } } };
    }

    [Fact]
    public async Task Stickers_and_collage_templates_are_listed_with_their_groups()
    {
        var stickers = await Call("overlay.stickers", new JsonObject());
        Assert.True(stickers["result"]!["stickers"]!.AsArray().Count >= 40);
        Assert.Contains("Flechas", stickers["result"]!["groups"]!.AsArray().Select(g => g!.GetValue<string>()));
        var templates = await Call("collage.templates", new JsonObject());
        Assert.True(templates["result"]!["templates"]!.AsArray().Count >= 10);
        Assert.NotNull(templates["result"]!["templates"]![0]!["landscape"]);
    }

    [Fact]
    public async Task A_sticker_overlay_is_created_with_the_defaults_of_its_role_and_anchored_to_the_clip()
    {
        var project = Film(2);
        var reply = await Call("overlay.create", new JsonObject { ["project"] = Node(project), ["source"] = "sticker:heart", ["clipId"] = "c002", ["start"] = 0.5 });
        var item = JsonSerializer.Deserialize<OverlayItem>(reply["result"]!["item"]!.ToJsonString(), RpcJson.Options)!;
        Assert.Equal("o001", item.Id);
        Assert.Equal(OverlayKind.Sticker, item.Kind);
        Assert.Equal("sticker", item.Role);
        Assert.Equal(TextAnchor.Clip, item.Anchor);
        Assert.Equal("c002", item.ClipId);
        Assert.Equal(0.5, item.Start);
        Assert.Equal("pop", item.Animation.In);
    }

    [Fact]
    public async Task An_unknown_sticker_is_refused()
    {
        var reply = await Call("overlay.create", new JsonObject { ["project"] = Node(Film(1)), ["source"] = "sticker:nope" });
        Assert.NotNull(reply["error"]);
    }

    [Fact]
    public async Task A_photo_overlay_is_probed_for_its_size()
    {
        var project = Film(1);
        var logo = Picture("logo.png", "200x100");
        var reply = await Call("overlay.create", new JsonObject { ["project"] = Node(project), ["source"] = logo, ["role"] = "logo" });
        var item = JsonSerializer.Deserialize<OverlayItem>(reply["result"]!["item"]!.ToJsonString(), RpcJson.Options)!;
        Assert.Equal(OverlayKind.Photo, item.Kind);
        Assert.Equal(200, item.SourceWidth);
        Assert.Equal(100, item.SourceHeight);
        Assert.Equal("logo", item.Role);
        Assert.Equal(TextAnchor.Time, item.Anchor);
    }

    [Fact]
    public async Task A_missing_file_is_refused()
    {
        var reply = await Call("overlay.create", new JsonObject { ["project"] = Node(Film(1)), ["source"] = Path.Combine(_dir, "none.png") });
        Assert.NotNull(reply["error"]);
    }

    [Fact]
    public async Task A_collage_replaces_the_picked_scenes_and_comes_back_with_a_plan()
    {
        var project = Film(4);
        var reply = await Call("collage.create", new JsonObject { ["project"] = Node(project), ["clipIds"] = new JsonArray("c001", "c002"), ["templateId"] = "grid-2" });
        var result = reply["result"]!;
        var film = JsonSerializer.Deserialize<Project>(result["project"]!.ToJsonString(), RpcJson.Options)!.Films[0];
        Assert.Equal(3, film.Tracks.Visual.Count);
        var collage = film.Tracks.Visual[0];
        Assert.Equal(ClipKind.Collage, collage.Kind);
        Assert.Equal(2, collage.Collage!.Cells.Count);
        Assert.Equal(collage.Id, result["clipId"]!.GetValue<string>());
        Assert.Equal("collage", result["plan"]!["clips"]![0]!["kind"]!.GetValue<string>());
        Assert.Equal(2, result["plan"]!["clips"]![0]!["collage"]!["cells"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_collage_with_an_unknown_template_is_refused()
    {
        var reply = await Call("collage.create", new JsonObject { ["project"] = Node(Film(2)), ["clipIds"] = new JsonArray("c001"), ["templateId"] = "zzz" });
        Assert.NotNull(reply["error"]);
    }
}
