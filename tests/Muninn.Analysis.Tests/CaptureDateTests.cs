using Muninn.Analysis.Grouping;
using Muninn.Analysis.Pipeline;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>BE-09 and BE-18: a date that comes from the file time is not a capture date.</summary>
public class CaptureDateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-cd-" + Guid.NewGuid().ToString("N"));

    public CaptureDateTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static float[] Embedding(float tilt)
    {
        var v = new float[] { 1, tilt, 0 };
        var n = MathF.Sqrt(1 + tilt * tilt);
        return v.Select(x => x / n).ToArray();
    }

    [Fact]
    public void Photos_copied_in_the_same_minute_are_not_a_burst_when_their_date_is_the_file_time()
    {
        var when = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var a = new DupItem("a", 0x00000000FFFFFFFFUL, 0, Embedding(0.2f), LibraryAnalyzer.DupTime(when, TakenAtSources.Mtime));
        var b = new DupItem("b", 0x0000FFFF0000FFFFUL, 0, Embedding(0.3f), LibraryAnalyzer.DupTime(when.AddSeconds(1), TakenAtSources.Mtime));

        Assert.Empty(DuplicateGrouper.Group(new[] { a, b }));
    }

    [Fact]
    public void The_same_photos_with_an_exif_date_are_still_a_burst()
    {
        var when = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var a = new DupItem("a", 0x00000000FFFFFFFFUL, 0, Embedding(0.2f), LibraryAnalyzer.DupTime(when, TakenAtSources.Exif));
        var b = new DupItem("b", 0x0000FFFF0000FFFFUL, 0, Embedding(0.3f), LibraryAnalyzer.DupTime(when.AddSeconds(1), TakenAtSources.Exif));

        var groups = DuplicateGrouper.Group(new[] { a, b });
        Assert.Single(groups);
        Assert.Equal("burst", groups[0].Kind);
    }

    [Fact]
    public void A_cached_file_time_is_replaced_by_the_current_one_and_an_exif_date_is_kept()
    {
        var path = Path.Combine(_dir, "x.jpg");
        File.WriteAllBytes(path, new byte[] { 1 });
        var mtime = new DateTime(2024, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, mtime);

        var stale = new PhotoRaw { TakenAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), TakenAtSource = TakenAtSources.Mtime };
        Assert.Equal(Muninn.Core.Media.CaptureClock.FromUtc(new DateTimeOffset(mtime)), LibraryAnalyzer.ResolveTakenAt(stale, path));

        var exif = new DateTimeOffset(2019, 7, 7, 8, 0, 0, TimeSpan.Zero);
        var withExif = new PhotoRaw { TakenAt = exif, TakenAtSource = TakenAtSources.Exif };
        Assert.Equal(exif, LibraryAnalyzer.ResolveTakenAt(withExif, path));

        // a vanished file keeps whatever the cache has instead of failing
        Assert.Equal(stale.TakenAt, LibraryAnalyzer.ResolveTakenAt(stale, Path.Combine(_dir, "gone.jpg")));
    }

    /// <summary>The photos of a new film are read through links made a moment ago, and all of them looked taken then.</summary>
    [Fact]
    public void The_file_time_behind_a_link_is_the_one_of_the_photo()
    {
        var photo = Path.Combine(_dir, "photo.jpg");
        File.WriteAllBytes(photo, new byte[] { 1 });
        var mtime = new DateTime(2024, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(photo, mtime);
        var link = Path.Combine(_dir, "link.jpg");
        try
        {
            File.CreateSymbolicLink(link, photo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // links not allowed here (Windows without developer mode)
        }

        var expected = Muninn.Core.Media.CaptureClock.FromUtc(new DateTimeOffset(mtime));
        Assert.Equal((expected, TakenAtSources.Mtime), (MediaMetadata.ReadPhoto(link).TakenAt, MediaMetadata.ReadPhoto(link).TakenAtSource));
        Assert.Equal(expected, LibraryAnalyzer.ResolveTakenAt(new PhotoRaw { TakenAtSource = TakenAtSources.Mtime }, link));
    }

    [Fact]
    public void The_library_indexer_marks_a_photo_failed_only_for_a_decode_error_on_a_file_that_is_still_there()
    {
        var path = Path.Combine(_dir, "still-here.jpg");
        File.WriteAllBytes(path, new byte[] { 1 });
        Assert.False(Muninn.Analysis.Library.LibraryIndexer.IsPassing(path, new InvalidDataException("cannot decode")));
        Assert.False(Muninn.Analysis.Library.LibraryIndexer.IsPassing(path, new EndOfStreamException()));
        Assert.True(Muninn.Analysis.Library.LibraryIndexer.IsPassing(path, new IOException("The device is not ready")));
        Assert.True(Muninn.Analysis.Library.LibraryIndexer.IsPassing(Path.Combine(_dir, "unplugged.jpg"), new InvalidDataException("cannot decode")));
        Assert.True(Muninn.Analysis.Library.LibraryIndexer.IsModelFailure(new InvalidOperationException("x", new OutOfMemoryException())));
        Assert.True(Muninn.Analysis.Library.LibraryIndexer.IsModelFailure(new DllNotFoundException("onnxruntime")));
        Assert.False(Muninn.Analysis.Library.LibraryIndexer.IsModelFailure(new InvalidDataException("cannot decode")));
    }
}
