using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class TimelineTests
{
    private static RenderPlan Plan(long seed = 3)
    {
        var project = TestData.Project(seed);
        return TimelineResolver.Resolve(project.Films[0], project.Output, c => new ResolvedAsset("/cache/" + c.Id, 1920, 1080));
    }

    [Fact]
    public void ClipsTileTheTimelineAndOverlapOnlyInTransitions()
    {
        var plan = Plan();
        Assert.Equal(0, plan.Clips[0].StartFrame);
        var last = plan.Clips[^1];
        Assert.Equal(plan.TotalFrames, last.StartFrame + last.Frames);

        for (var i = 0; i < plan.Clips.Count - 1; i++)
        {
            var a = plan.Clips[i];
            var b = plan.Clips[i + 1];
            var overlap = (a.StartFrame + a.Frames) - b.StartFrame;
            Assert.True(overlap >= 0, "gap between clips");
            var t = plan.Transitions.SingleOrDefault(x => x.FromClip == a.Id);
            if (overlap > 0)
            {
                Assert.NotNull(t);
                Assert.Equal(overlap, t!.Frames);
                Assert.Equal(b.StartFrame, t.StartFrame);
            }
        }
    }

    [Fact]
    public void EveryFrameHasOneLayerOrTwoDuringATransition()
    {
        var plan = Plan();
        for (var f = 0; f < plan.TotalFrames; f++)
        {
            var state = TimelineResolver.Describe(plan, f);
            if (state.Transition is null)
            {
                Assert.Single(state.Layers);
            }
            else
            {
                Assert.Equal(2, state.Layers.Count);
                Assert.InRange(state.Progress, 0.0, 1.0);
            }

            foreach (var layer in state.Layers)
            {
                var clip = plan.Clips.Single(c => c.Id == layer.ClipId);
                Assert.InRange(layer.LocalFrame, 0, clip.Frames - 1);
            }
        }
    }

    [Fact]
    public void TransitionProgressIncreasesFromNearZeroToNearOne()
    {
        var plan = Plan();
        var t = plan.Transitions.First(x => x.Frames >= 8);
        double previous = 0;
        for (var f = t.StartFrame; f < t.StartFrame + t.Frames; f++)
        {
            var p = TimelineResolver.Describe(plan, f).Progress;
            Assert.True(p > previous);
            previous = p;
        }

        Assert.True(TimelineResolver.Describe(plan, t.StartFrame).Progress < 0.15);
        Assert.True(previous > 0.85);
    }

    [Fact]
    public void FadeFromAndToBlack()
    {
        var plan = Plan();
        Assert.True(TimelineResolver.Describe(plan, 0).Fade < 0.1);
        Assert.Equal(1.0, TimelineResolver.Describe(plan, plan.TotalFrames / 2).Fade);
        Assert.True(TimelineResolver.Describe(plan, plan.TotalFrames - 1).Fade < 0.1);
    }

    [Fact]
    public void KenBurnsInterpolatesBetweenTheEndpoints()
    {
        var kb = new KenBurns { From = new Rect(0, 0, 1, 1), To = new Rect(0.2, 0.1, 0.8, 0.8), Easing = Easing.EaseInOut };
        var start = TimelineResolver.KenBurnsAt(kb, 0, 101);
        var mid = TimelineResolver.KenBurnsAt(kb, 50, 101);
        var end = TimelineResolver.KenBurnsAt(kb, 100, 101);
        Assert.Equal(kb.From.X, start.X, 6);
        Assert.Equal(kb.To.W, end.W, 6);
        Assert.Equal(0.9, mid.W, 6);
        Assert.Equal(0.1, mid.X, 6);
    }

    [Fact]
    public void ClipStartsFollowTheTransitionOverlap()
    {
        var film = TestData.Project(7).Films[0];
        var starts = TimelineResolver.ClipStarts(film);
        for (var i = 1; i < starts.Length; i++)
        {
            var expected = starts[i - 1] + film.Tracks.Visual[i - 1].Duration - film.Tracks.Visual[i - 1].Transition!.Duration;
            Assert.Equal(expected, starts[i], 9);
        }
    }

    [Fact]
    public void ChaptersAreWrittenAsFfMetadata()
    {
        var film = TestData.Project(3).Films[0];
        var text = RenderPipeline.BuildFfMetadata(film, 113);
        Assert.StartsWith(";FFMETADATA1", text);
        Assert.Equal(2, text.Split("[CHAPTER]").Length - 1);
        Assert.Contains("START=0", text);
        Assert.Contains("END=113000", text);
    }

    [Fact]
    public void ChaptersJsonListsEveryChapter()
    {
        var project = TestData.Project(3);
        var plan = TimelineResolver.Resolve(project.Films[0], project.Output, c => new ResolvedAsset("x", 1, 1));
        var file = RenderPipeline.BuildChaptersFile(project.Films[0], plan, "/out/film.mp4");
        Assert.Equal(2, file.Chapters.Count);
        Assert.Equal("film.mp4", file.Video);
        Assert.Equal("00:00:00.000", file.Chapters[0].Timecode);
    }

    [Fact]
    public void AudioGraphHasCrossfadeAdelayDuckingAndLoudnorm()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("x", 1, 1));
        var args = AudioMixer.BuildArgs(film, plan, "/out/a.wav");
        var graph = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("acrossfade", graph);
        Assert.Contains("adelay", graph);
        Assert.Contains("sidechaincompress", graph);
        Assert.Contains("loudnorm=I=-16", graph);
        Assert.Contains("afade=t=out", graph);
    }

    [Fact]
    public void DuckingCanBeSwitchedOff()
    {
        var project = TestData.Project(3);
        var film = project.Films[0] with { Ducking = new Ducking { Enabled = false } };
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("x", 1, 1));
        var graph = AudioMixer.BuildArgs(film, plan, "/out/a.wav").Single(a => a.Contains("loudnorm"));
        Assert.DoesNotContain("sidechaincompress", graph);
    }
}

