using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>A panorama is told once, when the file is probed; the director only reads what the probe found (review 01, M6).</summary>
public sealed class PanoramaProbeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("muninn-pano-").FullName;

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    /// <summary>A real 2:1 JPEG; with <paramref name="sphere"/> it carries the Google panorama tag in an XMP segment, as a phone writes it.</summary>
    private string Jpeg(string name, bool sphere)
    {
        using var surface = SKSurface.Create(new SKImageInfo(400, 200));
        surface.Canvas.Clear(new SKColor(90, 140, 200));
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        var bytes = data.ToArray();
        var path = Path.Combine(_dir, name);
        if (!sphere)
        {
            File.WriteAllBytes(path, bytes);
            return path;
        }

        var xmp = System.Text.Encoding.UTF8.GetBytes("http://ns.adobe.com/xap/1.0/\0<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:GPano=\"http://ns.google.com/photos/1.0/panorama/\" GPano:ProjectionType=\"equirectangular\"/></rdf:RDF></x:xmpmeta>");
        var length = xmp.Length + 2;
        using var stream = File.Create(path);
        stream.Write(bytes, 0, 2);
        stream.Write(new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) });
        stream.Write(xmp);
        stream.Write(bytes, 2, bytes.Length - 2);
        return path;
    }

    [Fact]
    public async Task TheProbeTellsA360PictureFromAPlainWidePhoto()
    {
        var sphere = await MediaProbe.ProbeAsync(Jpeg("sphere.jpg", true), Path.Combine(_dir, "cache"));
        var plain = await MediaProbe.ProbeAsync(Jpeg("plain.jpg", false), Path.Combine(_dir, "cache"));
        Assert.Equal(PanoramaModes.Sweep, sphere.Panorama);
        Assert.Equal(PanoramaModes.Off, plain.Panorama);
        Assert.Equal(PanoramaModes.Sweep, MediaProbe.ToMediaItem(sphere).Panorama);
    }

    [Fact]
    public void TheDirectorUsesWhatTheProbeFoundAndNeverOpensTheFile()
    {
        // the file is gone (a library that moved): what the probe found still decides, so the same input gives the same film
        var media = TestData.Media(8, 0);
        var gone = Path.Combine(_dir, "moved-away.jpg");
        media[0] = new MediaItem(gone, ClipKind.Photo, 4000, 2000, 0, false, media[0].CapturedAt, media[0].Modified, false, Panorama: PanoramaModes.Sweep);
        var film = Director.Generate(media, TestData.Songs(), TestData.Options(3)).Films[0];
        var clip = film.Tracks.Visual.Single(c => c.Source == gone);
        Assert.Equal(PanoramaModes.Sweep, clip.Panorama);

        // a tagged file the probe did not look at is taken by its shape alone: 2:1 is not wide enough to pan
        var tagged = Jpeg("tagged.jpg", true);
        media[0] = new MediaItem(tagged, ClipKind.Photo, 4000, 2000, 0, false, media[0].CapturedAt, media[0].Modified, false);
        Assert.Equal(PanoramaModes.Off, Panoramas.Of(media[0]));
        Assert.Null(Director.Generate(media, TestData.Songs(), TestData.Options(3)).Films[0].Tracks.Visual.Single(c => c.Source == tagged).Panorama);
    }

    [Fact]
    public void AScenesPanoramaComesFromTheSceneNotFromItsFile()
    {
        var tagged = Jpeg("scene.jpg", true);
        var shownWhole = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = tagged, SourceWidth = 4000, SourceHeight = 2000, Duration = 4, Panorama = PanoramaModes.Off };
        var sweep = shownWhole with { Panorama = PanoramaModes.Sweep };
        var unknown = shownWhole with { Panorama = null };
        Assert.False(Panoramas.IsPanorama(shownWhole));
        Assert.True(Panoramas.IsPanorama(sweep));
        Assert.False(Panoramas.IsPanorama(unknown));
        Assert.True(Panoramas.IsPanorama(unknown with { SourceWidth = 9000 }));
        Assert.Equal(PanoramaModes.Sweep, Panoramas.Of(sweep));
        Assert.Equal(PanoramaModes.Off, Panoramas.Of(unknown));
    }
}
