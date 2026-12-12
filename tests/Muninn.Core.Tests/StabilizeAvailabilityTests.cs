using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

[CollectionDefinition("FfmpegCapabilities", DisableParallelization = true)]
public sealed class FfmpegCapabilitiesCollection
{
}

/// <summary>An ffmpeg without vid.stab (the macOS build): stabilising is reported, not skipped in silence, and never tried on every export.</summary>
[Collection("FfmpegCapabilities")]
public sealed class StabilizeAvailabilityTests : IDisposable
{
    private readonly Func<IReadOnlyCollection<string>?> _previous = FfmpegCapabilities.ListFilters;

    public void Dispose()
    {
        FfmpegCapabilities.ListFilters = _previous;
        FfmpegCapabilities.Reset();
    }

    private static void Without(params string[] missing)
    {
        var all = new[] { "scale", "fps", "vidstabdetect", "vidstabtransform", "zscale", "tonemap", "arnndn" };
        FfmpegCapabilities.ListFilters = () => all.Except(missing).ToList();
        FfmpegCapabilities.Reset();
    }

    private static Clip Shaky(string source)
    {
        return new Clip { Id = "c1", Kind = ClipKind.Video, Source = source, SourceWidth = 1920, SourceHeight = 1080, In = 0, Duration = 3, Video = new VideoEdit { Stabilize = StabilizeLevel.Normal, Deinterlace = false } };
    }

    [Fact]
    public void TheFilterListingIsParsed()
    {
        const string listing = "Filters:\n  T.. = Timeline support\n  | = Source or sink filter\n  ------\n TS aap               AA->A      Apply Affine Projection.\n .. vidstabdetect     V->V       Extract relative transformations.\n .. anullsrc          |->A       Null audio source.\n";
        Assert.Equal(new[] { "aap", "vidstabdetect", "anullsrc" }, FfmpegCapabilities.ParseFilters(listing));

        // ffmpeg 6 and older (the Ubuntu one): no dashed line under the legend.
        const string old = "Filters:\n  T.. = Timeline support\n  .S. = Slice threading\n  ..C = Command support\n  A = Audio input/output\n  | = Source or sink filter\n ... abench            A->A       Benchmark part of a filtergraph.\n .S. scale             V->V       Scale the input video size.\n";
        Assert.Equal(new[] { "abench", "scale" }, FfmpegCapabilities.ParseFilters(old));
    }

    [Fact]
    public void TheRealFfmpegIsReadWhateverItsVersion()
    {
        FfmpegCapabilities.ListFilters = _previous;
        FfmpegCapabilities.Reset();
        // scale is in every ffmpeg build; the made-up name in none, so a listing that was read at all says no to it.
        Assert.True(FfmpegCapabilities.HasFilter("scale"));
        Assert.False(FfmpegCapabilities.HasFilter("no-such-filter-here"));
    }

    [Fact]
    public async Task WithoutVidStabTheClipIsPreparedWithoutADetectPassAndSaysSo()
    {
        Without("vidstabdetect", "vidstabtransform");
        // The source does not exist: a detect pass would fail on it, so getting an answer proves no pass was run.
        var prep = await VideoFx.PrepareAsync(Shaky(Path.Combine(Path.GetTempPath(), "muninn-none-" + Guid.NewGuid().ToString("N") + ".mp4")), Path.GetTempPath(), CancellationToken.None);
        Assert.True(prep.StabilizeUnavailable);
        Assert.Null(prep.StabilizeFile);
        Assert.False(FfmpegCapabilities.Report()["stabilize"]);
        Assert.True(FfmpegCapabilities.Report()["hdr"]);
    }

    [Fact]
    public void TheExportNamesWhatItCouldNotDo()
    {
        var film = new Film { Id = "f1", Name = "Film", Tracks = new FilmTracks { Visual = new List<Clip> { Shaky("/m/a.mp4") } } };
        Without("vidstabdetect");
        Assert.Equal(new[] { Loc.T("core.stabilize.unavailable") }, RenderPipeline.Warnings(film));
        Without();
        Assert.Empty(RenderPipeline.Warnings(film));

        // A frozen scene is not stabilised anyway: nothing to say.
        Without("vidstabdetect");
        var frozen = film with { Tracks = new FilmTracks { Visual = new List<Clip> { Shaky("/m/a.mp4") with { Video = new VideoEdit { Stabilize = StabilizeLevel.Strong, Freeze = true } } } } };
        Assert.Empty(RenderPipeline.Warnings(frozen));
    }

    [Fact]
    public void AFailedRunIsRememberedSoTheFailingPassIsNotRepeated()
    {
        Without();
        Assert.True(FfmpegCapabilities.CanStabilize);
        FfmpegCapabilities.MarkMissing("vidstabdetect");
        Assert.False(FfmpegCapabilities.CanStabilize);
    }

    [Fact]
    public async Task CleaningAFileRefusesToStabiliseWithASentence()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-clean-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "a.mp4");
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=160x90:r=25:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", source });
            Without("vidstabdetect", "vidstabtransform");
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => MediaCleaner.CleanAsync(source, new CleanOptions(Stabilize: "normal"), null, null, CancellationToken.None));
            Assert.Equal(Loc.T("core.clean.noStabilize"), error.Message);
            Assert.False(File.Exists(MediaCleaner.OutputPath(source, ".mp4")));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
