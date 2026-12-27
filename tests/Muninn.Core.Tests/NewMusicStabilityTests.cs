using Muninn.Core.Directing;
using Muninn.Core.Model;
using static Muninn.Core.Tests.NewMusicTests;

namespace Muninn.Core.Tests;

/// <summary>
/// Many changes of music one after another: each one is worked out from the film as it was before the first, not from the result of the last one,
/// so small losses never add up and a list that comes back brings its film back.
/// </summary>
public class NewMusicStabilityTests
{
    private static Project Made(int photos, params SongInput[] songs)
    {
        return Director.Generate(DirectorEdgeCaseTests.Photos(photos), songs, TestData.Options(3, "soft") with { Intro = false });
    }

    private static Song Added(SongInput song)
    {
        return new Song { File = song.File, Duration = song.Duration, Whole = true };
    }

    /// <summary>What the app does with a change of the list (<c>arrangeSongs</c>) and the engine's answer.</summary>
    private static Project Change(Project project, Func<List<Song>, IEnumerable<Song>> change)
    {
        return Refit(Listed(project, change), true);
    }

    private static Project Listed(Project project, Func<List<Song>, IEnumerable<Song>> change)
    {
        var film = project.Films[0];
        var old = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music)?.Songs ?? new List<Song>();
        var last = old.LastOrDefault();
        var fitted = film.Timing.FitToMusic || film.Timing.FitStamp is not null;
        var next = change(old.ToList()).ToList();
        next = next.Select((s, i) => ReferenceEquals(s, last) && !fitted && !s.Whole && s.Loop is null && i < next.Count - 1 ? s with { Duration = SongFor(s.File).Duration - s.In } : s).ToList();
        return WithFilm(project, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = next } : t).ToList() } });
    }

    private static Project Refit(Project project, bool newMusic = false, bool fitNow = false)
    {
        return Retimer.Retime(ProjectEditor.Normalize(project, null, null, null), SongFor, fitNow: fitNow, newMusic: newMusic);
    }

    private static Project WithTiming(Project project, Func<Timing, Timing> change)
    {
        return WithFilm(project, f => f with { Timing = change(f.Timing) });
    }

    private static double Length(Project project)
    {
        return Cuts(project)[^1];
    }

    private static double MusicLength(Project project)
    {
        var music = Music(project);
        return music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * music.Crossfade);
    }

    /// <summary>Start and end of a scene on the film.</summary>
    private static (double From, double To) Scene(Project project, int index)
    {
        var cuts = Cuts(project);
        return (index == 0 ? ClipTimes.Lead(project.Films[0]) : cuts[index - 1], cuts[index]);
    }

    private static List<AudioClip> Voices(Project project)
    {
        return project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Voice).Clips;
    }

    private static Project WithVoices(Project project, IEnumerable<AudioClip> clips)
    {
        return WithFilm(project, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Append(new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice, Clips = clips.ToList() }).ToList() } });
    }

    private static AudioClip Voice(int scene, double start, double seconds)
    {
        return new AudioClip { Id = $"v{scene}", File = $"/v{scene}.wav", Start = Math.Round(start, 3), Duration = seconds };
    }

    [Fact]
    public void AVoiceOnEveryScenePlaysOverItsSceneAfterASongGoesAndAnotherComes()
    {
        var made = Refit(Made(60, A, B), true);
        var project = WithVoices(made, Enumerable.Range(10, 40).Select(i => Voice(i, Scene(made, i).From + 0.3, 4.2)));
        var before = Voices(project).Select((v, k) => v.Start - Scene(project, 10 + k).From).ToList();

        var fewer = Change(project, l => l.Skip(1));
        var other = Change(fewer, l => l.Append(Added(C)));
        var back = Change(other, l => l.Where(s => s.File != C.File).Prepend(Added(A) with { Whole = false }));

        foreach (var film in new[] { other, back })
        {
            for (var k = 0; k < 40; k++)
            {
                var (from, to) = Scene(film, 10 + k);
                Assert.InRange(Voices(film)[k].Start, from - 0.01, to);
                if (to - from >= 4.6)
                {
                    Assert.InRange(Voices(film)[k].Start - from, before[k] - 0.6, before[k] + 0.6);
                }
            }
        }
    }

    [Fact]
    public void TextsAndSubtitlesComeBackToWhatTheyWereWithTheirSongs()
    {
        var made = Refit(Made(80, A, B, C), true);
        var at = Scene(made, 40).From;
        var project = WithFilm(made, f => f with
        {
            TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(at + 1, 3), Duration = 4 } },
            Overlays = new List<OverlayItem> { new() { Id = "o", Anchor = TextAnchor.Time, Start = Math.Round(at + 0.5, 3), Duration = 3 } },
            Titles = new List<TextOverlay> { new() { Text = "y", Kind = TitleKind.Text, Start = Math.Round(at + 2, 3), Duration = 2 } },
            Subtitles = new SubtitleTrack
            {
                Cues = new List<SubtitleCue>
                {
                    new() { Id = "s1", Start = Math.Round(at + 0.2, 3), End = Math.Round(at + 2.2, 3), Text = "uno", Words = new List<SubtitleWord> { new("uno", Math.Round(at + 0.2, 3), Math.Round(at + 1, 3)) } },
                    new() { Id = "s2", Start = Math.Round(at + 2.4, 3), End = Math.Round(at + 4.4, 3), Text = "dos" },
                },
            },
        });

        var film = project;
        for (var i = 0; i < 6; i++)
        {
            film = Change(film, l => l.Skip(1));
            var cues = film.Films[0].Subtitles!.Cues;
            Assert.True(cues[1].Start >= cues[0].End - 0.002, $"round {i}: {cues[0].Start:0.00}-{cues[0].End:0.00} and {cues[1].Start:0.00}-{cues[1].End:0.00}");
            Assert.All(cues, c => Assert.Equal(2, c.End - c.Start, 2));
            film = Change(film, l => l.Prepend(new Song { File = A.File, Duration = A.Duration }));
        }

        Assert.Equal(Cuts(project), Cuts(film), (a, b) => Math.Abs(a - b) < 0.02);
        var (was, now) = (project.Films[0], film.Films[0]);
        Assert.Equal(4, now.TextItems[0].Duration, 1);
        Assert.Equal(was.TextItems[0].Start, now.TextItems[0].Start, 1);
        Assert.Equal((was.Overlays[0].Start, 3.0), (now.Overlays[0].Start, now.Overlays[0].Duration), (a, b) => Math.Abs(a.Item1 - b.Item1) < 0.03 && Math.Abs(a.Item2 - b.Item2) < 0.03);
        Assert.Equal(was.Titles[0].Start, now.Titles[0].Start, 1);
        Assert.Equal(was.Subtitles!.Cues.Select(c => c.Start), now.Subtitles!.Cues.Select(c => c.Start), (a, b) => Math.Abs(a - b) < 0.03);
        Assert.Equal(now.Subtitles.Cues[0].Start, now.Subtitles.Cues[0].Words[0].Start, 2);
    }

    [Fact]
    public void WhatThePersonMovesAfterwardsStaysWhereTheyPutIt()
    {
        var made = Refit(Made(80, A, B, C), true);
        var moved = Change(WithVoices(made, new[] { Voice(40, Scene(made, 40).From + 1, 2) }), l => l.Skip(1));
        // the person drags the voice to another scene
        var dragged = WithFilm(moved, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Voice ? t with { Clips = new List<AudioClip> { t.Clips[0] with { Start = Math.Round(Scene(moved, 20).From + 0.5, 3) } } } : t).ToList() } });

        var after = Change(dragged, l => l.Append(Added(D)));

        Assert.Equal(Scene(after, 20).From + 0.5, Voices(after)[0].Start, 1);
    }

    [Theory]
    [InlineData(4.0)]
    [InlineData(4.9)]
    [InlineData(4.5)]
    public void TheOpeningSlideNeverWandersFromTheLengthItHad(double lead)
    {
        var film = WithFilm(Made(80, A, B, C), f => f with { Intro = new Intro { Place = "Gijón", Duration = lead + 0.4, Transition = new Transition { Name = "fade", Duration = 0.8 } } });
        Assert.Equal(lead, ClipTimes.Lead(film.Films[0]), 2);
        film = Refit(film, true);
        var first = ClipTimes.Lead(film.Films[0]);
        double[]? cuts = null;

        for (var i = 0; i < 12; i++)
        {
            // the first song goes to the end: after three of them the order is the first one again
            film = Change(film, l => l.Skip(1).Append(l[0]));
            Assert.InRange(ClipTimes.Lead(film.Films[0]), Math.Min(lead, 3) - 0.01, lead + 1.51);
            if (i % 3 == 2)
            {
                Assert.Equal(first, ClipTimes.Lead(film.Films[0]), 2);
                // (the film was made without its slide: the first round finds the end of its last song)
                cuts ??= Cuts(film);
                Assert.Equal(cuts, Cuts(film), (a, b) => Math.Abs(a - b) < 0.02);
            }
        }
    }

    [Fact]
    public void AFilmThatCannotHoldTheNewSongsStaysAsItWas()
    {
        var made = Made(5, A);

        var more = Change(made, l => l.Append(Added(B)).Append(Added(C)));

        // «a» alone would have to play whole for the others to come in, and five photos do not reach its end and another song
        Assert.Equal("a", Order(more));
        Assert.Equal(Length(made), Length(more), 0);
        // and an edit of something else keeps that film
        Assert.Equal(Length(more), Length(Refit(more)), 1);
        Assert.Equal(Order(more), Order(Refit(more)));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(40)]
    public void AShortFilmEndsWithItsMusicAfterASongComesAndGoes(int photos)
    {
        var made = Made(photos, A);

        var more = Change(made, l => l.Prepend(Added(D)));
        var less = Change(more, _ => Music(made).Songs);

        Assert.Equal(MusicLength(more), Length(more), 1);
        Assert.Equal(MusicLength(less), Length(less), 1);
        Assert.Equal(Length(made), Length(less), 0);
        var none = Change(more, _ => Array.Empty<Song>());
        Assert.InRange(ClipTimes.Visible(none.Films[0]).Average(), 4.5, 6.5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SongsRepeatedToFillAFixedTimeAreNotThePersons(bool wantedLength)
    {
        var made = Change(Made(30, A), l => l.ToList());
        var normal = Length(made);

        var longer = wantedLength
            ? Retimer.Retime(made, SongFor, target: 600)
            : Refit(WithTiming(made, t => t with { PhotoSeconds = TimeSetting.Fixed(20) }));
        Assert.Equal("a a a a", Order(longer));
        var again = Refit(WithTiming(longer, t => t with { PhotoSeconds = TimeSetting.Auto }));

        Assert.Equal("a", Order(again));
        Assert.Equal(normal, Length(again), 0);
    }

    [Fact]
    public void TheSameSongTwiceKeepsWhatEachOneHas()
    {
        var made = Made(30, A);
        var twice = Change(made, l => l.Append(Added(A) with { In = 30, Duration = 150, Volume = 0.5, FadeIn = 2 }));

        foreach (var film in new[] { twice, Refit(twice), Refit(Refit(twice)) })
        {
            var songs = Music(film).Songs;
            Assert.Equal(new[] { 180.0, 150 }, songs.Select(s => Math.Round(s.Duration)));
            Assert.Equal((0.0, 1.0, false), (songs[0].In, songs[0].Volume, songs[0].Whole));
            Assert.Equal((30.0, 0.5, 2.0, true), (songs[1].In, songs[1].Volume, songs[1].FadeIn, songs[1].Whole));
            Assert.Equal(MusicLength(film), Length(film), 1);
        }

        // twice in a film with a fixed time, and back
        var there = Refit(WithTiming(twice, t => t with { PhotoSeconds = TimeSetting.Fixed(15) }));
        Assert.Equal(0.5, Music(there).Songs[1].Volume);
        var back = Refit(WithTiming(there, t => t with { PhotoSeconds = TimeSetting.Auto }));
        Assert.Equal("a a", Order(back));
        Assert.Equal(30, Music(back).Songs[1].In);
    }

    [Fact]
    public void APhotoTimeAskedForWithTheSongsWinsOverAnOldFit()
    {
        var fitted = Refit(Made(80, A, B, C), fitNow: true);
        Assert.NotNull(fitted.Films[0].Timing.FitStamp);

        var both = Change(WithTiming(fitted, t => t with { PhotoSeconds = TimeSetting.Fixed(3) }), l => l.Skip(1).Append(l[0]));

        Assert.InRange(ClipTimes.Visible(both.Films[0]).Average(), 2.9, 3.1);
        // a film with a fixed time that was then made as long as its songs is still fitted
        var fixedAndFitted = Refit(WithTiming(fitted, t => t with { PhotoSeconds = TimeSetting.Fixed(3) }), fitNow: true);
        var moved = Change(fixedAndFitted, l => l.Skip(1).Append(l[0]));
        Assert.Equal(Length(fixedAndFitted), Length(moved), 1);
    }

    [Fact]
    public void AFitThatWasTurnedOffDoesNotComeBackWithTheSongs()
    {
        var on = Refit(WithTiming(Made(30, A, B), t => t with { FitToMusic = true }));
        var off = Refit(WithTiming(on, t => t with { FitToMusic = false }));
        Assert.Equal(Length(on), Length(off), 1);

        var more = Change(off, l => l.Append(new Song { File = C.File, Duration = C.Duration }));

        Assert.Null(more.Films[0].Timing.FitStamp);
        Assert.True(Music(more).Songs[^1].Duration < C.Duration - 1, "the last song ends with the pictures again");
    }

    [Fact]
    public void OnlyTheEditedFilmIsPutTogetherAgain()
    {
        var one = Made(30, A);
        var two = Made(40, B).Films[0] with { Id = "f2" };
        var project = one with { Films = new List<Film> { one.Films[0], two } };
        var plain = Retimer.Retime(project, SongFor);

        var changed = Retimer.Retime(project, SongFor, newMusic: true);

        Assert.True(changed.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Arranged);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(plain.Films[1], ProjectJson.Options), System.Text.Json.JsonSerializer.Serialize(changed.Films[1], ProjectJson.Options));
    }

    [Fact]
    public void ATitleNearTheEndMovesWithItsSceneInsteadOfGoingAway()
    {
        var made = Refit(Made(80, A, B, C), true);
        var project = WithFilm(made, f => f with { Titles = new List<TextOverlay> { new() { Text = "fin", Kind = TitleKind.Text, Start = Math.Round(Scene(made, 78).From + 0.5, 3), Duration = 2 } } });

        var less = Change(project, l => l.Take(1));

        var title = Assert.Single(less.Films[0].Titles);
        Assert.InRange(title.Start, Scene(less, 78).From, Scene(less, 78).To);
    }

    [Fact]
    public void AnEditOfSomethingElseLeavesEveryCutWhereItIs()
    {
        var film = Change(Change(Made(60, A, B), l => l.Append(Added(C))), l => l.Skip(1));
        var cuts = Cuts(film);
        for (var i = 0; i < 4; i++)
        {
            film = Refit(film);
        }

        Assert.Equal(cuts, Cuts(film), (a, b) => Math.Abs(a - b) < 0.01);
    }

    [Fact]
    public void AFilmSavedAndOpenedAgainStillRemembersWhereThingsWere()
    {
        var made = Refit(Made(60, A, B), true);
        var project = WithVoices(made, Enumerable.Range(10, 20).Select(i => Voice(i, Scene(made, i).From + 0.3, 4.2)));
        var shorter = Change(project, l => l.Skip(1));
        var file = Path.Combine(Path.GetTempPath(), $"muninn-{Guid.NewGuid():N}.muninn.json");
        try
        {
            shorter.Save(file);
            var opened = Project.Load(file);
            Assert.Equal(shorter.Films[0].MusicReference!.Items, opened.Films[0].MusicReference!.Items);

            var back = Change(opened, _ => Music(project).Songs);

            Assert.Equal(Voices(project).Select(v => v.Start), Voices(back).Select(v => v.Start), (a, b) => Math.Abs(a - b) < 0.02);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void AVoiceThatHadToWaitGoesBackToItsPlace()
    {
        // three touching voices over scenes that become shorter than them, up to the end of the film
        var made = Refit(Made(30, B), true);
        var from = Length(made) - 12.2;
        var project = WithVoices(made, Enumerable.Range(0, 3).Select(k => Voice(27 + k, from + (k * 4), 4)));

        var shorter = Change(project, _ => new[] { new Song { File = A.File, Duration = 100, Whole = true } });
        var voices = Voices(shorter);
        Assert.True(voices[1].Start >= voices[0].Start + 3.99 && voices[2].Start >= voices[1].Start + 3.99);
        Assert.True(voices[2].Start + 4 <= Length(shorter) + 0.01, "the last voice is heard to its end");

        var back = Change(shorter, _ => Music(project).Songs);
        Assert.Equal(Voices(project).Select(v => v.Start), Voices(back).Select(v => v.Start), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Fact]
    public void ALastSongWithALengthSetByHandKeepsIt()
    {
        var made = Refit(Made(80, A, B, C), true);
        var byHand = Change(made, l => l.Take(2).Append(l[2] with { Duration = 110, Whole = true }));
        Assert.Equal(110, Music(byHand).Songs[^1].Duration, 1);

        var moved = Change(byHand, l => l.Skip(2).Concat(l.Take(2)));

        Assert.Equal(110, Music(moved).Songs[0].Duration, 1);
    }

    [Fact]
    public void AFilmWhoseSongsWereNeverChangedGainsNoNewField()
    {
        foreach (var film in new[] { Refit(Made(30, A)), Refit(WithTiming(Made(30, A), t => t with { PhotoSeconds = TimeSetting.Fixed(20) })) })
        {
            var json = System.Text.Json.JsonSerializer.Serialize(film, ProjectJson.Options);
            Assert.DoesNotContain("musicReference", json);
            Assert.DoesNotContain("arranged", json);
            Assert.DoesNotContain("\"repeat\"", json);
            Assert.DoesNotContain("\"whole\"", json);
            Assert.DoesNotContain("fitSettings", json);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void AnyNumberOfRandomChangesLeavesEverythingInItsPlace(int seed)
    {
        var random = new Random(seed);
        var photos = random.Next(20, 90);
        var film = WithFilm(Made(photos, A, B, C), f => f with { Intro = new Intro { Place = "Gijón", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } } });
        film = Refit(film, true);
        for (var i = 0; i < Music(film).Songs.Count; i++)
        {
            film = Change(film, l => l.Skip(1).Append(l[0]));
        }

        var home = film;
        var scenes = Enumerable.Range(1, photos - 2).Where(i => i % 3 == 0).ToList();
        film = WithVoices(film, scenes.Select(i => Voice(i, Scene(film, i).From + 0.4, 2)));
        film = WithFilm(film, f => f with
        {
            TextItems = scenes.Select(i => new TextItem { Id = $"t{i}", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(Scene(home, i).From + 0.5, 3), Duration = 2 }).ToList(),
        });
        var start = film;

        for (var i = 0; i < 40; i++)
        {
            film = random.Next(4) switch
            {
                0 when Music(film).Songs.Count > 1 => Change(film, l => l.Where((_, k) => k != i % l.Count)),
                1 when Music(film).Songs.Count < 5 => Change(film, l => l.Append(Added(new[] { A, B, C, D }[random.Next(4)]))),
                2 => Refit(film),
                _ => Change(film, l => l.Skip(1).Append(l[0])),
            };
            Assert.Equal(MusicLength(film), Length(film), 1);
            Assert.InRange(ClipTimes.Lead(film.Films[0]), 3 - 0.01, 6.01);
            Assert.True(ClipTimes.Visible(film.Films[0]).Average() < 31);
            for (var k = 0; k < scenes.Count; k++)
            {
                var (from, to) = Scene(film, scenes[k]);
                Assert.InRange(Voices(film)[k].Start, from - 0.7, to + 0.7);
                Assert.InRange(film.Films[0].TextItems[k].Start, from - 0.7, to + 0.7);
            }
        }

        // the first list again: the first film again, to the last text
        film = Change(film, _ => Music(start).Songs.Select((s, k) => k < 2 ? s : s with { Duration = SongFor(s.File).Duration }));
        Assert.Equal(Cuts(start), Cuts(film), (a, b) => Math.Abs(a - b) < 0.05);
        Assert.Equal(Voices(start).Select(v => v.Start), Voices(film).Select(v => v.Start), (a, b) => Math.Abs(a - b) < 0.1);
        Assert.All(film.Films[0].TextItems, t => Assert.Equal(2, t.Duration, 1));
    }
}
