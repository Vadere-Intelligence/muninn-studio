using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Tests;

/// <summary>Cheap frame differencing: moving, almost static or just shaky; and which frame of the clip is the still photo.</summary>
public sealed class MotionAnalysisTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-analysis-" + Guid.NewGuid().ToString("N"));

    public MotionAnalysisTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private const int W = MotionAnalysis.FrameWidth;
    private const int H = MotionAnalysis.FrameHeight;

    /// <summary>A smooth picture bigger than the frame (so it can be shifted), with a few edges.</summary>
    private static double Scene(int x, int y)
    {
        return 128 + (60 * Math.Sin(x / 3.1)) + (50 * Math.Cos(y / 2.3)) + (((x / 7) + (y / 5)) % 2 == 0 ? 25 : -25);
    }

    private static byte[] Frame(int shiftX, int shiftY, Random? noise = null, (int X, int Y)? block = null)
    {
        var frame = new byte[W * H];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var v = Scene(x + shiftX + 20, y + shiftY + 20) + (noise is null ? 0 : noise.NextDouble() - 0.5);
                if (block is { } b && x >= b.X && x < b.X + 8 && y >= b.Y && y < b.Y + 8)
                {
                    v = 250;
                }

                frame[(y * W) + x] = (byte)Math.Clamp(v, 0, 255);
            }
        }

        return frame;
    }

    [Fact]
    public void AClipWhereNothingChangesIsNotMoving()
    {
        var rng = new Random(1);
        var frames = Enumerable.Range(0, 30).Select(_ => Frame(0, 0, rng)).ToList();
        var result = MotionAnalysis.Evaluate(frames);
        Assert.False(result.Moving);
        Assert.True(result.Activity < 1.0, $"{result.Activity}");
    }

    [Fact]
    public void AShakingHandIsNotMovement()
    {
        var rng = new Random(2);
        var frames = Enumerable.Range(0, 30).Select(i => Frame(rng.Next(-2, 3), rng.Next(-2, 3), rng)).ToList();
        var result = MotionAnalysis.Evaluate(frames);
        Assert.True(result.RawDifference > result.Activity * 2, $"raw {result.RawDifference} aligned {result.Activity}");
        Assert.False(result.Moving, $"activity {result.Activity}, drift {result.Drift}");
    }

    [Fact]
    public void ASubjectThatMovesIsMovement()
    {
        var rng = new Random(3);
        var frames = Enumerable.Range(0, 30).Select(i => Frame(0, 0, rng, (2 + i, 10 + (i % 6)))).ToList();
        var result = MotionAnalysis.Evaluate(frames);
        Assert.True(result.Moving, $"activity {result.Activity}");
    }

    [Fact]
    public void ASlowPanIsMovementEvenThoughEachFrameLooksLikeTheLast()
    {
        var rng = new Random(4);
        var frames = Enumerable.Range(0, 30).Select(i => Frame(i / 2, 0, rng)).ToList();
        var result = MotionAnalysis.Evaluate(frames);
        Assert.True(result.Drift >= MotionAnalysis.DriftThreshold, $"drift {result.Drift}");
        Assert.True(result.Moving);
    }

    [Fact]
    public void TooFewFramesAreNotAClip()
    {
        Assert.False(MotionAnalysis.Evaluate(new List<byte[]>()).Moving);
        Assert.False(MotionAnalysis.Evaluate(new List<byte[]> { Frame(0, 0), Frame(5, 5) }).Moving);
        Assert.False(MotionAnalysis.Evaluate(new List<byte[]> { new byte[3], new byte[3], new byte[3] }).Moving);
    }

    [Fact]
    public void TheStillIsTheFrameThatLooksMostLikeIt()
    {
        var frames = Enumerable.Range(0, 20).Select(i => Frame(0, 0, null, (i * 2, 12))).ToList();
        var still = Frame(0, 0, new Random(5), (14, 12));
        var index = MotionAnalysis.BestMatch(still, frames, out var score);
        Assert.Equal(7, index);
        Assert.True(score < 3);
        Assert.Equal(-1, MotionAnalysis.BestMatch(still, new List<byte[]>(), out _));
    }

    [Fact]
    public void RawBytesAreCutIntoFrames()
    {
        var raw = new byte[(W * H * 3) + 17];
        Assert.Equal(3, MotionAnalysis.Split(raw).Count);
        Assert.Empty(MotionAnalysis.Split(new byte[10]));
    }

    // ---- real clips through ffmpeg ----

    private async Task<MotionSpec> SpecOf(string kind, double key = -1)
    {
        var video = await MotionSamples.VideoAsync(_dir, kind);
        return new MotionSpec { Kind = MotionKinds.Apple, Companion = video, Video = video, Seconds = 3, KeyTime = key };
    }

    [Theory]
    [InlineData("moving", true)]
    [InlineData("static", false)]
    [InlineData("shaky", false)]
    [InlineData("pan", true)]
    public async Task ClipsAreToldApart(string kind, bool moving)
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = Path.Combine(_dir, kind + ".jpg");
        File.WriteAllBytes(photo, await MotionSamples.JpegAsync(_dir));
        var spec = await SpecOf(kind, 1.0);
        var measured = await MotionAnalysis.AnalyseAsync(photo, spec, Path.Combine(_dir, "cache"));
        Assert.Equal(moving, measured.Moving);
        Assert.Equal(1.0, measured.KeyTime, 3);
    }

    [Theory]
    [InlineData("pixel-6-pro.jpg", null)]
    [InlineData("pixel-8a.jpg", null)]
    [InlineData("samsung-one-ui-5.jpg", null)]
    [InlineData("samsung-one-ui-6.jpg", false)] // a wall and a hand that sways: just shaky
    [InlineData("samsung-one-ui-6.heic", true)] // a light that comes on
    public async Task RealClipsAreMeasured(string name, bool? expected)
    {
        var folder = Environment.GetEnvironmentVariable("MUNINN_MOTION_SAMPLES");
        var path = folder is null ? null : Path.Combine(folder, name);
        if (path is null || !File.Exists(path) || !MotionSamples.HasFfmpeg())
        {
            return;
        }

        var cache = Path.Combine(_dir, "cache");
        var spec = (await MotionPhotos.ProbeAsync(path, cache))!;
        var measured = await MotionAnalysis.AnalyseAsync(path, spec, cache);
        Assert.NotNull(measured.Moving);
        if (expected is { } want)
        {
            Assert.Equal(want, measured.Moving);
        }
    }

    [Fact]
    public async Task TheStillIsFoundInTheClipWhenTheFileDoesNotSayWhere()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var video = await MotionSamples.VideoAsync(_dir, "moving");
        var photo = Path.Combine(_dir, "frame.jpg");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", "1.6", "-i", video, "-frames:v", "1", "-q:v", "2", photo });
        var spec = new MotionSpec { Kind = MotionKinds.Apple, Companion = video, Video = video, Seconds = 3, KeyTime = -1 };
        var cache = Path.Combine(_dir, "cache");
        var measured = await MotionAnalysis.AnalyseAsync(photo, spec, cache);
        Assert.InRange(measured.KeyTime, 1.4, 1.8);
        Assert.True(measured.Moving);

        // the answer is kept: a second ask does not decode again
        var again = await MotionAnalysis.AnalyseAsync(photo, spec, cache);
        Assert.Equal(measured.KeyTime, again.KeyTime);
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "motion"), "*.json"));
    }

    [Fact]
    public async Task APhotoThatLooksNothingLikeTheClipHasNoKeyMoment()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var photo = Path.Combine(_dir, "other.jpg");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=0xffe000:s=320x240", "-frames:v", "1", photo });
        var measured = await MotionAnalysis.AnalyseAsync(photo, await SpecOf("moving"), Path.Combine(_dir, "cache"));
        Assert.Equal(-1, measured.KeyTime);
    }

    [Fact]
    public async Task AClipThatCannotBeReadIsNotMoving()
    {
        var photo = Path.Combine(_dir, "none.jpg");
        File.WriteAllBytes(photo, new byte[100]);
        var broken = Path.Combine(_dir, "broken.mov");
        File.WriteAllBytes(broken, new byte[200]);
        var measured = await MotionAnalysis.AnalyseAsync(photo, new MotionSpec { Kind = MotionKinds.Apple, Companion = broken, Video = broken }, Path.Combine(_dir, "cache"));
        Assert.False(measured.Moving);
        var gone = await MotionAnalysis.AnalyseAsync(photo, new MotionSpec { Kind = MotionKinds.Google, Offset = 1, Length = 5000 }, Path.Combine(_dir, "cache"));
        Assert.False(gone.Moving);
    }
}
