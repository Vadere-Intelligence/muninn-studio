using Muninn.Core.Media.Full;
using SkiaSharp;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Alone: the memory it counts is the one of the whole process, with what other tests running at once would add.</summary>
[CollectionDefinition(nameof(PhotoStreamTests), DisableParallelization = true)]
public sealed class PhotoStreamCollection;

[Collection(nameof(PhotoStreamTests))]
public sealed class PhotoStreamTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-stream-" + Guid.NewGuid().ToString("N"));

    public PhotoStreamTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestFiles.DeleteDirectory(_dir);

    private static SKColor Pixel(int x, int y) => new((byte)(x * 7), (byte)(y * 5), (byte)((x ^ y) & 1) == 0 ? (byte)30 : (byte)220);

    /// <summary>A picture written as its file would hold it for an EXIF orientation, with the tag (JPEG at the best quality, or PNG without one).</summary>
    private string Photo(int width, int height, int orientation = 1, bool png = false, Func<int, int, SKColor>? pixel = null)
    {
        pixel ??= Pixel;
        var swap = orientation >= 5;
        var (w, h) = swap ? (height, width) : (width, height);
        var map = StripMap.For((SKEncodedOrigin)orientation, w, h);
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        for (var row = 0; row < h; row++)
        {
            for (var column = 0; column < w; column++)
            {
                var (x, y) = map.Upright(column, row);
                bitmap.SetPixel(column, row, pixel(x, y));
            }
        }

        using var pixels = bitmap.PeekPixels();
        using var data = png ? pixels.Encode(SKPngEncoderOptions.Default) : pixels.Encode(new SKJpegEncoderOptions(100, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore));
        var bytes = data.ToArray();
        if (orientation > 1)
        {
            byte[] tiff = [0x4d, 0x4d, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
            byte[] body = [.. "Exif\0\0"u8, .. tiff];
            bytes = [0xff, 0xd8, 0xff, 0xe1, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body, .. bytes[2..]];
        }

        var path = Path.Combine(_dir, $"{width}x{height}-{orientation}-{Guid.NewGuid():N}.{(png ? "png" : "jpg")}");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static SKColor At(PhotoPixels p, int x, int y)
    {
        var i = ((y * p.Width) + x) * 4;
        return new SKColor(p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void APartAtItsOwnSizeHasEveryPixelWhateverTheOrientation(int orientation)
    {
        var path = Photo(230, 170, orientation, pixel: (x, y) => new SKColor((byte)x, (byte)y, 90));
        Assert.Equal((230, 170), PhotoStream.UprightSize(path));
        var part = PhotoStream.Read(path, new PixelRect(37, 81, 120, 77), 120, 77);
        Assert.Equal((120, 77), (part.Width, part.Height));
        foreach (var (x, y) in new[] { (0, 0), (119, 0), (0, 76), (119, 76), (60, 40) })
        {
            var c = At(part, x, y);
            Assert.InRange(c.Red, 37 + x - 3, 37 + x + 3);
            Assert.InRange(c.Green, 81 + y - 3, 81 + y + 3);
        }

        // and the same corners once reduced
        var small = PhotoStream.Read(path, new PixelRect(37, 81, 120, 77), 60, 38);
        Assert.InRange(At(small, 30, 19).Red, 94, 102);
        Assert.InRange(At(small, 30, 19).Green, 116, 125);
    }

    [Fact]
    public void ALosslessFileComesOutExactly()
    {
        var part = PhotoStream.Read(Photo(300, 200, png: true), new PixelRect(13, 70, 200, 101), 200, 101);
        for (var y = 0; y < 101; y++)
        {
            for (var x = 0; x < 200; x++)
            {
                Assert.Equal(Pixel(13 + x, 70 + y), At(part, x, y));
            }
        }
    }

    [Fact]
    public void NeighbouringPartsMeetWithoutASeam()
    {
        var path = Photo(800, 600);
        var whole = PhotoStream.Read(path, new PixelRect(0, 0, 800, 600), 400, 300);
        var left = PhotoStream.Read(path, new PixelRect(0, 0, 400, 600), 200, 300);
        var right = PhotoStream.Read(path, new PixelRect(400, 0, 400, 600), 200, 300);
        for (var y = 0; y < 300; y += 7)
        {
            for (var x = 0; x < 400; x++)
            {
                Assert.Equal(At(whole, x, y), x < 200 ? At(left, x, y) : At(right, x - 200, y));
            }
        }
    }

    [Fact]
    public void FineLinesTurnIntoAnEvenGreyInsteadOfMoire()
    {
        // lines of one pixel, reduced by a number that is not whole: a filter narrower than the reduction leaves bands
        var path = Photo(1600, 400, png: true, pixel: (x, _) => (x & 1) == 0 ? SKColors.Black : SKColors.White);
        var small = PhotoStream.Read(path, new PixelRect(0, 0, 1600, 400), 430, 107);
        var values = Enumerable.Range(20, 390).Select(x => (int)At(small, x, 50).Red).ToList();
        Assert.InRange(values.Max() - values.Min(), 0, 6);
        Assert.InRange(values.Average(), 124, 131);
    }

    [Fact]
    public void ThePhotoIsNeverEnlarged()
    {
        var part = PhotoStream.Read(Photo(100, 80), new PixelRect(10, 10, 40, 20), 400, 200);
        Assert.Equal((40, 20), (part.Width, part.Height));
    }

    [Fact]
    public void ReadingABigPhotoTakesAStripOfMemoryNotAllOfIt()
    {
        // 12 MP: 48 MB once decoded
        var path = Photo(4000, 3000, pixel: (x, y) => new SKColor((byte)(x >> 4), (byte)(y >> 4), 100));
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(true);
        var part = PhotoStream.Read(path, new PixelRect(0, 0, 4000, 3000), 800, 600);
        Assert.Equal(800, part.Width);
        Assert.InRange(GC.GetTotalAllocatedBytes(true) - before, 0, 120_000_000);
    }
}
