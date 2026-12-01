using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class TimingTests
{
    private static List<MediaItem> Photos(int count, int videos = 0)
    {
        var list = new List<MediaItem>();
        var start = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            list.Add(new MediaItem($"/media/p{i:D3}.jpg", ClipKind.Photo, 1920, 1080, 0, false, start.AddHours(i), start.AddHours(i), false));
        }

        for (var i = 0; i < videos; i++)
        {
            list.Add(new MediaItem($"/media/v{i}.mp4", ClipKind.Video, 1920, 1080, 14, false, start.AddHours(count + i), start.AddHours(count + i), false));
        }

        return list;
    }

    private static SongInput Song(string name, double duration, double bpm = 120, double offset = 0.1)
    {
        return new SongInput($"/music/{name}.mp3", duration, BeatAnalysis.Grid(name, duration, bpm, offset));
    }

    private static DirectorOptions Options(Timing? timing = null, double? target = null, string? introPlace = null)
    {
        return new DirectorOptions
        {
            Seed = 5,
            Style = "travel",
            Timing = timing ?? new Timing(),
            TargetDuration = target,
            IntroPlace = introPlace,
            Intro = introPlace is not null,
            Output = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) },
        };
    }

    private static Timing Fixed(double seconds, bool snap = true, TimeSetting? transition = null)
    {
        return new Timing { PhotoSeconds = TimeSetting.Fixed(seconds), SnapToBeat = snap, TransitionSeconds = transition ?? TimeSetting.Auto };
    }

    private static double MusicLength(Film film)
    {
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        return music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * music.Crossfade);
    }

    /// <summary>Visible start of every clip and the end of the last one.</summary>
    private static List<double> Cuts(Film film)
    {
        var starts = TimelineResolver.ClipStarts(film);
        var clips = film.Tracks.Visual;
        var cuts = new List<double>();
        for (var i = 1; i < clips.Count; i++)
        {
            cuts.Add(starts[i] + ((clips[i - 1].Transition?.Duration ?? 0) / 2));
        }

        return cuts;
    }

    private static double[] PhotoSeconds(Film film)
    {
        var visible = ClipTimes.Visible(film);
        return film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Kind == ClipKind.Photo).Select(x => visible[x.i]).ToArray();
    }

    private static double DistanceToGrid(double t, BeatAnalysis grid)
    {
        return grid.Beats.Min(b => Math.Abs(b - t));
    }

    [Fact]
    public void FixedPhotoTimeAveragesTheRequestedTimeAndTheFilmEndsWithTheMusic()
    {
        var project = Director.Generate(Photos(30), new[] { Song("a", 300) }, Options(Fixed(4)));
        var film = project.Films[0];
        var photos = PhotoSeconds(film);
        Assert.InRange(photos.Average(), 3.8, 4.2);
        Assert.Equal(30, photos.Length);
        Assert.Equal(MusicLength(film), TimelineResolver.TotalDuration(film), 2);
        Assert.True(MusicLength(film) < 300, "the long song is trimmed to the pictures");
        Assert.Equal(TimeSetting.Fixed(4).Seconds, film.Timing.PhotoSeconds.Seconds);
    }

    [Fact]
    public void FixedPhotoTimeCutsStayOnTheBeatAndTheMusicEndsOnADownbeat()
    {
        var song = Song("a", 300, 120, 0.1);
        var film = Director.Generate(Photos(20), new[] { song }, Options(Fixed(3.7))).Films[0];
        var beats = song.Beats!;
        foreach (var cut in Cuts(film))
        {
            Assert.True(DistanceToGrid(cut, beats) < 0.02, $"cut at {cut} is {DistanceToGrid(cut, beats)} s from a beat");
        }

        var end = film.Tracks.Audio[0].Songs[0].Duration;
        Assert.True(beats.EffectiveDownbeats().Any(d => Math.Abs(d - end) < 0.01), $"music ends at {end}, not on a downbeat");
        var photos = PhotoSeconds(film);
        Assert.All(photos, p => Assert.InRange(p, 3.7 - 1.0, 3.7 + 1.0));
        Assert.InRange(photos.Average(), 3.55, 3.85);
    }

    [Fact]
    public void WithoutSnappingEveryPhotoLastsTheRequestedTime()
    {
        var film = Director.Generate(Photos(12), new[] { Song("a", 300) }, Options(Fixed(3.3, snap: false))).Films[0];
        var photos = PhotoSeconds(film);
        Assert.All(photos.Take(photos.Length - 1), p => Assert.Equal(3.3, p, 1));
    }

    [Fact]
    public void ShortMusicIsRepeatedWithACrossfade()
    {
        var film = Director.Generate(Photos(30), new[] { Song("a", 40) }, Options(Fixed(4))).Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        Assert.True(music.Songs.Count >= 3);
        Assert.All(music.Songs, s => Assert.Equal("/music/a.mp3", s.File));
        Assert.True(music.Crossfade > 0.5);
        Assert.InRange(MusicLength(film), 110, 130);
        Assert.Equal(MusicLength(film), TimelineResolver.TotalDuration(film), 2);
        Assert.Single(film.Chapters);
    }

    [Fact]
    public void TargetDurationWinsOverThePhotoCount()
    {
        var project = Director.Generate(Photos(60), new[] { Song("a", 400) }, Options(Fixed(4), target: 60));
        var film = project.Films[0];
        var total = TimelineResolver.TotalDuration(film);
        Assert.InRange(total, 58, 62.5);
        Assert.InRange(PhotoSeconds(film).Length, 13, 16);
        Assert.Equal(60 - PhotoSeconds(film).Length, film.Excluded.Count);
        Assert.InRange(PhotoSeconds(film).Average(), 3.7, 4.3);
    }

    [Fact]
    public void FixedTimeWithTargetAndTooFewPhotosGivesAShorterFilm()
    {
        var film = Director.Generate(Photos(5), new[] { Song("a", 400) }, Options(Fixed(4), target: 100)).Films[0];
        Assert.InRange(TimelineResolver.TotalDuration(film), 18, 24);
    }

    [Fact]
    public void VideosKeepTheirOwnLengthWhenThePhotoTimeIsFixed()
    {
        var film = Director.Generate(Photos(10, videos: 2), new[] { Song("a", 300) }, Options(Fixed(5))).Films[0];
        var visible = ClipTimes.Visible(film);
        for (var i = 0; i < film.Tracks.Visual.Count; i++)
        {
            if (film.Tracks.Visual[i].Kind == ClipKind.Video)
            {
                Assert.InRange(visible[i], 6.5, 9.5);
            }
        }
    }

    [Fact]
    public void FixedTransitionTimeIsClampedToHalfOfTheShorterNeighbour()
    {
        var film = Director.Generate(Photos(20), new[] { Song("a", 300) }, Options(Fixed(2, transition: TimeSetting.Fixed(10)))).Films[0];
        var visible = ClipTimes.Visible(film);
        var clips = film.Tracks.Visual;
        for (var i = 0; i < clips.Count - 1; i++)
        {
            var limit = 0.5 * Math.Min(visible[i] + (clips[i].Transition!.Duration / 2), visible[i + 1] + (clips[i].Transition!.Duration / 2));
            Assert.True(clips[i].Transition!.Duration <= limit + 0.01, $"transition {i}: {clips[i].Transition!.Duration} > {limit}");
            Assert.True(clips[i].Transition!.Duration > 0.8);
        }
    }

    [Fact]
    public void FixedTransitionTimeAppliesToEveryTransitionAndZeroIsACut()
    {
        var timing = Fixed(4, transition: TimeSetting.Fixed(1.2));
        var film = Director.Generate(Photos(20), new[] { Song("a", 120), Song("b", 120, 96) }, Options(timing)).Films[0];
        Assert.All(film.Tracks.Visual.Where(c => c.Transition is not null), c => Assert.Equal(1.2, c.Transition!.Duration, 3));

        var cut = Director.Generate(Photos(20), new[] { Song("a", 300) }, Options(Fixed(4, transition: TimeSetting.Fixed(0)))).Films[0];
        Assert.All(cut.Tracks.Visual.Where(c => c.Transition is not null), c => Assert.Equal(0, c.Transition!.Duration));
        Assert.Equal(MusicLength(cut), TimelineResolver.TotalDuration(cut), 2);
    }

    [Fact]
    public void AutomaticModeIsUnchangedByTheTimingBlock()
    {
        var songs = new[] { Song("a", 120) };
        var a = Director.Generate(Photos(24, 2), songs, Options());
        var b = Director.Generate(Photos(24, 2), songs, Options(new Timing()));
        Assert.Equal(ProjectJson.Serialize(a), ProjectJson.Serialize(b));
        Assert.True(a.Films[0].Timing.PhotoSeconds.IsAuto);
        Assert.True(a.Films[0].Timing.TransitionSeconds.IsAuto);
    }

    [Fact]
    public void ALockedClipLengthIsKeptAndTheRestRefitsTheMusic()
    {
        var songs = new[] { Song("a", 120) };
        var first = Director.Generate(Photos(24), songs, Options());
        var film = first.Films[0];
        var baselineLength = TimelineResolver.TotalDuration(film);
        var edited = film.Tracks.Visual.Select((c, i) => i == 5 ? c with { Duration = 9.0, DurationLocked = true } : c).ToList();
        var previous = first with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = edited } } } };
        var visibleEdited = ClipTimes.Visible(previous.Films[0])[5];

        var second = Director.Generate(Photos(24), songs, Options(), previous).Films[0];
        var source = edited[5].Source;
        var index = second.Tracks.Visual.FindIndex(c => c.Source == source);
        Assert.True(second.Tracks.Visual[index].DurationLocked);
        Assert.Equal(visibleEdited, ClipTimes.Visible(second)[index], 2);
        Assert.Equal(baselineLength, TimelineResolver.TotalDuration(second), 2);
        Assert.Equal(MusicLength(second), TimelineResolver.TotalDuration(second), 2);
        Assert.Equal(24, second.Tracks.Visual.Count);
        Assert.All(second.Tracks.Visual.Where((_, i) => i != index), c => Assert.True(ClipTimes.Visible(second)[second.Tracks.Visual.IndexOf(c)] > 0.4));
    }

    [Fact]
    public void ALockedClipLengthIsKeptWithAFixedPhotoTimeToo()
    {
        var songs = new[] { Song("a", 300) };
        var first = Director.Generate(Photos(20), songs, Options(Fixed(4)));
        var film = first.Films[0];
        var edited = film.Tracks.Visual.Select((c, i) => i == 3 ? c with { Duration = 10.0, DurationLocked = true } : c).ToList();
        var previous = first with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = edited } } } };
        var held = ClipTimes.Visible(previous.Films[0])[3];

        var second = Director.Generate(Photos(20), songs, Options(Fixed(4)), previous).Films[0];
        var index = second.Tracks.Visual.FindIndex(c => c.Source == edited[3].Source);
        Assert.Equal(held, ClipTimes.Visible(second)[index], 2);
        var others = PhotoSeconds(second).Where((_, i) => i != index).ToArray();
        Assert.InRange(others.Average(), 3.6, 4.4);
        Assert.Equal(MusicLength(second), TimelineResolver.TotalDuration(second), 2);
    }

    [Fact]
    public void ALockedTransitionKeepsItsNameAndLength()
    {
        var songs = new[] { Song("a", 120) };
        var first = Director.Generate(Photos(24), songs, Options());
        var film = first.Films[0];
        var edited = film.Tracks.Visual.Select((c, i) => i == 4 ? c with { Transition = c.Transition! with { Name = "fade", Duration = 1.7, Locked = true } } : c).ToList();
        var previous = first with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = edited } } } };

        var second = Director.Generate(Photos(24), songs, Options(Fixed(4, transition: TimeSetting.Fixed(0.6))), previous).Films[0];
        var index = second.Tracks.Visual.FindIndex(c => c.Source == edited[4].Source);
        Assert.Equal("fade", second.Tracks.Visual[index].Transition!.Name);
        Assert.Equal(1.7, second.Tracks.Visual[index].Transition!.Duration, 2);
        Assert.True(second.Tracks.Visual[index].Transition!.Locked);
        Assert.Contains(second.Tracks.Visual.Where((_, i) => i != index && i < second.Tracks.Visual.Count - 1), c => Math.Abs(c.Transition!.Duration - 0.6) < 0.001);
    }

    [Fact]
    public void TheOpeningSlideKeepsWorkingWithAFixedPhotoTime()
    {
        var song = Song("a", 300);
        var film = Director.Generate(Photos(20), new[] { song }, Options(Fixed(4), introPlace: "Gijón")).Films[0];
        Assert.NotNull(film.Intro);
        Assert.True(film.Intro!.Active);
        Assert.InRange(film.Intro.Duration, 3.5, 5.5);
        Assert.True(song.Beats!.EffectiveDownbeats().Any(d => Math.Abs(d - ClipTimes.Lead(film)) < 0.02), "the first clip starts on a downbeat");
        Assert.Equal(MusicLength(film), TimelineResolver.TotalDuration(film), 2);
        Assert.Equal(0, film.Chapters[0].Time);
    }

    [Fact]
    public void TimingSurvivesAJsonRoundTrip()
    {
        var project = Director.Generate(Photos(10), new[] { Song("a", 200) }, Options(Fixed(4.5, snap: false, transition: TimeSetting.Fixed(1.2))));
        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"photoSeconds\": 4.5", json);
        Assert.Contains("\"transitionSeconds\": 1.2", json);
        Assert.Contains("\"snapToBeat\": false", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(4.5, back.Films[0].Timing.PhotoSeconds.Seconds);
        Assert.Equal(1.2, back.Films[0].Timing.TransitionSeconds.Seconds);
        Assert.False(back.Films[0].Timing.SnapToBeat);
        Assert.Equal(json, ProjectJson.Serialize(back));

        var auto = ProjectJson.Serialize(Director.Generate(Photos(10), new[] { Song("a", 200) }, Options()));
        Assert.Contains("\"photoSeconds\": \"auto\"", auto);
        var edited = ProjectJson.Deserialize<Timing>("{\"photoSeconds\": 6, \"transitionSeconds\": \"AUTO\"}");
        Assert.Equal(6, edited.PhotoSeconds.Seconds);
        Assert.True(edited.TransitionSeconds.IsAuto);
        Assert.True(edited.SnapToBeat);
        Assert.True(ProjectJson.Deserialize<Timing>("{}").PhotoSeconds.IsAuto);
    }

    [Fact]
    public void CutErrorsDoNotAccumulate()
    {
        var song = Song("a", 400, 117, 0.37);
        var entries = new List<PlaylistEntry> { new(0, 0, new SongInput(song.File, 400, song.Beats), song.Beats!, 0, 400, 400) };
        var items = Enumerable.Range(0, 60).Select(_ => new CutItem(3.1, CutKind.Flexible)).ToList();
        var ends = TimingCutter.Cut(items, 0, 186, BeatGrid.FromPlaylist(entries), true, out var scale);
        Assert.Equal(1.0, scale, 2);
        Assert.Equal(186, ends[^1], 6);
        Assert.InRange(ends[^1] / 60.0, 3.05, 3.15);
        for (var i = 0; i < ends.Length; i++)
        {
            Assert.InRange(ends[i], ((i + 1) * 3.1) - 1.6, ((i + 1) * 3.1) + 1.6);
        }
    }

    private static Project Retimable(out Func<string, SongInput> songs)
    {
        var song = Song("a", 120);
        songs = _ => song;
        return Director.Generate(Photos(24), new[] { song }, Options(introPlace: "Gijón"));
    }

    [Fact]
    public void RetimeAppliesTheTimingBlockAndRebuildsTheMusic()
    {
        var project = Retimable(out var songs);
        var film = project.Films[0];
        var edited = project with { Films = new List<Film> { film with { Timing = Fixed(5, transition: TimeSetting.Fixed(1.0)) } } };
        var retimed = Retimer.Retime(edited, songs).Films[0];
        Assert.Equal(24, retimed.Tracks.Visual.Count);
        Assert.InRange(PhotoSeconds(retimed).Average(), 4.7, 5.3);
        Assert.Equal(MusicLength(retimed), TimelineResolver.TotalDuration(retimed), 2);
        Assert.All(retimed.Tracks.Visual.Where(c => c.Transition is not null), c => Assert.Equal(1.0, c.Transition!.Duration, 3));
        Assert.Equal(film.Tracks.Visual.Select(c => c.Source), retimed.Tracks.Visual.Select(c => c.Source));
        Assert.Equal(film.Tracks.Visual[2].KenBurns, retimed.Tracks.Visual[2].KenBurns);
        Assert.True(retimed.Intro!.Active);
        Assert.Equal(0, retimed.Chapters[0].Time);
    }

    [Fact]
    public void RetimeKeepsLockedLengthsAndGoesBackToAutoOnTheSameMusic()
    {
        var project = Retimable(out var songs);
        var film = project.Films[0];
        var visibleBefore = ClipTimes.Visible(film);
        var locked = film.Tracks.Visual.Select((c, i) => i == 7 ? c with { Duration = c.Duration + 3, DurationLocked = true } : c).ToList();
        var edited = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = locked }, Timing = Fixed(4) } } };
        var held = ClipTimes.Visible(edited.Films[0])[7];
        var fixedFilm = Retimer.Retime(edited, songs).Films[0];
        Assert.Equal(held, ClipTimes.Visible(fixedFilm)[7], 2);

        var auto = Retimer.Retime(project with { Films = new List<Film> { fixedFilm with { Timing = new Timing() } } }, songs).Films[0];
        Assert.Equal(MusicLength(fixedFilm), TimelineResolver.TotalDuration(auto), 2);
        Assert.Equal(held, ClipTimes.Visible(auto)[7], 2);
        _ = visibleBefore;
    }
}
