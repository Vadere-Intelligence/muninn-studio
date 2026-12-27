using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using static Muninn.Core.Tests.NewMusicStabilityTests;
using static Muninn.Core.Tests.NewMusicTests;

namespace Muninn.Core.Tests;

/// <summary>Edits of a film between one change of its songs and the next: scenes come and go, are joined, split and moved, and times and settings change.</summary>
public class NewMusicEditsTests
{
    private static Project WithScenes(Project project, Func<List<Clip>, IEnumerable<Clip>> change)
    {
        return WithFilm(project, f => f with { Tracks = f.Tracks with { Visual = change(f.Tracks.Visual.ToList()).ToList() } });
    }

    private static Clip Photo(string id)
    {
        return ProjectEditor.CreateClip(DirectorEdgeCaseTests.Photos(1)[0] with { Path = $"/media/{id}.jpg" }, id, "soft", TestData.Options(3, "soft").Output, 7);
    }

    private static double Seconds(Project project, string id)
    {
        var film = project.Films[0];
        return ClipTimes.Visible(film)[film.Tracks.Visual.FindIndex(c => c.Id == id)];
    }

    private static Project Times(Project project, int count, Func<Project, Project> step)
    {
        return Enumerable.Range(0, count).Aggregate(project, (p, _) => step(p));
    }

    private static Project WithIntro(Project project)
    {
        return WithFilm(project, f => f with { Intro = new Intro { Place = "Gijón", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } } });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASceneAddedAfterwardsKeepsAnAutomaticLength(bool longer)
    {
        var film = longer ? Change(Refit(Made(10, A)), l => l.Append(Added(C))) : Change(Refit(Made(80, A, B, C)), l => l.Take(1));

        var more = Refit(WithScenes(film, c => c.Append(Photo("c900"))));
        var first = Seconds(more, "c900");
        var later = Times(more, 6, p => Refit(p));

        Assert.Equal(first, Seconds(later, "c900"), 2);
        var others = ClipTimes.Visible(later.Films[0]).Average();
        Assert.InRange(first, others * 0.4, others * 1.7);
    }

    [Fact]
    public void ASceneThatGetsTheIdOfAnotherOneLastsWhatAPhotoLasts()
    {
        var film = Change(Refit(ProjectEditor.Normalize(Made(20, A), new Dictionary<string, double?> { ["c005"] = 25 }, null, null)), l => l.Append(Added(C)));
        var unlocked = Refit(WithScenes(film, c => c.Select(x => x.Id == "c005" ? x with { DurationLocked = false } : x)));

        var again = Refit(WithScenes(unlocked, c => c.Where(x => x.Id != "c005").Append(Photo("c005"))));

        Assert.InRange(Seconds(again, "c005"), 1, ClipTimes.Visible(again.Films[0]).Average() * 1.7);
    }

    [Fact]
    public void ScenesJoinedAndSplitAgainLastWhatTheyAre()
    {
        var made = Director.Generate(DirectorEdgeCaseTests.Photos(30, portrait: true), new[] { A }, TestData.Options(3, "soft") with { Intro = false, PairPortraits = false });
        var film = Change(Refit(made), l => l.Append(Added(C)));
        var id = film.Films[0].Tracks.Visual[4].Id;
        var before = Seconds(film, id);

        var joined = Refit(PortraitPairs.Join(film, id, null)!);
        var pace = joined.Films[0].Tracks.Visual.Select((c, i) => (c.Pair is null, ClipTimes.Visible(joined.Films[0])[i])).Where(x => x.Item1).Average(x => x.Item2);
        Assert.InRange(Seconds(joined, id), before * 1.1, before * 1.6);

        var split = Refit(PortraitPairs.Split(joined, id, null)!);
        Assert.InRange(ClipTimes.Visible(split.Films[0]).Min(), pace * 0.4, pace);
        Assert.Equal(before, Seconds(split, id), 0);
    }

