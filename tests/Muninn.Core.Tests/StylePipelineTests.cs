using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Core.Tests;

public class StylePipelineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-sp-" + Guid.NewGuid().ToString("N"));
    private readonly IPhotoStylizer? _previous = PhotoStylizers.Default;

    public StylePipelineTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        PhotoStylizers.Default = _previous;
        TestFiles.DeleteDirectory(_dir);
    }

    private static Clip PhotoWith(Look? look, string source = "a.jpg")
    {
        return new Clip { Id = "c1", Duration = 3, Kind = ClipKind.Photo, Source = source, SourceWidth = 4000, SourceHeight = 3000, Look = look };
    }

    private sealed class FakeStylizer : IPhotoStylizer, IPhotoColorizer
    {
        public List<string> Steps { get; } = new();

        public double LastAmount { get; private set; }

        public HashSet<string> Installed { get; } = new() { "mosaic", "candy" };

        public bool Available => true;

        public bool IsAvailable(string styleId) => Installed.Contains(styleId);

        public Task<NormalizedAsset> StyleAsync(NormalizedAsset source, string styleId, double amount, string cacheDir, CancellationToken ct)
        {
            LastAmount = amount;
            Steps.Add("style:" + styleId);
            return Task.FromResult(source with { Path = source.Path + "+" + styleId });
        }

        public Task<string> PreviewAsync(string sourcePath, string styleId, int side, string cacheDir, CancellationToken ct) => Task.FromResult(sourcePath);

        public Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
        {
            Steps.Add("colour");
            return Task.FromResult(source with { Path = source.Path + "+colour" });
        }
    }

    [Fact]
    public void StylePolicyReadsTheClipLookAndOnlyForPhotos()
    {
        var clip = PhotoWith(new Look { ArtStyle = "mosaic", ArtStyleAmount = 0.62 });
        Assert.True(StylePolicy.Wants(clip));
        Assert.Equal(0.6, StylePolicy.Amount(clip), 6);
        Assert.Equal(StylePolicy.DefaultAmount, StylePolicy.Amount(PhotoWith(new Look { ArtStyle = "candy" })), 6);
        Assert.False(StylePolicy.Wants(PhotoWith(new Look { ArtStyle = "nope" })));
        Assert.False(StylePolicy.Wants(PhotoWith(null)));
        Assert.False(StylePolicy.Wants(clip with { Kind = ClipKind.Video }));
    }

    [Fact]
    public void TheLookCarriesTheStyleThroughTheProjectJson()
    {
        var project = new Project { Films = new List<Film> { new() { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = new List<Clip> { PhotoWith(new Look { ArtStyle = "udnie", ArtStyleAmount = 0.7 }) } } } } };
        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"artStyle\": \"udnie\"", json);
        Assert.Contains("\"artStyleAmount\"", json);
        var back = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!;
        Assert.Equal("udnie", back.ArtStyle);
        Assert.Equal(0.7, back.ArtStyleAmount);
    }

    [Fact]
    public async Task TheStyleIsTheLastStepAfterTheColour()
    {
        var steps = new FakeStylizer();
        PhotoStylizers.Default = steps;
        var clip = PhotoWith(new Look { Colorize = true, ArtStyle = "candy", ArtStyleAmount = 0.5, Upscale = "off" });
        var result = await PhotoPipeline.EnhanceAsync(clip, new NormalizedAsset("p.png", 3000, 2000), new OutputSettings(), null, null, steps, "f", _dir, _ => { }, CancellationToken.None);
        Assert.Equal(new[] { "colour", "style:candy" }, steps.Steps);
        Assert.Equal("p.png+colour+candy", result.Path);
        Assert.Equal(0.5, steps.LastAmount, 6);
    }

    [Fact]
    public async Task AStyleWhoseModelIsMissingLeavesThePhotoAlone()
    {
        var steps = new FakeStylizer();
        PhotoStylizers.Default = steps;
        var asset = new NormalizedAsset("p.png", 3000, 2000);
        var result = await PhotoPipeline.EnhanceAsync(PhotoWith(new Look { ArtStyle = "udnie", Upscale = "off" }), asset, new OutputSettings(), null, null, null, "f", _dir, _ => { }, CancellationToken.None);
        Assert.Empty(steps.Steps);
        Assert.Equal(asset, result);
    }

    [Fact]
    public void ThePreviewWaitsForTheStyleOnlyWhenItsModelIsInstalled()
    {
        PhotoStylizers.Default = new FakeStylizer();
        Assert.True(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { ArtStyle = "mosaic" }), null, null));
        Assert.False(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { ArtStyle = "udnie" }), null, null));
        Assert.False(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { Contrast = 0.2 }), null, null));
        PhotoStylizers.Default = null;
        Assert.False(PhotoPipeline.NeedsPreviewProcessing(PhotoWith(new Look { ArtStyle = "mosaic" }), null, null));
    }

    [Fact]
    public void ThePreviewMarkerSeparatesStyleAndStrengthAndLeavesOlderKeysAlone()
    {
        var file = Path.Combine(_dir, "a.jpg");
        File.WriteAllText(file, "x");
        var output = new OutputSettings();
        var plain = PhotoPipeline.PreviewMarkerPath(PhotoWith(new Look { Colorize = true }, file), output, _dir);
        var styled = PhotoPipeline.PreviewMarkerPath(PhotoWith(new Look { Colorize = true, ArtStyle = "mosaic" }, file), output, _dir);
        Assert.NotEqual(plain, styled);
        Assert.NotEqual(styled, PhotoPipeline.PreviewMarkerPath(PhotoWith(new Look { Colorize = true, ArtStyle = "candy" }, file), output, _dir));
        Assert.NotEqual(styled, PhotoPipeline.PreviewMarkerPath(PhotoWith(new Look { Colorize = true, ArtStyle = "mosaic", ArtStyleAmount = 0.4 }, file), output, _dir));
        Assert.Equal(styled, PhotoPipeline.PreviewMarkerPath(PhotoWith(new Look { Colorize = true, ArtStyle = "mosaic", Contrast = 0.4 }, file), output, _dir));
        Assert.Equal(string.Empty, StylePolicy.MarkerKey(PhotoWith(null)));
    }
}
