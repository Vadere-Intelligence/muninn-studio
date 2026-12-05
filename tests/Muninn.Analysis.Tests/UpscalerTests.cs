using Muninn.Analysis.Enhance;
using Muninn.Analysis.Runtime;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Analysis.Tests;

public class UpscalerTests
{
    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    [Fact]
    public void CachePathDependsOnTheFileAndTheTargetSize()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-sr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.png");
            File.WriteAllText(file, "x");
            var asset = new NormalizedAsset(file, 10, 10);
            var a = RealEsrganUpscaler.CachePath(asset, 1920, dir);
            Assert.Equal(a, RealEsrganUpscaler.CachePath(asset, 1920, dir));
            Assert.NotEqual(a, RealEsrganUpscaler.CachePath(asset, 2560, dir));
            File.WriteAllText(file, "changed");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));
            Assert.NotEqual(a, RealEsrganUpscaler.CachePath(asset, 1920, dir));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task UpscalesASmallPhotoAndReusesTheCache()
    {
        var upscaler = new RealEsrganUpscaler();
        var photo = Path.Combine(MediaRoot, "photos", "Bennett_Lake.jpg");
        if (!upscaler.Available || !File.Exists(photo))
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "muninn-sr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var small = Path.Combine(dir, "small.png");
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", photo, "-vf", "scale=320:-2", "-frames:v", "1", small });
            var source = PhotoNormalizer.ReadPngSize(small);
            var first = await upscaler.UpscaleAsync(source, 960, dir, CancellationToken.None);
            Assert.Equal(960, first.Width);
            Assert.True(first.Height > 500);
            var stamp = File.GetLastWriteTimeUtc(first.Path);
            var second = await upscaler.UpscaleAsync(source, 960, dir, CancellationToken.None);
            Assert.Equal(first.Path, second.Path);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(second.Path));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
