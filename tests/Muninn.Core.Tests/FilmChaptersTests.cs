using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Chapters put by hand inside a video: they stay on their picture and are chapters of the film like the others.</summary>
public sealed class FilmChaptersTests
{
    private static Clip Video(double at = 10, double duration = 60, VideoEdit? edit = null, params ChapterMark[] marks)
    {
        return new Clip { Id = "v", Kind = ClipKind.Video, Source = "/v.mp4", In = at, Duration = duration, Video = edit, ChapterMarks = marks.ToList() };
    }

    private static Film Film(List<Chapter> chapters, params Clip[] clips)
    {
        return new Film { Id = "f", Name = "Boda", Chapters = chapters, Tracks = new FilmTracks { Visual = clips.ToList() } };
    }

    private static (string, double)[] Of(Film film)
    {
        return FilmChapters.Of(film).Select(c => (c.Title, Math.Round(c.Time, 2))).ToArray();
    }

    [Fact]
    public void TheOffsetIsTheInverseOfTheSourceTime()
    {
        var ramp = new List<SpeedKey> { new(0, 1), new(0.4, 0.3), new(1, 4) };
        foreach (var edit in new[] { new VideoEdit(), new VideoEdit { Speed = 2 }, new VideoEdit { Reverse = true }, new VideoEdit { Ramp = ramp }, new VideoEdit { Ramp = ramp, Reverse = true } })
        {
            var clip = Video(edit: edit);
            foreach (var offset in new[] { 0, 7, 31.5, 60 })
            {
                Assert.Equal(offset, VideoFx.OffsetOf(clip, VideoFx.SourceTimeAt(clip, offset))!.Value, 2);
            }
        }

        Assert.Null(VideoFx.OffsetOf(Video(), 9));
        Assert.Null(VideoFx.OffsetOf(Video(), 71));
        Assert.Null(VideoFx.OffsetOf(Video(edit: new VideoEdit { Freeze = true }), 10));
    }

    [Fact]
    public void SeveralMarksOfOneVideoAreChaptersOfTheFilm()
    {
        var photo = new Clip { Id = "p", Kind = ClipKind.Photo, Source = "/p.jpg", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } };
        var film = Film(new List<Chapter> { new("Uno", 0) }, photo, Video(marks: new[] { new ChapterMark(50, "Tarta"), new ChapterMark(30, "Baile"), new ChapterMark(200, "Fuera") }));
        Assert.Equal(new[] { ("Uno", 0.0), ("Baile", 24.0), ("Tarta", 44.0) }, Of(film));
        var metadata = RenderPipeline.BuildFfMetadata(film, 64);
        Assert.Contains("START=24000\nEND=44000\ntitle=Baile", metadata, StringComparison.Ordinal);
        // a mark in the last half second is a dead one on a disc
        Assert.Equal(2, RenderPipeline.ChaptersWithin(film, 44.3).Count);
    }

    [Fact]
    public void AMarkWinsOverAChapterOfTheMontageAndThereIsAlwaysOneAtZero()
    {
        var marked = Video(marks: new ChapterMark(30, "Baile"));
        Assert.Equal(new[] { ("Uno", 0.0), ("Baile", 20.0) }, Of(Film(new List<Chapter> { new("Uno", 0), new("Canción", 20.6) }, marked)));
        Assert.Equal(new[] { 0.0, 20.0 }, FilmChapters.Of(Film(new List<Chapter>(), marked)).Select(c => c.Time));
        Assert.Equal(new[] { ("Llegada", 0.0) }, Of(Film(new List<Chapter> { new("Uno", 0) }, Video(marks: new ChapterMark(10.4, "Llegada")))));
    }

    [Fact]
    public void AFilmWithoutMarksKeepsItsChapters()
    {
        var film = Film(new List<Chapter> { new("B", 0.3), new("C", 0.6) }, Video());
        Assert.Equal(film.Chapters, FilmChapters.Of(film));
    }

    [Fact]
    public void TheMarksAreSavedAndOlderProjectsHaveNone()
    {
        var film = Film(new List<Chapter> { new("Uno", 0) }, Video(marks: new ChapterMark(30, "Baile")));
        var json = ProjectJson.Serialize(film);
        Assert.Contains("chapterMarks", json, StringComparison.Ordinal);
        Assert.DoesNotContain("fromMark", json, StringComparison.Ordinal);
        Assert.Equal(new ChapterMark(30, "Baile"), ProjectJson.Deserialize<Film>(json)!.Tracks.Visual[0].ChapterMarks!.Single());
        Assert.DoesNotContain("chapterMarks", ProjectJson.Serialize(Film(new List<Chapter>(), Video() with { ChapterMarks = null })), StringComparison.Ordinal);
    }
}
