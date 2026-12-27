using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>Changing the songs of a finished film puts it together again on the new list (<c>newMusic</c>), without losing songs or anything the person did.</summary>
public class NewMusicTests
{
    internal static readonly SongInput A = DirectorEdgeCaseTests.Song(180, 100, "a");
    internal static readonly SongInput B = DirectorEdgeCaseTests.Song(200, 140, "b");
    internal static readonly SongInput C = DirectorEdgeCaseTests.Song(150, 75, "c");
    internal static readonly SongInput D = DirectorEdgeCaseTests.Song(170, 120, "d");

    internal static SongInput SongFor(string file)
    {
        return new[] { A, B, C, D }.First(s => s.File == file);
    }

    /// <summary>80 photos at 5.5 s on three songs: the third one is cut short.</summary>
    private static Project Made()
    {
        return Director.Generate(DirectorEdgeCaseTests.Photos(80), new[] { A, B, C }, TestData.Options(3, "soft") with { Intro = false });
    }

    internal static AudioTrack Music(Project project)
    {
        return project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
    }

    internal static string Order(Project project)
    {
        return string.Join(" ", Music(project).Songs.Select(s => Path.GetFileNameWithoutExtension(s.File)));
    }

    /// <summary>What the app sends: the new list, with the song that no longer is the last one played to its end.</summary>
    private static Project Change(Project project, params (SongInput Song, bool Added)[] list)
    {
        var old = Music(project).Songs;
        var songs = list.Select((x, i) => x.Added
            ? new Song { File = x.Song.File, Duration = x.Song.Duration, Whole = true }
            : old.First(s => s.File == x.Song.File) is var kept && kept == old[^1] && i < list.Length - 1 ? kept with { Duration = x.Song.Duration } : kept).ToList();
        return WithFilm(project, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = songs } : t).ToList() } });
    }

    internal static Project WithFilm(Project project, Func<Film, Film> change)
    {
        return project with { Films = new List<Film> { change(project.Films[0]) } };
    }

    private static Project Refit(Project project, bool newMusic = true)
    {
        return Retimer.Retime(ProjectEditor.Normalize(project, null, null, null), SongFor, newMusic: newMusic);
    }

    internal static double[] Cuts(Project project)
    {
        var at = ClipTimes.Lead(project.Films[0]);
        return ClipTimes.Visible(project.Films[0]).Select(v => at += v).ToArray();
    }

    private static void EndsWithItsMusicOnTheBeat(Project project)
    {
        var music = Music(project);
        var starts = new List<double>();
        var at = 0.0;
        foreach (var song in music.Songs)
        {
            starts.Add(at);
            at += song.Duration - music.Crossfade;
        }

        var cuts = Cuts(project);
        Assert.Equal(at + music.Crossfade, cuts[^1], 1);
        var onBeat = cuts.SkipLast(1).Count(c => starts.Select((s, i) => SongFor(music.Songs[i].File).Beats!.Beats.Any(b => Math.Abs(s + b - c) < 0.03)).Any(x => x));
        Assert.True(onBeat >= 0.9 * (cuts.Length - 1), $"{onBeat} of {cuts.Length - 1} cuts on a beat");
    }

    [Fact]
    public void ASongMovedForwardPlaysToItsEndAndTheNewLastOneIsCutWhereThePicturesEnd()
    {
        var made = Made();
        Assert.True(Music(made).Songs[^1].Duration < 100);

        var moved = Refit(Change(made, (C, false), (A, false), (B, false)));

        Assert.Equal("c a b", Order(moved));
        Assert.Equal(150, Music(moved).Songs[0].Duration, 1);
        Assert.InRange(Music(moved).Songs[2].Duration, 20, 199);
        Assert.InRange(Cuts(moved)[^1], Cuts(made)[^1] - 3, Cuts(made)[^1] + 3);
        EndsWithItsMusicOnTheBeat(moved);
    }

    [Fact]
    public void MovingASongAwayAndBackGivesTheSameFilm()
    {
        var first = Refit(Made());

        var back = Refit(Change(Refit(Change(first, (C, false), (A, false), (B, false))), (A, false), (B, false), (C, false)));

        Assert.Equal(Order(first), Order(back));
        Assert.Equal(Cuts(first)[^1], Cuts(back)[^1], 1);
        Assert.Equal(Music(first).Songs.Select(s => s.Duration), Music(back).Songs.Select(s => s.Duration));
    }

    [Fact]
    public void ALaterEditThatIsNotOfTheMusicChangesNothing()
    {
        var moved = Refit(Change(Made(), (C, false), (A, false), (B, false)));

        var again = Refit(moved, newMusic: false);

        Assert.Equal(Music(moved).Songs, Music(again).Songs, (a, b) => a.File == b.File && Math.Abs(a.Duration - b.Duration) < 0.01);
        Assert.Equal(moved.Films[0].Tracks.Visual.Select(c => c.Transition?.Duration), again.Films[0].Tracks.Visual.Select(c => c.Transition?.Duration));
        Assert.Equal(Cuts(moved)[^1], Cuts(again)[^1], 1);
    }

    [Fact]
    public void AnAddedSongIsHeardWholeAndThePicturesTakeItsTime()
    {
        // It was dropped at once: the pictures already had music enough at their pace.
        var made = Made();

        var more = Refit(Change(made, (A, false), (B, false), (C, false), (D, true)));

        Assert.Equal("a b c d", Order(more));
        Assert.Equal(170, Music(more).Songs[^1].Duration, 1);
        Assert.True(Cuts(more)[^1] > Cuts(made)[^1] + 150);
        EndsWithItsMusicOnTheBeat(more);
        // and it is still there after an edit that has nothing to do with the music
        Assert.Equal("a b c d", Order(Refit(more, newMusic: false)));
    }

    [Fact]
    public void ARemovedSongLeavesAFilmThatEndsWithWhatIsLeft()
    {
        var less = Refit(Change(Made(), (B, false), (C, false)));

        Assert.Equal("b c", Order(less));
        Assert.Equal(150, Music(less).Songs[^1].Duration, 1);
        EndsWithItsMusicOnTheBeat(less);
    }

    [Fact]
    public void AShortFilmKeepsEverySongInItsList()
    {
        // 10 photos need one song; once the person has put two in, moving them must not take one out
        var small = Director.Generate(DirectorEdgeCaseTests.Photos(10), new[] { A }, TestData.Options(3, "soft") with { Intro = false });

        var two = Refit(Change(small, (B, true), (A, false)));

        Assert.Equal("b a", Order(two));
        Assert.True(Music(two).Songs[^1].Duration >= 18);
    }

    [Fact]
    public void SongsNoPictureCouldReachAreLeftOut()
    {
        // 5 photos last 150 s at the most
        var small = Director.Generate(DirectorEdgeCaseTests.Photos(5), new[] { A }, TestData.Options(3, "soft") with { Intro = false });

        var many = Refit(Change(small, (A, false), (B, true), (C, true), (D, true)));

        Assert.Equal("a", Order(many));
        // and the film is not stretched for songs that are not in it
        Assert.Equal(Cuts(small)[^1], Cuts(many)[^1], 0);
    }

    [Fact]
    public void AFilmFittedToItsMusicIsFittedToTheNewOne()
    {
        // «Alargar la película» fits it once: changing the order threw the fit away and the last songs were cut again
        var made = Made();
        var fitted = Retimer.Retime(Change(made, (A, false), (B, false), (C, true)), SongFor, fitNow: true);
        Assert.NotNull(fitted.Films[0].Timing.FitStamp);

        var moved = Refit(Change(fitted, (C, false), (A, false), (B, false)));

        Assert.Equal("c a b", Order(moved));
        Assert.Equal(new[] { 150.0, 180, 200 }, Music(moved).Songs.Select(s => Math.Round(s.Duration)));
        Assert.NotNull(moved.Films[0].Timing.FitStamp);
        Assert.Equal(Cuts(fitted)[^1], Cuts(moved)[^1], 1);
    }

    [Fact]
    public void AFixedPhotoTimeIsRespected()
    {
        var made = Made();
        var fixedTime = Retimer.Retime(made, SongFor, new Timing { PhotoSeconds = TimeSetting.Fixed(5) });

        var more = Refit(Change(fixedTime, (A, false), (B, false), (C, false), (D, true)));

        // 80 photos of 5 s end during the third song: the fourth has no picture to play under
        Assert.Equal("a b c", Order(more));
        Assert.InRange(ClipTimes.Visible(more.Films[0]).Average(), 4.9, 5.1);
    }

    [Fact]
    public void WhatThePersonDidStays()
    {
        var made = Made();
        var film = made.Films[0];
        var scenes = film.Tracks.Visual;
        var locked = new Transition { Name = "fade", Duration = 1.2, Locked = true };
        var edited = ProjectEditor.Normalize(
            WithFilm(made, f => f with { Tracks = f.Tracks with { Visual = scenes.Select((c, i) => i == 20 ? c with { Transition = locked } : c).ToList() } }),
            new Dictionary<string, double?> { [scenes[7].Id] = 12 },
            null,
            null);

        var moved = Refit(Change(Refit(edited, newMusic: false), (C, false), (A, false), (B, false))).Films[0];

        Assert.Equal(scenes.Select(c => c.Id), moved.Tracks.Visual.Select(c => c.Id));
        Assert.Equal(12, ClipTimes.Visible(moved)[7], 1);
        Assert.Equal(1.2, moved.Tracks.Visual[20].Transition!.Duration, 2);
        Assert.Equal("fade", moved.Tracks.Visual[20].Transition!.Name);
    }

    [Fact]
    public void VoicesTextsAndSubtitlesStayOverTheirScene()
    {
        var made = Refit(Made());
        var cuts = Cuts(made);
        var total = cuts[^1];
        // a voice one second into scene 41, another right after it, a text over scenes 60 and 61, and a sticker over the whole film
        var project = WithFilm(made, f => f with
        {
            Tracks = f.Tracks with
            {
                Audio = f.Tracks.Audio.Append(new AudioTrack
                {
                    Id = "voice",
                    Kind = AudioTrackKind.Voice,
                    Clips = new List<AudioClip> { new() { Id = "v1", File = "/v1.wav", Start = cuts[40] + 1, Duration = 9 }, new() { Id = "v2", File = "/v2.wav", Start = cuts[40] + 10.2, Duration = 4 } },
                }).ToList(),
            },
            TextItems = new List<TextItem> { new() { Id = "t1", Text = "x", Anchor = TextAnchor.Time, Start = cuts[59], Duration = cuts[61] - cuts[59] }, new() { Id = "t2", Text = "y", ClipId = f.Tracks.Visual[3].Id, Start = 1, Duration = 2 } },
            Overlays = new List<OverlayItem> { new() { Id = "o1", Anchor = TextAnchor.Time, Start = 0, Duration = total } },
            Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Id = "s1", Start = cuts[40] + 7, End = cuts[40] + 9, Text = "hola", Words = new List<SubtitleWord> { new("hola", cuts[40] + 7, cuts[40] + 8) } } } },
        });

        foreach (var changed in new[] { Refit(Change(project, (B, false))), Refit(Change(project, (A, false), (B, false), (C, false), (D, true))) })
        {
            var film = changed.Films[0];
            var now = Cuts(changed);
            Assert.True(Math.Abs(now[^1] - total) > 100);
            var voice = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Voice).Clips;
            Assert.InRange(voice[0].Start, now[40], now[41]);
            Assert.True(voice[1].Start >= voice[0].Start + voice[0].Duration - 0.01, "the two voices do not talk at once");
            Assert.Equal(now[59], film.TextItems[0].Start, 1);
            Assert.Equal(now[61], film.TextItems[0].Start + film.TextItems[0].Duration, 1);
            Assert.Equal((1.0, 2.0), (film.TextItems[1].Start, film.TextItems[1].Duration));
            Assert.Equal(now[^1], film.Overlays[0].Duration, 1);
            var cue = film.Subtitles!.Cues[0];
            Assert.Equal(voice[0].Start + 6, cue.Start, 1);
            Assert.Equal(cue.Start, cue.Words[0].Start, 2);
            Assert.Equal(2, cue.End - cue.Start, 2);
        }
    }

    [Fact]
    public void TheOpeningSlideEndsOnABarOfTheNewFirstSong()
    {
        var made = WithFilm(Made(), f => f with { Intro = new Intro { Place = "Gijón", Duration = 4.4, Transition = new Transition { Name = "fade", Duration = 0.8 } } });
        Assert.True(ClipTimes.Lead(made.Films[0]) > 1);

        var moved = Refit(Change(made, (C, false), (A, false), (B, false)));

        // 75 beats a minute: a bar every 3.2 s
        var lead = ClipTimes.Lead(moved.Films[0]);
        Assert.True(Math.Abs(Math.IEEERemainder(lead, 3.2)) < 0.02, $"lead {lead:0.000}");
    }
}
