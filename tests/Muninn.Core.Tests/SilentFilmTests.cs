using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class SilentFilmTests
{
    [Theory]
    [InlineData("soft")]
    [InlineData("travel")]
    [InlineData("energetic")]
    public void ADirectorWithoutSongsMakesAFilmWithNaturalPhotoTimesAndNoMusic(string style)
    {
        var project = Director.Generate(TestData.Media(), new List<SongInput>(), TestData.Options(7, style));
        var film = project.Films[0];
        Assert.NotEmpty(film.Tracks.Visual);
        Assert.All(film.Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music), a => Assert.Empty(a.Songs));
        Assert.All(film.Chapters, c => Assert.Null(c.Song));
        Assert.Contains(film.Tracks.Visual, c => c.Kind == ClipKind.Photo);
        var average = film.Tracks.Visual.Sum(c => c.Duration) / film.Tracks.Visual.Count;
        Assert.InRange(average, 2.0, 12.0);
    }

    private static Project Silent()
    {
        return Director.Generate(DirectorEdgeCaseTests.Photos(20, 60), new List<SongInput>(), TestData.Options(3) with { Intro = false });
    }

    private static double Length(Project project)
    {
        return ClipTimes.Lead(project.Films[0]) + ClipTimes.Visible(project.Films[0]).Sum();
    }

    private static SongInput NoSong(string file)
    {
        throw new InvalidOperationException($"A silent film asked for the song {file}.");
    }

    [Fact]
    public void RetimingASilentFilmFollowsTheTimingSettings()
    {
        // The retimer returned a film without music untouched while its timing block said 2 s per photo and hard cuts.
        var timing = new Timing { PhotoSeconds = TimeSetting.Parse("2"), TransitionSeconds = TimeSetting.Parse("0") };

        var retimed = Retimer.Retime(Silent(), NoSong, timing);

        var film = retimed.Films[0];
        Assert.Equal(40, Length(retimed), 0);
        Assert.All(film.Tracks.Visual.Where(c => c.Transition is not null), c => Assert.Equal(0, c.Transition!.Duration));
        Assert.All(film.Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music), a => Assert.Empty(a.Songs));
        Assert.All(film.Chapters, c => Assert.Null(c.Song));
        Assert.Equal(timing.PhotoSeconds, film.Timing.PhotoSeconds);
    }

    [Fact]
    public void RetimingASilentFilmToATargetLengthReachesIt()
    {
        var retimed = Retimer.Retime(Silent(), NoSong, null, 30);

        Assert.InRange(Length(retimed), 29, 31);
        Assert.All(retimed.Films[0].Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music), a => Assert.Empty(a.Songs));
    }

    [Fact]
    public void RetimingAnUnchangedSilentFilmKeepsItsLength()
    {
        var project = Silent();

        var retimed = Retimer.Retime(project, NoSong);

        Assert.InRange(Length(retimed), Length(project) - 1, Length(project) + 1);
        Assert.Equal(project.Films[0].Tracks.Visual.Count, retimed.Films[0].Tracks.Visual.Count);
    }

    [Fact]
    public void ASilentFilmIsDeterministic()
    {
        var a = ProjectJson.Serialize(Director.Generate(TestData.Media(), new List<SongInput>(), TestData.Options(3)));
        var b = ProjectJson.Serialize(Director.Generate(TestData.Media(), new List<SongInput>(), TestData.Options(3)));
        Assert.Equal(a, b);
    }
}
