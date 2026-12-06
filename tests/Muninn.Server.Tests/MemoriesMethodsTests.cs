using System.Text.Json.Nodes;
using Muninn.Core.Library;

namespace Muninn.Server.Tests;

/// <summary><c>memories.*</c> through the JSON-RPC dispatcher, on a library file of its own.</summary>
[Collection("Language")]
public sealed class MemoriesMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-memories-methods-" + Guid.NewGuid().ToString("N"));
    private readonly string _libraryFile;

    public MemoriesMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _libraryFile = Path.Combine(_dir, "data", "library.db");
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache"), _libraryFile).Register(_rpc);
    }

    public void Dispose()
    {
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

    private static long At(int y, int m, int d, int h = 12) => new DateTimeOffset(y, m, d, h, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>80 photos at home over two years and a thirty-photo trip to Lisbon, written straight into the library file.</summary>
    private string Seed()
    {
        var folder = Path.Combine(_dir, "photos");
        Directory.CreateDirectory(folder);
        var plan = new List<(string Name, long Taken, double Lat, double Lon, string Place, string Country)>();
        for (var i = 0; i < 80; i++)
        {
            plan.Add(($"home{i:D3}.jpg", new DateTimeOffset(new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc).AddDays(i * 9)).ToUnixTimeSeconds(), 43.36, -5.84, "Oviedo, Asturias, Spain", "Spain"));
        }

        for (var i = 0; i < 30; i++)
        {
            plan.Add(($"lisbon{i:D3}.jpg", At(2025, 5, 10 + (i / 6), 9 + ((i % 6) * 2)), 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal"));
        }

        foreach (var p in plan)
        {
            File.WriteAllText(Path.Combine(folder, p.Name), "pixels of " + p.Name);
        }

        using var store = new LibraryStore(_libraryFile);
        store.ScanFolder(store.AddFolder(folder));
        var pending = store.PendingMetadata(1000).OrderBy(x => x.Path, StringComparer.Ordinal).ToList();
        var byName = plan.ToDictionary(p => p.Name);
        store.SetMetadata(pending.Select(x =>
        {
            var p = byName[Path.GetFileName(x.Path)];
            return new LibraryStore.Metadata(x.Id, p.Taken, "exif", 100, 80, 0, p.Lat, p.Lon, p.Place, p.Country);
        }));
        return folder;
    }

    [Fact]
    public async Task AMachineWithoutALibraryHasNoSuggestionsAndNoDatabaseFile()
    {
        var list = Ok(await Call("memories.list"));
        Assert.Empty(list["items"]!.AsArray());
        Assert.False(File.Exists(_libraryFile), "reading must not create the database");
    }

    [Fact]
    public async Task TheListHasATitleDatesCountsCoverThumbnailsThemeAndReason()
    {
        Seed();
        var items = Ok(await Call("memories.list"))["items"]!.AsArray();
        var trip = Assert.Single(items, i => i!["kind"]!.GetValue<string>() == "trip")!;
        Assert.Equal("Viaje a Lisboa · mayo 2025", trip["title"]!.GetValue<string>());
        Assert.Equal("2025-05-10", trip["from"]!.GetValue<string>());
        Assert.Equal("2025-05-14", trip["to"]!.GetValue<string>());
        Assert.Equal(30, trip["photos"]!.GetValue<int>());
        Assert.Equal(0, trip["videos"]!.GetValue<int>());
        Assert.Equal("viaje", trip["theme"]!.GetValue<string>());
        Assert.Equal("trip:2025-05-10..2025-05-14", trip["key"]!.GetValue<string>());
        Assert.Contains("km", trip["reason"]!.GetValue<string>());
        Assert.EndsWith(".jpg", trip["cover"]!["path"]!.GetValue<string>());
        Assert.InRange(trip["thumbs"]!.AsArray().Count, 3, 4);
        Assert.True(items.Count <= 8);
    }

    [Fact]
    public async Task DismissingHidesItForGoodAndTheListComesBackWithoutIt()
    {
        Seed();
        var key = "trip:2025-05-10..2025-05-14";
        var dismissed = Ok(await Call("memories.dismiss", new JsonObject { ["key"] = key }));
        Assert.Equal(key, dismissed["dismissed"]!.GetValue<string>());
        Assert.DoesNotContain(dismissed["items"]!.AsArray(), i => i!["key"]!.GetValue<string>() == key);
        Assert.DoesNotContain(Ok(await Call("memories.list"))["items"]!.AsArray(), i => i!["key"]!.GetValue<string>() == key);

        // a rescan of the folder does not bring it back
        Ok(await Call("library.scan", new JsonObject { ["index"] = false }));
        Assert.DoesNotContain(Ok(await Call("memories.list"))["items"]!.AsArray(), i => i!["kind"]!.GetValue<string>() == "trip");
        Assert.Equal(1, new LibraryStore(_libraryFile).DismissedMemories().Count);

        var bad = await Call("memories.dismiss", new JsonObject { ["key"] = "nonsense" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task CreatingStagesTheFilmFolderLikeASelectionAndReturnsTheTheme()
    {
        Seed();
        var made = Ok(await Call("memories.create", new JsonObject { ["key"] = "trip:2025-05-10..2025-05-14" }));
        var folder = made["folder"]!.GetValue<string>();
        Assert.True(Directory.Exists(folder));
        Assert.Contains(Path.Combine("selections"), folder);
        Assert.Equal(30, made["count"]!.GetValue<int>());
        Assert.Equal(30, made["photos"]!.GetValue<int>());
        Assert.Equal("viaje", made["theme"]!.GetValue<string>());
        Assert.Equal("Viaje a Lisboa · mayo 2025", made["name"]!.GetValue<string>());
        Assert.Equal(30, Directory.GetFiles(folder).Length);
        Assert.All(Directory.GetFiles(folder), f => Assert.StartsWith("lisbon", Path.GetFileName(f)));

        // the person may choose another theme, and a second film gets a folder of its own
        var other = Ok(await Call("memories.create", new JsonObject { ["key"] = "trip:2025-05-10..2025-05-14", ["theme"] = "aventura" }));
        Assert.Equal("aventura", other["theme"]!.GetValue<string>());
        Assert.NotEqual(folder, other["folder"]!.GetValue<string>());
    }

    [Fact]
    public async Task ASuggestionThatIsGoneOrNoKeyAreRefused()
    {
        Seed();
        var gone = await Call("memories.create", new JsonObject { ["key"] = "trip:1999-01-01..1999-01-02" });
        Assert.Equal(-32602, gone["error"]!["code"]!.GetValue<int>());
        var none = await Call("memories.create", new JsonObject { ["key"] = "" });
        Assert.Equal(-32602, none["error"]!["code"]!.GetValue<int>());
        var empty = await Call("memories.create", new JsonObject { ["key"] = "trip:2025-05-10..2025-05-14" });
        Assert.Null(empty["error"]);
    }

    [Fact]
    public async Task TheMethodsAreListedByServerInfo()
    {
        var info = Ok(await Call("server.info"));
        var methods = info["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        Assert.Contains("memories.list", methods);
        Assert.Contains("memories.dismiss", methods);
        Assert.Contains("memories.create", methods);
    }
}
