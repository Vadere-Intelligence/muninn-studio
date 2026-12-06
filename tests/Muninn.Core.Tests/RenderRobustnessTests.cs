using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class RenderRobustnessTests
{
    [Fact]
    public void OnlyAGraphicsOutOfMemoryIsWorthARetryOnTheCpu()
    {
        Assert.True(Muninn.Core.Processing.Failures.IsGpuOutOfMemory(new InvalidOperationException("[ErrorCode:RuntimeException] BFCArena::AllocateRawInternal Failed to allocate memory")));
        Assert.False(Muninn.Core.Processing.Failures.IsGpuOutOfMemory(new OutOfMemoryException("Array dimensions exceeded supported range.")));
        Assert.False(Muninn.Core.Processing.Failures.IsGpuOutOfMemory(new AggregateException(new OutOfMemoryException())));
        Assert.False(Muninn.Core.Processing.Failures.IsGpuOutOfMemory(new InvalidOperationException("no")));
        Assert.True(Muninn.Core.Processing.Failures.IsOutOfMemory(new OutOfMemoryException()));
    }

    [Fact]
    public async Task WhenOneSideFailsTheOtherIsCancelledAndTheRealErrorSurfaces()
    {
        var siblingCancelled = false;
        Func<CancellationToken, Task> failing = _ => Task.FromException(new InvalidOperationException("audio failed"));
        Func<CancellationToken, Task> slow = async token =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), token);
            }
            catch (OperationCanceledException)
            {
                siblingCancelled = true;
                throw;
            }
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => LinkedTasks.RunTogetherAsync(failing, slow, CancellationToken.None));
        Assert.Equal("audio failed", ex.Message);
        Assert.True(siblingCancelled);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task TheSecondTaskFailingCancelsTheFirstToo()
    {
        Func<CancellationToken, Task> slow = token => Task.Delay(TimeSpan.FromSeconds(30), token);
        Func<CancellationToken, Task> failing = _ => Task.FromException(new InvalidOperationException("renderer failed"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => LinkedTasks.RunTogetherAsync(slow, failing, CancellationToken.None));
        Assert.Equal("renderer failed", ex.Message);
    }

    [Fact]
    public async Task CallerCancellationStaysACancellation()
    {
        using var cts = new CancellationTokenSource();
        Func<CancellationToken, Task> slow = token => Task.Delay(TimeSpan.FromSeconds(30), token);
        var run = LinkedTasks.RunTogetherAsync(slow, slow, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task BothSucceedingReturns()
    {
        await LinkedTasks.RunTogetherAsync(_ => Task.CompletedTask, _ => Task.CompletedTask, CancellationToken.None);
    }

    [Fact]
    public void PartPathIsUniqueBesideTheTargetAndKeepsTheExtension()
    {
        var target = Path.Combine(Path.GetTempPath(), "out", "film.mkv");
        var a = RenderPipeline.PartPath(target);
        var b = RenderPipeline.PartPath(target);
        Assert.NotEqual(a, b);
        Assert.Equal(Path.GetDirectoryName(target), Path.GetDirectoryName(a));
        Assert.EndsWith(".part.mkv", a);
        Assert.StartsWith("film.", Path.GetFileName(a));
    }

    [Fact]
    public void LoudnessIsMeasuredOnTheSameTrimmedChainThatIsApplied()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("x", 1, 1));
        foreach (var measure in new[] { true, false })
        {
            var args = AudioMixer.BuildArgs(film, plan, "/out/a.wav", loudness: new LoudnessSpec(-16), measureOnly: measure);
            var graph = args[args.IndexOf("-filter_complex") + 1];
            Assert.True(graph.IndexOf("atrim=end=", StringComparison.Ordinal) < graph.IndexOf("loudnorm", StringComparison.Ordinal) && graph.Contains("atrim=end=", StringComparison.Ordinal));
            Assert.Matches(@"atrim=end=[\d.]+,loudnorm", graph);
        }
    }

    [Fact]
    public void ChapterTimecodeRoundsToMilliseconds()
    {
        var project = TestData.Project(3);
        var film = project.Films[0] with { Chapters = new List<Chapter> { new("A", 10.04), new("B", 20.9996) } };
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("x", 1, 1));
        var file = RenderPipeline.BuildChaptersFile(film, plan, "/out/film.mp4");
        Assert.Equal("00:00:10.040", file.Chapters[0].Timecode);
        Assert.Equal("00:00:21.000", file.Chapters[1].Timecode);
    }
}
