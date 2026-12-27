using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>«Ajustar a la música»: the film is exactly as long as its music, proportionally, never touching the videos.</summary>
public class MusicFitTests
{
    private static List<MediaItem> Media(int photos, int videos)
    {
        var list = new List<MediaItem>();
        var start = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < photos; i++)
        {
            list.Add(new MediaItem($"/media/p{i:D3}.jpg", ClipKind.Photo, 1920, 1080, 0, false, start.AddHours(i), start.AddHours(i), false));
        }

        for (var i = 0; i < videos; i++)
        {
            list.Add(new MediaItem($"/media/v{i}.mp4", ClipKind.Video, 1920, 1080, 14, false, start.AddHours(photos + (i * 5) + 2), start.AddHours(photos + (i * 5) + 2), false));
        }

        return list;
    }

    private static SongInput Song(string name, double duration)
    {
        return new SongInput($"/music/{name}.mp3", duration, BeatAnalysis.Grid(name, duration, 120, 0.1));
    }

    private static Project Generate(int photos, int videos, params SongInput[] songs)
    {
        var options = new DirectorOptions
        {
            Seed = 5,
            Style = "travel",
            Timing = new Timing(),
            IntroPlace = "Gijón",
            Intro = true,
            Output = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) },
        };
        return Director.Generate(Media(photos, videos), songs, options);
    }

    private static Func<string, SongInput> Lookup(params SongInput[] songs)
    {
        var map = songs.ToDictionary(s => s.File);
        return f => map[f];
    }

    private static Project WithMusic(Project project, Func<List<Song>, List<Song>> change, Func<AudioTrack, AudioTrack>? track = null)
    {
        var film = project.Films[0];
        var audio = film.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? (track?.Invoke(t) ?? t) with { Songs = change(t.Songs) } : t).ToList();
        return project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Audio = audio } } } };
    }

    private static Project WithTiming(Project project, Func<Timing, Timing> change)
    {
        var film = project.Films[0];
        return project with { Films = new List<Film> { film with { Timing = change(film.Timing) } } };
    }

    private static Project FitOn(Project project, string scope = FitScopes.Both)
    {
        return WithTiming(project, t => t with { FitToMusic = true, FitScope = scope });
    }

    private static double MusicLength(Film film)
    {
        return MusicFit.MusicSeconds(film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music));
    }

    private static double[] Visible(Film film, Func<Clip, bool> pick)
    {
        var visible = ClipTimes.Visible(film);
        return film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => pick(x.c)).Select(x => visible[x.i]).ToArray();
    }

    private static bool IsPhoto(Clip c)
    {
        return c.Kind == ClipKind.Photo;
    }

    private static bool IsVideo(Clip c)
    {
        return c.Kind == ClipKind.Video;
    }

    private static Project WithSongSeconds(Project project, double seconds)
    {
        return WithMusic(project, songs => songs.Select(s => s with { Duration = seconds, In = 0 }).Take(1).ToList());
    }

    [Theory]
    [InlineData(200.0)]
    [InlineData(60.0)]
    public void LongerAndShorterMusicMakeTheFilmExactlyAsLong(double seconds)
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(24, 0, Song("a", 120)), seconds);
        var fitted = Retimer.Retime(FitOn(project), Lookup(song)).Films[0];
        Assert.Equal(seconds, MusicLength(fitted), 3);
        Assert.Equal(seconds, TimelineResolver.TotalDuration(fitted), 2);
        Assert.Equal(24, fitted.Tracks.Visual.Count);
        Assert.Equal(0, MusicFit.Report(fitted).Miss, 1);
        Assert.Equal(MusicFit.Problem.None, MusicFit.Report(fitted).Problem);
    }

    [Fact]
    public void VideosKeepTheirLengthAndPhotosAndTransitionsTakeTheRest()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(20, 3, Song("a", 120)), 150);
        var before = project.Films[0];
        foreach (var scope in new[] { FitScopes.Both, FitScopes.Photos, FitScopes.Transitions })
        {
            var fitted = Retimer.Retime(FitOn(project, scope), Lookup(song)).Films[0];
            var videosBefore = Visible(before, IsVideo);
            Assert.Equal(3, videosBefore.Length);
            Assert.Equal(videosBefore.Length, Visible(fitted, IsVideo).Length);
            Assert.All(videosBefore.Zip(Visible(fitted, IsVideo)), pair => Assert.True(Math.Abs(pair.First - pair.Second) < 0.01, $"{scope}: {pair.First} vs {pair.Second}"));
            if (scope == FitScopes.Transitions)
            {
                // Transitions alone cannot stretch this much: they get as close as their limits allow.
                Assert.InRange(TimelineResolver.TotalDuration(fitted), TimelineResolver.TotalDuration(before) - 0.01, 150.01);
            }
            else
            {
                Assert.Equal(150, TimelineResolver.TotalDuration(fitted), 2);
            }

            Assert.All(fitted.Tracks.Visual.Where(IsVideo), c => Assert.Null(c.FitWeight));
        }
    }

    [Fact]
    public void LockedLengthsKeepTheirRatioAndScaleToo()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(20, 0, Song("a", 120)), 160);
        var ids = project.Films[0].Tracks.Visual.Select(c => c.Id).ToList();

        // The person gives photo 7 twice the time of photo 8 and locks both.
        var edited = ProjectEditor.Normalize(FitOn(project), new Dictionary<string, double?> { [ids[7]] = 8.0, [ids[8]] = 4.0 }, null, null);
        var fitted = Retimer.Retime(edited, Lookup(song));
        var times = ClipTimes.Visible(fitted.Films[0]);
        Assert.Equal(2.0, times[7] / times[8], 2);
        Assert.True(fitted.Films[0].Tracks.Visual[7].DurationLocked);
        Assert.Equal(160, TimelineResolver.TotalDuration(fitted.Films[0]), 2);

        // Making the music longer scales both, still 2:1.
        var longer = Retimer.Retime(WithSongSeconds(fitted, 220), Lookup(song)).Films[0];
        var longTimes = ClipTimes.Visible(longer);
        Assert.Equal(2.0, longTimes[7] / longTimes[8], 2);
        Assert.True(longTimes[7] > times[7]);
        Assert.Equal(220, TimelineResolver.TotalDuration(longer), 2);
    }

    private static Project Replace(Project project, Film film)
    {
        return project with { Films = new List<Film> { film } };
    }

    [Fact]
    public void EveryScalableItemIsMultipliedByTheSameFactor()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(20, 2, Song("a", 120)), 190);
        var first = Retimer.Retime(FitOn(project), Lookup(song)).Films[0];
        var weights = first.Tracks.Visual.Where(IsPhoto).Select(c => c.FitWeight!.Value).ToArray();
        var slots = Visible(first, IsPhoto);
        var factor = first.Timing.FitFactor!.Value;
        for (var i = 0; i < weights.Length; i++)
        {
            Assert.Equal(weights[i] * factor, slots[i], 2);
        }

        var transitions = first.Tracks.Visual.Where(c => c.Transition is not null).Select(c => (c.Transition!.Duration, c.Transition.FitWeight!.Value)).ToArray();
        var tf = first.Timing.FitTransitionFactor!.Value;
        Assert.All(transitions, t => Assert.True(t.Duration <= (t.Item2 * tf) + 0.002));
    }

    [Fact]
    public void ScopesChangeOnlyWhatTheyShould()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(20, 0, Song("a", 120)), 110);
        var plain = Retimer.Retime(project, Lookup(song)).Films[0];
        var plainTransitions = plain.Tracks.Visual.Where(c => c.Transition is not null).Select(c => c.Transition!.Duration).ToArray();

        var photos = Retimer.Retime(FitOn(project, FitScopes.Photos), Lookup(song)).Films[0];
        var photoTransitions = photos.Tracks.Visual.Where(c => c.Transition is not null).Select(c => c.Transition!.Duration).ToArray();
        Assert.Equal(110, TimelineResolver.TotalDuration(photos), 2);
        Assert.Equal(plainTransitions.Average(), photoTransitions.Average(), 1);

        var both = Retimer.Retime(FitOn(project, FitScopes.Both), Lookup(song)).Films[0];
        var bothTransitions = both.Tracks.Visual.Where(c => c.Transition is not null).Select(c => c.Transition!.Duration).ToArray();
        Assert.Equal(110, TimelineResolver.TotalDuration(both), 2);
        Assert.True(bothTransitions.Average() > photoTransitions.Average());

        var transitionsOnly = Retimer.Retime(FitOn(project, FitScopes.Transitions), Lookup(song)).Films[0];
        var onlyTransitions = transitionsOnly.Tracks.Visual.Where(c => c.Transition is not null).Select(c => c.Transition!.Duration).ToArray();
        Assert.Equal(110, TimelineResolver.TotalDuration(transitionsOnly), 1);
        Assert.True(onlyTransitions.Average() > plainTransitions.Average());
        Assert.All(onlyTransitions, d => Assert.True(d <= MusicFit.MaxTransitionSeconds + 0.001));
    }

    [Theory]
    [InlineData(FitScopes.Both)]
    [InlineData(FitScopes.Photos)]
    [InlineData(FitScopes.Transitions)]
    public void FittingTwiceChangesNothingAndRepeatedEditsDoNotDrift(string scope)
    {
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(20, 2, Song("a", 120)), 170), scope);
        var once = Retimer.Retime(project, Lookup(song));
        var twice = Retimer.Retime(once, Lookup(song));
        var f1 = once.Films[0];
        var f2 = twice.Films[0];
        Assert.Equal(f1.Tracks.Visual.Select(c => c.Duration), f2.Tracks.Visual.Select(c => c.Duration));
        Assert.Equal(f1.Tracks.Visual.Select(c => c.Transition?.Duration), f2.Tracks.Visual.Select(c => c.Transition?.Duration));
        Assert.Equal(f1.Tracks.Visual.Select(c => c.FitWeight), f2.Tracks.Visual.Select(c => c.FitWeight));

        // Longer, then back to the same music: the very same film as before. (The first change of music may give the automatic transitions the beats of its tempo.)
        var current = scope == FitScopes.Photos ? Retimer.Retime(WithSongSeconds(Retimer.Retime(WithSongSeconds(once, 200), Lookup(song)), 170), Lookup(song)) : once;
        f1 = current.Films[0];
        foreach (var seconds in new[] { 210.0, 140.0, 250.0, 170.0 })
        {
            current = Retimer.Retime(WithSongSeconds(current, seconds), Lookup(song));
        }

        Assert.Equal(f1.Tracks.Visual.Select(c => c.FitWeight), current.Films[0].Tracks.Visual.Select(c => c.FitWeight));
        Assert.Equal(f1.Tracks.Visual.Select(c => c.Duration).ToArray(), current.Films[0].Tracks.Visual.Select(c => c.Duration).ToArray(), new DurationComparer());
    }

    private sealed class DurationComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y)
        {
            return Math.Abs(x - y) < 0.0025;
        }

        public int GetHashCode(double obj)
        {
            return 0;
        }
    }

    [Fact]
    public void FitNowAppliesOnceWithoutTurningTheModeOn()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(20, 0, Song("a", 120)), 190);
        var onceProject = Retimer.Retime(project, Lookup(song), fitNow: true);
        var once = onceProject.Films[0];
        Assert.False(once.Timing.FitToMusic);
        Assert.Equal(190, TimelineResolver.TotalDuration(once), 2);
        Assert.NotNull(once.Tracks.Visual[0].FitWeight);

        // Mode off but still fitted: an unrelated edit (a look, a transition name) keeps the times and the whole playlist.
        var film = onceProject.Films[0];
        var visual = film.Tracks.Visual.ToList();
        visual[2] = visual[2] with { Fit = FitMode.Cover, Transition = visual[2].Transition! with { Name = "wipe-left" } };
        var edited = onceProject with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };
        var later = Retimer.Retime(edited, Lookup(song)).Films[0];
        Assert.False(later.Timing.FitToMusic);
        Assert.Equal(190, TimelineResolver.TotalDuration(later), 2);
        Assert.Equal(190, MusicLength(later), 2);
        Assert.Equal(once.Tracks.Visual.Select(c => c.Duration), later.Tracks.Visual.Select(c => c.Duration), new DurationComparer());
        Assert.NotNull(later.Tracks.Visual[0].FitWeight);

        // A change that matters (a scene removed) undoes it: the next retime goes back to the usual rules and drops the fit.
        var fewer = onceProject with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Take(10).ToList() } } } };
        var undone = Retimer.Retime(fewer, Lookup(song)).Films[0];
        Assert.Null(undone.Tracks.Visual[0].FitWeight);
        Assert.Null(undone.Timing.FitFactor);
        Assert.Null(undone.Timing.FitStamp);
    }

    [Fact]
    public void AFitStaysUntilTheTimingSettingsOrAHandSetLengthChange()
    {
        var song = Song("a", 300);
        var fittedProject = Retimer.Retime(WithSongSeconds(Generate(20, 0, Song("a", 120)), 190), Lookup(song), fitNow: true);
        var film = fittedProject.Films[0];

        var fixedTime = fittedProject with { Films = new List<Film> { film with { Timing = film.Timing with { PhotoSeconds = TimeSetting.Fixed(4) } } } };
        Assert.Null(Retimer.Retime(fixedTime, Lookup(song)).Films[0].Timing.FitStamp);

        var visual = film.Tracks.Visual.ToList();
        visual[4] = visual[4] with { Duration = visual[4].Duration + 2, DurationLocked = true };
        var typed = fittedProject with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };
        Assert.Null(Retimer.Retime(typed, Lookup(song)).Films[0].Timing.FitStamp);

        // turning the mode off keeps the film as it is, and the next edit keeps it too
        var on = Retimer.Retime(FitOn(WithSongSeconds(Generate(20, 0, Song("a", 120)), 190)), Lookup(song));
        var off = on with { Films = new List<Film> { on.Films[0] with { Timing = on.Films[0].Timing with { FitToMusic = false } } } };
        Assert.Equal(190, TimelineResolver.TotalDuration(Retimer.Retime(off, Lookup(song)).Films[0]), 2);
    }

    [Theory]
    [InlineData(FitScopes.Both)]
    [InlineData(FitScopes.Transitions)]
    public void LockedHardCutsStayCutsOnEveryFit(string scope)
    {
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(12, 0, Song("a", 120)), 100), scope);
        var film = project.Films[0];
        var visual = film.Tracks.Visual.ToList();
        visual[3] = visual[3] with { Transition = visual[3].Transition! with { Duration = 0, Locked = true } };
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };

        var current = project;
        for (var round = 0; round < 3; round++)
        {
            // a different music length every round: the others scale, the cuts do not
            var seconds = 100 + (round * 20);
            current = Retimer.Retime(WithSongSeconds(current, seconds), Lookup(song));
            var fitted = current.Films[0].Tracks.Visual;
            Assert.Equal(0, fitted[3].Transition!.Duration);
            if (scope == FitScopes.Both)
            {
                Assert.Equal(seconds, TimelineResolver.TotalDuration(current.Films[0]), 1);
            }
        }
    }

    [Theory]
    [InlineData(FitScopes.Both)]
    [InlineData(FitScopes.Transitions)]
    public void ALockedTransitionStillScalesUnlessItsLengthWasTyped(string scope)
    {
        var song = Song("a", 300);
        var first = Retimer.Retime(FitOn(WithSongSeconds(Generate(12, 0, Song("a", 120)), 100), scope), Lookup(song));
        var film = first.Films[0];
        var before = film.Tracks.Visual.Select(c => c.Transition?.Duration ?? 0).ToArray();

        // a name picked by hand locks the transition but must not freeze its length
        var picked = film.Tracks.Visual.ToList();
        picked[4] = picked[4] with { Transition = picked[4].Transition! with { Name = "wipe-left", Locked = true } };
        var longer = Retimer.Retime(WithSongSeconds(first with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = picked } } } }, 160), Lookup(song)).Films[0];
        Assert.NotEqual(before[4], longer.Tracks.Visual[4].Transition!.Duration, 2);

        // a typed length keeps its proportion: weight = typed / factor
        var typed = film.Tracks.Visual.ToList();
        typed[4] = typed[4] with { Transition = typed[4].Transition! with { Duration = 1.8, Locked = true } };
        var refit = Retimer.Retime(first with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = typed } } } }, Lookup(song)).Films[0];
        var t = refit.Tracks.Visual[4].Transition!;
        Assert.Equal(1.8 / film.Timing.FitTransitionFactor!.Value, t.FitWeight!.Value, 2);
    }

    [Fact]
    public void AnUnlockedHardCutStaysACutWhenTheFitRunsAgain()
    {
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(12, 0, Song("a", 120)), 100));
        var film = project.Films[0];
        var visual = film.Tracks.Visual.ToList();
        visual[2] = visual[2] with { Transition = visual[2].Transition! with { Duration = 0 } };
        var first = Retimer.Retime(project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } }, Lookup(song));
        Assert.Equal(0, first.Films[0].Tracks.Visual[2].Transition!.Duration);
        var second = Retimer.Retime(WithSongSeconds(first, 130), Lookup(song));
        Assert.Equal(0, second.Films[0].Tracks.Visual[2].Transition!.Duration);
    }

    [Theory]
    [InlineData(FitScopes.Both)]
    [InlineData(FitScopes.Transitions)]
    public void AVideoNeverShowsMoreThanItsFootage(string scope)
    {
        var song = Song("a", 500);
        var project = FitOn(WithSongSeconds(Generate(16, 4, Song("a", 120)), 400), scope);
        double Reach(Clip clip) => clip.In + Muninn.Core.Media.VideoFx.SourceSeconds(clip, clip.Duration);

        // without the footage length the stretched transitions run videos past their end (the review's case)
        var loose = Retimer.Retime(project, Lookup(song)).Films[0];
        Assert.Contains(loose.Tracks.Visual.Where(IsVideo), c => Reach(c) > 14.0 + 0.01);

        var film = Retimer.Retime(project, Lookup(song), videoLength: _ => 14.0).Films[0];
        Assert.NotEmpty(film.Tracks.Visual.Where(IsVideo));
        Assert.All(film.Tracks.Visual.Where(IsVideo), clip => Assert.True(Reach(clip) <= 14.0 + 0.01, $"clip {clip.Id} in {clip.In} duration {clip.Duration}"));
    }

    [Fact]
    public void TitlesAfterTheEndOfTheMusicStayWhileTheFilmGoesOn()
    {
        // the videos alone are longer than the music: the film runs past it and a title in that stretch is kept
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(2, 6, Song("a", 120)), 30));
        var film = project.Films[0];
        var cards = new List<TextOverlay> { new() { Text = "Late", Start = 50, Duration = 3, Kind = TitleKind.Text } };
        project = project with { Films = new List<Film> { film with { Titles = cards } } };
        var fitted = Retimer.Retime(project, Lookup(song)).Films[0];
        Assert.True(TimelineResolver.TotalDuration(fitted) > 52);
        Assert.Contains(fitted.Titles, t => t.Text == "Late");
    }

    [Fact]
    public void PhotosNeverGoUnderTheMinimumOrOverTheMaximum()
    {
        var song = Song("a", 900);

        // Far too many photos for the music: everything at the minimum, the film runs past the music.
        var crowded = FitOn(WithSongSeconds(Generate(40, 0, Song("a", 120)), 30));
        var tight = Retimer.Retime(crowded, Lookup(song)).Films[0];
        Assert.All(Visible(tight, IsPhoto), s => Assert.True(s >= MusicFit.MinPhotoSeconds - 0.01));
        var report = MusicFit.Report(tight);
        Assert.Equal(MusicFit.Problem.PhotosBelowMinimum, report.Problem);
        Assert.True(report.Miss > 5);
        Assert.True(report.PhotosToDrop >= 10);

        // Music far longer than 30 s a photo can fill: everything at the maximum, the film ends before the music.
        var sparse = FitOn(WithSongSeconds(Generate(4, 0, Song("a", 120)), 400));
        var wide = Retimer.Retime(sparse, Lookup(song)).Films[0];
        Assert.All(Visible(wide, IsPhoto), s => Assert.True(s <= MusicFit.MaxPhotoSeconds + 0.01));
        var wideReport = MusicFit.Report(wide);
        Assert.Equal(MusicFit.Problem.MusicTooLong, wideReport.Problem);
        Assert.True(wideReport.Miss < -100);
        Assert.True(wide.FadeOut >= 3.0 - 1e-9);
    }

    [Fact]
    public void VideosLongerThanTheMusicAreReportedAndNeverCut()
    {
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(3, 4, Song("a", 120)), 20));
        var before = project.Films[0];
        var fitted = Retimer.Retime(project, Lookup(song)).Films[0];
        var report = MusicFit.Report(fitted);
        Assert.Equal(MusicFit.Problem.VideosLongerThanMusic, report.Problem);
        Assert.True(report.VideoSeconds > 20);
        Assert.Equal(4, Visible(fitted, IsVideo).Length);
        Assert.All(Visible(fitted, IsVideo).Zip(Visible(before, IsVideo)), pair => Assert.Equal(pair.Second, pair.First, 2));
    }

    [Fact]
    public void LoopedAndTrimmedSongsCountAsPlayed()
    {
        var song = Song("a", 300);
        var other = Song("b", 200);
        var project = Generate(24, 0, Song("a", 120));
        project = WithMusic(project, _ => new List<Song>
        {
            new() { File = song.File, In = 30, Duration = 90, Loop = new LoopRange(40, 60) },
            new() { File = other.File, In = 10, Duration = 55 },
        }, t => t with { Crossfade = 3 });
        var fitted = Retimer.Retime(FitOn(project), Lookup(song, other)).Films[0];
        Assert.Equal(90 + 55 - 3, MusicLength(fitted), 3);
        Assert.Equal(142, TimelineResolver.TotalDuration(fitted), 2);
        var songs = fitted.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs;
        Assert.Equal(30, songs[0].In);
        Assert.Equal(90, songs[0].Duration);
        Assert.NotNull(songs[0].Loop);
        Assert.Equal(10, songs[1].In);
        Assert.Equal(55, songs[1].Duration);
    }

    [Fact]
    public void AddingAndRemovingPhotosKeepsTheFilmFitted()
    {
        var song = Song("a", 300);
        var project = FitOn(WithSongSeconds(Generate(20, 0, Song("a", 120)), 150));
        var fitted = Retimer.Retime(project, Lookup(song));
        var film = fitted.Films[0];
        var weights = film.Tracks.Visual.Select(c => c.FitWeight!.Value).ToArray();

        var visual = film.Tracks.Visual.ToList();
        var added = visual[5] with { Id = "new1", Source = "/media/new.jpg", Duration = 3.0, FitWeight = null, DurationLocked = false, Transition = null };
        visual.Insert(6, added);
        var edited = fitted with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };
        edited = ProjectEditor.Normalize(edited, null, null, null);
        var after = Retimer.Retime(edited, Lookup(song)).Films[0];
        Assert.Equal(21, after.Tracks.Visual.Count);
        Assert.Equal(150, TimelineResolver.TotalDuration(after), 2);
        Assert.Equal(weights.Average(), after.Tracks.Visual[6].FitWeight!.Value, 2);
        // The photos that were there keep their weights.
        Assert.Equal(weights[0], after.Tracks.Visual[0].FitWeight!.Value, 6);
        Assert.Equal(weights[19], after.Tracks.Visual[20].FitWeight!.Value, 6);

        var fewer = after.Tracks.Visual.Where((c, i) => i != 3 && i != 9).ToList();
        var removed = fitted with { Films = new List<Film> { after with { Tracks = after.Tracks with { Visual = fewer } } } };
        removed = ProjectEditor.Normalize(removed, null, null, null);
        var end = Retimer.Retime(removed, Lookup(song)).Films[0];
        Assert.Equal(19, end.Tracks.Visual.Count);
        Assert.Equal(150, TimelineResolver.TotalDuration(end), 2);
    }

    [Fact]
    public void ChangingSongsKeepsItFitted()
    {
        var song = Song("a", 300);
        var other = Song("b", 200);
        var project = FitOn(WithSongSeconds(Generate(20, 0, Song("a", 120)), 100));
        var fitted = Retimer.Retime(project, Lookup(song, other));
        var more = WithMusic(fitted, songs => songs.Concat(new[] { new Song { File = other.File, Duration = 60 } }).ToList(), t => t with { Crossfade = 2 });
        var after = Retimer.Retime(more, Lookup(song, other)).Films[0];
        Assert.Equal(100 + 60 - 2, MusicLength(after), 3);
        Assert.Equal(158, TimelineResolver.TotalDuration(after), 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SongsAddedToAOneSongFilmCrossfadeAsWhenTheFilmIsMade(bool fit)
    {
        // A film made with one song has no crossfade; songs added in the editor get the style's (travel: 3 s), as the director gives a film made with several.
        var song = Song("a", 300);
        var other = Song("b", 200);
        var project = WithSongSeconds(Generate(20, 0, Song("a", 120)), 20);
        Assert.Equal(0, project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Crossfade);
        var more = WithMusic(fit ? FitOn(project) : project, songs => songs.Concat(new[] { new Song { File = other.File, Duration = 60 } }).ToList());
        var music = Retimer.Retime(more, Lookup(song, other)).Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        Assert.Equal(2, music.Songs.Count);
        Assert.Equal(Math.Min(StyleProfile.Travel.Crossfade, 20 * 0.25), music.Crossfade, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShortSongCapsTheCrossfadeAtAQuarterOfIt(bool fit)
    {
        // 45, 30, 20 and 15 s: a 4 s crossfade would leave the 15 s song with more than half of it fading; a quarter of it (3.75 s) at most, as the director does.
        var songs = new[] { Song("s45", 45), Song("s30", 30), Song("s20", 20), Song("s15", 15) };
        var project = WithSongSeconds(Generate(20, 0, Song("a", 120)), 45);
        var four = WithMusic(fit ? FitOn(project) : project, _ => songs.Select(s => new Song { File = s.File, Duration = s.Duration }).ToList(), t => t with { Crossfade = 4 });
        var film = Retimer.Retime(four, Lookup(songs)).Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        Assert.Equal(3.75, music.Crossfade, 3);
        if (fit)
        {
            Assert.Equal(45 + 30 + 20 + 15 - (3 * 3.75), MusicLength(film), 3);
        }
    }

    [Fact]
    public void TransitionsNeverExceedHalfOfTheShorterNeighbour()
    {
        var song = Song("a", 900);
        foreach (var scope in new[] { FitScopes.Both, FitScopes.Transitions })
        {
            var fitted = Retimer.Retime(FitOn(WithSongSeconds(Generate(12, 0, Song("a", 120)), 300), scope), Lookup(song)).Films[0];
            var visible = ClipTimes.Visible(fitted);
            var clips = fitted.Tracks.Visual;
            for (var k = 0; k < clips.Count - 1; k++)
            {
                Assert.True(clips[k].Transition!.Duration <= (0.5 * Math.Min(visible[k], visible[k + 1])) + 0.002, $"{scope} transition {k}");
            }
        }
    }

    [Fact]
    public void KenBurnsFollowsTheNewDurationUntouched()
    {
        var song = Song("a", 300);
        var project = WithSongSeconds(Generate(12, 0, Song("a", 120)), 200);
        var before = project.Films[0].Tracks.Visual.Select(c => c.KenBurns).ToList();
        var fitted = Retimer.Retime(FitOn(project), Lookup(song)).Films[0];
        Assert.Equal(before, fitted.Tracks.Visual.Select(c => c.KenBurns).ToList());
    }

    [Fact]
    public void SolveClampsAndReportsTheMiss()
    {
        var weights = new[] { 5.0, 5.0, 10.0 };
        var scalable = new[] { true, true, true };
        var u = new[] { 1.0, 1.0 };
        var exact = MusicFit.Solve(weights, scalable, u, 0, 40, FitScopes.Both);
        Assert.Equal(40, exact.Slots.Sum(), 6);
        Assert.Equal(2.0, exact.Slots[2] / exact.Slots[0], 6);
        Assert.Equal(0, exact.Miss, 6);

        var tooShort = MusicFit.Solve(weights, scalable, u, 0, 2, FitScopes.Photos);
        Assert.All(tooShort.Slots, s => Assert.Equal(MusicFit.MinPhotoSeconds, s));
        Assert.Equal(1.0, tooShort.Miss, 6);
        Assert.Null(tooShort.Transitions);

        var tooLong = MusicFit.Solve(weights, scalable, u, 0, 500, FitScopes.Both);
        Assert.All(tooLong.Slots, s => Assert.Equal(MusicFit.MaxPhotoSeconds, s));
        Assert.Equal(-410, tooLong.Miss, 6);
    }
}
