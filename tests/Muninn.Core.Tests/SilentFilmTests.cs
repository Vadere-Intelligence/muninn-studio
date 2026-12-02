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

    [Fact]
    public void ASilentFilmIsDeterministic()
    {
        var a = ProjectJson.Serialize(Director.Generate(TestData.Media(), new List<SongInput>(), TestData.Options(3)));
        var b = ProjectJson.Serialize(Director.Generate(TestData.Media(), new List<SongInput>(), TestData.Options(3)));
        Assert.Equal(a, b);
    }
}
