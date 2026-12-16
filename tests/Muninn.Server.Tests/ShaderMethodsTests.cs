using System.Text.Json.Nodes;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Alone: they change the folder of the imported effects for the whole process and delete it, while any other test may be listing the transitions.</summary>
[CollectionDefinition("UserShaders", DisableParallelization = true)]
public sealed class UserShadersCollection;

/// <summary>"Mis efectos": importing, listing and deleting GLSL files, and the particle overlay created through <c>overlay.create</c>.</summary>
[Collection("UserShaders")]
public sealed class ShaderMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-shader-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previous = Environment.GetEnvironmentVariable("MUNINN_SHADERS");

    public ShaderMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", Path.Combine(_dir, "shaders"));
        Environment.SetEnvironmentVariable("MUNINN_LUMAS", Path.Combine(_dir, "lumas"));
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
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", _previous);
        Environment.SetEnvironmentVariable("MUNINN_LUMAS", null);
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

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task AnEffectFileIsImportedListedAndDeleted()
    {
        var file = Write("sepia-mia.glsl", "// @name Sepia mía\nvec4 effect(vec2 uv) { vec4 c = getColor(uv); return vec4(c.rgb * vec3(1.0, 0.9, 0.7), 1.0); }\n");
        var imported = await Call("shaders.import", new JsonObject { ["path"] = file });
        var shader = imported["result"]!["shader"]!;
        Assert.Equal("user:sepia-mia", shader["id"]!.GetValue<string>());
        Assert.Equal("effect", shader["kind"]!.GetValue<string>());
        Assert.Equal("Sepia mía", shader["label"]!.GetValue<string>());

        var list = await Call("shaders.list", new JsonObject());
        Assert.Single(list["result"]!["shaders"]!.AsArray());

        var deleted = await Call("shaders.delete", new JsonObject { ["id"] = "user:sepia-mia" });
        Assert.True(deleted["result"]!["deleted"]!.GetValue<bool>());
        Assert.Empty((await Call("shaders.list", new JsonObject()))["result"]!["shaders"]!.AsArray());
    }

    [Fact]
    public async Task ATransitionAppearsInTheTransitionListUnderMisEfectos()
    {
        var file = Write("cortina.glsl", "vec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), step(uv.x, progress)); }\n");
        await Call("shaders.import", new JsonObject { ["path"] = file });
        var list = (await Call("transition.list", new JsonObject()))["result"]!["transitions"]!.AsArray();
        var mine = list.Single(t => t!["name"]!.GetValue<string>() == "user:cortina");
        Assert.Equal("Mis efectos", mine!["family"]!.GetValue<string>());
        Assert.Equal("Cortina", mine["labelEs"]!.GetValue<string>());
    }

    [Fact]
    public async Task RiskyCodeAndUnknownFilesAreRefusedWithAMessage()
    {
        var risky = Write("riesgo.glsl", "uniform sampler2D t;\nvec4 effect(vec2 uv) { return texture(t, uv); }\n");
        var r1 = await Call("shaders.import", new JsonObject { ["path"] = risky });
        Assert.Equal(-32602, r1["error"]!["code"]!.GetValue<int>());
        Assert.Contains("sampler", r1["error"]!["message"]!.GetValue<string>());

        var other = Write("nada.glsl", "void main() {}\n");
        var r2 = await Call("shaders.import", new JsonObject { ["path"] = other });
        Assert.Equal(-32602, r2["error"]!["code"]!.GetValue<int>());

        var r3 = await Call("shaders.import", new JsonObject { ["path"] = Path.Combine(_dir, "no-existe.glsl") });
        Assert.Equal(-32602, r3["error"]!["code"]!.GetValue<int>());
        Assert.Empty((await Call("shaders.list", new JsonObject()))["result"]!["shaders"]!.AsArray());
    }

    [Fact]
    public async Task OverlayCreateBuildsAParticleOverlayAndRefusesUnknownStyles()
    {
        var project = new JsonObject { ["version"] = 1, ["films"] = new JsonArray { new JsonObject { ["id"] = "f", ["name"] = "f" } } };
        var ok = await Call("overlay.create", new JsonObject { ["project"] = project, ["source"] = "particles:rain" });
        Assert.Equal("particles", ok["result"]!["item"]!["kind"]!.GetValue<string>());
        Assert.Equal("rain", ok["result"]!["item"]!["particles"]!["style"]!.GetValue<string>());
        var bad = await Call("overlay.create", new JsonObject { ["project"] = project.DeepClone(), ["source"] = "particles:lava" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    private string WritePicture(string name, int width, int height)
    {
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque));
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var g = (byte)(x * 255 / (width - 1));
                bitmap.SetPixel(x, y, new SkiaSharp.SKColor(g, g, g));
            }
        }

        var path = Path.Combine(_dir, name);
        using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public async Task APictureIsImportedAsALumaTransitionListedAndDeleted()
    {
        var file = WritePicture("barrido-lateral.png", 1600, 900);
        var imported = await Call("shaders.import", new JsonObject { ["path"] = file });
        var shader = imported["result"]!["shader"]!;
        Assert.Equal("user:barrido-lateral", shader["id"]!.GetValue<string>());
        Assert.Equal("transition", shader["kind"]!.GetValue<string>());
        var mask = shader["mask"]!.GetValue<string>();
        Assert.True(File.Exists(mask));

        var list = (await Call("transition.list", new JsonObject()))["result"]!["transitions"]!.AsArray();
        var mine = list.Single(t => t!["name"]!.GetValue<string>() == "user:barrido-lateral");
        Assert.Equal("Mis efectos", mine!["family"]!.GetValue<string>());
        Assert.Equal(mask, mine["mask"]!.GetValue<string>());
        var spiral = list.Single(t => t!["name"]!.GetValue<string>() == "LumaSpiral");
        Assert.Equal("Cortinillas", spiral!["family"]!.GetValue<string>());
        Assert.True(File.Exists(spiral["mask"]!.GetValue<string>()));

        var deleted = await Call("shaders.delete", new JsonObject { ["id"] = "user:barrido-lateral" });
        Assert.True(deleted["result"]!["deleted"]!.GetValue<bool>());
        Assert.False(File.Exists(mask));
    }

    [Fact]
    public async Task ABrokenPictureIsRefusedWithAMessage()
    {
        var bad = Write("rota.png", "not really a png");
        var r = await Call("shaders.import", new JsonObject { ["path"] = bad });
        Assert.Equal(-32602, r["error"]!["code"]!.GetValue<int>());
        Assert.Empty((await Call("shaders.list", new JsonObject()))["result"]!["shaders"]!.AsArray());
    }
}
