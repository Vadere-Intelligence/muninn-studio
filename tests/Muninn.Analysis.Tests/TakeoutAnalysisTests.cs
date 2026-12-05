using Muninn.Analysis.Contract;
using Muninn.Analysis.Pipeline;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Google Takeout: a photo without EXIF gets its date, place and favourite flag from the sidecar next to it.</summary>
public class TakeoutAnalysisTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-tk-" + Guid.NewGuid().ToString("N")[..8]);

    public TakeoutAnalysisTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private string Jpeg(string name)
    {
        var path = Path.Combine(_dir, name);
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(SKColors.Gray);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Jpeg, 80);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void Photo_without_exif_takes_date_place_and_favourite_from_the_sidecar()
    {
        var photo = Jpeg("IMG_0001.jpg");
        File.WriteAllText(
            photo + ".supplemental-metadata.json",
            "{\"title\":\"IMG_0001.jpg\",\"description\":\"Playa\",\"photoTakenTime\":{\"timestamp\":\"1500000000\"},\"geoData\":{\"latitude\":43.5453,\"longitude\":-5.6619,\"altitude\":3.0},\"favorited\":true,\"people\":[{\"name\":\"Ana\"}]}");
        var meta = MediaMetadata.ReadPhoto(photo);
        Assert.Equal(TakenAtSources.Takeout, meta.TakenAtSource);
        Assert.Equal(Muninn.Core.Library.GoogleTakeout.ToWallClock(DateTimeOffset.FromUnixTimeSeconds(1_500_000_000), TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid")) /* the sidecar's coordinates are in Gijón: the zone of the place, not the clock of the machine running the test */, meta.TakenAt);
        Assert.Equal(43.5453, meta.Gps!.Lat);
        Assert.True(meta.Takeout!.Favourite);
        Assert.Equal("Playa", meta.Takeout.Description);
    }

    [Fact]
    public void Photo_without_sidecar_keeps_the_file_time()
    {
        var meta = MediaMetadata.ReadPhoto(Jpeg("IMG_0002.jpg"));
        Assert.Equal(TakenAtSources.Mtime, meta.TakenAtSource);
        Assert.Null(meta.Gps);
        Assert.Null(meta.Takeout);
    }

    [Fact]
    public void Zero_zero_location_in_the_sidecar_gives_no_place()
    {
        var photo = Jpeg("IMG_0003.jpg");
        File.WriteAllText(photo + ".json", "{\"photoTakenTime\":{\"timestamp\":\"1500000000\"},\"geoData\":{\"latitude\":0.0,\"longitude\":0.0,\"altitude\":0.0}}");
        var meta = MediaMetadata.ReadPhoto(photo);
        Assert.Null(meta.Gps);
        Assert.Equal(TakenAtSources.Takeout, meta.TakenAtSource);
    }

    private static PhotoEntry Entry(string path, bool favourite = false)
    {
        return new PhotoEntry { Path = path, Quality = 0.5, Width = 4000, Height = 3000, Favourite = favourite };
    }

    [Fact]
    public void The_edited_copy_beats_the_original_in_a_duplicate_group()
    {
        Assert.True(Selection.GroupScore(Entry("/a/IMG_1-editado.jpg")) > Selection.GroupScore(Entry("/a/IMG_1.jpg")));
        Assert.True(Selection.GroupScore(Entry("/a/IMG_1-edited.jpg")) > Selection.GroupScore(Entry("/a/IMG_1.jpg")));
    }

    [Fact]
    public void A_favourite_beats_a_look_alike()
    {
        Assert.True(Selection.GroupScore(Entry("/a/IMG_2.jpg", true)) > Selection.GroupScore(Entry("/a/IMG_3.jpg")));
    }
}
