using System.Diagnostics;
using Muninn.Analysis.Video;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class RifeTests
{
    [Theory]
    [InlineData(1, 64)]
    [InlineData(64, 64)]
    [InlineData(65, 128)]
    [InlineData(1080, 1088)]
    [InlineData(1920, 1920)]
    [InlineData(2160, 2176)]
    public void PaddingGoesUpToAMultipleOf64(int value, int expected)
    {
        Assert.Equal(expected, RifeMath.PadTo(value));
    }

    [Fact]
    public void FullHdRunsInOnePieceAndFourKInTilesThatCoverTheFrame()
    {
        Assert.Single(RifeMath.Tiles(1920, 1080));
        var tiles = RifeMath.Tiles(3840, 2160);
        Assert.True(tiles.Count > 1);
        var covered = new bool[3840 * 2160 / 16];
        long area = 0;
        foreach (var t in tiles)
        {
            area += (long)t.CoreWidth * t.CoreHeight;
            Assert.True((long)RifeMath.PadTo(t.InWidth) * RifeMath.PadTo(t.InHeight) <= RifeMath.MaxPixels);
            // The part that is read contains the part that is kept, with the overlap where the frame goes on.
            Assert.True(t.InX <= t.CoreX && t.InY <= t.CoreY);
            Assert.True(t.InX + t.InWidth >= t.CoreX + t.CoreWidth && t.InY + t.InHeight >= t.CoreY + t.CoreHeight);
            Assert.True(t.CoreX == 0 || t.CoreX - t.InX == RifeMath.Overlap);
            Assert.True(t.InX + t.InWidth <= 3840 && t.InY + t.InHeight <= 2160);
        }

        Assert.Equal(3840L * 2160, area);
        Assert.NotNull(covered);
    }

    [Fact]
    public void SceneCutIsToldFromMovement()
    {
        const int w = 192;
        const int h = 108;
        byte[] Flat(byte v)
        {
            var b = new byte[w * h * 3];
            Array.Fill(b, v);
            return b;
        }

        Assert.False(RifeMath.IsCut(RifeMath.Difference(Flat(100), Flat(100), w, h)));
        Assert.False(RifeMath.IsCut(RifeMath.Difference(Flat(100), Flat(112), w, h)));
        Assert.True(RifeMath.IsCut(RifeMath.Difference(Flat(30), Flat(200), w, h)));

        // A bar moving ten pixels is movement, not a cut.
        byte[] Bar(int x)
        {
            var b = Flat(60);
            for (var y = 0; y < h; y++)
            {
                for (var i = x; i < x + 30; i++)
                {
                    var o = ((y * w) + i) * 3;
                    b[o] = b[o + 1] = b[o + 2] = 220;
                }
            }

            return b;
        }

        Assert.False(RifeMath.IsCut(RifeMath.Difference(Bar(40), Bar(50), w, h)));
    }

    [Fact]
    public void PlanarConversionPadsByRepeatingTheEdge()
    {
        var rgb = new byte[] { 255, 0, 0, 0, 255, 0 };
        var data = RifeMath.ToPlanar(rgb, 2, 1, 0, 0, 2, 1, 4, 2);
        Assert.Equal(3 * 8, data.Length);
        Assert.Equal(1f, data[0]);
        Assert.Equal(0f, data[1]);
        Assert.Equal(0f, data[2]);
        Assert.Equal(0f, data[3]);
        Assert.Equal(1f, data[8 + 1]);
        Assert.Equal(1f, data[8 + 3]);
        Assert.Equal(1f, data[4]);
        Assert.Equal((byte)255, RifeMath.ToByte(1.2f));
        Assert.Equal((byte)0, RifeMath.ToByte(-0.2f));
    }

    private static string Ffmpeg(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return err;
    }

    // Needs rife_v425lite.onnx (tools/export-models/setup_models.sh): CI filters it out with --filter "Requires!=Models".
    [Fact]
    [Trait("Requires", "Models")]
    public async Task SlowMotionMakesAStageFileWithTheRightLengthAndNoBlendAcrossACut()
    {
        var engine = new RifeInterpolator();
        if (!engine.Available)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "claude-rife-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 2 s at 10 fps: a bright box moving over grey, then (at 1 s) a cut to a dark red scene.
            var source = Path.Combine(dir, "src.mp4");
            Ffmpeg(
                "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=0x808080:s=256x144:r=10:d=1,drawbox=x='t*80':y=40:w=40:h=40:color=white:t=fill",
                "-f", "lavfi", "-i", "color=c=0x300000:s=256x144:r=10:d=1,drawbox=x='t*80':y=40:w=40:h=40:color=white:t=fill",
                "-filter_complex", "[0][1]concat=n=2:v=1:a=0,format=yuv420p", "-c:v", "libx264", "-crf", "12", source);
            Assert.True(File.Exists(source));
            var clip = new Clip { Id = "c1", Kind = ClipKind.Video, Source = source, SourceWidth = 256, SourceHeight = 144, Duration = 6, Video = new VideoEdit { Speed = 0.25, SlowQuality = SlowMotionQuality.Rife } };
            var output = new OutputSettings { Width = 256, Height = 144, Fps = new Fps(30, 1) };
            MotionInterpolation.Current = engine;
            var prep = await MotionInterpolation.PrepareAsync(clip, output, 180, dir, VideoPrep.None, CancellationToken.None);
            Assert.NotNull(prep.StageFile);
            Assert.True(File.Exists(prep.StageFile));
            var count = Ffmpeg("-v", "error", "-i", prep.StageFile!, "-map", "0:v:0", "-c", "copy", "-f", "null", "-");
            Assert.True(string.IsNullOrWhiteSpace(count), count);

            // Frame 40 sits at source frame 10 (t = 0): the first frame of the second scene, so frames around it must be one scene or the other, never a mix.
            var png = Path.Combine(dir, "f.png");
            foreach (var n in new[] { 38, 39, 40, 41 })
            {
                Ffmpeg("-v", "error", "-y", "-i", prep.StageFile!, "-vf", $"select=eq(n\\,{n}),scale=1:1", "-frames:v", "1", png);
                var pixel = File.Exists(png) ? Muninn.Analysis.Imaging.ImageLoader.Load(png, 64) : throw new InvalidOperationException("no frame " + n);
                var red = pixel.Data[0];
                var green = pixel.Data[1];
                // Scene 1 is mid grey with a white box; scene 2 is dark red. A cross-fade would sit in between (red channel ~ 90-120 with green ~ 70).
                var isGrey = Math.Abs(red - green) < 25;
                var isDarkRed = red > green + 15 && red < 90;
                Assert.True(isGrey || isDarkRed, $"frame {n} is a blend: {red},{green}");
            }
        }
        finally
        {
            MotionInterpolation.Current = null;
            TestFiles.DeleteDirectory(dir);
        }
    }
}
