using Muninn.Core.Library;

namespace Muninn.Core.Tests;

/// <summary>What the library remembers about devices and their clocks: the corrected capture time reaches the order, the filters and «Recuerdos».</summary>
public sealed class LibraryDeviceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-device-lib-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;
    private readonly List<(long Id, string Name)> _items = new();

    private static long At(int y, int m, int d, int h = 12, int min = 0) => new DateTimeOffset(y, m, d, h, min, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    public LibraryDeviceTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "photos"));
        _store = new LibraryStore(Path.Combine(_dir, "library.db"));
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    /// <summary>Photos <c>a0..</c> by Ana's phone and <c>b0..</c> by Ben's, whose clock is two hours behind: on the same day, shot in the same order.</summary>
    private void Seed()
    {
        var folder = Path.Combine(_dir, "photos");
        var plan = new List<(string Name, long Taken, string Device)>();
        for (var i = 0; i < 4; i++)
        {
            plan.Add(($"a{i}.jpg", At(2026, 7, 14, 9 + i * 2), "ana"));
            plan.Add(($"b{i}.jpg", At(2026, 7, 14, 7 + i * 2, 1), "ben"));
        }

        foreach (var p in plan)
        {
            File.WriteAllText(Path.Combine(folder, p.Name), "pixels of " + p.Name);
        }

        _store.ScanFolder(_store.AddFolder(folder));
        var pending = _store.PendingMetadata(100);
        var byName = plan.ToDictionary(p => p.Name);
        _store.SetMetadata(pending.Select(x =>
        {
            var p = byName[Path.GetFileName(x.Path)];
            return new LibraryStore.Metadata(x.Id, p.Taken, "exif", 100, 80, 0, 43.36, -5.84, null, null, null, false, p.Device, p.Device == "ana" ? "Ana's phone" : "Ben's phone");
        }));
        foreach (var x in pending)
        {
            _items.Add((x.Id, Path.GetFileName(x.Path)));
        }
    }

    private long Id(string name) => _items.Single(i => i.Name == name).Id;

    private List<string> Order() => _store.Query(new LibraryFilter { Sort = "date-asc" }).Select(r => Path.GetFileName(r.Path)).ToList();

    [Fact]
    public void TheDeviceAndItsNameAreRememberedWithTheMetadata()
    {
        Seed();
        var items = _store.DeviceItems(_items.Select(i => i.Id), embeddings: false);
        Assert.Equal(4, items.Count(i => i.Device == "ana"));
        Assert.Equal(4, items.Count(i => i.Device == "ben"));
        Assert.Equal("Ben's phone", _store.DeviceNames()["ben"]);
    }

    [Fact]
    public void WithoutAClockTheOrderIsTheFilesOrder()
    {
        Seed();
        Assert.Equal(new[] { "b0.jpg", "a0.jpg", "b1.jpg", "a1.jpg" }, Order().Take(4));
    }

    [Fact]
    public void WhatAClockWouldDoIsToldBeforeAndIsWhatItDoes()
    {
        Seed();
        long[] Dates() => _store.Query(new LibraryFilter { Sort = "date-asc" }).Where(r => Path.GetFileName(r.Path).StartsWith('b')).Select(r => r.TakenAt!.Value).ToArray();
        var before = Dates();
        // one that ran a minute a day fast, counted from ten days before, for three of the four photos
        var clock = new DeviceClockRow("ben", "Ben", At(2026, 7, 14, 0), before[2], 7200, 60, At(2026, 7, 4, 9), false, "manual");

        var told = _store.PreviewDeviceClock("ben", clock)!;
        Assert.Equal(before, Dates());
        _store.SetDeviceClocks(new[] { clock });
        var after = Dates();

        Assert.Equal((3, before[0], before[2]), (told.Items, told.FirstBefore, told.LastBefore));
        var changed = after.Except(before).ToList();
        Assert.Equal((changed.Min(), changed.Max()), (told.FirstAfter, told.LastAfter));
        Assert.Null(_store.PreviewDeviceClock("ben", clock));

        // and back
        var back = _store.PreviewDeviceClock("ben", null)!;
        Assert.Equal((3, told.FirstAfter, told.FirstBefore), (back.Items, back.FirstBefore, back.FirstAfter));
        _store.ClearDeviceClocks(new[] { "ben" });
        Assert.Equal(before, Dates());
    }

    [Fact]
    public void AClockMovesThePhotosOfThatDeviceOnlyAndOnlyInItsStretchOfTime()
    {
        Seed();
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 7200, 0, 0, false, "auto") });
        // b is now one minute after the matching photo of a, in the same order
        Assert.Equal(new[] { "a0.jpg", "b0.jpg", "a1.jpg", "b1.jpg" }, Order().Take(4));
        var rows = _store.Query(new LibraryFilter { Sort = "date-asc" });
        Assert.Equal(At(2026, 7, 14, 7, 1) + 7200, rows.Single(r => r.Path.EndsWith("b0.jpg")).TakenAt);
        // the raw time the file has is still there
        Assert.Equal(At(2026, 7, 14, 7, 1), _store.DeviceItems(new[] { Id("b0.jpg") }, false).Single().Taken);

        // outside the stretch nothing moves
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 8, 1), At(2026, 8, 2), 99999, 0, 0, false, "auto") });
        Assert.Equal(At(2026, 7, 14, 7, 1) + 7200, _store.Query(new LibraryFilter { Sort = "date-asc" }).Single(r => r.Path.EndsWith("b0.jpg")).TakenAt);
    }

    [Fact]
    public void TheDayFiltersUseTheCorrectedTime()
    {
        Seed();
        // two hours behind and late in the evening: after the correction the last photo of ben falls on the next day
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 18 * 3600, 0, 0, false, "manual") });
        var on15 = _store.Query(new LibraryFilter { From = "2026-07-15", To = "2026-07-15" });
        Assert.Contains(on15, r => r.Path.EndsWith("b3.jpg"));
        Assert.DoesNotContain(on15, r => r.Path.EndsWith("a0.jpg"));
    }

    [Fact]
    public void ADriftIsAppliedByTheTimeSinceItsAnchor()
    {
        Seed();
        var anchor = At(2026, 7, 14, 7, 1);
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 0, 86400, anchor, false, "auto") });
        // a day of drift per day: after 6 hours it has added a quarter of a day
        var b3 = _store.Query(new LibraryFilter { Sort = "date-asc" }).Single(r => r.Path.EndsWith("b3.jpg"));
        Assert.Equal(At(2026, 7, 14, 13, 1) + 6 * 3600, b3.TakenAt);
    }

    [Fact]
    public void ResettingGivesTheFilesTimesBack()
    {
        Seed();
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 3600, 0, 0, false, "auto") });
        Assert.Single(_store.DeviceClocks());
        _store.ClearDeviceClocks(new[] { "ben" });
        Assert.Empty(_store.DeviceClocks());
        Assert.Equal(new[] { "b0.jpg", "a0.jpg", "b1.jpg", "a1.jpg" }, Order().Take(4));
    }

    [Fact]
    public void AClockOfZeroIsKeptAsAMarkAndMovesNothing()
    {
        Seed();
        var row = new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 3600, 0, 0, false, "auto");
        _store.SetDeviceClocks(new[] { row });
        _store.SetDeviceClocks(new[] { row with { OffsetSeconds = 0, Origin = "none" } });
        var kept = Assert.Single(_store.DeviceClocks());
        Assert.Equal("none", kept.Origin);
        Assert.Equal(new[] { "b0.jpg", "a0.jpg", "b1.jpg", "a1.jpg" }, Order().Take(4));
    }

    [Fact]
    public void TheMemoriesAndTheirCacheSeeTheCorrectedTimes()
    {
        Seed();
        var before = _store.Revision();
        var item = _store.MemoryItems().Single(i => i.Id == Id("b0.jpg"));
        Assert.Equal(At(2026, 7, 14, 7, 1), item.TakenAt);
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 7200, 0, 0, false, "auto") });
        Assert.NotEqual(before, _store.Revision());
        Assert.Equal(At(2026, 7, 14, 9, 1), _store.MemoryItems().Single(i => i.Id == Id("b0.jpg")).TakenAt);
    }

    [Fact]
    public void TheClocksOfASelectionAreTheOnesThatCoverItsPhotos()
    {
        Seed();
        _store.SetDeviceClocks(new[]
        {
            new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 7200, 0, 0, false, "auto"),
            new DeviceClockRow("ben", "Ben's phone", At(2026, 9, 1), At(2026, 9, 5), 60, 0, 0, false, "auto"),
        });
        var used = _store.ClocksFor(_items.Select(i => i.Id));
        var one = Assert.Single(used);
        Assert.Equal(7200, one.OffsetSeconds);
    }

    [Fact]
    public void ASelectionAcrossTwoStretchesCarriesBothClocksOfTheDevice()
    {
        Seed();
        // Ben's clock was two hours off in the morning and right in the afternoon: the film needs both, not the one that covers most photos
        _store.SetDeviceClocks(new[]
        {
            new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 14, 0), At(2026, 7, 14, 10), 7200, 0, 0, false, "auto"),
            new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 14, 10, 30), At(2026, 7, 14, 23), 0, 0, 0, false, "manual"),
        });
        var used = _store.ClocksFor(_items.Select(i => i.Id));
        Assert.Equal(2, used.Count);
        Assert.Equal(new long[] { 7200, 0 }, used.OrderBy(c => c.From).Select(c => c.OffsetSeconds));
    }

    [Fact]
    public void TheAutomaticPathNeverReplacesAClockThePersonTyped()
    {
        Seed();
        var manual = new DeviceClockRow("ben", "Ben's phone", At(2026, 7, 13), At(2026, 7, 15), 7200, 0, 0, false, "manual");
        _store.SetDeviceClocks(new[] { manual });
        // a later automatic estimate over a wider stretch overlaps it: it is left out and the typed clock stays
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 1, 1), At(2026, 12, 31), 60, 0, 0, false, "auto") }, keepManual: true);
        var kept = Assert.Single(_store.DeviceClocks());
        Assert.Equal(("manual", 7200L), (kept.Origin, kept.OffsetSeconds));
        // an automatic estimate that does not touch it is stored
        _store.SetDeviceClocks(new[] { new DeviceClockRow("ben", "Ben's phone", At(2026, 9, 1), At(2026, 9, 2), 60, 0, 0, false, "auto") }, keepManual: true);
        Assert.Equal(2, _store.DeviceClocks().Count);
        // the person, in the dialog, still replaces it
        _store.SetDeviceClocks(new[] { manual with { OffsetSeconds = 3600 } });
        Assert.Contains(_store.DeviceClocks(), c => c.Origin == "manual" && c.OffsetSeconds == 3600);
    }

    [Fact]
    public void AnOldLibraryFileGainsTheDeviceColumnsWithoutLosingAnything()
    {
        var file = Path.Combine(_dir, "v4.db");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE folders(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, added_at INTEGER NOT NULL, scanned_at INTEGER);
                CREATE TABLE items(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, folder_id INTEGER REFERENCES folders(id) ON DELETE CASCADE,
                  kind TEXT NOT NULL, size INTEGER NOT NULL, mtime INTEGER NOT NULL, added_at INTEGER NOT NULL,
                  taken_at INTEGER, taken_source TEXT, width INTEGER NOT NULL DEFAULT 0, height INTEGER NOT NULL DEFAULT 0, duration REAL NOT NULL DEFAULT 0,
                  lat REAL, lon REAL, place TEXT, place_norm TEXT, country TEXT,
                  rating INTEGER NOT NULL DEFAULT 0, hash TEXT, meta INTEGER NOT NULL DEFAULT 0, ai INTEGER NOT NULL DEFAULT 0,
                  embedding BLOB, missing INTEGER NOT NULL DEFAULT 0, description TEXT, takeout INTEGER NOT NULL DEFAULT 0, motion INTEGER NOT NULL DEFAULT 0, aesthetic REAL);
                INSERT INTO items(path, kind, size, mtime, added_at, taken_at) VALUES('/a.jpg', 'photo', 1, 1, 1, 1700000000);
                PRAGMA user_version = 4;
                """;
            cmd.ExecuteNonQuery();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var store = new LibraryStore(file);
        var item = Assert.Single(store.DeviceItems(new long[] { 1 }, false));
        Assert.Null(item.Device);
        Assert.Equal(1700000000, item.Taken);
        store.SetDevices(new[] { (1L, "ana", "Ana's phone") });
        Assert.Equal("ana", Assert.Single(store.DeviceItems(new long[] { 1 }, false)).Device);
    }
}
