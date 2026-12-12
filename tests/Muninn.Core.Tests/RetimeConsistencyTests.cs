using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>The retimer re-fits a film the way the director made it: same pace, same music, nothing lost on the way and nothing that cannot be undone.</summary>
public class RetimeConsistencyTests
{
    private static readonly SongInput SongA = DirectorEdgeCaseTests.Song(600, 120, "a");
    private static readonly SongInput SongB = DirectorEdgeCaseTests.Song(600, 120, "b");

    private static SongInput SongFor(string file)
    {
        return file == SongA.File ? SongA : SongB;
    }

    private static DirectorOptions Options()
    {
        return TestData.Options(3, "travel") with { Intro = false };
    }

    private static double Length(Project project)
    {
        var film = project.Films[0];
        return ClipTimes.Lead(film) + ClipTimes.Visible(film).Sum();
    }

    private static double MusicLength(Project project)
    {
        var music = project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        return music.Songs.Sum(s => s.Duration) - (Math.Max(0, music.Songs.Count - 1) * music.Crossfade);
    }

    private static void Near(double expected, double actual, double tolerance)
    {
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"expected {expected:0.00}, got {actual:0.00}");
    }

    [Fact]
    public void ADiptychIsOneSceneOfOnePointThreePhotosAtGenerationToo()
    {
        // 80 portrait photos a minute apart: 32 diptychs and 16 single photos. The director used to keep music for 80 photos, so every pair held 8 s.
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(80, portrait: true), new[] { SongA, SongB }, Options());
        var film = project.Films[0];
        var visible = ClipTimes.Visible(film);
        var pairs = Enumerable.Range(0, visible.Length).Where(i => film.Tracks.Visual[i].Pair is not null).Select(i => visible[i]).ToList();

        Assert.NotEmpty(pairs);
        var style = StyleProfile.Get("travel");
        Assert.True(pairs.Average() <= style.PaceSeconds * PairLayout.TimeFactor * 1.15, $"pairs {pairs.Average():0.00} s");
        Assert.True(visible.Max() <= style.MaxShot * PairLayout.TimeFactor + 1.0, $"longest {visible.Max():0.00} s");
    }

    [Fact]
    public void TheFirstRetimeKeepsTheLengthOfAFilmWithDiptychs()
    {
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(80, portrait: true), new[] { SongA, SongB }, Options());

        var again = Retimer.Retime(project, SongFor);

        Near(Length(project), Length(again), 2.1);
        Near(MusicLength(project), MusicLength(again), 2.1);
    }

    [Fact]
    public void SplittingTheDiptychsAgainGivesThePhotosTheirPaceBack()
    {
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(80, portrait: true), new[] { SongA, SongB }, Options());
        var paired = Retimer.Retime(project, SongFor);

        var single = Retimer.Retime(PortraitPairs.UnpairAll(paired, null), SongFor);

        var visible = ClipTimes.Visible(single.Films[0]);
        Assert.Equal(80, visible.Length);
        Assert.True(visible.Average() >= 0.85 * StyleProfile.Get("travel").PaceSeconds, $"average {visible.Average():0.00} s");
    }

    [Fact]
    public void ScenesPutBackGetTheirMusicBack()
    {
        // 60 photos at the travel pace; 30 taken out and re-fitted (the song is trimmed), then put back: the song grows again instead of squeezing 60 photos into half the time.
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(60), new[] { SongA }, Options());
        var film = project.Films[0];
        var half = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Take(30).ToList() } };
        var fewer = Retimer.Retime(ProjectEditor.Normalize(project with { Films = new List<Film> { half } }, null, null, null), SongFor);
        Assert.True(MusicLength(fewer) < 0.6 * MusicLength(project), $"{MusicLength(fewer):0.0} of {MusicLength(project):0.0}");

        var putBack = film with { Tracks = film.Tracks with { Audio = fewer.Films[0].Tracks.Audio } };
        var again = Retimer.Retime(project with { Films = new List<Film> { putBack } }, SongFor);

        Near(Length(project), Length(again), 2.1);
        Assert.True(ClipTimes.Visible(again.Films[0]).Min() >= 1.5, $"shortest {ClipTimes.Visible(again.Films[0]).Min():0.00} s");
    }

    [Fact]
    public void ARetimeKeepsTheLengthsOfTheAutomaticTransitions()
    {
        // The first re-fit after generation set every transition to the middle of the style's range (0.75 s everywhere).
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(30), new[] { SongA }, Options());
        var before = project.Films[0].Tracks.Visual.Select(c => c.Transition?.Duration).ToList();
        Assert.True(before.OfType<double>().Distinct().Count() > 3);

        var after = Retimer.Retime(project, SongFor).Films[0].Tracks.Visual.Select(c => c.Transition?.Duration).ToList();

        Assert.Equal(before, after);
    }

    [Fact]
    public void HandSetLengthsLongerThanTheMusicAreKeptAndTheFilmRunsPastIt()
    {
        // Six scenes set to 60 s on 90 s of music came out as 0.1, 0.1, 11.9, 24, 24, 24 s and the other scenes as flash frames of 0.05 s.
        var song = DirectorEdgeCaseTests.Song(90, 120, "short");
        var project = Director.Generate(DirectorEdgeCaseTests.Photos(20), new[] { song }, Options());
        var ids = project.Films[0].Tracks.Visual.Where((c, i) => i % 3 == 0).Take(6).Select(c => c.Id).ToList();
        var edited = ProjectEditor.Normalize(project, ids.ToDictionary(id => id, _ => (double?)60), null, null);

        var retimed = Retimer.Retime(edited, _ => song);

        var film = retimed.Films[0];
        var visible = ClipTimes.Visible(film);
        for (var i = 0; i < visible.Length; i++)
        {
            if (ids.Contains(film.Tracks.Visual[i].Id))
            {
                Assert.Equal(60, visible[i], 2);
            }
        }

        Assert.True(visible.Min() >= TimingCutter.MinSlot - 0.001, $"shortest {visible.Min():0.000} s");
        Assert.True(Length(retimed) > 360, $"film {Length(retimed):0.0} s");
    }

    private static Project WithSongStart(Project project, double start)
    {
        return project with
        {
            Films = project.Films.Select(f => f with
            {
                Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = t.Songs.Select(s => s with { In = start }).ToList() } : t).ToList() },
            }).ToList(),
        };
    }

    [Fact]
    public void ASongWithATrimmedStartIsCutOnTheBeatsThatAreHeard()
    {
        // The beat grid of the file was used as if the song started at its beginning: with the start half a beat in, every cut fell between two beats.
        var song = DirectorEdgeCaseTests.Song(200, 120, "trimmed");
        var project = WithSongStart(Director.Generate(DirectorEdgeCaseTests.Photos(30), new[] { song }, Options()), 0.25);

        var film = Retimer.Retime(project, _ => song).Films[0];

        var cuts = DirectorEdgeCaseTests.Slots(film).Select(s => s.End).SkipLast(1).ToList();
        var onBeat = cuts.Count(c => Math.Abs(Math.IEEERemainder(c + 0.25, 0.5)) < 0.01);
        Assert.True(onBeat >= 0.9 * cuts.Count, $"{onBeat} of {cuts.Count} cuts on a heard beat");
    }

    [Fact]
    public void AFixedTimePlaylistNeverRunsPastTheEndOfASongWithATrimmedStart()
    {
        var song = DirectorEdgeCaseTests.Song(200, 120, "trimmed");
        var project = WithSongStart(Director.Generate(DirectorEdgeCaseTests.Photos(30), new[] { song }, Options()), 30.25);

        var retimed = Retimer.Retime(project, _ => song, new Timing { PhotoSeconds = TimeSetting.Parse("8") });

        var songs = retimed.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs;
        Assert.True(songs.Count >= 2, $"{songs.Count} songs");
        Assert.All(songs, s => Assert.True(s.In + s.Duration <= song.Duration + 0.01, $"in {s.In} + {s.Duration} > {song.Duration}"));
    }

    [Fact]
    public void TheCutterNeverSqueezesALockedItem()
    {
        var entries = new List<PlaylistEntry> { new(0, 0, SongA, SongA.Beats!, 0, 30, 30) };
        var items = new List<CutItem> { new(4, CutKind.Flexible), new(20, CutKind.Locked), new(4, CutKind.Flexible), new(20, CutKind.Locked), new(4, CutKind.Flexible) };

        var ends = TimingCutter.Cut(items, 0, 30, BeatGrid.FromPlaylist(entries), true, out _);

        Assert.Equal(20, ends[1] - ends[0], 3);
        Assert.Equal(20, ends[3] - ends[2], 3);
        Assert.True(ends[0] >= TimingCutter.MinSlot && ends[2] - ends[1] >= TimingCutter.MinSlot && ends[4] - ends[3] >= TimingCutter.MinSlot, string.Join(" ", ends));
    }
}
