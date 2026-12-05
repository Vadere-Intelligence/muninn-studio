using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Methods added by the leftover rows: file formats of the export, tone presets of the equaliser and the Whisper device report.</summary>
public sealed class LeftoversMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-leftovers-tests-" + Guid.NewGuid().ToString("N"));

    public LeftoversMethodsTests()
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

    [Fact]
    public async Task TheExportListsEveryFormatAndWhetherThisComputerCanMakeIt()
    {
        var reply = await Call("export.formats", new JsonObject());
        var formats = reply["result"]!["formats"]!.AsArray();
        Assert.Equal(10, formats.Count);
        Assert.Equal(new[] { "mp4", "mkv", "mov" }, formats.Take(3).Select(f => f!["id"]!.GetValue<string>()).ToArray());
        Assert.All(formats.Take(3), f => Assert.True(f!["available"]!.GetValue<bool>()));
        Assert.Equal(".mpg", formats.Single(f => f!["id"]!.GetValue<string>() == "mpeg2")!["extension"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnUnknownFormatIsRefusedBeforeAnythingIsRendered()
    {
        var project = new Project { Name = "Prueba" };
        var reply = await Call("render.start", new JsonObject { ["project"] = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options)), ["out"] = Path.Combine(_dir, "x.flv"), ["format"] = "flv" });
        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        Assert.Contains("flv", reply["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolsReportTonePresetsWithTheirCurveAndTheWhisperDevice()
    {
        var reply = await Call("audio.tools", new JsonObject());
        var presets = reply["result"]!["presets"]!.AsArray();
        var radio = presets.Single(p => p!["id"]!.GetValue<string>() == "radio")!;
        Assert.Equal("Radio", radio["label"]!.GetValue<string>());
        Assert.True(radio["eq"]!["lowGain"]!.GetValue<double>() < 0);
        Assert.Null(presets.Single(p => p!["id"]!.GetValue<string>() == "voice-clear")!["eq"]);
        Assert.NotNull(reply["result"]!["subtitles"]!["gpu"]);
    }
}
