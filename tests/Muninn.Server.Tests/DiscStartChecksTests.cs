using System.Text.Json.Nodes;
using Muninn.Core.Processing;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary><c>disc.start</c> checks its target before hours of work, and a disk that is too small is named (review 02 I-9, review 03 #15).</summary>
[Collection("Language")]
public sealed class DiscStartChecksTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-disc-checks-" + Guid.NewGuid().ToString("N"));

    public DiscStartChecksTests()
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
        foreach (var dir in Directory.Exists(_dir) ? Directory.GetDirectories(_dir) : Array.Empty<string>())
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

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

    [UnixFact(Needs.Modes)]
    public async Task AReadOnlyTargetFolderIsRefusedBeforeAnythingStarts()
    {
        var locked = Directory.CreateDirectory(Path.Combine(_dir, "locked")).FullName;
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var project = new JsonObject { ["name"] = "Verano", ["films"] = new JsonArray(new JsonObject { ["id"] = "f1", ["name"] = "Uno" }) };
        var reply = await Call("disc.start", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = project }), ["out"] = Path.Combine(locked, "disc.iso"), ["format"] = "dvd" });
        Assert.Equal(ErrorCatalog.CannotWrite, reply["error"]!["data"]!["code"]!.GetValue<string>());
    }

    /// <summary>A file that is not a font stands for a computer without one. The preview blamed the photos of the film, and making the disc a missing file.</summary>
    [Fact]
    public async Task WithoutAFontForTheMenusThePhotosAreNotBlamed()
    {
        var photo = Path.Combine(_dir, "a.png");
        using (var picture = new SkiaSharp.SKBitmap(320, 180))
        using (var data = picture.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
        {
            File.WriteAllBytes(photo, data.ToArray());
        }

        var font = Path.Combine(_dir, "broken.ttf");
        File.WriteAllText(font, "not a font");
        var clip = new JsonObject { ["id"] = "c001", ["kind"] = "photo", ["source"] = photo, ["sourceWidth"] = 320, ["sourceHeight"] = 180, ["duration"] = 4 };
        var film = new JsonObject { ["id"] = "f1", ["name"] = "Uno", ["tracks"] = new JsonObject { ["visual"] = new JsonArray(clip) } };
        var before = Environment.GetEnvironmentVariable("MUNINN_FONT");
        Environment.SetEnvironmentVariable("MUNINN_FONT", font);
        try
        {
            var reply = await Call("disc.menuPreview", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = new JsonObject { ["name"] = "Verano", ["films"] = new JsonArray(film) } }) });

            Assert.Contains("MUNINN_FONT", reply["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.NotEqual(ErrorCatalog.MissingFile, reply["error"]!["data"]!["code"]!.GetValue<string>());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_FONT", before);
        }
    }

    [Fact]
    public void ADiskThatIsTooSmallIsNamedWithTheSpaceMissing()
    {
        var error = ErrorCatalog.Translate(new NotEnoughSpaceException("/media/usb", 30L << 30, 10L << 30));
        var data = Assert.IsType<ErrorData>(error.Data);
        Assert.Equal(ErrorCatalog.DiskFull, data.Code);
        Assert.Equal("/media/usb", data.File);
        Assert.Contains("/media/usb", error.Message, StringComparison.Ordinal);
        Assert.True(data.Localized);
    }
}
