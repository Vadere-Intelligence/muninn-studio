using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

public class EditorTests
{
    [Fact]
    public void AudioCacheKeyIgnoresPhotoOrderTransitionsAndFraming()
    {
        var project = Director.Generate(TestData.Media(10, 0), TestData.Songs(), TestData.Options(3, "soft"));
        var film = project.Films[0];
        var key = PreviewBuilder.AudioKeyText(film, PreviewBuilder.SourcePlan(film, project.Output));

        var clips = film.Tracks.Visual.ToList();
        var swapped = clips.ToList();
        (swapped[2], swapped[3]) = (swapped[3], swapped[2]);
        var edited = film with { Tracks = film.Tracks with { Visual = swapped.Select(c => c with { KenBurns = null, Transition = c.Transition is null ? null : c.Transition with { Name = "fade" } }).ToList() } };
        Assert.Equal(key, PreviewBuilder.AudioKeyText(edited, PreviewBuilder.SourcePlan(edited, project.Output)));

        var music = film.Tracks.Audio[0] with { Songs = film.Tracks.Audio[0].Songs.Select(s => s with { Duration = s.Duration - 3 }).ToList() };
        var shorter = film with { Tracks = film.Tracks with { Audio = new List<AudioTrack> { music } } };
        Assert.NotEqual(key, PreviewBuilder.AudioKeyText(shorter, PreviewBuilder.SourcePlan(shorter, project.Output)));
    }

    [Fact]
    public void NormalizeFixesTransitionsAfterAMove()
    {
        var project = TestData.Project(4);
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        var last = clips[^1];
        clips.RemoveAt(clips.Count - 1);
        clips.Insert(0, last);
        var moved = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = clips } } } };
        var result = ProjectEditor.Normalize(moved, new Dictionary<string, double?> { [clips[1].Id] = 6.0 }, null, null).Films[0];
        Assert.All(result.Tracks.Visual.Take(result.Tracks.Visual.Count - 1), c => Assert.NotNull(c.Transition));
        Assert.Null(result.Tracks.Visual[^1].Transition);
        Assert.True(result.Tracks.Visual[1].DurationLocked);
        Assert.Equal(6.0, ClipTimes.Visible(result)[1], 2);
        Assert.Equal(result.Tracks.Visual.First(c => c.Kind == ClipKind.Photo).Source, result.Intro?.Backdrop ?? result.Tracks.Visual.First(c => c.Kind == ClipKind.Photo).Source);
    }

    [Fact]
    public void NormalizeRejectsAnEmptyFilm()
    {
        var project = TestData.Project(4);
        var empty = project with { Films = new List<Film> { project.Films[0] with { Tracks = new FilmTracks() } } };
        Assert.Throws<ArgumentException>(() => ProjectEditor.Normalize(empty, null, null, null));
    }

    [Theory]
    [InlineData("excluded: blurry (sharpness 0.10)", "blurry", "Está desenfocada")]
    [InlineData("excluded: looks like screenshot (0.90)", "screenshot", "Es una captura de pantalla")]
    [InlineData("excluded: too dark (exposure 0.10)", "dark", "Está demasiado oscura")]
    [InlineData("excluded: duplicate of a.jpg (g2), lower score", "duplicate", "Es casi igual que otra foto que sí está")]
    [InlineData("removed by you", "removed", "La quitaste tú")]
    [InlineData("dropped to fit 20 photos into the music (score 0.30)", "low-score", "Era de las menos buenas y no cabía en la música")]
    public void ExcludedReasonsAreInPlainSpanish(string reason, string code, string text)
    {
        var d = ExcludedReasons.Describe(reason);
        Assert.Equal(code, d.Code);
        Assert.Equal(text, d.Text);
    }

    [Fact]
    public void InsertByDateKeepsCaptureOrder()
    {
        var project = TestData.Project(4);
        var film = project.Films[0];
        var existing = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).Take(3).ToList();
        var small = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = existing } } } };
        var dates = existing.Select((c, i) => (c.Source, When: new DateTimeOffset(2026, 1, 1 + (i * 10), 0, 0, 0, TimeSpan.Zero))).ToDictionary(x => x.Source, x => (DateTimeOffset?)x.When);
        var media = new MediaItem("/new.jpg", ClipKind.Photo, 1920, 1080, 0, false, new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow, false);
        var clip = ProjectEditor.CreateClip(media, "c900", "soft", project.Output, 1);
        var result = ProjectEditor.InsertByDate(small, new[] { (media, clip) }, s => dates.GetValueOrDefault(s));
        Assert.Equal("c900", result.Films[0].Tracks.Visual[2].Id);
    }
}
