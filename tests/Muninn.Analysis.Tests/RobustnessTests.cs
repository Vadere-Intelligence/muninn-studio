using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Round-1 robustness fixes on the analysis side (RB-14, RB-21).</summary>
public class RobustnessTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-rb-" + Guid.NewGuid().ToString("N"));

    public RobustnessTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string MakeJpeg(string name)
    {
        var path = Path.Combine(_dir, name);
        using var bmp = new SKBitmap(64, 48);
        bmp.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bmp);
        File.WriteAllBytes(path, image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        return path;
    }

    [Fact]
    public void The_server_and_the_analysis_see_the_same_photo_extensions()
    {
        Assert.Contains(".avif", MediaProbe.PhotoExtensions);
        Assert.Contains(".gif", MediaProbe.PhotoExtensions);
        foreach (var ext in MediaProbe.PhotoExtensions)
        {
            Assert.True(ImageLoader.IsPhoto("x" + ext), $"{ext} is a photo for the server but not for the analysis");
        }

        foreach (var ext in ImageLoader.PhotoExtensions)
        {
            Assert.True(MediaProbe.IsPhoto("x" + ext), $"{ext} is a photo for the analysis but not for the server");
        }
    }

    [Fact]
    public void Gif_is_decoded_by_the_analysis_from_its_first_frame()
    {
        if (!(Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, "magick"))))
        {
            return;
        }

        var gif = Path.Combine(_dir, "a.gif");
        ProcessRunner.RunCheckedAsync("magick", new[] { "-size", "80x60", "xc:red", "-size", "80x60", "xc:blue", "-loop", "0", gif }).GetAwaiter().GetResult();
        var image = ImageLoader.Load(gif, 1024);
        Assert.Equal((80, 60), (image.Width, image.Height));
        Assert.True(image.Data[0] > 200 && image.Data[2] < 60, "first frame is red");
    }

    [Theory]
    [InlineData("1970:01:01 00:00:00")]
    [InlineData("2099:06:01 10:00:00")]
    public void An_impossible_exif_date_falls_back_to_the_file_time_not_the_title(string exifDate)
    {
        if (!(Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, "exiv2"))))
        {
            return;
        }

        var jpg = MakeJpeg("d.jpg");
        ProcessRunner.RunCheckedAsync("exiv2", new[] { "-M", $"set Exif.Photo.DateTimeOriginal Ascii {exifDate}", jpg }).GetAwaiter().GetResult();
        var meta = MediaMetadata.ReadPhoto(jpg);
        Assert.Equal(TakenAtSources.Mtime, meta.TakenAtSource);
        Assert.InRange(meta.TakenAt!.Value.Year, 2000, DateTimeOffset.UtcNow.Year + 1);
    }
}
