using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Chapters and subtitles stop at the end of the film, and the sidecar subtitles are written only once the film is in place (review 02, M-4 and M-9).</summary>
public sealed class FilmEndTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-end-" + Guid.NewGuid().ToString("N"));

    public FilmEndTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static Film Film()
    {
        return new Film
        {
            Id = "f1",
            Name = "Six seconds",
            Chapters = new List<Chapter> { new("Start", 0), new("Middle", 3), new("Too late", 20) },
            Subtitles = new SubtitleTrack
            {
                Cues = new List<SubtitleCue>
                {
                    new() { Start = 1, End = 2, Text = "Hola" },
                    new() { Start = 5, End = 9.5, Text = "Adiós" },
                    new() { Start = 7, End = 8, Text = "Nunca" },
                },
            },
        };
    }

    [Fact]
    public void AChapterAfterTheEndIsDropped()
    {
        var metadata = RenderPipeline.BuildFfMetadata(Film(), 6);
        Assert.Contains("title=Middle", metadata, StringComparison.Ordinal);
        Assert.DoesNotContain("Too late", metadata, StringComparison.Ordinal);
        Assert.DoesNotContain("START=20000", metadata, StringComparison.Ordinal);
        Assert.Equal(new[] { "Start", "Middle" }, RenderPipeline.ChaptersWithin(Film(), 6).Select(c => c.Title));
    }

    [Fact]
    public void ACueAfterTheEndIsDroppedAndOneAcrossItIsCut()
    {
        var cues = SubtitleOutput.WithinFilm(Film().Subtitles!.Cues, 6);
        Assert.Equal(new[] { "Hola", "Adiós" }, cues.Select(c => c.Text));
        Assert.Equal(6, cues[1].End);
    }

    [Fact]
    public async Task TheSidecarIsWrittenOnlyWhenTheFilmIsPublished()
    {
        var output = Path.Combine(_dir, "film.mp4");
        var sidecar = Path.ChangeExtension(output, ".srt");
        File.WriteAllText(sidecar, "the earlier export's subtitles");
        var plan = new RenderPlan { FilmId = "f1", Fps = new Fps(25, 1), Width = 320, Height = 240, TotalFrames = 150, Duration = 6 };
        var work = Directory.CreateDirectory(Path.Combine(_dir, "work")).FullName;

        var subs = await SubtitleOutput.PrepareAsync(Film(), plan.Duration, work, Path.Combine(work, "v.mp4"), output, "h264", CancellationToken.None);

        // A cancel or a failed mux here must leave the earlier export's subtitles alone.
        Assert.Equal("the earlier export's subtitles", File.ReadAllText(sidecar));
        subs.PublishSidecar(output);
        var text = File.ReadAllText(sidecar);
        Assert.Contains("Adiós", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Nunca", text, StringComparison.Ordinal);
        Assert.Contains("00:00:06,000", text, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_dir, "*.part*"));
    }
}
