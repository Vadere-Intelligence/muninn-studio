using System.Globalization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using SkiaSharp;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Colour matrices of the source videos: untagged HD is BT.709, untagged SD BT.601, and stills keep their colours.</summary>
public sealed class VideoColourTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-colour-" + Guid.NewGuid().ToString("N"));

    public VideoColourTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Theory]
    [InlineData("bt709", 640, 480, "bt709")]
    [InlineData("smpte170m", 1920, 1080, "bt601")]
    [InlineData("bt470bg", 1920, 1080, "bt601")]
    [InlineData("bt2020nc", 3840, 2160, "bt2020")]
    [InlineData("unknown", 1920, 1080, "bt709")]
    [InlineData(null, 1080, 1920, "bt709")]
    [InlineData("", 1280, 720, "bt709")]
    [InlineData("unknown", 720, 576, "bt601")]
    [InlineData("unknown", 640, 480, "bt601")]
    public void TheMatrixFollowsTheTagAndFallsBackOnTheSize(string? tag, int width, int height, string expected)
    {
        Assert.Equal(expected, VideoFx.MatrixFor(tag, width, height));
    }

    [Fact]
    public void AnHdrClipIsReadAsBt709AfterItsToneMapping()
    {
        var clip = new Clip { Id = "c", Kind = ClipKind.Video, Source = "/m/v.mov", Hdr = true, Duration = 2 };
        Assert.StartsWith("in_color_matrix=bt709:", VideoFx.ColorOptions(clip, new VideoPrep(false, null, SourceMatrix: "bt2020")), StringComparison.Ordinal);
        Assert.StartsWith("in_color_matrix=bt601:", VideoFx.ColorOptions(clip with { Hdr = false }, new VideoPrep(false, null, SourceMatrix: "bt601")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUntaggedHdVideoIsNotConvertedAsIfItWereBt601()
    {
        // An untagged 1920x1080 file holding BT.709 green 00 c0 00 (screen recordings, files re-encoded by messaging apps).
        var source = await GreenAsync("hd.mp4", 1920, 1080, "bt709");
        var clip = Clip(source, 1920, 1080);
        var output = new OutputSettings { Width = 640, Height = 360, Fps = new Fps(25, 1) };
        var asset = await VideoNormalizer.NormalizeAsync(clip, output, 5, Path.Combine(_dir, "cache"));
        // Before the fix this came out as 0b db 01.
        AssertGreen(await CentreAsync(asset.Path, "bt709", "tv"));
    }

    [Fact]
    public async Task AnUntaggedSdVideoStillReadsAsBt601()
    {
        var source = await GreenAsync("sd.mp4", 640, 480, "bt601");
        var clip = Clip(source, 640, 480);
        var output = new OutputSettings { Width = 640, Height = 480, Fps = new Fps(25, 1) };
        var asset = await VideoNormalizer.NormalizeAsync(clip, output, 5, Path.Combine(_dir, "cache"));
        AssertGreen(await CentreAsync(asset.Path, "bt709", "tv"));
    }

    [Fact]
    public async Task StillsOfAnUntaggedHdVideoKeepTheirGreenInPngAndJpeg()
    {
        var source = await GreenAsync("still.mp4", 1920, 1080, "bt709");
        var clip = Clip(source, 1920, 1080);
        foreach (var name in new[] { "frame.png", "frame.jpg" })
        {
            var path = Path.Combine(_dir, name);
            await VideoStills.ExtractSourceAsync(clip, 0.1, path, CancellationToken.None);
            using var bitmap = SKBitmap.Decode(path);
            var c = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            // A JPEG used to be written with BT.709 coefficients that every JPEG decoder reads as BT.601 (0d de 03).
            AssertGreen((c.Red, c.Green, c.Blue));
        }
    }

    private static Clip Clip(string source, int width, int height)
    {
        return new Clip { Id = "c1", Kind = ClipKind.Video, Source = source, SourceWidth = width, SourceHeight = height, In = 0, Duration = 0.2, Fit = FitMode.Cover };
    }

    private static void AssertGreen((int R, int G, int B) p)
    {
        Assert.True(p.R < 10 && p.B < 10 && Math.Abs(p.G - 192) <= 10, $"expected about 00 c0 00, got {p}");
    }

    /// <summary>A pure green clip encoded with <paramref name="matrix"/> and its colour tags removed.</summary>
    private async Task<string> GreenAsync(string name, int width, int height, string matrix)
    {
        var path = Path.Combine(_dir, name);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[]
        {
            "-v", "error", "-y", "-f", "lavfi", "-i", $"color=c=0x00c000:s={width}x{height}:r=25:d=0.4",
            "-vf", $"scale=out_color_matrix={matrix}:out_range=tv,format=yuv420p,setparams=colorspace=unknown:color_primaries=unknown:color_trc=unknown",
            "-c:v", "libx264", "-crf", "8", path,
        });
        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=color_space", "-of", "csv=p=0", path });
        Assert.DoesNotContain(matrix, probe.StdOut, StringComparison.Ordinal);
        return path;
    }

    private async Task<(int R, int G, int B)> CentreAsync(string video, string matrix, string range)
    {
        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", video });
        var size = probe.StdOut.Trim().Split(',');
        var (w, h) = (int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture));
        var raw = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".rgb");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", video, "-frames:v", "1", "-vf", $"scale=in_color_matrix={matrix}:in_range={range},format=rgb24", "-f", "rawvideo", raw });
        var rgb = File.ReadAllBytes(raw);
        var i = (((h / 2) * w) + (w / 2)) * 3;
        return (rgb[i], rgb[i + 1], rgb[i + 2]);
    }
}
