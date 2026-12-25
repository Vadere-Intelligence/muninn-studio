using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>A film id from a project file never picks the folder a work file is written to (review 03, finding 3).</summary>
public sealed class IdFileNameTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-ids-" + Guid.NewGuid().ToString("N"));

    public IdFileNameTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Theory]
    [InlineData("f1")]
    [InlineData("film_2-b")]
    public void PlainIdsAreKept(string id)
    {
        Assert.Equal(id, OutputFiles.SafeName(id));
    }

    [Theory]
    [InlineData("../../ESCAPED-film")]
    [InlineData("..\\..\\x")]
    [InlineData("/etc/passwd")]
    [InlineData("C:x")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("a b")]
    public void AnyOtherIdBecomesAHash(string? id)
    {
        var safe = OutputFiles.SafeName(id);
        Assert.Matches("^id-[0-9a-f]{16}$", safe);
        Assert.Equal(safe, OutputFiles.SafeName(id));
    }

    [Fact]
    public async Task TheRenderPlanOfAnEvilIdStaysInTheWorkFolder()
    {
        var photo = Path.Combine(_dir, "media", "a.png");
        Directory.CreateDirectory(Path.GetDirectoryName(photo)!);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=320x240", "-frames:v", "1", photo });
        var film = new Film
        {
            Id = "../../ESCAPED-film",
            Name = "Evil",
            Tracks = new FilmTracks { Visual = new List<Clip> { new() { Id = "c1", Kind = ClipKind.Photo, Source = photo, SourceWidth = 320, SourceHeight = 240, Duration = 1 } } },
        };
        var project = new Project { Name = "Evil", Output = new OutputSettings { Width = 320, Height = 240, Fps = new Fps(25, 1) }, Films = new List<Film> { film } };
        var work = Path.Combine(_dir, "a", "b", "work");
        try
        {
            await RenderPipeline.RenderAsync(project, new RenderOptions { OutputPath = Path.Combine(_dir, "out", "film.mp4"), CacheDir = Path.Combine(_dir, "cache"), WorkDir = work, KeepWork = true, PhotoEnhancer = null, PhotoRestorer = null, PhotoColorizer = null }, _ => { });
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or ToolFailedException)
        {
            // No renderer in the test run: the plan is written before it is looked for.
        }

        Assert.Empty(Directory.EnumerateFiles(_dir, "ESCAPED*", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(work, OutputFiles.SafeName(film.Id) + ".plan.json")));
    }

    [Fact]
    public async Task TheSubtitleWorkFileOfAnEvilIdStaysInTheWorkFolder()
    {
        var work = Path.Combine(_dir, "x", "y", "work");
        Directory.CreateDirectory(work);
        var film = new Film
        {
            Id = "../../ESCAPED-subs",
            Name = "Evil",
            Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Start = 0, End = 1, Text = "Hola" } } },
        };
        var plan = new RenderPlan { FilmId = "x", Fps = new Fps(25, 1), Width = 320, Height = 240, TotalFrames = 25, Duration = 1 };
        var subs = await SubtitleOutput.PrepareAsync(film, plan.Duration, work, Path.Combine(work, "v.mp4"), Path.Combine(_dir, "film.mp4"), "h264", CancellationToken.None);
        Assert.Empty(Directory.EnumerateFiles(_dir, "ESCAPED*", SearchOption.AllDirectories));
        Assert.Equal(work, Path.GetDirectoryName(subs.SoftSrt));
    }
}
