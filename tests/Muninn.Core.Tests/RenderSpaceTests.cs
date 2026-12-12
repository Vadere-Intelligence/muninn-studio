using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

[CollectionDefinition("DiskSpace", DisableParallelization = true)]
public sealed class DiskSpaceCollection
{
}

/// <summary>An export that cannot fit is refused before anything is drawn (review 02, I-9).</summary>
[Collection("DiskSpace")]
public sealed class RenderSpaceTests : IDisposable
{
    private readonly Func<string, (string Volume, long Free)?> _probe = DiskSpace.Probe;

    public void Dispose()
    {
        DiskSpace.Probe = _probe;
    }

    [Fact]
    public void AnHourOf4kDoesNotFitInTwoGigabytes()
    {
        var output = new OutputSettings { Width = 3840, Height = 2160, Fps = new Fps(25, 1) };
        var options = new RenderOptions { OutputPath = "/out/film.mp4" };
        DiskSpace.Probe = p => p.StartsWith("/cache", StringComparison.Ordinal) ? ("/cache", 2L << 30) : p.StartsWith("/out", StringComparison.Ordinal) ? ("/out", 1L << 40) : null;
        var error = Assert.Throws<NotEnoughSpaceException>(() => RenderPipeline.EnsureSpace(3600, output, options, "/cache/work/1", "/out/film.mp4"));
        Assert.Equal("/cache", error.Volume);
        Assert.Contains("/cache", error.Message, StringComparison.Ordinal);

        // A minute of 1080p fits.
        RenderPipeline.EnsureSpace(60, new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) }, options, "/cache/work/1", "/out/film.mp4");
    }

    [Fact]
    public void ADiskThatCannotBeToldIsNotChecked()
    {
        DiskSpace.Probe = p => p.StartsWith("/w", StringComparison.Ordinal) || p.StartsWith("/x", StringComparison.Ordinal) ? null : _probe(p);
        RenderPipeline.EnsureSpace(36000, new OutputSettings { Width = 7680, Height = 4320, Fps = new Fps(60, 1) }, new RenderOptions { OutputPath = "/x.mp4" }, "/w", "/x.mp4");
    }

    [Fact]
    public void TheRealProbeFindsTheDiskOfTheTempFolder()
    {
        var drive = DiskSpace.Probe(Path.GetTempPath());
        Assert.NotNull(drive);
        Assert.True(drive.Value.Free > 0);
    }
}
