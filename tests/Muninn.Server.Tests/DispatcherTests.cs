using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class DispatcherTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-server-tests-" + Guid.NewGuid().ToString("N"));

    public DispatcherTests()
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
        _rpc.Register("test.echo", ctx => Task.FromResult<object?>(new { echo = ctx.Get<JsonElement>().GetProperty("value").GetString() }));
        _rpc.Register("test.progress", ctx =>
        {
            ctx.Notify("progress", new { requestId = ctx.Id, task = "test", stage = "one", done = 1, total = 2 });
            return Task.FromResult<object?>("ok");
        });
        _rpc.Register("test.wait", async ctx =>
        {
            await Task.Delay(Timeout.Infinite, ctx.Cancellation);
            return null;
        });
        _rpc.Register("test.boom", _ => throw new InvalidOperationException("boom"));
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private List<JsonObject> Sent()
    {
        lock (_lines)
        {
            return _lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        }
    }

    [Theory]
    [InlineData("media.songs", "{}", "files")]
    [InlineData("subtitles.save", "{\"path\":\"/tmp/x.srt\"}", "cues")]
    [InlineData("pano.stitch", "{\"project\":{\"name\":\"t\",\"films\":[]}}", "clipIds")]
    public async Task A_missing_required_param_is_an_invalid_params_answer(string method, string json, string member)
    {
        await _rpc.HandleLineAsync($"{{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"{method}\",\"params\":{json}}}");
        var error = Sent().Last()["error"]!;
        Assert.Equal(-32602, error["code"]!.GetValue<int>());
        Assert.Contains($"'{member}'", error["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("invalid-params", error["data"]!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task SetLocale_without_params_falls_back_to_spanish()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":8,"method":"app.setLocale"}""");
        Assert.Equal("es", Sent().Last()["result"]!["locale"]!.GetValue<string>());
    }

    [Fact]
    public async Task Request_returns_result_with_the_same_id()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":7,"method":"test.echo","params":{"value":"hola"}}""");
        var reply = Assert.Single(Sent());
        Assert.Equal(7, reply["id"]!.GetValue<int>());
        Assert.Equal("hola", reply["result"]!["echo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unknown_method_is_32601()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"nope"}""");
        Assert.Equal(-32601, Assert.Single(Sent())["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Invalid_json_is_32700_with_null_id()
    {
        await _rpc.HandleLineAsync("{not json");
        var reply = Assert.Single(Sent());
        Assert.Equal(-32700, reply["error"]!["code"]!.GetValue<int>());
        Assert.Null(reply["id"]);
    }

    [Fact]
    public async Task Missing_or_invalid_params_are_32602()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"project.open"}""");
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"project.open","params":{"path":"/definitely/not/here.json"}}""");
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":3,"method":"media.thumbnail","params":{"path":42}}""");
        Assert.All(Sent(), m => Assert.Equal(-32602, m["error"]!["code"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Notification_without_id_gets_no_reply()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","method":"test.echo","params":{"value":"x"}}""");
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task Handler_exception_is_32000_and_the_server_keeps_working()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"test.boom"}""");
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"test.echo","params":{"value":"still alive"}}""");
        var sent = Sent();
        Assert.Equal(-32000, sent[0]["error"]!["code"]!.GetValue<int>());
        // people read a Spanish sentence; the technical text travels in data.detail
        Assert.Equal(ErrorCatalog.Message(ErrorCatalog.Internal), sent[0]["error"]!["message"]!.GetValue<string>());
        Assert.Equal("internal", sent[0]["error"]!["data"]!["code"]!.GetValue<string>());
        Assert.Contains("boom", sent[0]["error"]!["data"]!["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("still alive", sent[1]["result"]!["echo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Notifications_are_sent_before_the_result()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":"abc","method":"test.progress"}""");
        var sent = Sent();
        Assert.Equal(2, sent.Count);
        Assert.Equal("progress", sent[0]["method"]!.GetValue<string>());
        Assert.Null(sent[0]["id"]);
        Assert.Equal(2, sent[0]["params"]!["total"]!.GetValue<int>());
        Assert.Equal("ok", sent[1]["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task Cancel_notification_stops_a_request_in_flight()
    {
        var running = _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":5,"method":"test.wait"}""");
        await Task.Delay(100);
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","method":"$/cancel","params":{"id":5}}""");
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(-32800, Assert.Single(Sent())["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Cancel_notification_also_stops_a_request_with_a_text_id()
    {
        var running = _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":"job-7","method":"test.wait"}""");
        await Task.Delay(100);
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","method":"$/cancel","params":{"id":"job-7"}}""");
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(-32800, Assert.Single(Sent())["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Server_info_lists_the_methods_of_the_contract()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"server.info"}""");
        var methods = Sent()[0]["result"]!["methods"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        foreach (var m in new[] { "project.new", "project.open", "project.save", "project.retime", "media.list", "media.thumbnail", "preview.prepare", "render.start", "render.cancel", "render.estimate", "media.songs", "media.waveform", "media.songPreview", "media.info", "transition.list", "project.update", "project.excluded", "project.addMedia", "project.blank", "disc.estimate", "disc.start", "disc.cancel", "preview.audio", "burn.devices", "burn.start", "burn.cancel" })
        {
            Assert.Contains(m, methods);
        }
    }

    [Fact]
    public async Task Save_then_open_round_trips_the_project_and_returns_a_plan()
    {
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/x/a.jpg", SourceWidth = 4000, SourceHeight = 3000, Duration = 4, Fit = FitMode.Cover };
        var film = new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } };
        var project = new Project { Name = "Prueba", Films = new List<Film> { film } };
        var path = Path.Combine(_dir, "p.json");
        var save = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "project.save",
            ["params"] = new JsonObject { ["path"] = path, ["project"] = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options)) },
        };
        await _rpc.HandleLineAsync(save.ToJsonString());
        Assert.True(File.Exists(path));
        var quoted = JsonSerializer.Serialize(path);
        await _rpc.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"project.open\",\"params\":{\"path\":" + quoted + "}}");
        var reply = Sent()[1]["result"]!;
        Assert.Equal("Prueba", reply["project"]!["name"]!.GetValue<string>());
        Assert.Equal(100, reply["plan"]!["totalFrames"]!.GetValue<int>());
        Assert.Equal("c001", reply["plan"]!["clips"]![0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_copy_of_a_muninn_takes_its_cover_design_and_the_media_size_is_known()
    {
        var photo = Path.Combine(_dir, "a.jpg");
        File.WriteAllBytes(photo, new byte[1234]);
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = photo, SourceWidth = 4000, SourceHeight = 3000, Duration = 4, Fit = FitMode.Cover };
        var film = new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } };
        var project = JsonNode.Parse(JsonSerializer.Serialize(new Project { Name = "Prueba", Films = new List<Film> { film } }, RpcJson.Options));
        var original = Path.Combine(_dir, "Viaje.muninn");
        File.WriteAllText(ProjectPackage.CoverPathFor(original), "{\"title\":\"Verano\"}");
        var copy = Path.Combine(_dir, "usb", "Viaje (copia).muninn");
        var save = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "project.save",
            ["params"] = new JsonObject { ["path"] = copy, ["project"] = project!.DeepClone(), ["copy"] = true, ["source"] = original },
        };
        await _rpc.HandleLineAsync(save.ToJsonString());
        using (var zip = System.IO.Compression.ZipFile.OpenRead(copy))
        {
            Assert.NotNull(zip.GetEntry(ProjectPackage.CoverEntry));
        }

        var size = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "project.mediaSize", ["params"] = new JsonObject { ["project"] = project.DeepClone() } };
        await _rpc.HandleLineAsync(size.ToJsonString());
        Assert.Equal(1234, Sent()[1]["result"]!["bytes"]!.GetValue<long>());
    }

    [Fact]
    public async Task Opening_a_copy_with_the_photos_says_it_is_saved_without_them_from_then_on()
    {
        var photo = Path.Combine(_dir, "a.jpg");
        File.WriteAllBytes(photo, new byte[1234]);
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = photo, SourceWidth = 4000, SourceHeight = 3000, Duration = 4, Fit = FitMode.Cover };
        var film = new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } };
        var project = JsonNode.Parse(JsonSerializer.Serialize(new Project { Name = "Prueba", Films = new List<Film> { film } }, RpcJson.Options));
        var copy = Path.Combine(_dir, "usb", "Viaje.muninn");
        var save = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "project.save",
            ["params"] = new JsonObject { ["path"] = copy, ["project"] = project!.DeepClone(), ["copy"] = true, ["includeMedia"] = true },
        };
        await _rpc.HandleLineAsync(save.ToJsonString());
        File.Delete(photo);
        await _rpc.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"project.open\",\"params\":{\"path\":" + JsonSerializer.Serialize(copy) + "}}");
        var replies = Sent().Where(m => m["id"] is not null).OrderBy(m => m["id"]!.GetValue<int>()).ToList();
        var notice = replies[1]["result"]!["notice"]!.GetValue<string>();
        Assert.Contains("se han copiado en", notice, StringComparison.Ordinal);
        Assert.Contains("se guarda sin ellos", notice, StringComparison.Ordinal);
        Assert.False(replies[0]["result"]!["resultsLeftOut"]!.GetValue<bool>());
    }

    [Fact]
    public async Task New_project_rejects_a_missing_folder_and_a_folder_without_media()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"project.new","params":{"mediaFolder":"/no/such/folder","songs":["/a.mp3"]}}""");
        var empty = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(empty);
        var dir = JsonSerializer.Serialize(empty);
        await _rpc.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"project.new\",\"params\":{\"mediaFolder\":" + dir + ",\"songs\":[]}}");
        var sent = Sent().OrderBy(m => m["id"]!.GetValue<int>()).ToList();
        Assert.Equal(-32602, sent[0]["error"]!["code"]!.GetValue<int>());
        Assert.Equal("folder-missing", sent[0]["error"]!["data"]!["code"]!.GetValue<string>());
        Assert.Equal("no-media", sent[1]["error"]!["data"]!["code"]!.GetValue<string>());
        Assert.Equal("En esa carpeta no hay fotos ni vídeos. Elige otra.", sent[1]["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Render_cancel_without_a_render_is_harmless()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"render.cancel"}""");
        Assert.False(Sent()[0]["result"]!["cancelled"]!.GetValue<bool>());
    }
}
