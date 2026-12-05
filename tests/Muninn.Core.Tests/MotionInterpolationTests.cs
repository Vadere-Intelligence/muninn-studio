using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Core.Tests;

public sealed class MotionInterpolationTests
{
    private static Clip VideoClip(VideoEdit edit, double duration = 4)
    {
        return new Clip { Id = "c1", Kind = ClipKind.Video, Source = "/tmp/none.mp4", SourceWidth = 1920, SourceHeight = 1080, Duration = duration, Video = edit };
    }

    private static readonly OutputSettings Out30 = new() { Fps = new Fps(30, 1) };
    private static readonly OutputSettings Out60Smooth = new() { Fps = new Fps(60, 1), SmoothFrames = true };

    [Fact]
    public void AutoUsesRifeOnlyBelowThreeQuartersWithTheModel()
    {
        Assert.Equal(SlowMotionQuality.Rife, MotionInterpolation.Resolve(SlowMotionQuality.Auto, 0.5, true));
        Assert.Equal(SlowMotionQuality.Blend, MotionInterpolation.Resolve(SlowMotionQuality.Auto, 0.8, true));
        Assert.Equal(SlowMotionQuality.Blend, MotionInterpolation.Resolve(SlowMotionQuality.Auto, 0.5, false));
        Assert.Equal(SlowMotionQuality.Blend, MotionInterpolation.Resolve(SlowMotionQuality.Rife, 0.5, false));
        Assert.Equal(SlowMotionQuality.Flow, MotionInterpolation.Resolve(SlowMotionQuality.Flow, 0.5, true));
    }

    [Fact]
    public void TimestepScheduleHitsSourceFramesAndFractionsBetween()
    {
        // 30 fps source slowed to a quarter: output frame j sits at source frame j/4.
        for (var j = 0; j < 12; j++)
        {
            var p = MotionInterpolation.Position(j / 30.0 * 0.25, 30, 0);
            Assert.Equal(j / 4, p.Index);
            Assert.Equal(j % 4 * 0.25, p.T, 6);
            Assert.Equal(j % 4 == 0, p.IsWhole);
        }
    }

    [Fact]
    public void PositionSnapsNearWholeFramesAndHoldsTheLastFrame()
    {
        Assert.True(MotionInterpolation.Position(10.01 / 30, 30, 0).IsWhole);
        var up = MotionInterpolation.Position(9.99 / 30, 30, 0);
        Assert.Equal(10, up.Index);
        Assert.True(up.IsWhole);
        var end = MotionInterpolation.Position(500.0 / 30, 30, 100);
        Assert.Equal(99, end.Index);
        Assert.True(end.IsWhole);
        Assert.Equal(0, MotionInterpolation.Position(-1, 30, 0).Index);
    }

    [Fact]
    public void StageIsNeededForRifeSlowMotionAndForSmoothedFrameRates()
    {
        Assert.True(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 0.25 }), Out30, 30, true));
        Assert.False(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 0.25 }), Out30, 30, false));
        Assert.False(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 0.25, SlowQuality = SlowMotionQuality.Flow }), Out30, 30, true));
        Assert.False(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 0.85 }), Out30, 30, true));
        Assert.True(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 0.85, SlowQuality = SlowMotionQuality.Rife }), Out30, 30, true));
        Assert.False(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Speed = 4 }), Out30, 30, true));
        Assert.False(MotionInterpolation.NeedsStage(VideoClip(new VideoEdit { Freeze = true }), Out30, 30, true));

        // Frame-rate up-conversion: only when asked for, with the model, and when the output clearly has more frames.
        var plain = VideoClip(new VideoEdit());
        Assert.True(MotionInterpolation.NeedsStage(plain, Out60Smooth, 30, true));
        Assert.True(MotionInterpolation.NeedsStage(plain, Out60Smooth, 24, true));
        Assert.False(MotionInterpolation.NeedsStage(plain, Out60Smooth, 60, true));
        Assert.False(MotionInterpolation.NeedsStage(plain, Out60Smooth, 30, false));
        Assert.False(MotionInterpolation.NeedsStage(plain, Out60Smooth with { SmoothFrames = false }, 30, true));
    }

    [Fact]
    public void StageFramesRoundUpExceptForReversedClips()
    {
        Assert.Equal(120, MotionInterpolation.StageFrames(VideoClip(new VideoEdit()), 101));
        Assert.Equal(101, MotionInterpolation.StageFrames(VideoClip(new VideoEdit { Reverse = true }), 101));
    }

    [Fact]
    public void StageCacheKeyFollowsWhatChangesThePicture()
    {
        var dir = Path.Combine(Path.GetTempPath(), "claude-rife-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.mp4");
            File.WriteAllText(file, "x");
            var clip = VideoClip(new VideoEdit { Speed = 0.25 }) with { Source = file };
            var key = MotionInterpolation.StagePath(clip, Out30, 120, "scale", dir);
            Assert.Equal(key, MotionInterpolation.StagePath(clip, Out30, 120, "scale", dir));
            Assert.NotEqual(key, MotionInterpolation.StagePath(clip with { Video = new VideoEdit { Speed = 0.5 } }, Out30, 120, "scale", dir));
            Assert.NotEqual(key, MotionInterpolation.StagePath(clip with { In = 1 }, Out30, 120, "scale", dir));
            Assert.NotEqual(key, MotionInterpolation.StagePath(clip, Out30, 150, "scale", dir));
            Assert.NotEqual(key, MotionInterpolation.StagePath(clip, Out30, 120, "scale,hflip", dir));
            Assert.NotEqual(key, MotionInterpolation.StagePath(clip, new OutputSettings { Fps = new Fps(60, 1) }, 120, "scale", dir));
            // The slow-motion quality is not part of it (only Rife makes stages), and neither is the length the clip is trimmed to beyond the frames.
            Assert.Equal(key, MotionInterpolation.StagePath(clip with { Video = new VideoEdit { Speed = 0.25, SlowQuality = SlowMotionQuality.Rife } }, Out30, 120, "scale", dir));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public void ChainWithAStageFileOnlyHasTheTail()
    {
        var clip = VideoClip(new VideoEdit { Speed = 0.25, Reverse = true });
        var prep = new VideoPrep(false, null, StageFile: "/cache/rife/x.mp4");
        var filter = VideoFx.BuildFilter(clip, Out30, prep);
        Assert.Equal("reverse,setsar=1,format=yuv420p,tpad=stop=-1:stop_mode=clone", filter);
        var stage = VideoFx.BuildFilter(clip, Out30, null, stageOnly: true);
        Assert.Contains("scale=", stage);
        Assert.DoesNotContain("setpts", stage);
        Assert.DoesNotContain("minterpolate", stage);
        Assert.Equal(new List<string> { "-i", "/cache/rife/x.mp4" }, VideoFx.InputArgs(clip, 100, Out30.Fps, prep));
    }

    [Fact]
    public void WithoutTheModelAutoQualityBlends()
    {
        var filter = VideoFx.BuildFilter(VideoClip(new VideoEdit { Speed = 0.25 }), Out30);
        Assert.Contains("minterpolate=fps=30/1:mi_mode=blend", filter);
    }
}
