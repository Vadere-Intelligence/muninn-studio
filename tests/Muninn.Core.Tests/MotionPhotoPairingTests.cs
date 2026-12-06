using Microsoft.Data.Sqlite;
using Muninn.Core.Directing;
using Muninn.Core.Library;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Tests;

/// <summary>Apple Live Photos (a photo and a MOV pair by content identifier, else by name and time) and the library's flag for motion photos.</summary>
public sealed class MotionPhotoPairingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-pairing-tests-" + Guid.NewGuid().ToString("N"));

    public MotionPhotoPairingTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    private static readonly DateTimeOffset Noon = new(2025, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("A", "A", 3.0, true)]
    [InlineData("a", " A ", 3.0, true)]
    [InlineData("A", "B", 3.0, false)] // both known and different: not a pair, whatever the names say
    [InlineData(null, "B", 3.0, true)]
    [InlineData("A", null, 2.0, true)]
    [InlineData("A", "A", 4.5, false)] // not a Live Photo clip: too long
    [InlineData(null, null, 0.0, false)]
    public void IdentifiersDecideAndTheLengthOfTheClipGuardsTheRest(string? photoId, string? videoId, double seconds, bool pair)
    {
        Assert.Equal(pair, LivePhotos.IsPair(photoId, videoId, null, null, seconds));
    }

    [Fact]
    public void WithoutIdentifiersTheCaptureTimesMustBeWithinTwoSeconds()
    {
        Assert.True(LivePhotos.IsPair(null, null, Noon, Noon.AddSeconds(1.9), 3));
        Assert.True(LivePhotos.IsPair(null, null, Noon, Noon.AddSeconds(-2), 3));
        Assert.False(LivePhotos.IsPair(null, null, Noon, Noon.AddSeconds(2.1), 3));
        Assert.False(LivePhotos.IsPair(null, null, Noon, Noon.AddMinutes(5), 3));

        // one of the times unknown: the name and the length have to do
        Assert.True(LivePhotos.IsPair(null, null, null, Noon, 3));
        Assert.True(LivePhotos.IsPair(null, null, Noon, null, 3));

        // identifiers win over the times
        Assert.True(LivePhotos.IsPair("X", "X", Noon, Noon.AddHours(1), 3));
    }

    private async Task<string> PhotoAsync(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, await MotionSamples.JpegAsync(_dir));
        return path;
    }

    private async Task<string> MovAsync(string name, string? id, string? created = null, double seconds = 2)
    {
        var path = Path.Combine(_dir, name);
        var args = new List<string> { "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=s=320x240:r=15:d={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "-f", "lavfi", "-i", $"sine=f=330:d={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "-shortest", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-movflags", "use_metadata_tags" };
        if (id is not null)
        {
            args.AddRange(new[] { "-metadata", "com.apple.quicktime.content.identifier=" + id });
        }

        if (created is not null)
        {
            args.AddRange(new[] { "-metadata", "com.apple.quicktime.creationdate=" + created });
        }

        args.Add(path);
        await ProcessRunner.RunCheckedAsync("ffmpeg", args);
        return path;
    }

    [Fact]
    public async Task AMovWithTheSameIdentifierIsTheMovingPartOfThePhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = await PhotoAsync("IMG_0001.HEIC.jpg".Replace(".HEIC", string.Empty));
        var mov = await MovAsync("IMG_0001.MOV", "7C3E-AAAA");
        Assert.Equal(mov, LivePhotos.FindSibling(photo));
        var spec = await LivePhotos.PairAsync(photo, "7c3e-aaaa", null, Path.Combine(_dir, "cache"));
        Assert.NotNull(spec);
        Assert.Equal(MotionKinds.Apple, spec!.Kind);
        Assert.Equal(mov, spec.Companion);
        Assert.Equal(mov, spec.Video);
        Assert.InRange(spec.Seconds, 1.8, 2.2);
        Assert.Equal(spec.Seconds / 2, spec.KeyTime, 3);
        Assert.True(spec.HasAudio);
        Assert.Equal(320, spec.Width);

        // another identifier: another memory
        Assert.Null(await LivePhotos.PairAsync(photo, "OTHER", null, Path.Combine(_dir, "cache")));
    }

    [Fact]
    public async Task WithoutIdentifiersTheSameNameAndTheTimeDecide()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = await PhotoAsync("IMG_0002.jpg");
        await MovAsync("IMG_0002.mov", null, "2025-03-01T12:00:01+0000");
        var cache = Path.Combine(_dir, "cache");
        Assert.NotNull(await LivePhotos.PairAsync(photo, null, Noon, cache));
        Assert.Null(await LivePhotos.PairAsync(photo, null, Noon.AddMinutes(30), cache));
    }

    [Fact]
    public async Task ALongVideoWithTheSameNameIsNotALivePhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = await PhotoAsync("IMG_0003.jpg");
        await MovAsync("IMG_0003.MOV", null, null, seconds: 8);
        Assert.Null(await LivePhotos.PairAsync(photo, null, null, Path.Combine(_dir, "cache")));
    }

    [Fact]
    public async Task APhotoWithoutAMovOrWithADifferentNameIsAPlainPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = await PhotoAsync("IMG_0004.jpg");
        await MovAsync("IMG_0005.MOV", "X");
        Assert.Null(LivePhotos.FindSibling(photo));
        Assert.Null(await LivePhotos.PairAsync(photo, "X", null, Path.Combine(_dir, "cache")));
        Assert.Null(await LivePhotos.PairAsync(Path.Combine(_dir, "IMG_9999.jpg"), "X", null, Path.Combine(_dir, "cache")));
    }

    [Fact]
    public async Task TheProbeFindsTheLivePhotoOfAPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = await PhotoAsync("IMG_0006.jpg");
        var mov = await MovAsync("IMG_0006.MOV", "ID-6");
        var cache = Path.Combine(_dir, "cache");
        var probed = await MediaProbe.ProbeAsync(photo, cache);
        Assert.Equal(ClipKind.Photo, probed.Kind);
        Assert.NotNull(probed.Motion);
        Assert.Equal(MotionKinds.Apple, probed.Motion!.Kind);
        Assert.Equal(mov, probed.Motion.Companion);

        // the MOV is still a video of its own for anyone who asks, and the film leaves it out when its photo is used
        var video = await MediaProbe.ProbeAsync(mov, cache);
        var items = new[] { MediaProbe.ToMediaItem(probed), MediaProbe.ToMediaItem(video) };
        Assert.Equal(new[] { mov }, LivePhotos.CompanionVideos(items).ToArray());
    }

    [Fact]
    public void ThePairingIsRememberedByPathAndNotJustByName()
    {
        MediaItem Photo(string path, MotionSpec? motion = null) => new(path, ClipKind.Photo, 100, 100, 0, false, null, DateTimeOffset.UnixEpoch, false, motion);
        MediaItem Video(string path, double seconds) => new(path, ClipKind.Video, 100, 100, seconds, true, null, DateTimeOffset.UnixEpoch, false);
        var items = new[]
        {
            Photo("/m/IMG_1.HEIC", new MotionSpec { Kind = MotionKinds.Apple, Companion = "/m/clips/xyz.MOV" }),
            Video("/m/clips/xyz.MOV", 2.8),
            Photo("/m/IMG_2.HEIC"),
            Video("/m/IMG_2.mov", 3.0),
            Video("/m/IMG_3.mov", 3.0),
            Photo("/m/IMG_4.HEIC"),
            Video("/m/IMG_4.mov", 12),
            Photo("/m/IMG_5.HEIC", new MotionSpec { Kind = MotionKinds.Google }),
        };
        Assert.Equal(new[] { "/m/IMG_2.mov", "/m/clips/xyz.MOV" }, LivePhotos.CompanionVideos(items).Order(StringComparer.Ordinal).ToArray());
    }

    // ---- the library ----

    [Fact]
    public void TheLibraryFlagsMotionPhotosAndCountsThem()
    {
        using var store = new LibraryStore(Path.Combine(_dir, "library.db"));
        var folder = Path.Combine(_dir, "f");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(folder, "b.jpg"), new byte[] { 4, 5, 6 });
        File.WriteAllBytes(Path.Combine(folder, "c.mp4"), new byte[] { 7, 8, 9 });
        store.ScanFolder(store.AddFolder(folder));
        var pending = store.PendingMetadata(10);
        var a = pending.First(p => p.Path.EndsWith("a.jpg", StringComparison.Ordinal)).Id;
        store.SetMetadata(pending.Select(p => new LibraryStore.Metadata(p.Id, 1_700_000_000, "exif", 100, 80, 0, null, null, null, null, null, p.Id == a)));

        var rows = store.Query(new LibraryFilter { Sort = "name" });
        Assert.Equal(new[] { true, false, false }, rows.Select(r => r.Motion));
        Assert.Equal(1, store.Counts().MotionPhotos);
        Assert.True(store.Detail(a)!.Motion);
    }

    [Fact]
    public void ALibraryOfTheEarlierSchemaReadsItsPhotosOnceMore()
    {
        var path = Path.Combine(_dir, "old.db");
        using (var c = new SqliteConnection($"Data Source={path}"))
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
                  embedding BLOB, missing INTEGER NOT NULL DEFAULT 0, description TEXT, takeout INTEGER NOT NULL DEFAULT 0);
                INSERT INTO folders(id, path, added_at) VALUES(1, '/x', 1);
                INSERT INTO items(path, folder_id, kind, size, mtime, added_at, meta) VALUES('/x/a.jpg', 1, 'photo', 1, 1, 1, 1);
                INSERT INTO items(path, folder_id, kind, size, mtime, added_at, meta) VALUES('/x/b.mp4', 1, 'video', 1, 1, 1, 1);
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }

        using var store = new LibraryStore(path);
        Assert.Equal(1, store.Counts().Pending);
        Assert.Equal(0, store.Counts().MotionPhotos);
        Assert.All(store.Query(new LibraryFilter()), r => Assert.False(r.Motion));
    }

    [Fact]
    public async Task TheLibraryTestLooksAtTheFileAndAtTheMovBesideIt()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var jpeg = await MotionSamples.JpegAsync(_dir);
        var mp4 = File.ReadAllBytes(await MotionSamples.VideoAsync(_dir));
        var embedded = Path.Combine(_dir, "embedded.jpg");
        File.WriteAllBytes(embedded, MotionSamples.GoogleContainer(jpeg, mp4));
        var plain = Path.Combine(_dir, "plain.jpg");
        File.WriteAllBytes(plain, jpeg);
        var live = Path.Combine(_dir, "IMG_7.jpg");
        File.WriteAllBytes(live, jpeg);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_7.MOV"), mp4);
        var png = Path.Combine(_dir, "shot.png");
        File.WriteAllBytes(png, jpeg);

        Assert.True(MotionPhotos.LooksLikeMotionPhoto(embedded));
        Assert.True(MotionPhotos.LooksLikeMotionPhoto(live));
        Assert.False(MotionPhotos.LooksLikeMotionPhoto(plain));
        Assert.False(MotionPhotos.LooksLikeMotionPhoto(png));
        Assert.False(MotionPhotos.LooksLikeMotionPhoto(Path.Combine(_dir, "missing.jpg")));
    }
}
