using System.Diagnostics;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>A failed disc encode stops its siblings (review 02, M-15); quiet mixes are not pushed to programme level (M-2); long mixes are written as RF64 (ID-3).</summary>
public sealed class LinkedTasksTests
{
    [Fact]
    public async Task WhenOneOfThreeJobsFailsTheOthersAreCancelledAndItsErrorSurfaces()
    {
        var cancelled = 0;
        async Task Long(CancellationToken token)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(5), token);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref cancelled);
                throw;
            }
        }

        var watch = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => LinkedTasks.RunAllAsync(
            new Func<CancellationToken, Task>[] { Long, async _ => { await Task.Delay(50); throw new InvalidOperationException("x265 failed"); }, Long },
            CancellationToken.None));
        Assert.Equal("x265 failed", error.Message);
        Assert.Equal(2, cancelled);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void AQuietMixIsRaisedByTwelveDecibelsAtMost()
    {
        var quiet = new LoudnessMeasurement(-48.9, -30, 5, -59, 0);
        Assert.Equal(-36.9, AudioMixer.CapMakeUp(LoudnessSpec.File, quiet).IntegratedLufs, 1);
        Assert.Equal(-36.9, AudioMixer.CapMakeUp(LoudnessSpec.Disc, quiet).IntegratedLufs, 1);
        var normal = new LoudnessMeasurement(-20, -3, 7, -30, 0);
        Assert.Equal(-16, AudioMixer.CapMakeUp(LoudnessSpec.File, normal).IntegratedLufs);
        Assert.Equal(-23, AudioMixer.CapMakeUp(LoudnessSpec.Disc, normal).IntegratedLufs);
    }

    [Fact]
    public void TheMixIsWrittenAsRf64WhenItPassesFourGigabytes()
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/m/p.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = 4 };
        var film = new Film { Id = "f1", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
        var args = AudioMixer.BuildArgs(film, plan, "/out/a.wav");
        Assert.Equal("auto", args[args.IndexOf("-rf64") + 1]);
    }
}
