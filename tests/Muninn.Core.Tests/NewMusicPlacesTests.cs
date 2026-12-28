using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using static Muninn.Core.Tests.NewMusicStabilityTests;
using static Muninn.Core.Tests.NewMusicTests;

namespace Muninn.Core.Tests;

/// <summary>A film on new songs that goes on being edited: lengths set by hand in a fit, songs that start later, and what is over a video, a frozen frame or a scene that moves.</summary>
public class NewMusicPlacesTests
{
    private const int At = 12;

    private static Project Scenes(Project project, Func<List<Clip>, IEnumerable<Clip>> change)
    {
        return WithFilm(project, f => f with { Tracks = f.Tracks with { Visual = change(f.Tracks.Visual.ToList()).ToList() } });
    }

    /// <summary>What the app sends with a length typed or dragged (or, with null, a scene that is unlocked).</summary>
    private static Project Typed(Project project, string id, double? seconds, bool fitNow = false)
    {
        var sent = Scenes(project, c => c.Select(x => x.Id == id ? x with { DurationLocked = seconds is not null } : x));
        return Retimer.Retime(ProjectEditor.Normalize(sent, new Dictionary<string, double?> { [id] = seconds }, null, null), SongFor, fitNow: fitNow);
    }

    private static double Seconds(Project project, string id)
    {
        var film = project.Films[0];
        return ClipTimes.Visible(film)[film.Tracks.Visual.FindIndex(c => c.Id == id)];
    }