    [Fact]
    public void TurningOffTheStructureOfTheSongTakesTheFilmBackToItsPace()
    {
        static SongInput Structured(string file)
        {
            var song = SongFor(file);
            var sections = Enumerable.Range(0, 6).Select(k => new SongSection(k * song.Duration / 6, (k + 1) * song.Duration / 6, k % 2 == 0 ? 0.1 : 0.95, k % 2 == 0 ? SectionLabels.Verse : SectionLabels.Chorus, k % 2)).ToList();
            return song with { Structure = new SongStructure { Duration = song.Duration, Sections = sections } };
        }

        Project Fit(Project project, bool newMusic = false) => Retimer.Retime(ProjectEditor.Normalize(project, null, null, null), Structured, newMusic: newMusic);
        var plain = Fit(Made(40, A, B), true);

        var on = Fit(Fit(SongStructureSwitch.Set(Made(40, A, B), true)), true);
        Assert.True(Cuts(plain).Zip(Cuts(on)).Max(c => Math.Abs(c.First - c.Second)) > 3);
        var off = Fit(SongStructureSwitch.Set(on, false));

        Assert.Equal(Cuts(plain), Cuts(off), (a, b) => Math.Abs(a - b) < 0.05);
    }

    [Fact]
    public void AnOpeningSlideTurnedOffLeavesNoGap()
    {
        var film = Change(WithIntro(Made(40, A, B)), l => l.Skip(1).Append(l[0]));

        var off = Change(WithFilm(film, f => f with { Intro = f.Intro! with { Enabled = false } }), l => l.Skip(1).Append(l[0]));
        Assert.Equal(MusicLength(off), Length(off), 1);

        var on = Refit(WithFilm(off, f => f with { Intro = f.Intro! with { Enabled = true } }));
        Assert.InRange(ClipTimes.Lead(on.Films[0]), 3, 6);
        Assert.Equal(MusicLength(on), Length(on), 1);
        var silent = Change(WithFilm(on, f => f with { Intro = f.Intro! with { Enabled = false } }), _ => Array.Empty<Song>());
        Assert.Equal(ClipTimes.Visible(silent.Films[0]).Sum(), Length(silent), 1);
        Assert.Equal(0, ClipTimes.Lead(silent.Films[0]));
    }

    [Fact]
    public void VoicesThatDidNotTalkAtOnceStillDoNot()
    {
        var made = Change(Refit(Made(30, A)), l => l.Append(Added(B)).Append(Added(D)));
        var at = Scene(made, 3).From + 1;
        var film = WithVoices(made, new[] { Voice(1, at, 28), Voice(2, at + 29, 10) });

        var fewer = Change(film, l => l.Take(1));
        var voices = Voices(fewer);
        Assert.True(voices[1].Start >= voices[0].Start + 28 - 0.002, $"{voices[0].Start} and {voices[1].Start}");

        var back = Change(fewer, _ => Music(film).Songs);
        Assert.Equal(Voices(film).Select(v => v.Start), Voices(back).Select(v => v.Start), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Theory]
    [InlineData(AudioTrackKind.Voice)]
    [InlineData(AudioTrackKind.Effects)]
    public void ASoundPutOverAnotherOneStaysOverIt(AudioTrackKind kind)
    {
        var made = Change(Refit(Made(60, A, B)), l => l.Take(1));
        var film = WithFilm(made, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Append(new AudioTrack { Id = "x", Kind = kind, Clips = new List<AudioClip> { Voice(1, 8.6, 20), Voice(2, 24.6, 3) } }).ToList() } });
        double[] Starts(Project p) => p.Films[0].Tracks.Audio.First(t => t.Kind == kind).Clips.Select(c => c.Start).ToArray();

        var same = Change(film, l => l.ToList());
        Assert.Equal(new[] { 8.6, 24.6 }, Starts(same), (a, b) => Math.Abs(a - b) < 0.05);

        var other = Starts(Change(same, l => l.Append(Added(C)).Append(Added(D))));
        if (kind == AudioTrackKind.Voice)
        {
            Assert.Equal(16, other[1] - other[0], 1);
        }