public class AudioMixTests
{
    [Fact]
    public void OriginalOnlyMixHasNoMusicAndNoDucking()
    {
        var film = TestData.Project(3).Films[0];
        var withSound = film with
        {
            Tracks = film.Tracks with
            {
                Visual = film.Tracks.Visual.Select(c => c.Kind == Muninn.Core.Model.ClipKind.Video ? c with { HasAudio = true, Volume = 1 } : c).ToList(),
                Audio = film.Tracks.Audio.Where(a => a.Kind == Muninn.Core.Model.AudioTrackKind.Music).Concat(new[] { new Muninn.Core.Model.AudioTrack { Id = "original", Kind = Muninn.Core.Model.AudioTrackKind.Original } }).ToList(),
            },
        };
        var plan = Muninn.Core.Timeline.TimelineResolver.Resolve(withSound, TestData.Project(3).Output, c => new Muninn.Core.Timeline.ResolvedAsset(c.Source, 1920, 1080));
        Assert.True(Muninn.Core.Pipeline.AudioMixer.HasOriginalSound(withSound));

        var full = string.Join(' ', Muninn.Core.Pipeline.AudioMixer.BuildArgs(withSound, plan, "x.wav"));
        Assert.Contains("acrossfade", full);
        Assert.Contains("sidechaincompress", full);

        var original = string.Join(' ', Muninn.Core.Pipeline.AudioMixer.BuildArgs(withSound, plan, "x.wav", Muninn.Core.Pipeline.AudioMix.OriginalOnly));
        Assert.DoesNotContain("acrossfade", original);
        Assert.DoesNotContain("sidechaincompress", original);
        Assert.DoesNotContain("a.mp3", original);
        Assert.Contains("loudnorm", original);
    }

    [Fact]
    public void MutedVideosHaveNoOriginalSound()
    {
        var film = TestData.Project(3).Films[0];
        var muted = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c with { HasAudio = true, Volume = 0 }).ToList() } };
        Assert.False(Muninn.Core.Pipeline.AudioMixer.HasOriginalSound(muted));
    }
}

public class ResolutionTests
{
    [Theory]
    [InlineData("720p", 1280, 720)]
    [InlineData("1080p", 1920, 1080)]
    [InlineData("2160p", 3840, 2160)]
    [InlineData("4K", 3840, 2160)]
    [InlineData("UHD", 3840, 2160)]
    [InlineData("2560x1440", 2560, 1440)]
    public void ResolutionNamesParse(string text, int width, int height)
    {
        Assert.True(OutputSettings.TryParseResolution(text, out var w, out var h));
        Assert.Equal((width, height), (w, h));
    }

    [Theory]
    [InlineData("")]
    [InlineData("huge")]
    [InlineData("1919x1080")]
    [InlineData("0x0")]
    public void BadResolutionsAreRejected(string text)
    {
        Assert.False(OutputSettings.TryParseResolution(text, out _, out _));
        Assert.Throws<ArgumentException>(() => new OutputSettings().WithResolution(text));
    }

    [Fact]
    public void WithResolutionKeepsTheFrameRate()
    {
        var output = new OutputSettings { Fps = new Fps(24000, 1001) }.WithResolution("2160p");
        Assert.Equal((3840, 2160), (output.Width, output.Height));
        Assert.Equal(new Fps(24000, 1001), output.Fps);
    }
}
