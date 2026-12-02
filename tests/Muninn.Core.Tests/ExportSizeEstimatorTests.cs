using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

public class ExportSizeEstimatorTests
{
    [Fact]
    public void The_calibration_point_gives_the_measured_rate()
    {
        // 1080p25 libx264 crf 18: 11.1 Mbit/s measured; 60 s plus 192 kbit/s of sound.
        var size = ExportSizeEstimator.Estimate(60, 1920, 1080, 25, "mp4", "h264", 18);
        Assert.InRange(size.Bytes, 60 * 11_100_000 / 8 * 0.95, 60 * 11_500_000 / 8 * 1.05);
        Assert.True(size.Low < size.Bytes && size.Bytes < size.High);
    }

    [Fact]
    public void A_higher_crf_hevc_and_a_smaller_frame_make_smaller_files()
    {
        var base18 = ExportSizeEstimator.Estimate(60, 1920, 1080, 25, "mp4", "h264", 18).Bytes;
        Assert.True(ExportSizeEstimator.Estimate(60, 1920, 1080, 25, "mp4", "h264", 24).Bytes < base18 * 0.5);
        Assert.True(ExportSizeEstimator.Estimate(60, 1920, 1080, 25, "mp4", "hevc", 18).Bytes < base18);
        Assert.True(ExportSizeEstimator.Estimate(60, 1280, 720, 25, "mp4", "h264", 18).Bytes < base18);
        Assert.True(ExportSizeEstimator.Estimate(120, 1920, 1080, 25, "mp4", "h264", 18).Bytes > base18 * 1.9);
    }

    [Fact]
    public void Fixed_rate_formats_do_not_depend_on_crf_or_size()
    {
        var a = ExportSizeEstimator.Estimate(100, 1920, 1080, 25, "mpeg2", "h264", 18);
        var b = ExportSizeEstimator.Estimate(100, 1280, 720, 30, "mpeg2", "h264", 30);
        Assert.Equal(a.Bytes, b.Bytes);
        Assert.InRange(a.Bytes, 100 * 12_200_000 / 8, 100 * 12_400_000 / 8);
        Assert.InRange(ExportSizeEstimator.Estimate(100, 1920, 1080, 25, "wmv", "h264", 18).Bytes, 100 * 8_100_000 / 8, 100 * 8_400_000 / 8);
    }

    [Fact]
    public void ProRes_and_mjpeg_are_big()
    {
        var prores = ExportSizeEstimator.Estimate(10, 1920, 1080, 25, "prores", "h264", 18).Bytes;
        Assert.InRange(prores, 10 * 150_000_000 / 8, 10 * 175_000_000 / 8);
        var mjpeg = ExportSizeEstimator.Estimate(10, 1920, 1080, 25, "avi-mjpeg", "h264", 18).Bytes;
        Assert.InRange(mjpeg, 10 * 40_000_000 / 8, 10 * 45_000_000 / 8);
    }

    [Fact]
    public void An_empty_film_has_no_size()
    {
        Assert.Equal(0, ExportSizeEstimator.Estimate(0, 1920, 1080, 25, "mp4", "h264", 18).Bytes);
    }

    [Theory]
    [InlineData(1_234_000_000, "1,2 GB")]
    [InlineData(340_400_000, "340 MB")]
    public void Sizes_read_in_spanish(long bytes, string text)
    {
        Assert.Equal(text, ExportSizeEstimator.Format(bytes));
    }
}