    /// <summary>A film «Alargar la película» has made as long as its songs, with or without a fixed photo time.</summary>
    private static Project Lengthened(bool fixedTime)
    {
        var film = Refit(WithTiming(Made(40, A), t => t with { PhotoSeconds = fixedTime ? TimeSetting.Fixed(4) : TimeSetting.Auto }));
        return Refit(Listed(film, l => l.Append(Added(B))), true, fitNow: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALengthSetByHandCountsInAFilmMadeAsLongAsItsSongs(bool fixedTime)
    {
        var film = Lengthened(fixedTime);
        var id = film.Films[0].Tracks.Visual[6].Id;
        foreach (var wanted in new[] { 15.0, 2 })
        {
            var typed = Typed(film, id, wanted);

            // in a fit the scene keeps its proportion to the others, which make room for it
            Assert.InRange(Seconds(typed, id), wanted * 0.93, wanted * 1.07);
            Assert.Equal("a b", Order(typed));
            Assert.Equal(Length(typed), MusicLength(typed), 1);
            Assert.Equal(Cuts(typed), Cuts(Refit(typed)), (a, b) => Math.Abs(a - b) < 0.01);

            // and again over the first one, without having to unlock it
            Assert.InRange(Seconds(Typed(typed, id, 9), id), 8.4, 9.6);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASceneUnlockedInAFilmMadeAsLongAsItsSongsLastsWhatTheOthersDo(bool fixedTime)
    {
        var film = Lengthened(fixedTime);
        var id = film.Films[0].Tracks.Visual[6].Id;

        var unlocked = Typed(Typed(film, id, 20), id, null);

        Assert.False(unlocked.Films[0].Tracks.Visual[6].DurationLocked);
        Assert.InRange(Seconds(unlocked, id), 1, 14);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALengthSetTogetherWithAFitOrBeforeAnotherOneCounts(bool fixedTime)
    {
        var film = Lengthened(fixedTime);
        var id = film.Films[0].Tracks.Visual[6].Id;

        Assert.InRange(Seconds(Typed(film, id, 18, fitNow: true), id), 16.5, 19.5);

        // (a fit keeps the proportion of the scene to the others)
        var fitted = Refit(Typed(film, id, 18), fitNow: true);
        Assert.True(Seconds(fitted, id) > 15);
        Assert.All(fitted.Films[0].Tracks.Visual.Where(c => c.Id != id), c => Assert.True(Seconds(fitted, c.Id) < Seconds(fitted, id)));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(5, false)]
    [InlineData(8, true)]
    [InlineData(40, true)]
    public void ALengthSetByHandInAFittedFilmIsTheOneTypedAlsoWithFewPhotos(int photos, bool fixedTime)
    {
        var made = Refit(WithTiming(Made(photos, DirectorEdgeCaseTests.Song(60, 100, "a")), t => t with { PhotoSeconds = fixedTime ? TimeSetting.Fixed(4) : TimeSetting.Auto }));
        var film = Refit(Listed(made, l => l.Select(s => s with { Duration = photos * 7 })), true, fitNow: true);
        var id = film.Films[0].Tracks.Visual[2].Id;
        foreach (var wanted in new[] { 5.0, 12, 3 })
        {
            film = Typed(film, id, wanted);

            Assert.InRange(Seconds(film, id), wanted - 0.1, wanted + 0.1);
            Assert.Equal(MusicLength(film), Length(film), 1);
            Assert.Equal(Cuts(film), Cuts(Refit(Refit(film))), (a, b) => Math.Abs(a - b) < 0.01);
        }
    }

    [Fact]
    public void ASongThatStartsLaterEndsWithItsFile()
    {
        // cut short as the last one, then started a minute later (the length still fits, so the app leaves it), then alone
        var film = Change(Made(24, A), l => l.Prepend(Added(B)));
        Assert.True(Music(film).Songs[1].Duration < 100);
        var later = Refit(Listed(film, l => new[] { l[0], l[1] with { In = 100 } }), true);

        var alone = Refit(Scenes(Change(later, l => l.Skip(1)), c => c.Concat(Enumerable.Range(0, 40).Select(i => c[i % c.Count] with { Id = $"c{800 + i}" }))));

        var song = Music(alone).Songs[0];
        Assert.InRange(song.In + song.Duration, 20, 180.01);
    }

    [Fact]
    public void TheRepeatsOfAFixedTimeStayMarkedThroughEveryEdit()
    {
        static string Marks(Project p) => string.Join(" ", Music(p).Songs.Select(s => (s.File.Contains("b.") ? "b" : "a") + (s.Repeat ? "+" : "")));
        var film = Refit(WithTiming(Change(Made(40, A), l => l.Append(Added(B))), t => t with { PhotoSeconds = TimeSetting.Fixed(20) }));
        Assert.StartsWith("a b a+", Marks(film));
        var id = film.Films[0].Tracks.Visual[6].Id;

        var edits = new List<Project>
        {
            Refit(film),
            Typed(film, id, 25),
            Typed(Typed(film, id, 25), id, null),
            Refit(Scenes(film, c => c.Where(x => x.Id != id))),
            Refit(Listed(film, l => l.Select((s, i) => i == 0 ? s with { In = 60 } : s)), true),
            Refit(Listed(film, l => new[] { l[1], l[0] }.Concat(l.Skip(2))), true),
            Refit(WithTiming(film, t => t with { PhotoSeconds = TimeSetting.Fixed(25) })),
        };

        foreach (var edited in edits)
        {
            var marks = Marks(edited).Split(' ');
            Assert.Equal(new[] { "a", "b" }, marks.Where(m => !m.EndsWith('+')).Order());
            Assert.All(marks.Skip(2), m => Assert.EndsWith("+", m));
            Assert.True(marks.Length > 2);
        }
    }

    [Fact]
    public void AWholeSongCutByAPhotoTimeAndStartedLaterEndsWithItsFile()
    {
        var film = Refit(WithTiming(Change(Made(30, A), l => new[] { Added(B) }), t => t with { PhotoSeconds = TimeSetting.Fixed(3) }));
        Assert.True(Music(film).Songs[0].Duration < 120);

        var back = Refit(WithTiming(Listed(film, l => new[] { l[0] with { In = 80 } }), t => t with { PhotoSeconds = TimeSetting.Auto }), true);

        Assert.Equal(120, Music(back).Songs[0].Duration, 1);
    }

    /// <summary>A film on new songs with a video of 30 s that has a sound, a voice, a text and a subtitle on what is seen at second 10 of its file.</summary>
    private static Project WithVideo(VideoEdit? edit = null, bool refit = true)
    {
        var film = Change(Scenes(Made(40, A, B), c => c.Select((x, i) => i == At
            ? x with { Kind = ClipKind.Video, Source = "/media/v.mp4", In = 4, Duration = 24, DurationLocked = true, KenBurns = null, Video = edit }
            : x)), l => l.Reverse<Song>());
        var on = SecondOf(film, film.Films[0].Tracks.Visual[At].Id, 10);
        var placed = WithVoices(film, new[] { Voice(1, on, 1) });
        placed = WithFilm(placed, f => f with
        {
            Tracks = f.Tracks with { Audio = f.Tracks.Audio.Append(new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { Voice(1, on, 2) with { Id = "fx" } } }).ToList() },
            TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(on, 3), Duration = 2 } },
            Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Id = "q", Text = "x", Start = Math.Round(on, 3), End = Math.Round(on + 1, 3) } } },
        });
        return refit ? Refit(placed) : placed;
    }

    /// <summary>The moment of the film when a second of the file is on screen in a scene.</summary>
    private static double SecondOf(Project project, string id, double second)
    {
        var film = project.Films[0];
        var i = film.Tracks.Visual.FindIndex(c => c.Id == id);
        return Scene(project, i).From - ((film.Tracks.Visual[i - 1].Transition?.Duration ?? 0) / 2) + VideoFx.OffsetOf(film.Tracks.Visual[i], second)!.Value;
    }

    private static void AllAt(double moment, Project project)
    {
        var film = project.Films[0];
        var starts = new[] { Voices(project)[0].Start, film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Effects).Clips[0].Start, film.TextItems[0].Start, film.Subtitles!.Cues[0].Start };
        Assert.All(starts, s => Assert.InRange(s, moment - 0.02, moment + 0.02));
    }

    private static Project Video(Project project, Func<Clip, Clip> change, double seconds)
    {
        return Typed(Scenes(project, c => c.Select((x, i) => i == At ? change(x) : x)), project.Films[0].Tracks.Visual[At].Id, seconds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsOverAVideoStaysOnItsPicture(bool refit)
    {
        // (refit: false = it has just been put there, and the edit of the video is the first thing the engine hears of it)
        var film = WithVideo(refit: refit);
        var id = film.Films[0].Tracks.Visual[At].Id;
        AllAt(SecondOf(film, id, 10), film);
        var seconds = Seconds(film, id);

        var tail = Video(film, c => c, 12);
        AllAt(SecondOf(tail, id, 10), tail);
        var head = Video(film, c => c with { In = 8 }, seconds - 4);
        AllAt(SecondOf(head, id, 10), head);
        var slow = Video(film, c => c with { Video = new VideoEdit { Speed = 0.5 } }, seconds * 2);
        AllAt(SecondOf(slow, id, 10), slow);
        var backwards = Refit(Scenes(film, c => c.Select((x, i) => i == At ? x with { Video = new VideoEdit { Reverse = true } } : x)));
        AllAt(SecondOf(backwards, id, 10), backwards);
        var ramp = Refit(Scenes(film, c => c.Select((x, i) => i == At ? x with { Video = new VideoEdit { Ramp = new List<SpeedKey> { new(0, 0.5), new(1, 1.5) } } } : x)));
        AllAt(SecondOf(ramp, id, 10), ramp);
        var songs = Change(ramp, l => l.Take(1));
        AllAt(SecondOf(songs, id, 10), songs);
        AllAt(SecondOf(Refit(songs), id, 10), Refit(songs));
    }

    [Fact]
    public void WhatWasOverTheEndOfAVideoIsOverWhatIsLeftOfItAndComesBackWithIt()
    {
        var film = WithVideo();
        var id = film.Films[0].Tracks.Visual[At].Id;

        var trimmed = Video(film, c => c, 4);
        AllAt(Scene(trimmed, At).To - 0.1, trimmed);

        AllAt(SecondOf(Video(trimmed, c => c, 20), id, 10), Video(trimmed, c => c, 20));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatComesAfterAFrozenFrameStaysOnItsPicture(bool refit)
    {
        // the app's freezeFrame: the scene is cut at the frame, with a still of 3 s between the two halves
        var film = WithVideo(refit: refit);
        var frozen = Refit(Scenes(film, c => c.SelectMany((x, i) => i != At ? new[] { x } : new[]
        {
            x with { Duration = 3, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } },
            x with { Id = "c901", Kind = ClipKind.Photo, Source = "/still.png", Duration = 3, In = 0, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } },
            x with { Id = "c900", In = 7, Duration = x.Duration - 3 },
        })));

        AllAt(SecondOf(frozen, "c900", 10), frozen);
        AllAt(SecondOf(Refit(frozen), "c900", 10), Refit(frozen));
    }

    [Fact]
    public void WhatIsOverAVideoCutIntoItsBestMomentsGoesToThePieceThatShowsItOrTheNearest()
    {
        Project Cut(params (double From, double To)[] pieces)
        {
            return Refit(Scenes(WithVideo(), c => c.SelectMany((x, i) => i != At ? new[] { x } : pieces.Select((p, k) => x with
            {
                Id = k == 0 ? x.Id : $"c{900 + k}",
                In = p.From,
                Duration = p.To - p.From,
                Transition = k == pieces.Length - 1 ? x.Transition : new Transition { Name = "fade", Duration = 0, Locked = true },
            }))));
        }

        var shown = Cut((4, 7), (9, 12), (20, 25));
        AllAt(SecondOf(shown, "c901", 10), shown);
        var gone = Cut((4, 7), (11, 14), (20, 25));
        AllAt(Scene(gone, At + 1).From, gone);
    }

    [Fact]
    public void AVideoShorterThanItWasDoesNotGiveWhatIsOverItToAnotherPieceThatWasThere()
    {
        // two halves of a video since some time: trimming the first one leaves its sounds on it
        var film = WithVideo();
        var halves = Refit(Scenes(film, c => c.SelectMany((x, i) => i != At ? new[] { x } : new[]
        {
            x with { Duration = 8, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } },
            x with { Id = "c900", In = 12, Duration = x.Duration - 8 },
        })));
        AllAt(SecondOf(halves, film.Films[0].Tracks.Visual[At].Id, 10), halves);

        var trimmed = Video(halves, c => c, 3);

        AllAt(Scene(trimmed, At).To - 0.1, trimmed);
    }

    [Fact]
    public void SomethingOverAPhotoCutInTwoStaysWhereItWasOnIt()
    {
        var film = Typed(Change(Made(40, A, B), l => l.Reverse<Song>()), "c013", 10);
        var index = film.Films[0].Tracks.Visual.FindIndex(c => c.Id == "c013");
        var (from, _) = Scene(film, index);
        foreach (var at in new[] { 3.0, 7 })
        {
            var placed = Refit(WithVoices(film, new[] { Voice(1, from + at, 1) }));
            var cut = Refit(Scenes(placed, c => c.SelectMany((x, i) => i != index ? new[] { x } : new[]
            {
                x with { Duration = 5 + ((c[i - 1].Transition?.Duration ?? 0) / 2), Transition = new Transition { Name = "fade", Duration = 0, Locked = true } },
                x with { Id = "c900", Duration = 5 + ((x.Transition?.Duration ?? 0) / 2) },
            })));

            Assert.InRange(Voices(cut)[0].Start - Scene(cut, index).From, at - 0.02, at + 0.02);
        }
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("lock")]
    [InlineData("add")]
    [InlineData("move")]
    [InlineData("songs")]
    [InlineData("slide")]
    public void WhatWasPutSinceTheLastRefitBelongsToTheSceneThePersonSaw(string edit)
    {
        var film = Refit(WithFilm(Change(Made(40, A, B), l => l.Reverse<Song>()), f => f with { Intro = new Intro { Place = "x", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } } }));
        var clips = film.Films[0].Tracks.Visual;
        var (from, _) = Scene(film, 15);
        var placed = WithFilm(WithVoices(film, new[] { Voice(1, from + 0.4, 1) }), f => f with
        {
            TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(from + 0.4, 3), Duration = 2 } },
            Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Id = "q", Text = "x", Start = Math.Round(from + 0.4, 3), End = Math.Round(from + 1.4, 3) } } },
        });

        var edited = edit switch
        {
            "remove" => Refit(Scenes(placed, c => c.Skip(3))),
            "lock" => Typed(placed, clips[3].Id, 20),
            "add" => Refit(Scenes(placed, c => c.Take(4).Concat(Enumerable.Range(0, 5).Select(i => c[i] with { Id = $"c{800 + i}" })).Concat(c.Skip(4)))),
            "move" => Refit(Scenes(placed, c => c.Where((_, i) => i != 15).Append(c[15]))),
            "songs" => Change(placed, l => l.Take(1)),
            _ => Refit(WithFilm(placed, f => f with { Intro = f.Intro! with { Enabled = false } })),
        };

        var scene = Scene(edited, edited.Films[0].Tracks.Visual.FindIndex(c => c.Id == clips[15].Id));
        foreach (var start in new[] { Voices(edited)[0].Start, edited.Films[0].TextItems[0].Start, edited.Films[0].Subtitles!.Cues[0].Start })
        {
            Assert.InRange(start - scene.From, 0, 0.41);
        }
    }

    [Fact]
    public void AVolumeLineOverTwoVoicesComesBackWithItsSong()
    {
        var made = Change(Made(40, A, B), l => l.Reverse<Song>());
        var film = Refit(WithFilm(WithVoices(made, new[] { Voice(1, 100, 14), Voice(2, 116, 14) }), f => f with
        {
            Tracks = f.Tracks with
            {
                Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Voice
                    ? t with { Envelope = new List<VolumePoint> { new(99, 0.1), new(100, 1), new(114, 1), new(114.8, 0.1), new(115.5, 0.1), new(116, 1), new(130, 1), new(131, 0.1) } }
                    : t).ToList(),
            },
        }));

        static List<VolumePoint> Line(Project p) => p.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Voice).Envelope;
        static double Gain(Project p, double t)
        {
            var after = Line(p).FindIndex(x => x.Time > t);
            var (one, two) = (Line(p)[after - 1], Line(p)[after]);
            return one.Gain + ((two.Gain - one.Gain) * (t - one.Time) / (two.Time - one.Time));
        }

        var alone = Change(film, l => l.Take(1));
        var back = Change(alone, l => l.Append(Added(A) with { Whole = false }));
        foreach (var project in new[] { film, alone, back, Change(back, l => l.Take(1)) })
        {
            Assert.All(Voices(project), v => Assert.Equal(1, Gain(project, v.Start + 5), 2));
            Assert.Equal(Line(project).OrderBy(p => p.Time), Line(project));
        }

        Assert.Equal(Line(film).Select(p => p.Time), Line(back).Select(p => p.Time), (x, y) => Math.Abs(x - y) < 0.02);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASongThatIsNeverHeardDoesNotChangeTheOthers(bool fixedTime)
    {
        var shorty = DirectorEdgeCaseTests.Song(6, 120, "e");
        SongInput Find(string file) => file == shorty.File ? shorty : SongFor(file);
        var made = WithTiming(Made(fixedTime ? 20 : 7, A, B), t => t with { PhotoSeconds = fixedTime ? TimeSetting.Fixed(7) : TimeSetting.Auto });
        var film = Listed(made, _ => new[] { Added(A) with { Duration = 60 }, Added(B), Added(shorty) });

        var once = Retimer.Retime(film, Find, newMusic: true);
        var twice = Retimer.Retime(ProjectEditor.Normalize(once, null, null, null), Find);

        Assert.DoesNotContain(Music(once).Songs, s => s.File == shorty.File);
        Assert.Equal(Music(once).Crossfade, Music(twice).Crossfade, 2);
        Assert.Equal(Cuts(once), Cuts(twice), (a, b) => Math.Abs(a - b) < 0.02);
    }

    /// <summary>A film on new songs with a voice, a sound, a text and a sticker over scene <see cref="At"/>, and a voice over every scene of a stretch.</summary>
    private static Project Dressed()
    {
        var film = Change(Made(30, A), l => l.Prepend(Added(B)));
        double On(int scene) => Math.Round(Scene(film, scene).From + 1, 3);
        film = WithVoices(film, Enumerable.Range(6, 9).Select(i => Voice(i, On(i), 1)));
        return Refit(WithFilm(film, f => f with
        {
            Tracks = f.Tracks with { Audio = f.Tracks.Audio.Append(new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { Voice(At, On(At), 1) with { Id = "fx" } } }).ToList() },
            TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = On(At), Duration = 1 } },
            Overlays = new List<OverlayItem> { new() { Id = "o", Anchor = TextAnchor.Time, Start = On(At), Duration = 1 } },
            Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Id = "s", Text = "s", Start = On(At + 1) + 2, End = On(At + 1) + 3 } } },
        }));
    }

    private static List<(string Id, double Start)> Items(Project project)
    {
        var film = project.Films[0];
        return Voices(project).Select(v => (v.Id, v.Start)).Append(("fx", film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Effects).Clips[0].Start))
            .Append(("t", film.TextItems[0].Start)).Append(("o", film.Overlays[0].Start)).Append(("s", film.Subtitles!.Cues[0].Start)).ToList();
    }

    [Theory]
    [InlineData(5, 11)]
    [InlineData(12, 1)]
    [InlineData(0, 14)]
    public void WhatWasOverScenesThatAreTakenOutIsWhereTheyWere(int first, int count)
    {
        var film = Dressed();
        var gone = film.Films[0].Tracks.Visual.Skip(first).Take(count).Select(c => c.Id).ToHashSet();
        var next = film.Films[0].Tracks.Visual[first + count].Id;

        var less = Refit(Scenes(film, c => c.Where(x => !gone.Contains(x.Id))));

        var join = Scene(less, less.Films[0].Tracks.Visual.FindIndex(c => c.Id == next)).From;
        Assert.All(Items(less).Where(i => i.Id is "fx" or "t" or "o"), i => Assert.InRange(i.Start, join - 0.01, join + 0.4));
        // the voices one after another from there, in the order they had
        var voices = Voices(less).Where(v => gone.Contains(film.Films[0].Tracks.Visual[int.Parse(v.Id[1..])].Id)).ToList();
        Assert.Equal(voices.OrderBy(v => v.Start), voices);
        Assert.InRange(voices[0].Start, join - 0.01, join + 0.4);
        Assert.InRange(voices[^1].Start, join, join + voices.Count + 0.5);
        Assert.Equal(Items(less), Items(Refit(Refit(less))));

        // undone, the film is the one it was; and it stays there
        Assert.Equal(Items(film), Items(Refit(film)));
    }

    [Fact]
    public void WhatWasOverTheLastScenesEndsWithTheFilmWhenTheyAreTakenOut()
    {
        var film = Dressed();
        var less = Refit(Scenes(film, c => c.Take(9)));

        var last = Scene(less, 8);
        Assert.All(Items(less).Where(i => i.Id is "fx" or "t" or "o" or "s"), i => Assert.InRange(i.Start, last.To - 2.1, last.To - 0.99));
        Assert.Equal(Items(less), Items(Refit(less)));
        // scenes put after them do not take it along
        var more = Refit(Scenes(less, c => c.Concat(film.Films[0].Tracks.Visual.Skip(20))));
        var there = Scene(more, 8);
        Assert.InRange(Items(more).First(i => i.Id == "t").Start, there.From, there.To);
    }

    [Fact]
    public void WhatWasOverPhotosPutTogetherIsOnTheOneThatHasThem()
    {
        var film = Dressed();
        var both = Refit(Scenes(film, c => c.Select((x, i) => i == At ? x with { Id = "joined" } : x).Where((_, i) => i != At + 1)));

        Assert.Equal("joined", both.Films[0].TextItems[0].Hook!.To);
        Assert.Equal("joined", both.Films[0].Subtitles!.Cues[0].Hook!.To);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("paste")]
    [InlineData("best")]
    [InlineData("trim")]
    [InlineData("songs")]
    [InlineData("slide")]
    public void AFilmLeftHalfwayIsSeenAndPutRightWithoutItsSongs(string edit)
    {
        var film = Dressed();
        var clips = film.Films[0].Tracks.Visual;
        Assert.True(Retimer.Settled(film.Films[0]));
        Assert.Same(film, Retimer.Settle(film));

        var half = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(edit switch
        {
            "remove" => Scenes(film, c => c.Where((_, i) => i is < 3 or > 7)),
            "paste" => Scenes(film, c => c.Take(4).Concat(c.Skip(9).Take(3).Select((x, i) => x with { Id = $"p{i}" })).Concat(c.Skip(4))),
            "best" => Scenes(film, c => c.Select((x, i) => i == At ? x with { Duration = x.Duration / 2, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } } : x)),
            "trim" => Scenes(film, c => c.Select((x, i) => i == 4 ? x with { Duration = x.Duration + 2 } : x)),
            "slide" => WithFilm(film, f => f with { Intro = new Intro { Place = "Gijón", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } } }),
            _ => Listed(film, l => l.Skip(1)),
        }));
        Assert.False(Retimer.Settled(half.Films[0]));

        // the scenes last what they lasted, and everything is on its own
        var right = Retimer.Settle(half);
        Assert.Equal(Cuts(half), Cuts(right));
        var over = right.Films[0].Tracks.Visual.FindIndex(c => c.Id == clips[At].Id);
        Assert.InRange(right.Films[0].TextItems[0].Start, Scene(right, over).From, Scene(right, over).To);
        // and the next re-fit gives the film it would have given without stopping there
        Assert.Equal(Items(Refit(half)), Items(Refit(right)), (a, b) => a.Id == b.Id && Math.Abs(a.Start - b.Start) < 0.01);
        Assert.True(Retimer.Settled(Refit(half).Films[0]));
    }

    [Fact]
    public void AFilmWithoutNewSongsIsLeftAsItCame()
    {
        var film = Made(20, A);
        Assert.True(Retimer.Settled(film.Films[0]));
        var half = Scenes(Retimer.Adopt(film), c => c.Skip(4));
        Assert.True(Retimer.Settled(half.Films[0]));
        Assert.Same(half, Retimer.Settle(half));
    }

    [Fact]
    public void ScenesPastedOrMovedAroundLeaveWhatIsOverTheOthersThere()
    {
        var film = Dressed();
        var copies = film.Films[0].Tracks.Visual.Skip(At).Take(2).Select((c, i) => c with { Id = $"p{i}" }).ToList();
        foreach (var edited in new[] { Scenes(film, c => copies.Concat(c)), Scenes(film, c => c.Take(At + 2).Concat(copies).Concat(c.Skip(At + 2))), Scenes(film, c => c.Skip(10).Take(6).Concat(c.Take(10)).Concat(c.Skip(16))) })
        {
            var now = Refit(edited);
            var id = film.Films[0].Tracks.Visual[At].Id;
            Assert.Equal(id, now.Films[0].TextItems[0].Hook!.To);
            Assert.Equal(Items(now), Items(Refit(now)));
        }
    }
}
