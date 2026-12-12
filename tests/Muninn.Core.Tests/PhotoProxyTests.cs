using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using SkiaSharp;
using Xunit;

namespace Muninn.Core.Tests;

public class PhotoProxyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-proxy-" + Guid.NewGuid().ToString("N"));

    public PhotoProxyTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    /// <summary>A JPEG whose left half is red and right half blue, with an EXIF orientation tag spliced in after the SOI marker.</summary>
    private string MakeJpeg(string name, int w, int h, int orientation)
    {
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Red);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(w / 2f, 0, w / 2f, h, paint);
        }

        using var image = SKImage.FromBitmap(bmp);
        var bytes = image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
        var exif = new List<byte> { 0xFF, 0xE1, 0, 0, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 0x2A, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0 };
        exif[2] = (byte)((exif.Count - 2) >> 8);
        exif[3] = (byte)((exif.Count - 2) & 0xFF);
        var withExif = bytes.Take(2).Concat(exif).Concat(bytes.Skip(2)).ToArray();
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, withExif);
        return path;
    }

    private static SKColor Pixel(string path, double fx, double fy)
    {
        using var bmp = SKBitmap.Decode(path);
        return bmp.GetPixel((int)(bmp.Width * fx), (int)(bmp.Height * fy));
    }

    [Fact]
    public void Proxy_and_thumbnail_come_from_one_decode_with_the_long_side_capped()
    {
        var src = MakeJpeg("wide.jpg", 3000, 2000, 1);
        var proxy = Path.Combine(_dir, "proxy.jpg");
        var thumb = Path.Combine(_dir, "thumb.jpg");
        Assert.True(SkiaPhotoResizer.TryWrite(src, new[] { (1280, proxy), (240, thumb) }, jpeg: true));
        var p = PhotoNormalizer.ReadJpegSize(proxy);
        var t = PhotoNormalizer.ReadJpegSize(thumb);
        Assert.Equal((1280, 853), (p.Width, p.Height));
        Assert.Equal((240, 160), (t.Width, t.Height));
    }

    [Fact]
    public void A_small_photo_is_never_enlarged()
    {
        var src = MakeJpeg("small.jpg", 800, 600, 1);
        var proxy = Path.Combine(_dir, "small-proxy.jpg");
        Assert.True(SkiaPhotoResizer.TryWrite(src, new[] { (1280, proxy) }, jpeg: true));
        var p = PhotoNormalizer.ReadJpegSize(proxy);
        Assert.Equal((800, 600), (p.Width, p.Height));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    public void Orientation_is_applied_so_the_picture_comes_out_upright(int orientation)
    {
        // stored landscape 600x300, red on the left, blue on the right; orientation 6 (rotate 90 clockwise) puts red on top, 8 puts red at the bottom
        var src = MakeJpeg($"rot{orientation}.jpg", 600, 300, orientation);
        var output = Path.Combine(_dir, $"rot{orientation}-out.png");
        Assert.True(SkiaPhotoResizer.TryWrite(src, new[] { (1000, output) }, jpeg: false));
        var size = PhotoNormalizer.ReadPngSize(output);
        Assert.Equal((300, 600), (size.Width, size.Height));
        var top = Pixel(output, 0.5, 0.25);
        var bottom = Pixel(output, 0.5, 0.75);
        var (expectTop, expectBottom) = orientation == 6 ? (SKColors.Red, SKColors.Blue) : (SKColors.Blue, SKColors.Red);
        Assert.True(Math.Abs(top.Red - expectTop.Red) < 40 && Math.Abs(top.Blue - expectTop.Blue) < 40, $"top was {top}");
        Assert.True(Math.Abs(bottom.Red - expectBottom.Red) < 40 && Math.Abs(bottom.Blue - expectBottom.Blue) < 40, $"bottom was {bottom}");
    }

    [Fact]
    public void A_file_that_is_not_an_image_makes_the_fast_path_report_failure_and_leave_nothing_behind()
    {
        var bad = Path.Combine(_dir, "bad.jpg");
        File.WriteAllText(bad, "not a picture");
        var output = Path.Combine(_dir, "bad-out.jpg");
        Assert.False(SkiaPhotoResizer.TryWrite(bad, new[] { (1280, output) }, jpeg: true));
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(_dir, "*.part*"));
    }

    [Fact]
    public async Task Proxy_pair_is_cached_and_reused()
    {
        var src = MakeJpeg("cached.jpg", 2400, 1600, 1);
        var cache = Path.Combine(_dir, "cache");
        var first = await PhotoNormalizer.NormalizeProxyAndThumbnailAsync(src, 1280, 240, cache);
        // Put a recognisable picture in the cache entry: a reuse reads its size, a new write would bring back 1280.
        File.Copy(MakeJpeg("marker.jpg", 100, 50, 1), first.Proxy.Path, overwrite: true);
        var second = await PhotoNormalizer.NormalizeProxyAndThumbnailAsync(src, 1280, 240, cache);
        Assert.Equal(first.Proxy.Path, second.Proxy.Path);
        Assert.Equal(100, second.Proxy.Width);
        Assert.Equal(240, second.Thumbnail.Width);
    }

    [Fact]
    public void Export_photo_size_follows_the_output_and_reuses_the_heic_conversion()
    {
        var hd = new OutputSettings();
        var uhd = hd.WithResolution("2160p");
        var vertical = hd.WithResolution("1080x1920");
        Assert.Equal(3072, RenderPipeline.ExportPhotoSide(hd, "a.jpg"));
        Assert.Equal(3840, RenderPipeline.ExportPhotoSide(uhd, "a.jpg"));
        Assert.Equal(3072, RenderPipeline.ExportPhotoSide(vertical, "a.jpg"));
        Assert.Equal(3072, RenderPipeline.ExportPhotoSide(hd, "IMG_0001.HEIC"));
        Assert.Equal(2048, RenderPipeline.ExportPhotoSide(hd.WithResolution("720p"), "a.png"));
    }
}
