using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Core.Tests;

public class ColorizePipelineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-cp-" + Guid.NewGuid().ToString("N"));

    public ColorizePipelineTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static Clip PhotoWith(Look? look, string source = "a.jpg")
    {
        return new Clip { Id = "c1", Duration = 3, Kind = ClipKind.Photo, Source = source, SourceWidth = 4000, SourceHeight = 3000, Look = look };
    }

    private sealed class Recorder : IPhotoEnhancer, IPhotoRestorer, IPhotoColorizer
    {
        public List<string> Steps { get; } = new();

        public bool Available => true;

        public double LastAmount { get; private set; }

        private NormalizedAsset Step(string name, NormalizedAsset source)
        {
            Steps.Add(name);
            return source with { Path = source.Path + "+" + name };
        }

        public Task<NormalizedAsset> CleanAsync(NormalizedAsset source, string cacheDir, CancellationToken ct) => Task.FromResult(Step("clean", source));

        public Task<NormalizedAsset> RestoreFacesAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct) => Task.FromResult(Step("faces", source));

        public Task<NormalizedAsset> UpscaleAsync(NormalizedAsset source, int targetLongSide, string cacheDir, CancellationToken ct) => Task.FromResult(Step("upscale", source));

        public Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
        {
            LastAmount = amount;
            return Task.FromResult(Step("colour", source));
        }
    }

    [Fact]
    public void ColorizePolicyReadsTheClipLook()
    {
        var clip = PhotoWith(new Look { Colorize = true, ColorizeAmount = 0.62 });
        Assert.True(ColorizePolicy.Wants(clip));
        Assert.Equal(0.6, ColorizePolicy.Amount(clip), 6);
        Assert.Equal(ColorizePolicy.DefaultAmount, ColorizePolicy.Amount(PhotoWith(new Look { Colorize = true })), 6);
        Assert.False(ColorizePolicy.Wants(PhotoWith(new Look { Colorize = false })));
        Assert.False(ColorizePolicy.Wants(PhotoWith(null)));
        Assert.False(ColorizePolicy.Wants(clip with { Kind = ClipKind.Video }));
    }

    [Fact]
    public void TheLookCarriesColorizeThroughTheProjectJson()
    {
        var project = new Project { Films = new List<Film> { new() { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = new List<Clip> { PhotoWith(new Look { Colorize = true, ColorizeAmount = 0.7 }) } } } } };
        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"colorize\": true", json);
        Assert.Contains("\"colorizeAmount\"", json);
        var back = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!;
        Assert.True(back.Colorize);
        Assert.Equal(0.7, back.ColorizeAmount);
    }

    [Fact]
    public async Task TheChainIsCleanThenUpscaleThenFacesThenColour()
    {
        var steps = new Recorder();
        var clip = PhotoWith(new Look { Restore = "old", Colorize = true, ColorizeAmount = 0.5 });
        var asset = new NormalizedAsset("p.png", 800, 600);
        var result = await PhotoPipeline.EnhanceAsync(clip, asset, new OutputSettings(), steps, steps, steps, "f", _dir, _ => { }, CancellationToken.None);
        Assert.Equal(new[] { "clean", "upscale", "faces", "colour" }, steps.Steps);
        Assert.Equal("p.png+clean+upscale+faces+colour", result.Path);
        Assert.Equal(0.5, steps.LastAmount, 6);
    }

    [Fact]
    public async Task ColourAloneSkipsTheRestorationSteps()
    {
        var steps = new Recorder();
        var clip = PhotoWith(new Look { Colorize = true, Upscale = "off" });
        var result = await PhotoPipeline.EnhanceAsync(clip, new NormalizedAsset("p.png", 3000, 2000), new OutputSettings(), steps, steps, steps, "f", _dir, _ => { }, CancellationToken.None);
        Assert.Equal(new[] { "colour" }, steps.Steps);
        Assert.Equal("p.png+colour", result.Path);
    }

    [Fact]
    public async Task APlainPhotoGoesThroughUntouched()
    {
        var steps = new Recorder();
        var asset = new NormalizedAsset("p.png", 3000, 2000);
        var result = await PhotoPipeline.EnhanceAsync(PhotoWith(null), asset, new OutputSettings(), steps, steps, steps, "f", _dir, _ => { }, CancellationToken.None);
        Assert.Empty(steps.Steps);
        Assert.Equal(asset, result);
    }

    [Fact]
    public void ThePreviewOnlyWaitsForStepsWhoseModelIsInstalled()
    {
        var steps = new Recorder();
        Assert.True(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { Colorize = true }), null, steps));
        Assert.False(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { Colorize = true }), steps, null));
        Assert.True(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { Restore = "faces" }), steps, null));
        Assert.False(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { Contrast = 0.3 }), steps, steps));
    }

    [Fact]
    public void ThePreviewMarkerDependsOnTheFileTheStepsAndTheFrameButNotOnOtherAdjustments()
    {
        var file = Path.Combine(_dir, "a.jpg");
        File.WriteAllText(file, "x");
        var output = new OutputSettings();
        var look = new Look { Colorize = true, ColorizeAmount = 0.8 };
        var a = PhotoPipeline.PreviewMarkerPath(PhotoWith(look, file), output, _dir);
        Assert.Equal(a, PhotoPipeline.PreviewMarkerPath(PhotoWith(look with { Contrast = 0.4, Vignette = 0.2 }, file), output, _dir));
        Assert.NotEqual(a, PhotoPipeline.PreviewMarkerPath(PhotoWith(look with { ColorizeAmount = 0.5 }, file), output, _dir));
        Assert.NotEqual(a, PhotoPipeline.PreviewMarkerPath(PhotoWith(look with { Restore = "old" }, file), output, _dir));
        Assert.NotEqual(a, PhotoPipeline.PreviewMarkerPath(PhotoWith(look, file), output with { Width = 1280, Height = 720 }, _dir));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));
        Assert.NotEqual(a, PhotoPipeline.PreviewMarkerPath(PhotoWith(look, file), output, _dir));
    }

    [Fact]
    public void ThePreviewMarkerIsOnlyReadWhileTheProcessedFileExists()
    {
        var file = Path.Combine(_dir, "a.jpg");
        File.WriteAllText(file, "x");
        var clip = PhotoWith(new Look { Colorize = true }, file);
        var output = new OutputSettings();
        Assert.Null(PhotoPipeline.ReadPreviewMarker(clip, output, _dir));
        var marker = PhotoPipeline.PreviewMarkerPath(clip, output, _dir);
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        var processed = Path.Combine(_dir, "done.png");
        File.WriteAllText(marker, processed);
        Assert.Null(PhotoPipeline.ReadPreviewMarker(clip, output, _dir));
        File.WriteAllText(processed, "y");
        Assert.Equal(processed, PhotoPipeline.ReadPreviewMarker(clip, output, _dir));
    }
}
