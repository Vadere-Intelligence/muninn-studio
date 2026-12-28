using Muninn.Core.Media;
using Muninn.Core.Library;

namespace Muninn.Core.Tests;

/// <summary>The persistent library (SQLite), the camera import and the scanner parser.</summary>
public sealed class LibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-library-tests-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;

    public LibraryTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new LibraryStore(Path.Combine(_dir, "library.db"));
    }

    public void Dispose()
    {
        _store.Dispose();
        TestFiles.DeleteDirectory(_dir);
    }

    private string Photo(string folder, string name, int bytes = 100, DateTime? mtime = null)
    {
        var dir = Path.Combine(_dir, folder);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Enumerable.Range(0, bytes).Select(i => (byte)(i * 7 + name.Length)).ToArray());
        File.SetLastWriteTimeUtc(path, mtime ?? new DateTime(2025, 8, 14, 10, 0, 0, DateTimeKind.Utc));
        return path;
    }

    private long Folder(string name)
    {
        var id = _store.AddFolder(Path.Combine(_dir, name));
        _store.ScanFolder(id);
        return id;
    }

    [Fact]
    public void DefaultPathHonoursTheExplicitPathThenTheEnvironment()
    {
        Assert.Equal(Path.GetFullPath("/tmp/x/library.db"), LibraryPaths.DatabasePath("/tmp/x/library.db"));
        var old = Environment.GetEnvironmentVariable(LibraryPaths.DatabaseEnv);
        try
        {
            Environment.SetEnvironmentVariable(LibraryPaths.DatabaseEnv, "/tmp/y/lib.db");
            Assert.Equal(Path.GetFullPath("/tmp/y/lib.db"), LibraryPaths.DatabasePath());
            Environment.SetEnvironmentVariable(LibraryPaths.DatabaseEnv, null);
            Assert.EndsWith(Path.Combine("muninn", "library.db"), LibraryPaths.DatabasePath(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(LibraryPaths.DatabaseEnv, old);
        }
    }

    [Fact]
    public void ScanIsIncrementalByPathSizeAndTime()
    {
        Photo("a", "one.jpg");
        Photo("a", "two.jpg");
        var id = _store.AddFolder(Path.Combine(_dir, "a"));
        var first = _store.ScanFolder(id);
        Assert.Equal(2, first.Added);
        Assert.Equal(2, _store.Counts().Items);

        var again = _store.ScanFolder(id);
        Assert.Equal(0, again.Added);
        Assert.Equal(0, again.Changed);

        // a new file, a changed file and a missing file
        Photo("a", "three.jpg");
        Photo("a", "one.jpg", 250);
        File.Delete(Path.Combine(_dir, "a", "two.jpg"));
        var third = _store.ScanFolder(id);
        Assert.Equal(1, third.Added);
        Assert.Equal(1, third.Changed);
        Assert.Equal(1, third.Missing);
        Assert.Equal(2, _store.Counts().Items);

        // a file that comes back is found again, with its stars
        var two = Photo("a", "two.jpg");
        _store.ScanFolder(id);
        Assert.Equal(3, _store.Counts().Items);
        Assert.Contains(_store.Query(new LibraryFilter()), r => r.Path == two);
    }

    [Fact]
    public void ChangedFilesGoBackToThePendingQueue()
    {
        Photo("a", "one.jpg");
        var id = Folder("a");
        var pending = _store.PendingMetadata(10);
        Assert.Single(pending);
        _store.SetMetadata(new[] { new LibraryStore.Metadata(pending[0].Id, 1_700_000_000, "exif", 100, 80, 0, null, null, null, null) });
        Assert.Empty(_store.PendingMetadata(10));
        Photo("a", "one.jpg", 999);
        _store.ScanFolder(id);
        Assert.Single(_store.PendingMetadata(10));
    }

    [Fact]
    public void RemovingAFolderForgetsItsItemsButNotTheFiles()
    {
        var path = Photo("a", "one.jpg");
        Folder("a");
        Assert.True(_store.RemoveFolder(Path.Combine(_dir, "a")));
        Assert.Equal(0, _store.Counts().Items);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void FiltersByDatePlaceStarsTagsKindAndAlbum()
    {
        Photo("a", "beach.jpg", 100, new DateTime(2024, 8, 3, 0, 0, 0, DateTimeKind.Utc));
        Photo("a", "city.jpg", 101, new DateTime(2025, 1, 20, 0, 0, 0, DateTimeKind.Utc));
        Photo("a", "clip.mp4", 102, new DateTime(2025, 1, 21, 0, 0, 0, DateTimeKind.Utc));
        Folder("a");
        var rows = _store.Query(new LibraryFilter { Sort = "date-asc" });
        Assert.Equal(new[] { "beach.jpg", "city.jpg", "clip.mp4" }, rows.Select(r => Path.GetFileName(r.Path)));
        var beach = rows[0].Id;
        var city = rows[1].Id;
        _store.SetMetadata(new[]
        {
            new LibraryStore.Metadata(beach, new DateTimeOffset(2024, 8, 3, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, 38.7, -9.1, "Lisboa, Lisboa, Portugal", "Portugal"),
            new LibraryStore.Metadata(city, new DateTimeOffset(2025, 1, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, null, null, null, null),
        });

        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { Years = { 2024 } }).Select(r => r.Id));
        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { Place = "LISBOA" }).Select(r => r.Id));
        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { Place = "portugal" }).Select(r => r.Id));
        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { From = "2024-08-01", To = "2024-08-31" }).Select(r => r.Id));
        Assert.Equal(2, _store.Query(new LibraryFilter { Months = { 1 } }).Count);
        Assert.Single(_store.Query(new LibraryFilter { Kind = "video" }));

        _store.SetRating(new[] { beach, city }, 3);
        _store.SetRating(new[] { city }, 5);
        Assert.Equal(new[] { city }, _store.Query(new LibraryFilter { MinRating = 4 }).Select(r => r.Id));
        Assert.Equal(city, _store.Query(new LibraryFilter { Sort = "rating" })[0].Id);

        _store.ChangeTags(new[] { beach }, new[] { "Vacaciones", "  verano   2024 " }, Array.Empty<string>());
        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { Tags = { "vacaciones" } }).Select(r => r.Id));
        Assert.Contains("verano 2024", _store.Detail(beach)!.Tags);
        _store.ChangeTags(new[] { beach }, Array.Empty<string>(), new[] { "vacaciones" });
        Assert.Empty(_store.Query(new LibraryFilter { Tags = { "vacaciones" } }));
        Assert.DoesNotContain(_store.TagCounts(), t => t.Name == "Vacaciones");

        var album = _store.CreateAlbum("Favoritas", "manual", null, new[] { city });
        Assert.Equal(new[] { city }, _store.Query(new LibraryFilter { AlbumId = album }).Select(r => r.Id));
        _store.UpdateAlbum(album, "Mejores", null, new[] { beach }, new[] { city });
        Assert.Equal(new[] { beach }, _store.Query(new LibraryFilter { AlbumId = album }).Select(r => r.Id));
        Assert.Equal("Mejores", _store.Albums().Single().Name);
    }

    [Fact]
    public void SmartAlbumKeepsItsFilterAndCountsWhatItFindsNow()
    {
        Photo("a", "one.jpg");
        Photo("a", "two.jpg");
        Folder("a");
        var rows = _store.Query(new LibraryFilter());
        _store.SetRating(new[] { rows[0].Id }, 5);
        var id = _store.CreateAlbum("Cinco estrellas", "smart", new LibraryFilter { MinRating = 5, Text = "playa" }, null);
        var album = _store.Album(id)!;
        Assert.Equal("smart", album.Kind);
        Assert.Equal(5, album.Filter!.MinRating);
        Assert.Equal("playa", album.Filter.Text);
        Assert.Equal(1, album.Items);
        _store.SetRating(new[] { rows[1].Id }, 5);
        Assert.Equal(2, _store.Album(id)!.Items);
    }

    [Fact]
    public void NamingAPersonMergesWithTheSameName()
    {
        Photo("a", "one.jpg");
        Photo("a", "two.jpg");
        Folder("a");
        var rows = _store.Query(new LibraryFilter());
        var e1 = new float[] { 1, 0, 0 };
        var e2 = new float[] { 0.9f, 0.1f, 0 };
        _store.SetAnalysis(rows[0].Id, "h1", null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, e1) });
        _store.SetAnalysis(rows[1].Id, "h2", null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, e2) });
        var faces = _store.UnassignedFaces();
        var a = _store.AssignFaces(null, new[] { faces[0].Id }, e1, 1);
        var b = _store.AssignFaces(null, new[] { faces[1].Id }, e2, 1);
        Assert.Equal(2, _store.People().Count);
        _store.NamePerson(a, "Marta");
        var survivor = _store.NamePerson(b, "marta");
        Assert.Equal(a, survivor);
        var people = _store.People();
        Assert.Single(people);
        Assert.Equal(2, people[0].Items);
        Assert.Equal("Marta", people[0].Name);
        Assert.Equal(2, _store.Query(new LibraryFilter { People = { a } }).Count);
        Assert.Equal(2, _store.Centroids().Single().Count);
    }

    [Fact]
    public void WhatIsPendingCanBeThatOfOneFolder()
    {
        var one = Photo("a", "one.jpg");
        Photo("ab", "two.jpg");
        var folder = Path.GetDirectoryName(one)!;
        Folder("a");
        Folder("ab");

        Assert.Equal(2, _store.PendingMetadata(10).Count);
        Assert.Equal(one, Assert.Single(_store.PendingMetadata(10, folder)).Path);
        Assert.Equal((1, 1), _store.CountPending(folder));
        Assert.Equal((2, 2), _store.CountPending());
        Assert.Equal(new[] { 1, 1 }, _store.Folders().Select(f => f.Pending));

        _store.SetMetadata(_store.PendingMetadata(10).Select(p => new LibraryStore.Metadata(p.Id, null, null, 0, 0, 0, null, null, null, null)));

        Assert.Equal((0, 1), _store.CountPending(folder));
        Assert.Equal(one, Assert.Single(_store.PendingAi(10, folder: folder)).Path);
        Assert.Equal(new[] { 1, 1 }, _store.Folders().Select(f => f.PendingAi));
    }

    [Fact]
    public void ANameSomebodyHasIsNotGivenWhenTheTwoAreNotToBeJoined()
    {
        var gone = Photo("a", "one.jpg");
        Photo("a", "two.jpg");
        Folder("a");
        foreach (var row in _store.Query(new LibraryFilter()))
        {
            _store.SetAnalysis(row.Id, row.Path, null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, new float[] { 1, 0 }) });
        }

        var people = _store.UnassignedFaces().Select(f => (f.ItemId, Person: _store.AssignFaces(null, new[] { f.Id }, new float[] { 1, 0 }, 1))).ToList();
        var missing = people.Single(p => p.ItemId == _store.Query(new LibraryFilter()).Single(r => r.Path == gone).Id).Person;
        var other = people.Single(p => p.Person != missing).Person;
        Assert.Equal(missing, _store.NamePerson(missing, "Marta", join: false));
        File.Delete(gone);
        Folder("a");
        Assert.Single(_store.People());

        Assert.Null(_store.NamePerson(other, " marta ", join: false));

        Assert.Equal(2, _store.Centroids().Count);
        Assert.Null(_store.People().Single().Name);
    }

    [Fact]
    public void HiddenPeopleLeaveTheListButKeepTheirFaces()
    {
        Photo("a", "one.jpg");
        Folder("a");
        var item = _store.Query(new LibraryFilter())[0].Id;
        _store.SetAnalysis(item, "h", null, new[] { new FaceInput(0, 0, 0.3f, 0.3f, new float[] { 1, 0 }) });
        var person = _store.AssignFaces(null, new[] { _store.UnassignedFaces()[0].Id }, new float[] { 1, 0 }, 1);
        Assert.Single(_store.People());
        _store.HidePerson(person);
        Assert.Empty(_store.People());
        Assert.Empty(_store.UnassignedFaces());
    }

    [Fact]
    public void ImportLedgerRemembersByKeyAndByHash()
    {
        var key = CameraImport.KeyOf("IMG_0001.JPG", 1234, 1_700_000_000);
        Assert.False(_store.WasImported(key));
        var dest = Photo("dest", "IMG_0001.JPG");
        _store.MarkImported(key, "abc", dest);
        Assert.True(_store.WasImported(key));
        Assert.True(_store.WasImported("other|1|1", "abc"));
        Assert.False(_store.WasImported("other|1|1", "zzz"));
        Assert.Contains(key, _store.ImportedKeys());

        // the copy is gone (folder deleted, disk lost): the ledger no longer counts, so the next import copies it again
        File.Delete(dest);
        Assert.False(_store.WasImported(key));
        Assert.False(_store.WasImported("other|1|1", "abc"));
        Assert.DoesNotContain(key, _store.ImportedKeys());
    }

    [Fact]
    public void SettingsAreStored()
    {
        Assert.Null(_store.GetSetting("importDestination"));
        _store.SetSetting("importDestination", "/x");
        Assert.Equal("/x", _store.GetSetting("importDestination"));
        _store.SetSetting("importDestination", null);
        Assert.Null(_store.GetSetting("importDestination"));
    }

    [Fact]
    public void ReopeningTheDatabaseKeepsEverything()
    {
        Photo("a", "one.jpg");
        Folder("a");
        var item = _store.Query(new LibraryFilter())[0].Id;
        _store.SetRating(new[] { item }, 4);
        using var again = new LibraryStore(_store.Path);
        Assert.Equal(4, again.Query(new LibraryFilter())[0].Rating);
        Assert.Single(again.Folders());
    }

    // ---------- camera import ----------

    private string Card(string root, string name, params string[] files)
    {
        var mount = Path.Combine(_dir, root, name);
        foreach (var f in files)
        {
            var path = Path.Combine(mount, f);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes("data-" + f));
            File.SetLastWriteTimeUtc(path, new DateTime(2025, 5, 1, 9, 0, 0, DateTimeKind.Utc));
        }

        return mount;
    }

    [Fact]
    public void DetectsCardsCamerasAndPhonesButNotPlainDisks()
    {
        Card("media", "EOS_DIGITAL", "DCIM/100CANON/IMG_0001.JPG", "DCIM/100CANON/IMG_0002.CR2");
        Card("media", "KINGSTON", "DCIM/Camera/a.jpg");
        Card("media", "BACKUP", "documents/a.txt");
        Card("media", "CAMCORDER", "PRIVATE/AVCHD/BDMV/STREAM/00001.MTS");
        // A folder named "mtp:host=..." (how gvfs mounts a phone) cannot exist on Windows.
        var phones = !OperatingSystem.IsWindows();
        if (phones)
        {
            Card("gvfs", "mtp:host=SAMSUNG_SAMSUNG_Android_RF8N31", "Almacenamiento interno/DCIM/Camera/20250501.jpg");
        }

        var devices = CameraImport.Detect(new[] { Path.Combine(_dir, "media"), Path.Combine(_dir, "gvfs"), Path.Combine(_dir, "nothing-here") }, "");
        Assert.Equal(phones ? 4 : 3, devices.Count);
        Assert.Equal("camera", devices.Single(d => d.Name == "EOS_DIGITAL").Kind);
        Assert.Equal("card", devices.Single(d => d.Name == "KINGSTON").Kind);
        Assert.Equal("camera", devices.Single(d => d.Name == "CAMCORDER").Kind);
        if (phones)
        {
            var phone = devices.Single(d => d.Kind == "phone");
            Assert.Equal("SAMSUNG Android", phone.Name);
            Assert.EndsWith("DCIM", phone.Path);
        }
        Assert.DoesNotContain(devices, d => d.Name == "BACKUP");
    }

    [Fact]
    public void FakeCameraPretendsAFolderIsMounted()
    {
        var folder = Card("fake", "x", "a.jpg");
        var devices = CameraImport.Detect(Array.Empty<string>(), folder);
        var device = Assert.Single(devices);
        Assert.Equal("fake", device.Id);
        Assert.Equal("camera", device.Kind);
        Assert.Single(CameraImport.ListFiles(device, new HashSet<string>()));
    }

    [Fact]
    public void ImportCopiesOnlyNewFilesIntoADatedFolderAndSkipsDuplicates()
    {
        var mount = Card("media", "EOS", "DCIM/100CANON/IMG_0001.JPG", "DCIM/100CANON/IMG_0002.JPG", "DCIM/100CANON/MVI_0003.MP4", "DCIM/100CANON/notes.txt");
        var device = CameraImport.Detect(new[] { Path.Combine(_dir, "media") }, "").Single();
        Assert.Equal(Path.Combine(mount, "DCIM"), device.Path);
        var dest = Path.Combine(_dir, "pictures");
        var folder = CameraImport.DatedFolder(dest, new DateTime(2026, 12, 2));
        Assert.EndsWith(Path.Combine("pictures", "2026-12-02"), folder);

        var files = CameraImport.ListFiles(device, _store.ImportedKeys());
        Assert.Equal(3, files.Count);
        Assert.All(files, f => Assert.True(f.IsNew));
        var progress = new List<ImportProgress>();
        var result = CameraImport.Copy(files, folder, (k, h) => _store.WasImported(k, h), (f, h, d) => _store.MarkImported(f.Key, h, d), progress.Add);
        Assert.Equal(3, result.Copied);
        Assert.Equal(0, result.Failed);
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Equal(files.Sum(f => f.Size), result.Bytes);
        Assert.Equal(3, progress.Last().Done);
        Assert.Equal(new DateTime(2025, 5, 1, 9, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(folder, "IMG_0001.JPG")));
        Assert.Empty(Directory.GetFiles(folder, "*.part"));

        // the second time nothing is new
        var second = CameraImport.ListFiles(device, _store.ImportedKeys());
        Assert.All(second, f => Assert.False(f.IsNew));

        // a new shot appears, and the same photo taken off another card (other name and time, same content) is a duplicate
        Card("media", "EOS", "DCIM/100CANON/IMG_0004.JPG");
        var other = Card("media", "OTHER", "DCIM/100CANON/IMG_0099.JPG");
        File.WriteAllBytes(Path.Combine(other, "DCIM", "100CANON", "IMG_0099.JPG"), File.ReadAllBytes(Path.Combine(mount, "DCIM", "100CANON", "IMG_0001.JPG")));
        File.SetLastWriteTimeUtc(Path.Combine(other, "DCIM", "100CANON", "IMG_0099.JPG"), new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var third = CameraImport.ListFiles(device, _store.ImportedKeys()).Where(f => f.IsNew).ToList();
        Assert.Single(third);
        var again = CameraImport.Copy(third, folder, (k, h) => _store.WasImported(k, h), (f, h, d) => _store.MarkImported(f.Key, h, d));
        Assert.Equal(1, again.Copied);
        var otherDevice = CameraImport.Detect(new[] { Path.Combine(_dir, "media") }, "").Single(d => d.Name == "OTHER");
        var dupes = CameraImport.ListFiles(otherDevice, _store.ImportedKeys()).Where(f => f.IsNew).ToList();
        var dup = CameraImport.Copy(dupes, folder, (k, h) => _store.WasImported(k, h), (f, h, d) => _store.MarkImported(f.Key, h, d));
        Assert.Equal(0, dup.Copied);
        Assert.Equal(1, dup.Duplicates);
        Assert.Equal(4, Directory.GetFiles(folder).Length);
    }

    [Fact]
    public void ImportGivesAFreeNameWhenADifferentFileHasTheSameName()
    {
        var mount = Card("media", "EOS", "DCIM/100CANON/IMG_0001.JPG");
        var device = CameraImport.Detect(new[] { Path.Combine(_dir, "media") }, "").Single();
        var folder = Path.Combine(_dir, "dest");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "IMG_0001.JPG"), "something else");
        var files = CameraImport.ListFiles(device, new HashSet<string>());
        var result = CameraImport.Copy(files, folder, (k, h) => false, (f, h, d) => { });
        Assert.Equal(1, result.Copied);
        Assert.True(File.Exists(Path.Combine(folder, "IMG_0001_1.JPG")));
        Assert.Equal("something else", File.ReadAllText(Path.Combine(folder, "IMG_0001.JPG")));
        Assert.True(File.Exists(Path.Combine(mount, "DCIM", "100CANON", "IMG_0001.JPG")), "the card is never touched");
    }

    [Fact]
    public void ImportCanBeCancelled()
    {
        Card("media", "EOS", "DCIM/100CANON/a.jpg", "DCIM/100CANON/b.jpg");
        var device = CameraImport.Detect(new[] { Path.Combine(_dir, "media") }, "").Single();
        var files = CameraImport.ListFiles(device, new HashSet<string>());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => CameraImport.Copy(files, Path.Combine(_dir, "d"), (k, h) => false, (f, h, d) => { }, null, cts.Token));
    }

    [Fact]
    public void ParsesTheListOfSaneScanners()
    {
        var output = "device `epson2:net:192.168.1.5' is a Epson ET-2850 flatbed scanner\ndevice `v4l:/dev/video0' is a Noname Integrated Camera virtual device\n";
        var scanners = ScannerSupport.ParseList(output);
        Assert.Single(scanners); // the webcam SANE lists is not a scanner
        Assert.Equal("epson2:net:192.168.1.5", scanners[0].Id);
        Assert.Equal("Epson ET-2850 flatbed scanner", scanners[0].Name);
        Assert.Empty(ScannerSupport.ParseList("No scanners were identified."));
    }

    [Fact]
    public void ReimportCopiesAgainWhenTheEarlierCopyWasDeleted()
    {
        Card("media", "EOS", "DCIM/100CANON/IMG_0001.JPG", "DCIM/100CANON/IMG_0002.JPG");
        var device = CameraImport.Detect(new[] { Path.Combine(_dir, "media") }, "").Single();
        var folder = Path.Combine(_dir, "pictures", "2026-12-02");
        var first = CameraImport.Copy(CameraImport.ListFiles(device, _store.ImportedKeys()), folder, (k, h) => _store.WasImported(k, h), (f, h, d) => _store.MarkImported(f.Key, h, d));
        Assert.Equal(2, first.Copied);

        Directory.Delete(Path.Combine(_dir, "pictures"), true);
        var files = CameraImport.ListFiles(device, _store.ImportedKeys());
        Assert.All(files, f => Assert.True(f.IsNew));
        var again = CameraImport.Copy(files, folder, (k, h) => _store.WasImported(k, h), (f, h, d) => _store.MarkImported(f.Key, h, d));
        Assert.Equal(2, again.Copied);
        Assert.Equal(0, again.Skipped);
        Assert.Equal(0, again.Duplicates);
    }

    [Fact]
    public void NestedWatchedFoldersKeepOneOwnerAndStillSeeEditsAndDeletes()
    {
        Photo("pics", "outer.jpg");
        var inner = Photo(Path.Combine("pics", "Muninn"), "inner.jpg");
        var outerId = Folder("pics");
        var innerId = Folder(Path.Combine("pics", "Muninn"));

        // scanning again in any order adds nothing and flips nothing
        Assert.Equal(0, _store.ScanFolder(outerId).Added);
        Assert.Equal(0, _store.ScanFolder(innerId).Added);
        Assert.Equal(0, _store.ScanFolder(outerId).Added);
        Assert.Equal(2, _store.Counts().Items);
        var folders = _store.Folders();
        Assert.Equal(1, folders.Single(f => f.Id == innerId).Items);
        Assert.Equal(1, folders.Single(f => f.Id == outerId).Items);

        // an edit under the inner folder is seen by the outer scan
        Photo(Path.Combine("pics", "Muninn"), "inner.jpg", 300);
        Assert.Equal(1, _store.ScanFolder(outerId).Changed);

        // a deleted file under the inner folder is marked missing by the outer scan
        File.Delete(inner);
        Assert.Equal(1, _store.ScanFolder(outerId).Missing);
        Assert.Equal(1, _store.Counts().Items);
    }

    [UnixFact]
    public void AnUnreadableSubfolderIsSkippedNotFatal()
    {
        var ok = Photo("card", "ok.jpg");
        var lockedDir = Path.Combine(_dir, "card", "System Volume Information");
        Directory.CreateDirectory(lockedDir);
        File.WriteAllBytes(Path.Combine(lockedDir, "hidden.jpg"), new byte[] { 1, 2, 3 });
        File.SetUnixFileMode(lockedDir, UnixFileMode.None);
        try
        {
            Assert.Equal(new[] { ok }, MediaProbe.FindMedia(Path.Combine(_dir, "card")).ToArray());
            var id = Folder("card");
            Assert.Equal(1, _store.Counts().Items);

            // the folder itself becomes unreadable: nothing is marked missing
            File.SetUnixFileMode(Path.Combine(_dir, "card"), UnixFileMode.None);
            try
            {
                var scan = _store.ScanFolder(id);
                Assert.Equal(0, scan.Missing);
                Assert.Equal(1, _store.Counts().Items);
            }
            finally
            {
                File.SetUnixFileMode(Path.Combine(_dir, "card"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        finally
        {
            File.SetUnixFileMode(lockedDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [UnixFact]
    public void FolderLinksAndHiddenFoldersAreNotWalked()
    {
        var root = Path.Combine(_dir, "home");
        var photo = Photo("home", "a.jpg");
        Photo(Path.Combine("home", ".thumbnails"), "t.jpg");
        Photo(Path.Combine("home", "work"), "w.jpg");
        Directory.CreateSymbolicLink(Path.Combine(root, "loop"), root);
        var found = MediaProbe.FindMedia(root).ToList();
        Assert.Equal(new[] { photo, Path.Combine(root, "work", "w.jpg") }, found);
    }

    [Fact]
    public void PendingAnalysisCanLeaveOutPhotosToRetryLater()
    {
        Photo("a", "one.jpg");
        Photo("a", "two.jpg");
        Folder("a");
        var pending = _store.PendingMetadata(10);
        _store.SetMetadata(pending.Select(p => new LibraryStore.Metadata(p.Id, 1_700_000_000, "exif", 100, 80, 0, null, null, null, null)));
        var ai = _store.PendingAi(10);
        Assert.Equal(2, ai.Count);
        var left = _store.PendingAi(10, new[] { ai[0].Id });
        Assert.Equal(ai[1].Id, Assert.Single(left).Id);
    }

    [Fact]
    public void FoldRemovesAccents()
    {
        Assert.Equal("a coruna", TextFold.Fold("A Coruña"));
        Assert.Equal("malaga", TextFold.Fold("MÁLAGA"));
        Assert.Equal("cancion", TextFold.Fold("cancio\u0301n")); // decomposed, as macOS writes file names
        Assert.Equal("cancion", Muninn.Core.Audio.AudioLibrary.Fold("Canción"));
    }
}