        Assert.Equal(new[] { 8.6, 24.6 }, Starts(Change(Change(same, l => l.Append(Added(C))), l => l.Take(1))), (a, b) => Math.Abs(a - b) < 0.05);
    }

    [Fact]
    public void WithVideosAndLockedScenesAVoiceStaysOnItsSceneToo()
    {
        var media = TestData.Media(60, 12);
        var made = Director.Generate(media, new[] { A, B, C }, TestData.Options(3, "soft") with { Intro = false });
        var some = made.Films[0].Tracks.Visual.Where((_, i) => i % 9 == 4).ToDictionary(c => c.Id, _ => (double?)7);
        made = Refit(ProjectEditor.Normalize(made, some, null, null), true);
        var last = made.Films[0].Tracks.Visual.Count - 6;
        var id = made.Films[0].Tracks.Visual[last].Id;
        var film = WithVoices(made, new[] { Voice(1, Scene(made, last).From + 0.4, 2) });
        film = WithFilm(film, f => f with { Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Id = "s", Text = "x", Start = Math.Round(Scene(made, last - 3).From + 0.4, 3), End = Math.Round(Scene(made, last - 3).From + 1.4, 3) } } } });

        var one = Times(Change(film, l => l.Take(1)), 3, p => Refit(p));
        var back = Change(one, _ => Music(film).Songs);

        foreach (var p in new[] { one, back })
        {
            var (from, to) = Scene(p, p.Films[0].Tracks.Visual.FindIndex(c => c.Id == id));
            Assert.InRange(Voices(p)[0].Start, from - 0.01, to);
            Assert.True(Voices(p)[0].Start + 2 <= Length(p) + 0.01);
            var (cueFrom, cueTo) = Scene(p, last - 3);
            Assert.InRange(p.Films[0].Subtitles!.Cues[0].Start, cueFrom - 0.01, cueTo);
        }

        Assert.Equal(Cuts(film), Cuts(back), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Fact]
    public void ASongAddedToARepeatedListIsHeard()
    {
        // (a list repeated by an older version does not say so)
        var fixedTime = Refit(WithTiming(Made(60, A), t => t with { PhotoSeconds = TimeSetting.Fixed(8) }));
        Assert.Equal("a a a", Order(fixedTime));

        foreach (var project in new[] { fixedTime, OlderVersion(fixedTime) })
        {
            var more = Change(project, l => l.Append(Added(B)));
            Assert.Equal("a b a", Order(more));

            var auto = Refit(WithTiming(more, t => t with { PhotoSeconds = TimeSetting.Auto }));
            Assert.Equal("a b", Order(auto));
            Assert.Equal(200, Music(auto).Songs[1].Duration, 1);
        }
    }

    /// <summary>The film saved by 1.3.0: it knows none of the fields of this version.</summary>
    private static Project OlderVersion(Project project)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(project, ProjectJson.Options)!;
        void Clean(System.Text.Json.Nodes.JsonNode? n)
        {
            if (n is System.Text.Json.Nodes.JsonObject o)
            {
                foreach (var name in new[] { "timedTo", "musicReference", "arranged", "repeat", "whole", "own", "ownCrossfade", "hook", "fitSettings" })
                {
                    o.Remove(name);
                }

                foreach (var child in o.ToList())
                {
                    Clean(child.Value);
                }
            }
            else if (n is System.Text.Json.Nodes.JsonArray list)
            {
                foreach (var child in list)
                {
                    Clean(child);
                }
            }
        }

        Clean(node);
        return System.Text.Json.JsonSerializer.Deserialize<Project>(node, ProjectJson.Options)!;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFixedTimeOrAWantedLengthDoesNotCutASongForGood(bool wantedLength)
    {
        var film = Change(Refit(Made(40, A)), l => l.Append(Added(B)));
        Assert.Equal(200, Music(film).Songs[1].Duration, 1);

        var shorter = wantedLength ? Retimer.Retime(film, SongFor, target: 210) : Refit(WithTiming(film, t => t with { PhotoSeconds = TimeSetting.Fixed(5) }));
        Assert.True(Music(shorter).Songs[1].Duration < 60);
        var back = Refit(WithTiming(shorter, t => t with { PhotoSeconds = TimeSetting.Auto }));

        Assert.Equal(200, Music(back).Songs[1].Duration, 1);
        Assert.Equal(Cuts(film), Cuts(back), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Fact]
    public void ALengthSetByHandIsRespectedWithAFixedTimeToo()
    {
        var film = Refit(WithTiming(Made(60, A, B), t => t with { PhotoSeconds = TimeSetting.Fixed(8) }));

        var byHand = Change(film, l => new[] { l[0] with { Duration = 60, Whole = true }, l[1] });
        Assert.Equal(60, Music(byHand).Songs[0].Duration, 1);
        var more = Change(byHand, l => l.Take(2).Append(Added(C)));

        Assert.Equal("a b c a b", Order(more));
        Assert.Equal(60, Music(more).Songs[0].Duration, 1);
        Assert.Equal(60, Music(Refit(more)).Songs[0].Duration, 1);
    }

    [Fact]
    public void AFilmWithAFixedTimeMadeLongerForItsSongsKeepsThemWhateverIsEdited()
    {
        // «Alargar la película»: ten photos of 4 s are 40 s, and the person wants them to last what the four songs do
        var film = Refit(WithTiming(Made(10, A), t => t with { PhotoSeconds = TimeSetting.Fixed(4) }));
        var longer = Refit(Listed(film, l => l.Append(Added(B)).Append(Added(C)).Append(Added(D))), true, fitNow: true);
        Assert.Equal("a b c d", Order(longer));
        var music = MusicLength(longer);
        Assert.True(music > 600);

        var removed = Refit(WithScenes(longer, c => c.Where((_, i) => i != 4)));
        var locked = Refit(ProjectEditor.Normalize(removed, new Dictionary<string, double?> { [removed.Films[0].Tracks.Visual[2].Id] = 12 }, null, null));

        foreach (var edited in new[] { removed, locked, Refit(locked) })
        {
            Assert.Equal("a b c d", Order(edited));
            Assert.Equal(music, MusicLength(edited), 1);
            Assert.NotNull(edited.Films[0].Timing.FitStamp);
        }

        // another photo time is another film: that time wins again
        var other = Refit(WithTiming(locked, t => t with { PhotoSeconds = TimeSetting.Fixed(6) }));
        Assert.Null(other.Films[0].Timing.FitStamp);
        Assert.True(Length(other) < 90);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATextOverSeveralScenesKeepsItsLengthWhenThoseScenesMove(bool inserted)
    {
        var made = Refit(Made(60, A, B), true);
        var film = WithFilm(made, f => f with { TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(Scene(made, 11).From + 0.5, 3), Duration = 11.6 } } });
        film = Change(film, l => l.Skip(1).Append(l[0]));

        var edited = WithScenes(film, c => inserted
            ? c.Take(12).Concat(Enumerable.Range(0, 4).Select(i => Photo($"c90{i}"))).Concat(c.Skip(12))
            : c.Where((_, i) => i != 13).Append(c[13]));
        var after = Change(edited, l => l.Skip(1).Append(l[0]));

        var text = after.Films[0].TextItems[0];
        Assert.Equal(11.6, text.Duration, 2);
        Assert.Equal(Scene(after, 11).From + 0.5, text.Start, 0);
    }

    [Fact]
    public void AVoiceOverTheSecondHalfOfASplitSceneStaysOnThatHalf()
    {
        var made = Refit(Made(30, A, B), true);
        var index = Enumerable.Range(5, 20).MaxBy(i => Scene(made, i).To - Scene(made, i).From);
        var (from, to) = Scene(made, index);
        var film = Change(WithVoices(made, new[] { Voice(1, to - 1, 1) }), l => l.ToList());
        (from, to) = Scene(film, index);

        // the app's «cut in two» (splitClip)
        var clip = film.Films[0].Tracks.Visual[index];
        var half = Math.Round(clip.Duration / 2, 3);
        var split = Refit(WithScenes(film, c => c.Take(index)
            .Append(clip with { Duration = half, DurationLocked = true, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } })
            .Append(clip with { Id = "c900", Duration = clip.Duration - half, DurationLocked = true })
            .Concat(c.Skip(index + 1))));

        foreach (var p in new[] { split, Change(split, l => l.Skip(1).Append(l[0])), Change(split, l => l.Take(1)) })
        {
            var second = Scene(p, index + 1);
            Assert.InRange(Voices(p)[0].Start, second.From - 0.01, second.To);
        }
    }

    [Fact]
    public void AFilmFullOfVideosAndLocksEndsWithItsMusicWhileItCan()
    {
        var packed = 0;
        for (var seed = 0; seed < 60; seed++)
        {
            var random = new Random(seed);
            var made = Director.Generate(TestData.Media(60, random.Next(4, 14)), new[] { A, B, C }, TestData.Options(3, "soft") with { Intro = false });
            var some = made.Films[0].Tracks.Visual.Where(_ => random.Next(4) == 0).ToDictionary(c => c.Id, _ => (double?)Math.Round(1 + (random.NextDouble() * 5), 1));
            var film = Refit(ProjectEditor.Normalize(made, some, null, null), true);

            var one = Change(film, _ => new[] { new Song { File = C.File, Duration = C.Duration } });

            var scenes = one.Films[0].Tracks.Visual;
            var visible = ClipTimes.Visible(one.Films[0]);
            var needed = scenes.Select((c, i) => c.Kind == ClipKind.Video || c.DurationLocked ? visible[i] : TimingCutter.MinSlot).Sum();
            if (needed < MusicLength(one) - 2)
            {
                packed++;
                Assert.True(Math.Abs(MusicLength(one) - Length(one)) < 0.05, $"film {seed}: {Length(one):0.0} s and {MusicLength(one):0.0} s of music, it needs {needed:0.0}");
            }
        }

        Assert.True(packed > 10);
    }

    [Fact]
    public void AVideoGoesBackToItsOwnLength()
    {
        var made = Refit(Director.Generate(TestData.Media(40, 8), new[] { A, B, C }, TestData.Options(3, "soft") with { Intro = false }), true);
        double[] Videos(Project p) => ClipTimes.Visible(p.Films[0]).Where((_, i) => p.Films[0].Tracks.Visual[i].Kind == ClipKind.Video).ToArray();

        var film = Times(made, 12, p => Change(p, l => l.Skip(1).Append(l[0])));

        Assert.Equal(Videos(made), Videos(film), (a, b) => Math.Abs(a - b) < 0.01);
    }

    [Fact]
    public void ACrossfadeAndATransitionSetByHandOutliveAShortSong()
    {
        var made = Made(40, A, B);
        made = WithScenes(made, c => c.Select((x, i) => i == 12 ? x with { Transition = x.Transition! with { Duration = 2.5, Locked = true } } : x));
        var film = Refit(made, true);
        var (crossfade, transition) = (Music(film).Crossfade, film.Films[0].Tracks.Visual[12].Transition!.Duration);

        var tight = Change(film, l => new[] { l[0] with { Duration = 6, Whole = true }, l[1] with { Duration = 60, Whole = true } });
        Assert.True(Music(tight).Crossfade < crossfade - 1);
        Assert.True(tight.Films[0].Tracks.Visual[12].Transition!.Duration < transition - 0.5);
        var back = Change(tight, _ => Music(film).Songs);

        Assert.Equal(crossfade, Music(back).Crossfade, 2);
        Assert.Equal(transition, back.Films[0].Tracks.Visual[12].Transition!.Duration, 2);
    }

    [Fact]
    public void TheEngineSeesByItselfThatTheSongsAreOtherOnes()
    {
        var made = Refit(Made(80, A, B, C));
        var film = WithVoices(made, new[] { Voice(1, Scene(made, 40).From + 0.5, 2) });
        Project Moved(Func<List<Song>, IEnumerable<Song>> change) => WithFilm(film, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = change(t.Songs).ToList() } : t).ToList() } });

        // nobody says that the music is new, nor that the last song was cut
        var after = Refit(Moved(l => l.Skip(2).Concat(l.Take(2)).Append(Added(D))));
        Assert.Equal("c a b d", Order(after));
        Assert.Equal(new[] { 150.0, 180, 200, 170 }, Music(after).Songs.Select(s => Math.Round(s.Duration)));
        Assert.InRange(Voices(after)[0].Start, Scene(after, 40).From, Scene(after, 40).To);

        var fitted = Refit(Moved(l => l.Append(Added(D))), fitNow: true);
        Assert.InRange(Voices(fitted)[0].Start, Scene(fitted, 40).From, Scene(fitted, 40).To);
        var fewer = Refit(WithScenes(fitted, c => c.Skip(1)));
        Assert.Equal("a b c d", Order(fewer));
    }

    [Fact]
    public void AFilmSavedHalfwayThroughAChangeOfSongsRecovers()
    {
        // left right after moving a song: the song has no length yet and the pictures are those of the old list
        var made = Refit(Made(80, A, B, C));
        var half = WithFilm(made, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = new List<Song> { t.Songs[0], t.Songs[2] with { Duration = 0 }, t.Songs[1] } } : t).ToList() } });

        foreach (var saved in new[] { half, OlderVersion(half) })
        {
            var after = Refit(WithScenes(saved, c => c.Skip(1)));

            Assert.Equal("a c b", Order(after));
            Assert.Equal(150, Music(after).Songs[1].Duration, 1);
            Assert.Equal(MusicLength(after), Length(after), 1);
        }
    }

    [Fact]
    public void TheVolumeDrawnOverAVoiceGoesWithIt()
    {
        var made = Refit(Made(60, A, B), true);
        var at = Math.Round(Scene(made, 30).From + 0.5, 3);
        var film = WithFilm(WithVoices(made, new[] { Voice(1, at, 3) }), f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Voice ? t with { Envelope = new List<VolumePoint> { new(at - 1, 1), new(at + 1, 0.5), new(at + 4, 1) } } : t).ToList() } });

        var after = Change(film, l => l.Take(1));

        var track = after.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Voice);
        Assert.Equal(new[] { -1.0, 1, 4 }, track.Envelope.Select(p => Math.Round(p.Time - track.Clips[0].Start, 2)));
    }
}
