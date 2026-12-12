using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using SkiaSharp;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>A preview whose processing failed shows the plain photo for a while, then is tried again.</summary>
[Collection("PhotoDefaults")]
public sealed class FailedPreviewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-failed-preview-" + Guid.NewGuid().ToString("N"));
    private readonly IPhotoColorizer? _colorizer = PhotoColorizers.Default;

    public FailedPreviewTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        PhotoColorizers.Default = _colorizer;
        TestFiles.DeleteDirectory(_dir);
    }

    private sealed class FullCard : IPhotoColorizer
    {
        public bool Available => true;

        public Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
        {
            throw new InvalidOperationException("Failed to allocate memory for requested buffer");
        }
    }

    [Fact]
    public async Task APassingFailureIsTriedAgainLater()
    {
        var file = Path.Combine(_dir, "a.jpg");
        using (var bitmap = new SKBitmap(64, 48))
        {
            bitmap.Erase(SKColors.Gray);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
            File.WriteAllBytes(file, data.ToArray());
        }

        var clip = new Clip { Id = "c1", Duration = 3, Kind = ClipKind.Photo, Source = file, SourceWidth = 64, SourceHeight = 48, Look = new Look { Colorize = true } };
        var output = new OutputSettings();
        PhotoColorizers.Default = new FullCard();
        await Assert.ThrowsAsync<InvalidOperationException>(() => PhotoPipeline.BuildPreviewAsync(clip, output, _dir, _ => { }, CancellationToken.None));

        // the editor stops waiting: the plain photo for now
        var plain = PhotoPipeline.ReadPreviewMarker(clip, output, _dir);
        Assert.NotNull(plain);
        Assert.True(File.Exists(plain));

        // a while later the job runs again instead of showing the photo without its colour until the look changes
        File.SetLastWriteTimeUtc(PhotoPipeline.PreviewMarkerPath(clip, output, _dir), DateTime.UtcNow - PhotoPipeline.FailedPreviewLife - TimeSpan.FromSeconds(5));
        Assert.Null(PhotoPipeline.ReadPreviewMarker(clip, output, _dir));
    }
}
