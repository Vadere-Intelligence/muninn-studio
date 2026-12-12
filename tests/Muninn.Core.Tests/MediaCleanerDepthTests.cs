using Muninn.Core.Media;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>«Limpiar un archivo» keeps a 10-bit HEVC video (an iPhone HDR clip) at 10 bits (review 02, M-13).</summary>
public sealed class MediaCleanerDepthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-clean-depth-" + Guid.NewGuid().ToString("N"));

    public MediaCleanerDepthTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void ATenBitHevcSourceKeepsTenBitsAndOthersStayAtEight()
    {
        Assert.Contains("yuv420p10le", MediaCleaner.BuildArguments("/v/a.mov", "/v/o.mp4", false, false, true, "hqdn3d=2:1.5:3:2.5", null, highBitDepth: true));
        Assert.DoesNotContain("yuv420p10le", MediaCleaner.BuildArguments("/v/a.mov", "/v/o.mp4", false, false, false, "hqdn3d=2:1.5:3:2.5", null, highBitDepth: true));
        Assert.DoesNotContain("yuv420p10le", MediaCleaner.BuildArguments("/v/a.mov", "/v/o.mp4", false, false, true, "hqdn3d=2:1.5:3:2.5", null));
    }

    [Fact]
    public async Task ADenoisedTenBitHevcClipComesOutAtTenBits()
    {
        var source = Path.Combine(_dir, "hdr.mov");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[]
        {
            "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=1", "-c:v", "libx265", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error",
            "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc", "-tag:v", "hvc1", source,
        });
        var output = await MediaCleaner.CleanAsync(source, new CleanOptions(ImageNoise: "light"), Path.Combine(_dir, "clean.mp4"), null, CancellationToken.None);
        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,pix_fmt", "-of", "csv=p=0", output });
        Assert.Equal("hevc,yuv420p10le", probe.StdOut.Trim());
    }
}
