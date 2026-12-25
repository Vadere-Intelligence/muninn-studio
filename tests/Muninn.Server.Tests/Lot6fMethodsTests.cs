using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Lot 6f methods: canvas, Shot Match, search, panoramas and the export limits.</summary>
public sealed class Lot6fMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-lot6f-tests-" + Guid.NewGuid().ToString("N"));

    public Lot6fMethodsTests()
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
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private string Photo(string name, string color, int w = 640, int h = 480)
    {
        var path = Path.Combine(_dir, name);
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"color=c={color}:s={w}x{h}:d=1", "-frames:v", "1", path })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    private static Clip PhotoClip(string id, string path) => new() { Id = id, Kind = ClipKind.Photo, Source = path, SourceWidth = 640, SourceHeight = 480, Duration = 4, Fit = FitMode.Cover, Transition = new Transition { Name = "fade", Duration = 1 } };

    private static JsonNode AsJson(Project project) => JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;

    private Project FilmOf(params Clip[] clips)
    {
        return new Project { Name = "Prueba", Films = new List<Film> { new() { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = clips.ToList() } } } };
    }

    /// <summary>Two sections of 4 s photos: one of three (with fades) and one of two, in a style of its own.</summary>
    private Project TwoSections()
    {
        var red = Photo("red.jpg", "red");
        var blue = Photo("blue.jpg", "blue");
        var first = FilmOf(PhotoClip("c001", red), PhotoClip("c002", blue), PhotoClip("c003", red)).Films[0] with { Id = "film-1", Name = "Boda", Style = "soft" };
        var second = FilmOf(PhotoClip("c001", blue), PhotoClip("c002", red)).Films[0] with { Id = "film-2", Name = "Viaje", Style = "energetic" };
        return new Project { Version = Project.SectionsVersion, Name = "El año", Style = "soft", Films = new List<Film> { first, second, first with { Id = "film-3", Name = "Vacía", Tracks = new FilmTracks() } } };
    }

    [Fact]
    public async Task TheLengthOfEverySectionIsToldAndTheirSumIsThatOfTheExport()
    {
        var project = TwoSections();
        var sections = (await Call("project.sections", new JsonObject { ["project"] = AsJson(project) }))["result"]!["sections"]!.AsArray();
        Assert.Equal(new[] { "film-1", "film-2", "film-3" }, sections.Select(s => (string)s!["id"]!));
        var seconds = sections.Select(s => (double)s!["seconds"]!).ToList();
        Assert.True(seconds[0] > seconds[1] && seconds[1] > 0);
        Assert.Equal(0, seconds[2]);
        var whole = (await Call("render.estimate", new JsonObject { ["project"] = AsJson(project) }))["result"]!;
        Assert.Equal(seconds.Sum(), (double)whole["seconds"]!, 3);
    }

    [Fact]
    public async Task AProjectOfANewerMuninnIsNotCalledDamaged()
    {
        var file = Path.Combine(_dir, "future.muninn.json");
        var json = AsJson(TwoSections()).AsObject();
        json["version"] = Project.NewestVersion + 1;
        File.WriteAllText(file, json.ToJsonString());
        var error = (await Call("project.open", new JsonObject { ["path"] = file }))["error"]!;
        Assert.Equal("project-newer", (string)error["data"]!["code"]!);
        File.WriteAllText(file, "{ not json");
        error = (await Call("project.open", new JsonObject { ["path"] = file }))["error"]!;
        Assert.Equal("project-invalid", (string)error["data"]!["code"]!);
    }

    [Fact]
    public async Task TheShapeOfTheFilmChangesInAllItsSections()
    {
        var reply = await Call("canvas.set", new JsonObject { ["project"] = AsJson(TwoSections()), ["aspect"] = "9:16", ["reframe"] = "bands", ["includePlan"] = false });
        var project = reply["result"]!["project"]!.Deserialize<Project>(RpcJson.Options)!;
        Assert.Equal((1080, 1920, Project.SectionsVersion, "El año"), (project.Output.Width, project.Output.Height, project.Version, project.Name));
        Assert.Equal(new[] { "soft", "energetic", "soft" }, project.Films.Select(f => f.Style));
        Assert.Equal(new[] { 3, 2, 0 }, project.Films.Select(f => f.Tracks.Visual.Count));
        Assert.All(project.Films.SelectMany(f => f.Tracks.Visual), c => Assert.Equal(FitMode.ContainBlur, c.Fit));
    }

    [Fact]
    public async Task ShotMatchBringsADarkAndABrightPhotoCloserAndNeedsTwoPhotos()
    {
        var dark = Photo("dark.jpg", "0x303030");
        var bright = Photo("bright.jpg", "0xd0d0d0");
        var project = FilmOf(PhotoClip("c1", dark), PhotoClip("c2", bright));
        var reply = await Call("look.match", new JsonObject { ["project"] = AsJson(project) });
        Assert.Null(reply["error"]);
        var clips = reply["result"]!["project"]!["films"]![0]!["tracks"]!["visual"]!.AsArray();
        var darkLook = clips[0]!["look"]!;
        var brightLook = clips[1]!["look"]!;
        Assert.True(darkLook["exposure"]!.GetValue<double>() > 0.2);
        Assert.True(brightLook["exposure"]!.GetValue<double>() < -0.2);

        var one = await Call("look.match", new JsonObject { ["project"] = AsJson(project), ["clipIds"] = new JsonArray("c1") });
        Assert.Equal(-32602, one["error"]!["code"]!.GetValue<int>());
        Assert.Contains("dos fotos", one["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var bad = await Call("look.match", new JsonObject { ["project"] = AsJson(project), ["mode"] = "everything" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task AutoOfManyPhotosGivesEachItsOwnLookInOrderAndTellsHowManyAreDone()
    {
        var sources = Enumerable.Range(0, 6).Select(i => Photo($"p{i}.jpg", $"0x{(0x20 + (i * 0x22)):x2}{(0x30 + (i * 0x1e)):x2}40")).ToList();
        var project = FilmOf(sources.Select((s, i) => PhotoClip("c" + i, s)).ToArray());
        var alone = new List<string?>();
        foreach (var s in sources)
        {
            alone.Add((await Call("look.auto", new JsonObject { ["source"] = s }))["result"]!["look"]!["exposure"]?.ToJsonString());
        }

        var reply = await Call("look.autoAll", new JsonObject { ["project"] = AsJson(project), ["clipIds"] = new JsonArray("c0", "c1", "c2", "c3", "c4") });
        Assert.Null(reply["error"]);
        var clips = reply["result"]!["project"]!["films"]![0]!["tracks"]!["visual"]!.AsArray();
        Assert.Equal(alone.Take(5), clips.Take(5).Select(c => c!["look"]?["exposure"]?.ToJsonString()));
        Assert.Null(clips[5]!["look"]);
        lock (_lines)
        {
            var done = _lines.Where(l => l.Contains("\"progress\"", StringComparison.Ordinal)).Select(l => JsonNode.Parse(l)!["params"]!).ToList();
            Assert.Equal([1, 2, 3, 4, 5], done.Select(d => d["done"]!.GetValue<int>()).Order());
            Assert.All(done, d => Assert.Equal(5, d["total"]!.GetValue<int>()));
        }
    }

    [Fact]
    public async Task TheCanvasChangesTheShapeOfTheFilmAndRefusesUnknownOnes()
    {
        var a = Photo("a.jpg", "0x808080", 1600, 900);
        var project = FilmOf(PhotoClip("c1", a) with { SourceWidth = 1600, SourceHeight = 900 });
        var reply = await Call("canvas.set", new JsonObject { ["project"] = AsJson(project), ["aspect"] = "9:16" });
        Assert.Null(reply["error"]);
        var output = reply["result"]!["project"]!["output"]!;
        Assert.Equal(1080, output["width"]!.GetValue<int>());
        Assert.Equal(1920, output["height"]!.GetValue<int>());

        var square = await Call("canvas.set", new JsonObject { ["project"] = reply["result"]!["project"]!.DeepClone(), ["aspect"] = "1:1" });
        Assert.Equal(1080, square["result"]!["project"]!["output"]!["width"]!.GetValue<int>());
        Assert.Equal(1080, square["result"]!["project"]!["output"]!["height"]!.GetValue<int>());

        var bad = await Call("canvas.set", new JsonObject { ["project"] = AsJson(project), ["aspect"] = "5:3" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());

        var list = await Call("canvas.list", new JsonObject());
        Assert.Equal(6, list["result"]!["aspects"]!.AsArray().Count);
    }

    [Fact]
    public async Task ARenderAtANamedSizeFollowsTheCanvasOfTheProject()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080"))) with { Output = new OutputSettings { Width = 1080, Height = 1920 } };
        var ok = await Call("render.limits", new JsonObject { ["project"] = AsJson(project), ["resolution"] = "720p", ["codec"] = "h264" });
        Assert.Equal(720, ok["result"]!["width"]!.GetValue<int>());
        Assert.Equal(1280, ok["result"]!["height"]!.GetValue<int>());
        Assert.True(ok["result"]!["ok"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EightKAndHdrAreCheckedBeforeTheExportStarts()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080")));
        var h264 = await Call("render.limits", new JsonObject { ["project"] = AsJson(project), ["resolution"] = "8k", ["codec"] = "h264" });
        Assert.False(h264["result"]!["ok"]!.GetValue<bool>());
        Assert.Contains("HEVC", h264["result"]!["problems"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(7680, h264["result"]!["width"]!.GetValue<int>());

        var hdr = await Call("render.limits", new JsonObject { ["project"] = AsJson(project), ["resolution"] = "1080p", ["codec"] = "h264", ["hdr"] = true });
        Assert.False(hdr["result"]!["ok"]!.GetValue<bool>());

        var good = await Call("render.limits", new JsonObject { ["project"] = AsJson(project), ["resolution"] = "4k", ["codec"] = "hevc", ["hdr"] = true });
        Assert.True(good["result"]!["ok"]!.GetValue<bool>());
        Assert.Contains("SDR", string.Join(' ', good["result"]!["warnings"]!.AsArray().Select(w => w!.GetValue<string>())), StringComparison.Ordinal);

        var render = await Call("render.start", new JsonObject { ["project"] = AsJson(project), ["out"] = Path.Combine(_dir, "x.mp4"), ["resolution"] = "8k", ["codec"] = "h264" });
        Assert.Equal(-32000, render["error"]!["code"]!.GetValue<int>());
        Assert.Contains("HEVC", render["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var unknown = await Call("render.limits", new JsonObject { ["project"] = AsJson(project), ["resolution"] = "9k" });
        Assert.Equal(-32602, unknown["error"]!["code"]!.GetValue<int>());
    }

    // Needs the CLIP text model (tools/export-models/setup_models.sh): CI filters it out with --filter "Requires!=Models".
    [Fact]
    [Trait("Requires", "Models")]
    public async Task SearchHandlesAnEmptyLibraryAndRejectsAnUnknownScope()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080")));
        var reply = await Call("media.search", new JsonObject { ["project"] = AsJson(project), ["query"] = "playa" });
        Assert.Null(reply["error"]);
        Assert.Equal(1, reply["result"]!["searched"]!.GetValue<int>());
        Assert.True(reply["result"]!["contentSearch"]!.GetValue<bool>());
        Assert.Equal("a photo of beach", reply["result"]!["english"]!.GetValue<string>());

        var scope = await Call("media.search", new JsonObject { ["project"] = AsJson(project), ["query"] = "playa", ["scope"] = "nowhere" });
        Assert.Equal(-32602, scope["error"]!["code"]!.GetValue<int>());

        var people = await Call("media.people", new JsonObject { ["project"] = AsJson(project) });
        Assert.Empty(people["result"]!["people"]!.AsArray());
    }

    [Fact]
    public async Task PreparingTheSearchHasNothingToDoWithoutPhotos()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080")));
        File.Delete(project.Films[0].Tracks.Visual[0].Source);
        var reply = await Call("media.prepareSearch", new JsonObject { ["project"] = AsJson(project) });
        Assert.Null(reply["error"]);
        Assert.Equal(0, reply["result"]!["prepared"]!.GetValue<int>());
        Assert.Equal(0, reply["result"]!["pending"]!.GetValue<int>());
    }

    // Needs the CLIP and face models: CI filters it out with --filter "Requires!=Models".
    [Fact]
    [Trait("Requires", "Models")]
    public async Task APhotoAddedByHandGetsItsContentWhenTheSearchIsPrepared()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080")));
        var first = await Call("media.prepareSearch", new JsonObject { ["project"] = AsJson(project) });
        Assert.Equal(1, first["result"]!["prepared"]!.GetValue<int>());
        var second = await Call("media.prepareSearch", new JsonObject { ["project"] = AsJson(project) });
        Assert.Equal(0, second["result"]!["prepared"]!.GetValue<int>());
    }

    [Fact]
    public async Task PanoramaDetectionAndStitchingNeedAtLeastTwoPhotos()
    {
        var project = FilmOf(PhotoClip("c1", Photo("a.jpg", "0x808080")));
        var detect = await Call("pano.detect", new JsonObject { ["project"] = AsJson(project) });
        Assert.Null(detect["error"]);
        Assert.Empty(detect["result"]!["groups"]!.AsArray());

        var stitch = await Call("pano.stitch", new JsonObject { ["project"] = AsJson(project), ["clipIds"] = new JsonArray("c1") });
        Assert.Equal(-32602, stitch["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ServerInfoListsTheNewMethods()
    {
        var info = await Call("server.info", new JsonObject());
        var methods = info["result"]!["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        foreach (var m in new[] { "look.match", "canvas.set", "canvas.list", "media.search", "media.people", "media.prepareSearch", "pano.detect", "pano.stitch", "render.limits" })
        {
            Assert.Contains(m, methods);
        }
    }

    [Fact]
    public async Task ThePanoramaAndRawChecksAreReportedAsOptionalParts()
    {
        var reply = await Call("system.check", new JsonObject());
        var items = reply["result"]!["items"]!.AsArray();
        foreach (var id in new[] { "raw", "search-text", "panorama" })
        {
            var item = items.Single(i => i!["id"]!.GetValue<string>() == id)!;
            Assert.False(item["required"]!.GetValue<bool>());
        }
    }
}
