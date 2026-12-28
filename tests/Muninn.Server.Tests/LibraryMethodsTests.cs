using System.Text.Json.Nodes;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary><c>library.*</c>, <c>import.*</c> and <c>scan.*</c> through the JSON-RPC dispatcher, on a library file of their own.</summary>
public sealed class LibraryMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-library-methods-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldDest = Environment.GetEnvironmentVariable("MUNINN_IMPORT_DEST") ?? string.Empty;
    private readonly string _oldFake = Environment.GetEnvironmentVariable("MUNINN_FAKE_CAMERA") ?? string.Empty;

    public LibraryMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("MUNINN_IMPORT_DEST", Path.Combine(_dir, "pictures"));
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache"), Path.Combine(_dir, "data", "library.db")).Register(_rpc);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_IMPORT_DEST", _oldDest.Length == 0 ? null : _oldDest);
        Environment.SetEnvironmentVariable("MUNINN_FAKE_CAMERA", _oldFake.Length == 0 ? null : _oldFake);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p = null)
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

    private static JsonNode Ok(JsonObject reply)
    {
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }

    private string Files(string folder, params string[] names)
    {
        var dir = Path.Combine(_dir, folder);
        Directory.CreateDirectory(dir);
        foreach (var n in names)
        {
            var path = Path.Combine(dir, n);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "pixels of " + n);
            File.SetLastWriteTimeUtc(path, new DateTime(2025, 6, 10, 12, 0, 0, DateTimeKind.Utc));
        }

        return dir;
    }

    [Fact]
    public async Task AnEmptyMachineGetsAnEmptyLibraryAndNoDatabaseFile()
    {
        var status = Ok(await Call("library.status"));
        Assert.False(status["exists"]!.GetValue<bool>());
        Assert.Equal(0, status["counts"]!["items"]!.GetValue<int>());
        var query = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject() }));
        Assert.Equal(0, query["total"]!.GetValue<int>());
        Ok(await Call("library.scan"));
        Assert.False(File.Exists(Path.Combine(_dir, "data", "library.db")), "reading must not create the database");
        Assert.Equal(0, Ok(await Call("library.facets"))["albums"]!.AsArray().Count);
    }

    [Fact]
    public async Task WatchedFolderScanQueryRateTagAndAlbum()
    {
        var folder = Files("fotos", "a.jpg", "b.jpg", "sub/c.jpg", "notes.txt");
        Assert.Contains("no existe", (await Call("library.addFolder", new JsonObject { ["path"] = Path.Combine(_dir, "nope") }))["error"]!["message"]!.GetValue<string>());
        var added = Ok(await Call("library.addFolder", new JsonObject { ["path"] = folder }));
        Assert.Single(added["folders"]!.AsArray());

        var scan = Ok(await Call("library.scan", new JsonObject { ["index"] = false }));
        Assert.Equal(3, scan["added"]!.GetValue<int>());
        var again = Ok(await Call("library.scan", new JsonObject { ["index"] = false }));
        Assert.Equal(0, again["added"]!.GetValue<int>());

        var status = Ok(await Call("library.status"));
        Assert.True(status["exists"]!.GetValue<bool>());
        Assert.Equal(3, status["counts"]!["items"]!.GetValue<int>());
        Assert.False(status["scan"]!["running"]!.GetValue<bool>());

        var items = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["sort"] = "name" } }))["items"]!.AsArray();
        Assert.Equal(3, items.Count);
        var first = items[0]!["id"]!.GetValue<long>();
        var second = items[1]!["id"]!.GetValue<long>();

        Assert.Equal(2, Ok(await Call("library.rate", new JsonObject { ["ids"] = new JsonArray(first, second), ["rating"] = 4 }))["updated"]!.GetValue<int>());
        Assert.NotNull((await Call("library.rate", new JsonObject { ["ids"] = new JsonArray(first), ["rating"] = 9 }))["error"]);
        Assert.Equal(2, Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["minRating"] = 4 } }))["total"]!.GetValue<int>());

        Ok(await Call("library.tag", new JsonObject { ["ids"] = new JsonArray(first), ["add"] = new JsonArray("Familia", "playa") }));
        var tagged = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["tags"] = new JsonArray("familia") } }));
        Assert.Equal(1, tagged["total"]!.GetValue<int>());
        var byText = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["text"] = "playa" } }));
        Assert.Equal(1, byText["total"]!.GetValue<int>());
        var detail = Ok(await Call("library.item", new JsonObject { ["id"] = first }))["item"]!;
        Assert.Equal(4, detail["rating"]!.GetValue<int>());
        Assert.Contains("Familia", detail["tags"]!.AsArray().Select(t => t!.GetValue<string>()));

        var album = Ok(await Call("library.albumCreate", new JsonObject { ["name"] = "Verano", ["ids"] = new JsonArray(first, second) }));
        var albumId = album["id"]!.GetValue<long>();
        Assert.Equal(2, album["albums"]![0]!["items"]!.GetValue<int>());
        Assert.Equal(2, Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["albumId"] = albumId } }))["total"]!.GetValue<int>());
        Ok(await Call("library.albumCreate", new JsonObject { ["name"] = "Buenas", ["kind"] = "smart", ["filter"] = new JsonObject { ["minRating"] = 4 } }));
        var facets = Ok(await Call("library.facets"));
        Assert.Equal(2, facets["albums"]!.AsArray().Count);
        Assert.Equal("familia", facets["tags"]![0]!["name"]!.GetValue<string>().ToLowerInvariant());
        Assert.NotNull((await Call("library.albumCreate", new JsonObject { ["name"] = " " }))["error"]);

        // a file that disappears leaves the grid at the next scan
        File.Delete(Path.Combine(folder, "a.jpg"));
        Ok(await Call("library.scan", new JsonObject { ["index"] = false }));
        Assert.Equal(2, Ok(await Call("library.status"))["counts"]!["items"]!.GetValue<int>());

        Assert.True(Ok(await Call("library.removeFolder", new JsonObject { ["path"] = folder }))["removed"]!.GetValue<bool>());
        Assert.Equal(0, Ok(await Call("library.status"))["counts"]!["items"]!.GetValue<int>());
    }

    [Fact]
    public async Task StageMakesAFolderOfLinksInCaptureOrderForANewFilm()
    {
        var folder = Files("fotos", "a.jpg", "b.jpg", "c.jpg");
        Ok(await Call("library.addFolder", new JsonObject { ["path"] = folder }));
        Ok(await Call("library.scan", new JsonObject { ["index"] = false }));
        var items = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["sort"] = "name" } }))["items"]!.AsArray();
        var ids = new JsonArray(items[0]!["id"]!.GetValue<long>(), items[2]!["id"]!.GetValue<long>());
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = ids, ["name"] = "Viaje / a Lisboa" }));
        var staging = staged["folder"]!.GetValue<string>();
        Assert.Equal(2, staged["count"]!.GetValue<int>());
        Assert.Equal("Viaje - a Lisboa", Path.GetFileName(staging));
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, Directory.GetFiles(staging).Select(Path.GetFileName).OrderBy(x => x));
        if (!OperatingSystem.IsWindows())
        {
            // Windows runners may fall back to hard links or copies (no symlink right without Developer Mode)
            Assert.All(Directory.GetFiles(staging), f => Assert.NotNull(new FileInfo(f).LinkTarget));
        }

        // a second film with the same name gets its own folder: the first film's links stay as they were
        var again = Ok(await Call("library.stage", new JsonObject { ["ids"] = new JsonArray(items[1]!["id"]!.GetValue<long>()), ["name"] = "Viaje / a Lisboa" }));
        Assert.Equal(staging + " (2)", again["folder"]!.GetValue<string>());
        Assert.Equal(new[] { "b.jpg" }, Directory.GetFiles(again["folder"]!.GetValue<string>()).Select(Path.GetFileName));
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, Directory.GetFiles(staging).Select(Path.GetFileName).OrderBy(x => x));

        var albumId = Ok(await Call("library.albumCreate", new JsonObject { ["name"] = "Mi álbum", ["ids"] = ids.DeepClone() }))["id"]!.GetValue<long>();
        var fromAlbum = Ok(await Call("library.stage", new JsonObject { ["albumId"] = albumId }));
        Assert.Equal("Mi álbum", Path.GetFileName(fromAlbum["folder"]!.GetValue<string>()));
        Assert.Equal(2, fromAlbum["count"]!.GetValue<int>());
        Assert.NotNull((await Call("library.stage", new JsonObject()))["error"]);
    }

    [Fact]
    public async Task ImportFromAFakeCameraCopiesNewFilesOnceAndWatchesTheDestination()
    {
        var card = Files("card", "DCIM/100TEST/IMG_0001.JPG", "DCIM/100TEST/IMG_0002.JPG", "DCIM/100TEST/MVI_0003.MP4");
        Environment.SetEnvironmentVariable("MUNINN_FAKE_CAMERA", card);
        var devices = Ok(await Call("import.devices"));
        var device = devices["devices"]!.AsArray()[0]!;
        Assert.Equal("fake", device["id"]!.GetValue<string>());
        Assert.Equal(3, device["new"]!.GetValue<int>());
        Assert.Equal(Path.Combine(_dir, "pictures"), devices["destination"]!.GetValue<string>());
        Assert.False(devices["gphoto2"]!.GetValue<bool>());

        var done = Ok(await Call("import.start", new JsonObject { ["deviceId"] = "fake" }));
        Assert.Equal(3, done["copied"]!.GetValue<int>());
        var dest = done["destination"]!.GetValue<string>();
        Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd"), Path.GetFileName(dest));
        Assert.Equal(3, Directory.GetFiles(dest).Length);
        Assert.Contains(_lines, l => l.Contains("\"task\":\"import\"", StringComparison.Ordinal) && l.Contains("\"stage\":\"copying\"", StringComparison.Ordinal));

        var status = Ok(await Call("library.status"));
        Assert.Equal(3, status["counts"]!["items"]!.GetValue<int>());
        Assert.Equal(Path.Combine(_dir, "pictures"), status["folders"]![0]!["path"]!.GetValue<string>());

        var after = Ok(await Call("import.devices"))["devices"]!.AsArray()[0]!;
        Assert.Equal(0, after["new"]!.GetValue<int>());
        var second = Ok(await Call("import.start", new JsonObject { ["deviceId"] = "fake" }));
        Assert.Equal(0, second["copied"]!.GetValue<int>());

        File.WriteAllText(Path.Combine(card, "DCIM", "100TEST", "IMG_0004.JPG"), "a new one");
        Assert.Equal(1, Ok(await Call("import.devices"))["devices"]![0]!["new"]!.GetValue<int>());
        Assert.NotNull((await Call("import.start", new JsonObject { ["deviceId"] = "nope" }))["error"]);
    }

    [Fact]
    public async Task TheImportDestinationNeedsAFullPathAndTheEnvironmentWins()
    {
        Assert.NotNull((await Call("import.destination", new JsonObject { ["path"] = "relative/dir" }))["error"]);
        var reply = Ok(await Call("import.destination", new JsonObject { ["path"] = Path.Combine(_dir, "elsewhere") }));
        Assert.Equal(Path.Combine(_dir, "pictures"), reply["destination"]!.GetValue<string>());
        Environment.SetEnvironmentVariable("MUNINN_IMPORT_DEST", null);
        Assert.Equal(Path.Combine(_dir, "elsewhere"), Ok(await Call("import.destination"))["destination"]!.GetValue<string>());
    }

    [Fact]
    public async Task ScannerIsReportedAsNotSupportedWhenThereIsNoSane()
    {
        var devices = Ok(await Call("scan.devices"));
        var supported = devices["supported"]!.GetValue<bool>();
        if (!supported)
        {
            var failed = await Call("scan.start");
            Assert.Contains("SANE", failed["error"]!["message"]!.GetValue<string>());
        }
        else
        {
            Assert.NotNull(devices["devices"]);
        }
    }

    [Fact]
    public async Task FakeScannerScansIntoTheLibrary()
    {
        var sample = Files("sample", "page.jpg") + "/page.jpg";
        Environment.SetEnvironmentVariable("MUNINN_FAKE_SCANNER", sample);
        try
        {
            var devices = Ok(await Call("scan.devices"));
            Assert.True(devices["supported"]!.GetValue<bool>());
            Assert.Equal("Escáner de prueba", devices["devices"]![0]!["name"]!.GetValue<string>());
            var scan = Ok(await Call("scan.start"));
            Assert.EndsWith(".jpg", scan["path"]!.GetValue<string>());
            Assert.StartsWith("Escaneo ", Path.GetFileName(scan["path"]!.GetValue<string>()));
            Assert.True(File.Exists(scan["path"]!.GetValue<string>()));
            Assert.Equal(1, Ok(await Call("library.status"))["counts"]!["items"]!.GetValue<int>());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_FAKE_SCANNER", null);
        }
    }

    [Fact]
    public async Task TheMethodsAreListedByServerInfo()
    {
        var methods = Ok(await Call("server.info"))["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        foreach (var m in new[] { "library.status", "library.addFolder", "library.removeFolder", "library.scan", "library.query", "library.facets", "library.item", "library.rate", "library.tag", "library.namePerson", "library.joinPeople", "library.hidePerson", "library.albumCreate", "library.albumUpdate", "library.albumDelete", "library.stage", "import.devices", "import.start", "import.destination", "scan.devices", "scan.start" })
        {
            Assert.Contains(m, methods);
        }
    }
}
