using Xunit;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Core.Model;

namespace Muninn.Analysis.Tests;

/// <summary>The parts of the face blur workflow that need no model: which stretch of the source a scene shows, when a search is stale, thumbnails.</summary>
public class FaceBlurWorkflowTests
{
    private static Clip Video(double @in, double duration, VideoEdit? edit = null, FaceBlurSpec? blur = null)
    {
        return new Clip { Id = "c1", Kind = ClipKind.Video, Source = "/media/v.mp4", SourceWidth = 1920, SourceHeight = 1080, In = @in, Duration = duration, Video = edit, FaceBlur = blur };
    }

    [Fact]
    public void ASceneShowsTheStretchItsSpeedAndDirectionSay()
    {
        var (from, seconds) = FaceBlurWorkflow.SourceRange(Video(4, 3));
        Assert.Equal(4, from, 6);
        Assert.Equal(3, seconds, 6);
        var (fastFrom, fastSeconds) = FaceBlurWorkflow.SourceRange(Video(4, 3, new VideoEdit { Speed = 2 }));
        Assert.Equal(4, fastFrom, 6);
        Assert.Equal(6, fastSeconds, 6);
        var (backFrom, backSeconds) = FaceBlurWorkflow.SourceRange(Video(4, 3, new VideoEdit { Reverse = true }));
        Assert.Equal(4, backFrom, 6);
        Assert.Equal(3, backSeconds, 6);
        var (frozenFrom, frozenSeconds) = FaceBlurWorkflow.SourceRange(Video(4, 3, new VideoEdit { Freeze = true }));
        Assert.Equal(4, frozenFrom, 6);
        Assert.Equal(0.4, frozenSeconds, 6);
        Assert.Equal((0.0, 0.0), FaceBlurWorkflow.SourceRange(new Clip { Id = "p", Kind = ClipKind.Photo, Source = "/p.jpg", Duration = 4 }));
    }

    [Fact]
    public void ASearchIsNeededWhenThereIsNoneOrTheSceneWasTrimmedLonger()
    {
        var searched = new FaceBlurSpec { Analysis = new FaceAnalysisData { From = 3.5, Seconds = 4 } };
        Assert.False(FaceBlurWorkflow.NeedsAnalysis(Video(4, 3)));
        Assert.True(FaceBlurWorkflow.NeedsAnalysis(Video(4, 3, blur: new FaceBlurSpec())));
        Assert.False(FaceBlurWorkflow.NeedsAnalysis(Video(4, 3, blur: searched)));
        Assert.True(FaceBlurWorkflow.NeedsAnalysis(Video(4, 5, blur: searched)), "trimmed longer at the end");
        Assert.True(FaceBlurWorkflow.NeedsAnalysis(Video(2, 3, blur: searched)), "trimmed earlier at the start");
        Assert.False(FaceBlurWorkflow.NeedsAnalysis(Video(2, 3, blur: searched with { Enabled = false })));
        var photo = new Clip { Id = "p", Kind = ClipKind.Photo, Source = "/p.jpg", Duration = 4, FaceBlur = searched };
        Assert.False(FaceBlurWorkflow.NeedsAnalysis(photo));
    }

    [Fact]
    public void AThumbnailIsASquareAroundTheFaceInsideThePicture()
    {
        var data = new byte[200 * 100 * 3];
        for (var i = 0; i < data.Length; i += 3)
        {
            data[i] = 200;
        }

        var image = new RgbImage(200, 100, data);
        var crop = FaceBlurAnalyzer.CropSquare(image, new FaceKey(0, 0.9, 0.1, 0.1, 0.2), 48);
        Assert.Equal(48, crop.Width);
        Assert.Equal(48, crop.Height);
        // A face at the corner still gives a full square: the window slides back inside the picture.
        var corner = FaceBlurAnalyzer.CropSquare(image, new FaceKey(0, 0.0, 0.0, 0.2, 0.4), 48);
        Assert.Equal(48, corner.Width);
    }

    [Fact]
    public void TheCacheKeyChangesWithTheStretchAndTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"face-key-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        try
        {
            var a = FaceBlurAnalyzer.CacheKey(path, 0, 5);
            Assert.Equal(a, FaceBlurAnalyzer.CacheKey(path, 0, 5));
            Assert.NotEqual(a, FaceBlurAnalyzer.CacheKey(path, 1, 5));
            Assert.NotEqual(a, FaceBlurAnalyzer.CacheKey(path, 0, 6));
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 5 });
            Assert.NotEqual(a, FaceBlurAnalyzer.CacheKey(path, 0, 5));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
