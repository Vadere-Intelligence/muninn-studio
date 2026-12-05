using System.Text.Json.Nodes;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class StyleRpcTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-style-rpc-" + Guid.NewGuid().ToString("N"));
    private readonly IPhotoStylizer? _previous = PhotoStylizers.Default;

    public StyleRpcTests()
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
        PhotoStylizers.Default = _previous;
        TestFiles.DeleteDirectory(_dir);
    }

    private sealed class FakeStylizer : IPhotoStylizer
    {
        public List<(string Style, int Side)> Previews { get; } = new();

        public bool IsAvailable(string styleId) => styleId is "mosaic" or "candy";

        public Task<NormalizedAsset> StyleAsync(NormalizedAsset source, string styleId, double amount, string cacheDir, CancellationToken ct) => Task.FromResult(source);

        public Task<string> PreviewAsync(string sourcePath, string styleId, int side, string cacheDir, CancellationToken ct)
        {
            Previews.Add((styleId, side));
            return Task.FromResult(Path.Combine(cacheDir, styleId + ".jpg"));
        }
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
        var path = Path.Combine(_dir, "p.jpg");
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public async Task Style_info_lists_the_five_styles_in_order_with_the_installed_ones_marked()
    {
        PhotoStylizers.Default = new FakeStylizer();
        var result = (await Call("look.styleInfo", new JsonObject()))["result"]!;
        Assert.True(result["available"]!.GetValue<bool>());
        var styles = result["styles"]!.AsArray();
        Assert.Equal(new[] { "mosaic", "candy", "udnie", "rain-princess", "pointilism" }, styles.Select(s => s!["id"]!.GetValue<string>()));
        Assert.Equal(new[] { "Mosaico", "Caramelo", "Abstracto", "Princesa de la lluvia", "Puntillismo" }, styles.Select(s => s!["label"]!.GetValue<string>()));
        Assert.Equal(new[] { true, true, false, false, false }, styles.Select(s => s!["available"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task Style_info_without_any_model_says_none_is_available()
    {
        PhotoStylizers.Default = null;
        var result = (await Call("look.styleInfo", new JsonObject()))["result"]!;
        Assert.False(result["available"]!.GetValue<bool>());
        Assert.All(result["styles"]!.AsArray(), s => Assert.False(s!["available"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task Style_preview_asks_the_stylizer_for_a_small_picture_and_clamps_the_side()
    {
        var fake = new FakeStylizer();
        PhotoStylizers.Default = fake;
        var reply = await Call("look.stylePreview", new JsonObject { ["source"] = Photo(), ["style"] = "candy" });
        Assert.Equal("candy", reply["result"]!["style"]!.GetValue<string>());
        Assert.EndsWith("candy.jpg", reply["result"]!["path"]!.GetValue<string>());
        await Call("look.stylePreview", new JsonObject { ["source"] = Photo(), ["style"] = "mosaic", ["side"] = 99999 });
        Assert.Equal(new[] { ("candy", 256), ("mosaic", 768) }, fake.Previews);
    }

    [Fact]
    public async Task Style_preview_rejects_missing_files_unknown_styles_and_missing_models()
    {
        PhotoStylizers.Default = new FakeStylizer();
        var missing = await Call("look.stylePreview", new JsonObject { ["source"] = "/nope.jpg", ["style"] = "candy" });
        Assert.Equal(-32602, missing["error"]!["code"]!.GetValue<int>());
        var unknown = await Call("look.stylePreview", new JsonObject { ["source"] = Photo(), ["style"] = "cubism" });
        Assert.Equal(-32602, unknown["error"]!["code"]!.GetValue<int>());
        var noModel = await Call("look.stylePreview", new JsonObject { ["source"] = Photo(), ["style"] = "udnie" });
        Assert.Equal(-32000, noModel["error"]!["code"]!.GetValue<int>());
    }
}
