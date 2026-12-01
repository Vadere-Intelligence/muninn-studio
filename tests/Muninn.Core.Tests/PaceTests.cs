using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class PaceTests
{
    private static List<SongInput> LongSongs(int count)
    {
        return Enumerable.Range(0, count).Select(i => new SongInput($"/music/s{i}.mp3", 120 + (i * 10), BeatAnalysis.Grid($"s{i}.mp3", 120 + (i * 10), 120, 0.1))).ToList();
    }

    private static Project Generate(int photos, List<SongInput> songs, string style, DirectorOptions? options = null)
    {
        var o = (options ?? TestData.Options(5, style)) with { Style = style };
        return Director.Generate(TestData.Media(photos, 0), songs, o);
    }

    [Theory]
    [InlineData("soft", 4.0, 7.5)]
    [InlineData("travel", 3.2, 6.5)]
    [InlineData("energetic", 2.0, 4.8)]
    public void LongMusicIsTrimmedToAPleasantPacePerPhoto(string style, double min, double max)
    {
        var project = Generate(20, LongSongs(4), style);
        var film = project.Films[0];
        var total = film.Tracks.Audio[0].Songs.Sum(s => s.Duration) - ((film.Tracks.Audio[0].Songs.Count - 1) * film.Tracks.Audio[0].Crossfade);
        var perPhoto = total / film.Tracks.Visual.Count;
        Assert.InRange(perPhoto, min, max);
    }

    [Fact]
    public void TrailingSongsAreDropped()
    {
        var project = Generate(12, LongSongs(4), "soft");
        Assert.True(project.Films[0].Tracks.Audio[0].Songs.Count < 4);
        Assert.True(project.Films[0].FadeOut >= 2.0);
    }

    [Fact]
    public void LastSongIsTrimmedOnADownbeat()
    {
        var songs = LongSongs(1);
        var project = Generate(10, songs, "travel");
        var song = project.Films[0].Tracks.Audio[0].Songs[0];
        Assert.True(song.Duration < songs[0].Duration - 10);
        var downbeats = songs[0].Beats!.EffectiveDownbeats();
        Assert.Contains(downbeats, d => Math.Abs(d - song.Duration) < 0.01);
    }

    [Fact]
    public void ShortMusicKeepsTheWholePlaylist()
    {
        var songs = TestData.Songs();
        var project = Director.Generate(TestData.Media(60, 0), songs, TestData.Options(3, "soft"));
        var music = project.Films[0].Tracks.Audio[0];
        Assert.Equal(2, music.Songs.Count);
        Assert.Equal(56, music.Songs[0].Duration, 1);
    }

    [Fact]
    public void FixedPhotoSecondsAreNotTouched()
    {
        var options = TestData.Options(5, "soft") with { Timing = new Timing { PhotoSeconds = TimeSetting.Fixed(8) } };
        var project = Generate(10, LongSongs(4), "soft", options);
        var film = project.Films[0];
        var total = film.Tracks.Audio[0].Songs.Sum(s => s.Duration);
        Assert.True(total >= 60, "fixed time follows the pictures (10 x 8 s)");
    }

    [Fact]
    public void ExplicitTargetStillWins()
    {
        var options = TestData.Options(5, "soft") with { TargetDuration = 150 };
        var project = Generate(40, LongSongs(4), "soft", options);
        var music = project.Films[0].Tracks.Audio[0];
        var total = music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * music.Crossfade);
        Assert.InRange(total, 120, 175);
    }
}
