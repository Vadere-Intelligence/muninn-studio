using System.Globalization;
using Muninn.Core.Processing;
using SkiaSharp;
using Xunit;

namespace Muninn.Disc.Tests;

/// <summary>What a DVD player shows: BT.601 colours and the shape of a film that is not 16:9.</summary>
public sealed class DvdPictureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-dvdpic-" + Guid.NewGuid().ToString("N"));

    public DvdPictureTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task APortraitFilmIsPillarboxedAndItsGreenDecodesRightOnABt601Player()
    {
        // A BT.709 1080x1920 source, as the renderer writes it (tagged), holding pure green 00 c0 00.
        var source = Path.Combine(_dir, "portrait.mp4");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[]
        {
            "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=0x00c000:s=1080x1920:r=25:d=1",
            "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
            "-c:v", "libx264", "-crf", "10", source,
        });
        var wav = Path.Combine(_dir, "a.wav");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", "1", wav });
        var mpg = Path.Combine(_dir, "film.mpg");
        await ProcessRunner.RunCheckedAsync("ffmpeg", DvdEncoding.FilmArgs(source, new[] { wav }, mpg, DvdSystem.Pal));

        var (w, h, pixels) = await DecodeBt601Async(mpg);
        Assert.Equal(720, w);
        Assert.Equal(576, h);
        // The 9:16 picture fills about 324 of the 1024 display columns: the sides are black, the centre is green.
        AssertBlack(Pixel(pixels, w, 20, h / 2));
        AssertBlack(Pixel(pixels, w, w - 20, h / 2));
        AssertGreen(Pixel(pixels, w, w / 2, h / 2));
        AssertBlack(Pixel(pixels, w, w / 2 - 150, h / 2));
    }

    [Fact]
    public async Task TheStreamIsTaggedBt601ForPalAndNtsc()
    {
        var source = Path.Combine(_dir, "wide.mp4");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=320x180:r=25:d=0.5", "-c:v", "libx264", "-pix_fmt", "yuv420p", source });
        var wav = Path.Combine(_dir, "a.wav");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", "0.5", wav });
        foreach (var (system, space) in new[] { (DvdSystem.Pal, "bt470bg"), (DvdSystem.Ntsc, "smpte170m") })
        {
            var mpg = Path.Combine(_dir, system.Name + ".mpg");
            await ProcessRunner.RunCheckedAsync("ffmpeg", DvdEncoding.FilmArgs(source, new[] { wav }, mpg, system));
            var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=color_space,width,height,display_aspect_ratio", "-of", "default=nw=1", mpg });
            Assert.Contains("color_space=" + space, probe.StdOut);
            Assert.Contains("width=720", probe.StdOut);
            Assert.Contains("height=" + system.Height.ToString(CultureInfo.InvariantCulture), probe.StdOut);
            Assert.Contains("display_aspect_ratio=16:9", probe.StdOut);
        }
    }

    [Fact]
    public async Task AMenuPictureKeepsItsGreenOnABt601Player()
    {
        var png = Path.Combine(_dir, "menu.png");
        using (var bitmap = new SKBitmap(1920, 1080))
        {
            bitmap.Erase(new SKColor(0, 192, 0));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(png, data.ToArray());
        }

        var mpg = Path.Combine(_dir, "menu.mpg");
        await ProcessRunner.RunCheckedAsync("ffmpeg", DvdEncoding.MenuArgs(png, mpg, DvdSystem.Pal, 1));
        var (w, h, pixels) = await DecodeBt601Async(mpg);
        AssertGreen(Pixel(pixels, w, w / 2, h / 2));
    }

    private static void AssertBlack((int R, int G, int B) p)
    {
        Assert.True(p.R < 24 && p.G < 24 && p.B < 24, $"expected black, got {p}");
    }

    private static void AssertGreen((int R, int G, int B) p)
    {
        // The old BT.709 stream decoded as 0e de 04 here (about 30 levels too bright).
        Assert.True(p.R < 12 && p.B < 12 && Math.Abs(p.G - 192) <= 12, $"expected about 00 c0 00, got {p}");
    }

    private static (int R, int G, int B) Pixel(byte[] rgb, int width, int x, int y)
    {
        var i = (y * width + x) * 3;
        return (rgb[i], rgb[i + 1], rgb[i + 2]);
    }

    /// <summary>First frame decoded the way a set-top player does: BT.601, limited range, whatever the stream says.</summary>
    private async Task<(int Width, int Height, byte[] Rgb)> DecodeBt601Async(string video)
    {
        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", video });
        var size = probe.StdOut.Trim().Split(',');
        var raw = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".rgb");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", video, "-frames:v", "1", "-vf", "scale=in_color_matrix=bt601:in_range=tv,format=rgb24", "-f", "rawvideo", raw });
        return (int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture), File.ReadAllBytes(raw));
    }
}
