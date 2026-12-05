using Muninn.Core.Media;
using Muninn.Core.Processing;
using SkiaSharp;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>HEIC / AVIF / GIF photos (RB-11, RB-14) and implausible capture dates (RB-21). Fixtures are made with libheif, ImageMagick and exiv2.</summary>
public class HeifAndFormatsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-heif-" + Guid.NewGuid().ToString("N"));
    private readonly string _cache;
    private readonly string _previousCache = HeifDecoder.CacheDirectory;

    public HeifAndFormatsTests()
    {
        Directory.CreateDirectory(_dir);
        _cache = Path.Combine(_dir, "heif-cache");
        HeifDecoder.CacheDirectory = _cache;
    }

    public void Dispose()
    {
        HeifDecoder.CacheDirectory = _previousCache;
        TestFiles.DeleteDirectory(_dir);
    }

    private static bool Has(string tool) => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, tool)));

    /// <summary>JPEG with a red top half and a blue bottom half, optionally tagged with an EXIF orientation.</summary>
    private async Task<string> MakeJpegAsync(string name, int w, int h, int orientation = 1)
    {
        var path = Path.Combine(_dir, name);
        using (var bmp = new SKBitmap(w, h))
        {
            using (var canvas = new SKCanvas(bmp))
            {
                canvas.Clear(SKColors.Red);
                using var paint = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(0, h / 2f, w, h / 2f, paint);
            }

            using var image = SKImage.FromBitmap(bmp);
            File.WriteAllBytes(path, image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray());
        }

        if (orientation != 1)
        {
            await ProcessRunner.RunCheckedAsync("exiv2", new[] { "-M", $"set Exif.Image.Orientation {orientation}", path }).ConfigureAwait(false);
        }

        return path;
    }

    private async Task<string> MakeHeifAsync(string name, int w, int h, int orientation = 1, bool avif = false)
    {
        var jpg = await MakeJpegAsync(name + ".src.jpg", w, h, orientation).ConfigureAwait(false);
        var output = Path.Combine(_dir, name + (avif ? ".avif" : ".heic"));
        var args = avif ? new[] { "-A", "-q", "60", jpg, "-o", output } : new[] { "-q", "60", jpg, "-o", output };
        await ProcessRunner.RunCheckedAsync("heif-enc", args).ConfigureAwait(false);
        return output;
    }

    [Fact]
    public async Task Heic_size_comes_from_the_header_with_the_rotation_applied_and_nothing_is_decoded()
    {
        if (!Has("heif-enc"))
        {
            return;
        }

        var landscape = await MakeHeifAsync("land", 640, 480);
        var rotated = await MakeHeifAsync("rot", 640, 480, orientation: 6);
        Assert.Equal((640, 480), HeifDecoder.ParseDisplaySize(landscape));
        Assert.Equal((480, 640), HeifDecoder.ParseDisplaySize(rotated));

        var probed = await MediaProbe.ProbeAsync(rotated, _dir);
        Assert.Equal((480, 640), (probed.Width, probed.Height));
        Assert.Equal(1, probed.Orientation);
        // probing must not have converted the picture
        Assert.False(Directory.Exists(_cache) && Directory.GetFiles(_cache).Length > 0);
    }

    [Fact]
    public async Task Heic_is_decoded_once_and_shared_by_every_size_and_concurrent_request()
    {
        if (!Has("heif-enc") || !Has("heif-convert"))
        {
            return;
        }

        var heic = await MakeHeifAsync("shared", 800, 600, orientation: 6);
        var png = PhotoNormalizer.NormalizeAsync(heic, 400, _dir);
        var pair = PhotoNormalizer.NormalizeProxyAndThumbnailAsync(heic, 300, 100, _dir);
        await Task.WhenAll(
            png,
            pair,
            PhotoNormalizer.NormalizeAsync(heic, 200, _dir, jpeg: true),
            PhotoNormalizer.NormalizeAsync(heic, 500, _dir, jpeg: true));

        // one full-size upright decode serves all of them
        Assert.Single(Directory.GetFiles(_cache));
        var first = await png;
        Assert.Equal((300, 400), (first.Width, first.Height));
        using var bmp = SKBitmap.Decode(first.Path);
        // orientation 6 turns the picture a quarter clockwise: the red top ends up on the right, the blue bottom on the left
        Assert.True(bmp.GetPixel(280, 200).Red > 200 && bmp.GetPixel(280, 200).Blue < 80, "right must be red after the rotation");
        Assert.True(bmp.GetPixel(20, 200).Blue > 200 && bmp.GetPixel(20, 200).Red < 80, "left must be blue");
        var thumb = (await pair).Thumbnail;
        Assert.Equal((75, 100), (thumb.Width, thumb.Height));
    }

    [Fact]
    public async Task Avif_is_a_photo_with_its_size_thumbnail_and_proxy()
    {
        if (!Has("heif-enc") || !Has("heif-convert"))
        {
            return;
        }

        var avif = await MakeHeifAsync("pic", 640, 480, avif: true);
        Assert.True(MediaProbe.IsPhoto(avif));
        Assert.Contains(avif, MediaProbe.FindMedia(_dir));
        var probed = await MediaProbe.ProbeAsync(avif, _dir);
        Assert.Equal((640, 480), (probed.Width, probed.Height));
        var thumb = await PhotoNormalizer.NormalizeAsync(avif, 160, _dir, jpeg: true);
        Assert.Equal((160, 120), (thumb.Width, thumb.Height));
    }

    [Fact]
    public async Task Gif_is_a_still_photo_from_its_first_frame()
    {
        if (!Has("magick"))
        {
            return;
        }

        var gif = Path.Combine(_dir, "anim.gif");
        await ProcessRunner.RunCheckedAsync("magick", new[] { "-size", "320x200", "xc:red", "-size", "320x200", "xc:blue", "-loop", "0", gif });
        Assert.True(MediaProbe.IsPhoto(gif));
        Assert.Contains(gif, MediaProbe.FindMedia(_dir));
        var probed = await MediaProbe.ProbeAsync(gif, _dir);
        Assert.Equal((320, 200), (probed.Width, probed.Height));
        var proxy = await PhotoNormalizer.NormalizeAsync(gif, 160, _dir, jpeg: true);
        Assert.Equal((160, 100), (proxy.Width, proxy.Height));
        using var bmp = SKBitmap.Decode(proxy.Path);
        Assert.True(bmp.GetPixel(80, 50).Red > 200, "first frame is the red one");
    }

    [Fact]
    public void Capture_dates_before_1990_or_after_tomorrow_are_no_date()
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        Assert.Null(CaptureDates.Plausible(null, now));
        Assert.Null(CaptureDates.Plausible(new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero), now));
        Assert.Null(CaptureDates.Plausible(new DateTimeOffset(1989, 12, 31, 23, 0, 0, TimeSpan.Zero), now));
        Assert.Null(CaptureDates.Plausible(new DateTimeOffset(2099, 5, 5, 0, 0, 0, TimeSpan.Zero), now));
        Assert.Null(CaptureDates.Plausible(now.AddDays(2), now));
        Assert.Equal(now.AddHours(5), CaptureDates.Plausible(now.AddHours(5), now));
        var real = new DateTimeOffset(2011, 8, 14, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(real, CaptureDates.Plausible(real, now));
    }

    [Theory]
    [InlineData("1970:01:01 00:00:00")]
    [InlineData("2099:06:01 10:00:00")]
    public async Task A_photo_with_an_impossible_exif_date_has_no_capture_date(string exifDate)
    {
        if (!Has("exiv2"))
        {
            return;
        }

        var jpg = await MakeJpegAsync("dated.jpg", 64, 48);
        await ProcessRunner.RunCheckedAsync("exiv2", new[] { "-M", $"set Exif.Photo.DateTimeOriginal Ascii {exifDate}", jpg });
        var probed = await MediaProbe.ProbeAsync(jpg, _dir);
        Assert.Null(probed.CapturedAt);
    }
}
