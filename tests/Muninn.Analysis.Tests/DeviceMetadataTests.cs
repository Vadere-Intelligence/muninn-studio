using Muninn.Analysis.Integration;
using Muninn.Analysis.Library;
using Muninn.Analysis.Pipeline;
using Muninn.Core.Library;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Which device a photo came from, what the library remembers of it, and a film that carries the clocks of its devices (no models needed).</summary>
public sealed class DeviceMetadataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-devmeta-" + Guid.NewGuid().ToString("N"));

    public DeviceMetadataTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    private string P(params string[] parts) => Path.Combine(new[] { _dir }.Concat(parts).ToArray());

    [Fact]
    public void ThePhotoSaysWhoTookItAndWhen()
    {
        var path = ExifJpeg.Write(P("a.jpg"), "SAMSUNG", "SM-G991B", "RF8N1234567", new DateTime(2026, 7, 14, 10, 30, 0));
        var meta = MediaMetadata.ReadPhoto(path);
        Assert.Equal(new DateTimeOffset(2026, 7, 14, 10, 30, 0, TimeSpan.Zero), meta.TakenAt);
        Assert.NotNull(meta.Device);
        Assert.False(meta.Device!.FromFolder);
        Assert.StartsWith("Samsung SM-G991B", meta.Device.Name);
        Assert.EndsWith("567", meta.Device.Name);
        Assert.Contains("rf8n1234567", meta.Device.Key);
    }

    [Fact]
    public void WithoutExifTheFolderIsTheDevice()
    {
        var path = ExifJpeg.Write(P("Ana", "a.jpg"), null, null);
        var d = MediaMetadata.ReadDevice(path);
        Assert.True(d.FromFolder);
        Assert.Equal("Ana", d.Name);
        // the same device whatever the file
        Assert.Equal(d.Key, MediaMetadata.ReadDevice(ExifJpeg.Write(P("Ana", "b.jpg"), null, null)).Key);
    }

    [Fact]
    public void TwoPhonesOfTheSameModelAreTwoDevicesWhenTheirSerialsDiffer()
    {
        var a = MediaMetadata.ReadDevice(ExifJpeg.Write(P("a.jpg"), "Google", "Pixel 8", "SER11112222", new DateTime(2026, 1, 1)));
        var b = MediaMetadata.ReadDevice(ExifJpeg.Write(P("b.jpg"), "Google", "Pixel 8", "SER33334444", new DateTime(2026, 1, 1)));
        Assert.NotEqual(a.Key, b.Key);
    }

    [Fact]
    public void TheLibraryIndexerRecordsTheDeviceOfEveryPhoto()
    {
        for (var i = 0; i < 3; i++)
        {
            ExifJpeg.Write(P("photos", $"ana{i}.jpg"), "Apple", "iPhone 14", null, new DateTime(2026, 7, 14, 10 + i, 0, 0), i);
            ExifJpeg.Write(P("photos", $"ben{i}.jpg"), "Google", "Pixel 8", null, new DateTime(2026, 7, 14, 8 + i, 0, 0), i);
        }

        using var store = new LibraryStore(P("library.db"));
        store.ScanFolder(store.AddFolder(P("photos")));
        using var indexer = new LibraryIndexer(store, P("ai"));
        indexer.IndexMetadata(null, CancellationToken.None);
        var items = store.DeviceItems(store.Query(new LibraryFilter()).Select(r => r.Id), embeddings: false);
        Assert.Equal(3, items.Count(i => i.Device == "apple|iphone 14"));
        Assert.Equal(3, items.Count(i => i.Device == "google|pixel 8"));
        Assert.Equal("Apple iPhone 14", store.DeviceNames()["apple|iphone 14"]);
    }

    [Fact]
    public async Task AFilmFromTwoPhonesIsOrderedByTheCorrectedClocksAndCarriesThem()
    {
        var folder = P("film");
        // Ana's phone is right; Ben's is two hours behind: his 07:xx shots were really taken at 09:xx
        for (var i = 0; i < 3; i++)
        {
            ExifJpeg.Write(Path.Combine(folder, $"ana{i}.jpg"), "Apple", "iPhone 14", null, new DateTime(2026, 7, 14, 9 + 2 * i, 0, 30), i);
            ExifJpeg.Write(Path.Combine(folder, $"ben{i}.jpg"), "Google", "Pixel 8", null, new DateTime(2026, 7, 14, 7 + 2 * i, 1, 0), i + 5);
        }

        DeviceClockSet.Save(folder, new[]
        {
            new DeviceClock("apple|iphone 14", "Apple iPhone 14", 0, 0, 0, true, "auto"),
            new DeviceClock("google|pixel 8", "Google Pixel 8", 7200, 0, 0, false, "auto"),
        });
        var request = new AutoRequest { MediaFolder = folder, Songs = Array.Empty<string>(), UseAi = false, CacheDir = P("cache"), Intro = "off" };
        var project = (await AutoMontage.BuildWithReportAsync(request, null, null, CancellationToken.None)).Project;
        var order = project.Films[0].Tracks.Visual.Select(c => Path.GetFileName(c.Source)).ToList();
        // ana at 09:00:30, ben at 09:01:00 (corrected): they alternate; without the clocks the three ben shots would come first
        Assert.Equal(new[] { "ana0.jpg", "ben0.jpg", "ana1.jpg", "ben1.jpg", "ana2.jpg", "ben2.jpg" }, order);
        Assert.Equal(2, project.Devices.Count);
        Assert.Equal(7200, project.Devices.Single(d => d.Key == "google|pixel 8").OffsetSeconds);
        // the files are untouched
        Assert.Equal(new DateTimeOffset(2026, 7, 14, 7, 1, 0, TimeSpan.Zero), MediaMetadata.ReadPhoto(Path.Combine(folder, "ben0.jpg")).TakenAt);
    }

    [Fact]
    public async Task ACopiedFolderWithoutCameraTagsUsesTheDevicesTheLibraryRecorded()
    {
        // staging by copy (Windows without Developer Mode): the files carry no camera tags and all sit in the staging folder, so reading them again
        // would make one device of both phones. The sidecar names the device of each file, as the library knew it from the original folders.
        var folder = P("copied");
        var files = new Dictionary<string, string>();
        for (var i = 0; i < 3; i++)
        {
            ExifJpeg.Write(Path.Combine(folder, $"ana{i}.jpg"), null, null, null, new DateTime(2026, 7, 14, 9 + 2 * i, 0, 30), i);
            ExifJpeg.Write(Path.Combine(folder, $"ben{i}.jpg"), null, null, null, new DateTime(2026, 7, 14, 7 + 2 * i, 1, 0), i + 5);
            files[$"ana{i}.jpg"] = "folder:/photos/ana";
            files[$"ben{i}.jpg"] = "folder:/photos/ben";
        }

        DeviceClockSet.Save(folder, new[]
        {
            new DeviceClock("folder:/photos/ana", "ana", 0, 0, 0, true, "auto"),
            new DeviceClock("folder:/photos/ben", "ben", 7200, 0, 0, false, "auto"),
        }, files);
        var request = new AutoRequest { MediaFolder = folder, Songs = Array.Empty<string>(), UseAi = false, CacheDir = P("cache"), Intro = "off" };
        var project = (await AutoMontage.BuildWithReportAsync(request, null, null, CancellationToken.None)).Project;
        var order = project.Films[0].Tracks.Visual.Select(c => Path.GetFileName(c.Source)).ToList();
        Assert.Equal(new[] { "ana0.jpg", "ben0.jpg", "ana1.jpg", "ben1.jpg", "ana2.jpg", "ben2.jpg" }, order);
        // the project keeps the device of each file for later edits (adding a photo, the excluded list)
        Assert.Equal(6, project.DeviceFiles.Count);
        Assert.Equal("folder:/photos/ben", new DeviceClockSet(project.Devices, project.DeviceFiles).KeyOf(Path.Combine(folder, "ben1.jpg")));
    }

    [Fact]
    public void AnUnreadableFileFallsBackToItsFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var path = ExifJpeg.Write(P("locked", "a.jpg"), "Apple", "iPhone 14", null, new DateTime(2026, 1, 1));
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            if (Environment.UserName == "root")
            {
                return;
            }

            var d = MediaMetadata.ReadDevice(path);
            Assert.True(d.FromFolder);
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task WithoutTheSidecarTheOrderIsTheFilesOrder()
    {
        var folder = P("plain");
        for (var i = 0; i < 3; i++)
        {
            ExifJpeg.Write(Path.Combine(folder, $"ana{i}.jpg"), "Apple", "iPhone 14", null, new DateTime(2026, 7, 14, 9 + 2 * i, 0, 30), i);
            ExifJpeg.Write(Path.Combine(folder, $"ben{i}.jpg"), "Google", "Pixel 8", null, new DateTime(2026, 7, 14, 7 + 2 * i, 1, 0), i + 5);
        }

        var request = new AutoRequest { MediaFolder = folder, Songs = Array.Empty<string>(), UseAi = false, CacheDir = P("cache2"), Intro = "off" };
        var project = (await AutoMontage.BuildWithReportAsync(request, null, null, CancellationToken.None)).Project;
        Assert.Empty(project.Devices);
        Assert.Equal(new[] { "ben0.jpg", "ana0.jpg", "ben1.jpg", "ana1.jpg", "ben2.jpg", "ana2.jpg" }, project.Films[0].Tracks.Visual.Select(c => Path.GetFileName(c.Source)));
    }
}
