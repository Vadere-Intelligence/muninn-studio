using System.Text.Json.Nodes;
using Muninn.Core.Library;
using Muninn.Core.Media;

namespace Muninn.Server.Tests;

/// <summary><c>devices.*</c> through the JSON-RPC dispatcher: a trip of two phones written straight into a library file with synthetic embeddings.</summary>
[Collection("Language")]
public sealed class DevicesMethodsTests : IDisposable
{
    private const int Dim = 64;
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-devices-methods-" + Guid.NewGuid().ToString("N"));
    private readonly string _libraryFile;
    private static readonly long Start = new DateTimeOffset(2026, 7, 14, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    public DevicesMethodsTests()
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

    /// <summary>The name of the folder a file sits in, whatever the separator of the platform (the server returns native paths).</summary>
    private static string FolderName(string path)
    {
        return Path.GetFileName(Path.GetDirectoryName(path)) ?? "";
    }

    private static JsonNode Ok(JsonObject reply)
    {
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }

    private static float[] Scene(int seed, Random? noise = null)
    {
        var rng = new Random(seed);
        var v = new float[Dim];
        for (var i = 0; i < Dim; i++)
        {
            v[i] = (float)(rng.NextDouble() * 2 - 1) + (noise is null ? 0 : (float)((noise.NextDouble() - 0.5) * 0.1));
        }

        return v;
    }

    /// <summary>
    /// Twenty scenes shot by Ana (right clock) and Ben (clock <paramref name="behind"/> seconds behind), in two folders; Ben also took six photos nobody else saw.
    /// Scene 0 and 1 are shot by both at almost the same second. With <paramref name="devices"/> false the library does not know the device of anything yet.
    /// </summary>
    private List<long> Seed(long behind = 7200, bool devices = false, long soloLater = 0)
    {
        var plan = new List<(string Folder, string Name, long Taken, int Scene)>();
        var noise = new Random(5);
        for (var k = 0; k < 20; k++)
        {
            var truth = Start + k * 1800;
            plan.Add(("ana", $"ana{k:D2}.jpg", truth, k));
            plan.Add(("ben", $"ben{k:D2}.jpg", truth + noise.Next(-25, 25) - behind, k));
        }

        for (var k = 0; k < 6; k++)
        {
            plan.Add(("ben", $"solo{k}.jpg", Start + 40_000 + soloLater + k * 600 - behind, 500 + k));
        }

        foreach (var p in plan)
        {
            Directory.CreateDirectory(Path.Combine(_dir, "photos", p.Folder));
            File.WriteAllText(Path.Combine(_dir, "photos", p.Folder, p.Name), "pixels of " + p.Name);
        }

        using var store = new LibraryStore(_libraryFile);
        store.ScanFolder(store.AddFolder(Path.Combine(_dir, "photos")));
        var pending = store.PendingMetadata(1000).OrderBy(x => x.Path, StringComparer.Ordinal).ToList();
        var byName = plan.ToDictionary(p => p.Name);
        store.SetMetadata(pending.Select(x =>
        {
            var p = byName[Path.GetFileName(x.Path)];
            return new LibraryStore.Metadata(x.Id, p.Taken, "exif", 100, 80, 0, 43.36, -5.84, null, null, null, false, devices ? p.Folder : null, devices ? p.Folder + "'s phone" : null);
        }));
        var random = new Random(9);
        foreach (var x in pending)
        {
            var p = byName[Path.GetFileName(x.Path)];
            store.SetAnalysis(x.Id, "h" + x.Id, Scene(p.Scene, random), Array.Empty<FaceInput>());
        }

        return pending.Select(x => x.Id).ToList();
    }

    private static JsonArray Ids(IEnumerable<long> ids) => new(ids.Select(i => JsonValue.Create(i)).ToArray<JsonNode?>());

    [Fact]
    public async Task TheDevicesOfASelectionAreFoundEvenInALibraryThatDidNotRecordThem()
    {
        var ids = Seed();
        var r = Ok(await Call("devices.list", new JsonObject { ["ids"] = Ids(ids) }));
        Assert.True(r["multi"]!.GetValue<bool>());
        var devices = r["devices"]!.AsArray();
        Assert.Equal(2, devices.Count);
        // folders stand in for the devices (no EXIF in the fake files): Ben has the most photos
        Assert.Equal("ben", devices[0]!["name"]!.GetValue<string>());
        Assert.Equal(26, devices[0]!["items"]!.GetValue<int>());
        Assert.Equal(20, devices[1]!["items"]!.GetValue<int>());
        Assert.Null(devices[0]!["clock"]);
    }

    [Fact]
    public async Task OneDeviceIsNotAMultiDeviceSelection()
    {
        Seed();
        var all = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject() }));
        var ana = all["items"]!.AsArray().Where(i => FolderName(i!["path"]!.GetValue<string>()) == "ana").Select(i => i!["id"]!.GetValue<long>());
        var r = Ok(await Call("devices.list", new JsonObject { ["ids"] = Ids(ana) }));
        Assert.False(r["multi"]!.GetValue<bool>());
        Assert.Single(r["devices"]!.AsArray());
    }

    [Fact]
    public async Task AlignFindsTheTwoHoursWithTheEvidenceAndTheGroups()
    {
        var ids = Seed(7200, devices: true);
        var r = Ok(await Call("devices.align", new JsonObject { ["ids"] = Ids(ids) }));
        Assert.Equal(46, r["embedded"]!.GetValue<int>());
        // Ben has more photos, so Ben is the reference and Ana is two hours ahead of him
        Assert.Equal("ben", r["reference"]!.GetValue<string>());
        var ana = r["devices"]!.AsArray().Single(d => d!["key"]!.GetValue<string>() == "ana")!;
        Assert.Equal("aligned", ana["status"]!.GetValue<string>());
        Assert.Equal(-7200, ana["offsetSeconds"]!.GetValue<long>());
        Assert.True(ana["snapped"]!.GetValue<bool>());
        Assert.True(ana["confidence"]!.GetValue<double>() > 0.8);
        var evidence = ana["evidence"]!.AsArray();
        Assert.InRange(evidence.Count, 3, 6);
        Assert.All(evidence, e =>
        {
            Assert.Equal("ben", FolderName(e!["referencePath"]!.GetValue<string>()));
            Assert.Equal("ana", FolderName(e["otherPath"]!.GetValue<string>()));
            Assert.InRange(e["deltaSeconds"]!.GetValue<long>(), -7300, -7100);
        });
        // with the clocks put right every scene was shot twice: twenty groups of two devices, the best of each kept
        var groups = r["groups"]!.AsArray();
        Assert.Equal(20, groups.Count);
        Assert.All(groups, g => Assert.Equal(2, g!["members"]!.AsArray().Count));
        Assert.All(groups, g => Assert.Single(g!["members"]!.AsArray(), m => m!["kept"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task AChosenReferenceIsHonoured()
    {
        var ids = Seed(7200, devices: true);
        var r = Ok(await Call("devices.align", new JsonObject { ["ids"] = Ids(ids), ["reference"] = "ana" }));
        Assert.Equal("ana", r["reference"]!.GetValue<string>());
        Assert.Equal(7200, r["devices"]!.AsArray().Single(d => d!["key"]!.GetValue<string>() == "ben")!["offsetSeconds"]!.GetValue<long>());
    }

    [Fact]
    public async Task GroupsFollowTheOffsetsThePersonEdits()
    {
        var ids = Seed(7200, devices: true);
        var wrong = Ok(await Call("devices.groups", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = 0 }) }));
        Assert.Empty(wrong["groups"]!.AsArray());
        var right = Ok(await Call("devices.groups", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = 7200 }) }));
        Assert.Equal(20, right["groups"]!.AsArray().Count);
    }

    [Fact]
    public async Task ApplyingStoresTheClockAndTheLibraryOrdersByTheCorrectedTime()
    {
        var ids = Seed(7200, devices: true);
        string First(JsonNode reply) => Path.GetFileName(reply["items"]!.AsArray()[0]!["path"]!.GetValue<string>());
        var before = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["sort"] = "date-asc" } }));
        Assert.StartsWith("ben", First(before));
        var applied = Ok(await Call("devices.apply", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = 7200, ["origin"] = "manual" }) }));
        Assert.Equal(1, applied["stored"]!.GetValue<int>());
        var ben = applied["devices"]!.AsArray().Single(d => d!["key"]!.GetValue<string>() == "ben")!;
        Assert.Equal(7200, ben["clock"]!["offsetSeconds"]!.GetValue<long>());
        Assert.Equal("manual", ben["clock"]!["origin"]!.GetValue<string>());
        var after = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["sort"] = "date-asc" } }));
        Assert.Matches("^(ana|ben)(00|01)", First(after));
        // the date shown for Ben's first photo is the corrected one
        var benFirst = after["items"]!.AsArray().First(i => i!["path"]!.GetValue<string>().EndsWith("ben00.jpg"))!;
        Assert.InRange(benFirst["takenAt"]!.GetValue<long>(), Start - 100, Start + 100);

        var reset = Ok(await Call("devices.reset"));
        Assert.Equal(1, reset["cleared"]!.GetValue<int>());
        Assert.StartsWith("ben", First(Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject { ["sort"] = "date-asc" } }))));
    }

    [Fact]
    public async Task StagingAFilmFromTwoPhonesCarriesTheirClocksAndOnePhoneCarriesNone()
    {
        var ids = Seed(7200, devices: true);
        Ok(await Call("devices.apply", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = 7200 }) }));
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Two phones" }));
        var folder = staged["folder"]!.GetValue<string>();
        var clocks = DeviceClockSet.Load(folder);
        Assert.Equal(2, clocks.All.Count);
        Assert.Equal(7200, clocks.Find("ben")!.OffsetSeconds);
        Assert.Equal(0, clocks.Find("ana")!.OffsetSeconds);

        var all = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject() }));
        var ana = all["items"]!.AsArray().Where(i => FolderName(i!["path"]!.GetValue<string>()) == "ana").Select(i => i!["id"]!.GetValue<long>());
        var alone = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ana), ["name"] = "One phone" }));
        Assert.False(File.Exists(Path.Combine(alone["folder"]!.GetValue<string>(), DeviceClockSet.SidecarName)));
    }

    [Fact]
    public async Task StagingWithoutLookedAtClocksLinesTheHoursUpAndRemembersIt()
    {
        var ids = Seed(7200, devices: true);
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Auto" }));
        Assert.Equal(2, staged["devices"]!.GetValue<int>());
        Assert.True(staged["aligned"]!.GetValue<bool>());
        var clocks = DeviceClockSet.Load(staged["folder"]!.GetValue<string>());
        // Ben has most photos and is the reference: Ana is two hours ahead of him
        Assert.Equal(0, clocks.Find("ben")!.OffsetSeconds);
        Assert.Equal(-7200, clocks.Find("ana")!.OffsetSeconds);
        Assert.True(clocks.Find("ben")!.Reference);

        // the library remembers it: the notice reads «aligned» and a second film does not work it out again
        var list = Ok(await Call("devices.list", new JsonObject { ["ids"] = Ids(ids) }));
        Assert.All(list["devices"]!.AsArray(), d => Assert.NotNull(d!["clock"]));
        var again = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Auto" }));
        Assert.False(again["aligned"]!.GetValue<bool>());
        Assert.Equal(-7200, DeviceClockSet.Load(again["folder"]!.GetValue<string>()).Find("ana")!.OffsetSeconds);

        // a person who removes the corrections gets the file times back, and the next film lines them up again
        Ok(await Call("devices.reset"));
        var third = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Auto" }));
        Assert.True(third["aligned"]!.GetValue<bool>());
    }

    [Fact]
    public async Task TheSidecarNamesTheDeviceOfEveryStagedFileSoACopyKeepsItsClock()
    {
        var ids = Seed(7200, devices: true);
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Keys" }));
        var folder = staged["folder"]!.GetValue<string>();
        var clocks = DeviceClockSet.Load(folder);
        // the film looks the device up by staged file, not by the folder of the link (a copy or a hard link has lost it)
        Assert.Equal("ana", clocks.KeyOf(Path.Combine(folder, "ana00.jpg")));
        Assert.Equal("ben", clocks.KeyOf(Path.Combine(folder, "solo3.jpg")));
        Assert.Equal(ids.Count, clocks.Files.Count);
    }

    [Fact]
    public async Task StagingStoresOneClockPerTripNotForTheMonthsBetween()
    {
        // Ben's six solo photos are ten days after the shared ones: two stretches, two rows, nothing stored for the days between
        var ids = Seed(7200, devices: true, soloLater: 10 * 86400);
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Two trips" }));
        Assert.True(staged["aligned"]!.GetValue<bool>());
        using var store = new LibraryStore(_libraryFile);
        var ben = store.DeviceClocks().Where(c => c.Device == "ben").OrderBy(c => c.From).ToList();
        Assert.Equal(2, ben.Count);
        Assert.True(ben[0].To < ben[1].From - 5 * 86400);
    }

    [Fact]
    public async Task ASelectionLongerThanATripIsNotLinedUpOnItsOwn()
    {
        // a «best of the year»: Ben's solo photos are three months later. Nothing is stored; the dialog can still do it
        var ids = Seed(7200, devices: true, soloLater: 90L * 86400);
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Year" }));
        Assert.Equal(2, staged["devices"]!.GetValue<int>());
        Assert.False(staged["aligned"]!.GetValue<bool>());
        using var store = new LibraryStore(_libraryFile);
        Assert.Empty(store.DeviceClocks());
        var clocks = DeviceClockSet.Load(staged["folder"]!.GetValue<string>());
        Assert.All(clocks.All, c => Assert.True(c.IsIdentity));
    }

    [Fact]
    public async Task ACameraOnItsFactoryDateCanBeEstimatedSavedAndStaged()
    {
        // Ben's camera was never set: it says 2000-01-01 for photos taken in 2026, more than twenty-six years behind
        var behind = Start - new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var ids = Seed(behind, devices: true);
        var r = Ok(await Call("devices.align", new JsonObject { ["ids"] = Ids(ids), ["reference"] = "ana" }));
        var ben = r["devices"]!.AsArray().Single(d => d!["key"]!.GetValue<string>() == "ben")!;
        Assert.Equal("aligned", ben["status"]!.GetValue<string>());
        var estimate = ben["offsetSeconds"]!.GetValue<long>();
        Assert.InRange(estimate, behind - 60, behind + 60);

        // what the dialog sends back is exactly what the server estimated: it is stored, not refused
        var applied = Ok(await Call("devices.apply", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = estimate }) }));
        Assert.Equal(1, applied["stored"]!.GetValue<int>());
        var staged = Ok(await Call("library.stage", new JsonObject { ["ids"] = Ids(ids), ["name"] = "Factory date" }));
        // the film's clocks keep it too (before, the library stored it and the film turned it into zero)
        Assert.Equal(estimate, DeviceClockSet.Load(staged["folder"]!.GetValue<string>()).Find("ben")!.OffsetSeconds);
    }

    [Fact]
    public async Task AnAbsurdClockFromTheAppIsRefused()
    {
        var ids = Seed(7200, devices: true);
        var reply = await Call("devices.apply", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = long.MaxValue / 2 }) });
        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        reply = await Call("devices.groups", new JsonObject { ["ids"] = Ids(ids), ["clocks"] = new JsonArray(new JsonObject { ["key"] = "ben", ["offsetSeconds"] = 0, ["driftSecondsPerDay"] = 1e9 }) });
        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task APhoneWithoutAnyMatchGetsNoClock()
    {
        // Ben's photos are all different scenes: nothing proves a clock
        var ids = Seed(7200, devices: true);
        using (var store = new LibraryStore(_libraryFile))
        {
            foreach (var x in store.DeviceItems(ids).Where(i => i.Device == "ben"))
            {
                store.SetAnalysis(x.Id, "z" + x.Id, Scene(9000 + (int)x.Id), Array.Empty<FaceInput>());
            }
        }

        var r = Ok(await Call("devices.align", new JsonObject { ["ids"] = Ids(ids) }));
        var statuses = r["devices"]!.AsArray().Select(d => d!["status"]!.GetValue<string>()).OrderBy(s => s).ToArray();
        Assert.Equal(new[] { "none", "reference" }, statuses);
        Assert.Empty(r["groups"]!.AsArray());
    }

    [Fact]
    public async Task TheMethodsAreListedByServerInfoAndAnEmptyScopeIsRefused()
    {
        Seed();
        var info = Ok(await Call("server.info"));
        var methods = info["methods"]!.AsArray().Select(m => m!.GetValue<string>()).ToList();
        foreach (var m in new[] { "devices.list", "devices.align", "devices.groups", "devices.apply", "devices.reset" })
        {
            Assert.Contains(m, methods);
        }

        Assert.Equal(-32602, (await Call("devices.align", new JsonObject()))["error"]!["code"]!.GetValue<int>());
    }
}
