using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>A clip whose object removal is switched on must never reach the export (or pass for erased in the preview) without its cleaned file.</summary>
[Collection("Language")]
public sealed class VideoEraseExportTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "erase-export-" + Guid.NewGuid().ToString("N")[..8]);

    public VideoEraseExportTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private (Clip Clip, VideoEraseOp Op) Make(double start = 2, double end = 8)
    {
        var source = Path.Combine(_dir, "clip.mp4");
        File.WriteAllText(source, "x");
        var op = new VideoEraseOp { Id = "a", Start = start, End = end, Keys = new List<VideoEraseKey> { new(3, 10, 10, "0,100,0") } };
        return (new Clip { Id = "c", Kind = ClipKind.Video, Source = source, In = 3, Duration = 4, Video = new VideoEdit { Erase = new List<VideoEraseOp> { op } } }, op);
    }

    private void WriteResult(Clip clip, VideoEraseOp op)
    {
        var file = VideoEraseResult.FilePath(_dir, VideoEraseResult.Key(clip.Source, new[] { op }));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "cleaned");
    }

    [Fact]
    public void The_state_tells_missing_from_ready_and_out_of_date()
    {
        var (clip, op) = Make();
        Assert.Equal(VideoEraseState.Missing, VideoEraseResult.StateOf(clip, _dir));
        WriteResult(clip, op);
        Assert.Equal(VideoEraseState.Ready, VideoEraseResult.StateOf(clip, _dir));
        // lengthened or sped up: the clip reads more of the source than the file covers
        Assert.Equal(VideoEraseState.OutOfDate, VideoEraseResult.StateOf(clip with { Duration = 9 }, _dir));
        Assert.Equal(VideoEraseState.OutOfDate, VideoEraseResult.StateOf(clip with { Video = clip.Video! with { Speed = 2 } }, _dir));
        Assert.Equal(VideoEraseState.None, VideoEraseResult.StateOf(clip with { Video = new VideoEdit() }, _dir));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public async Task The_export_stops_with_a_translated_error_when_the_result_is_missing(string language)
    {
        var before = Loc.Current;
        try
        {
            Loc.Current = language;
            var (clip, _) = Make();
            var ex = await Assert.ThrowsAsync<VideoEraseResultException>(() => VideoFx.PrepareAsync(clip, _dir, CancellationToken.None));
            Assert.Equal(VideoEraseState.Missing, ex.State);
            Assert.Contains("clip.mp4", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("core.videoErase", ex.Message, StringComparison.Ordinal);
            Assert.Equal(language == "es", ex.Message.Contains("Borrar objetos", StringComparison.Ordinal));
        }
        finally
        {
            Loc.Current = before;
        }
    }

    [Fact]
    public async Task The_export_stops_when_the_clip_was_lengthened_after_the_run()
    {
        var (clip, op) = Make();
        WriteResult(clip, op);
        var ex = await Assert.ThrowsAsync<VideoEraseResultException>(() => VideoFx.PrepareAsync(clip with { Duration = 9 }, _dir, CancellationToken.None));
        Assert.Equal(VideoEraseState.OutOfDate, ex.State);
    }

    [Fact]
    public async Task With_the_result_in_place_the_export_reads_the_cleaned_file()
    {
        var (clip, op) = Make();
        WriteResult(clip, op);
        var prep = await VideoFx.PrepareAsync(clip, _dir, CancellationToken.None);
        Assert.NotNull(prep.Erased);
        Assert.False(prep.EraseMissing);
    }

    [Fact]
    public async Task The_preview_marks_the_picture_instead_of_pretending_the_object_is_gone()
    {
        var (clip, _) = Make();
        var prep = await VideoFx.PrepareAsync(clip, _dir, CancellationToken.None, markMissingErase: true);
        Assert.Null(prep.Erased);
        Assert.True(prep.EraseMissing);
        var output = new OutputSettings();
        Assert.Contains(VideoFx.EraseMissingMarker, VideoFx.BuildFilter(clip, output, prep), StringComparison.Ordinal);
        Assert.DoesNotContain(VideoFx.EraseMissingMarker, VideoFx.BuildFilter(clip, output, VideoPrep.None), StringComparison.Ordinal);
    }
}
