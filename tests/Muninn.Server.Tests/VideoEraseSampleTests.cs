using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>The frames <c>videoErase.propagate</c> sends back.</summary>
public sealed class VideoEraseSampleTests
{
    [Fact]
    public void AFlaggedStretchReplacesTheFirstSampleToo()
    {
        // frames 0..9, two samples (0 and 9); the follow gave up on frames 1-2: the nearest sample, frame 0 at index 0, must make room
        var picks = AppMethods.SamplePicks(2, 10, new[] { 1, 2 });
        Assert.Contains(1, picks);
        Assert.Equal(2, picks.Count);
    }
}
