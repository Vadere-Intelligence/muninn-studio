using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Where a video or photo was taken, read from its tags.</summary>
public sealed class MetadataPlaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-place-" + Guid.NewGuid().ToString("N"));

    public MetadataPlaceTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void TheIphoneAccuracyTagDoesNotWipeOutThePlace()
    {
        var gps = MediaMetadata.LocationFromTags(new (string, string?)[]
        {
            ("com.apple.quicktime.location.ISO6709", "+40.4168-003.7038+650.000/"),
            ("com.apple.quicktime.location.accuracy.horizontal", "65.000000"),
            ("location", "+10.0000+010.0000/"),
        });
        Assert.NotNull(gps);
        Assert.Equal(40.4168, gps!.Lat, 4);
        Assert.Equal(-3.7038, gps.Lon, 4);
        Assert.Null(MediaMetadata.LocationFromTags(new (string, string?)[] { ("com.apple.quicktime.location.accuracy.horizontal", "65.000000") }));
        Assert.NotNull(MediaMetadata.LocationFromTags(new (string, string?)[] { ("location-eng", "+40.4168-003.7038/") }));
    }

    [Fact]
    public void OneEnricherServesConcurrentRequests()
    {
        var data = new byte[32 * 24 * 3];
        var clips = new List<Clip>();
        for (var i = 0; i < 200; i++)
        {
            var path = Path.Combine(_dir, $"p{i}.jpg");
            FaceRestorer.SaveJpeg(new RgbImage(32, 24, data), path, 80);
            clips.Add(new Clip { Id = $"c{i}", Kind = ClipKind.Photo, Source = path, Duration = 3 });
        }

        var project = new Project { Name = "t", Films = new List<Film> { new() { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = clips } } } };
        var enricher = new PlaceEnricher(null);
        Parallel.For(0, 8, _ => enricher.Enrich(project));
    }
}
