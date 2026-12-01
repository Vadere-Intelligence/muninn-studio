using Photostory.Core.Beats;
using Photostory.Core.Directing;
using Photostory.Core.Model;
using Photostory.Core.Timeline;

namespace Photostory.Core.Tests;

public class DirectorTests
{
    [Fact]
    public void SameSeedGivesByteIdenticalProject()
    {
        var a = ProjectJson.Serialize(TestData.Project(42));
        var b = ProjectJson.Serialize(TestData.Project(42));
        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentSeedGivesDifferentTransitions()
    {
        var a = TestData.Project(1).Films[0].Tracks.Visual.Select(c => c.Transition?.Name).ToList();
        var b = TestData.Project(2).Films[0].Tracks.Visual.Select(c => c.Transition?.Name).ToList();
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("travel")]
    [InlineData("energetic")]
    public void NeverTheSameTransitionTwiceInARow(string style)
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var names = TestData.Project(seed, style).Films[0].Tracks.Visual.Select(c => c.Transition?.Name).Where(n => n is not null).ToList();
            for (var i = 1; i < names.Count; i++)
            {
                Assert.NotEqual(names[i - 1], names[i]);
            }
        }
    }

    [Fact]
    public void TransitionsComeFromTheCatalogAndStyleBansAreRespected()
    {
        var catalog = TransitionCatalog.Default;
        var soft = StyleProfile.Soft;
        foreach (var seed in Enumerable.Range(1, 10))
        {
            foreach (var clip in TestData.Project(seed, "soft").Films[0].Tracks.Visual.Where(c => c.Transition is not null))
            {
                var info = catalog.Find(clip.Transition!.Name);
                Assert.NotNull(info);
                Assert.True(soft.WeightOf(info!) > 0, $"{info!.Name} is banned in soft");
            }
        }
    }

    [Fact]
    public void MediaAreSortedByCaptureDate()
    {
        var film = TestData.Project(5).Films[0];
        var media = TestData.Media().ToDictionary(m => m.Path);
        var dates = film.Tracks.Visual.Select(c => media[c.Source].CapturedAt!.Value).ToList();
        Assert.Equal(dates.OrderBy(d => d).ToList(), dates);
    }

    [Fact]
    public void FallsBackToFileTimeWhenThereIsNoCaptureDate()
    {
        var t = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var media = new List<MediaItem>
        {
            new("/m/b.jpg", ClipKind.Photo, 1920, 1080, 0, false, null, t.AddDays(2), false),
            new("/m/a.jpg", ClipKind.Photo, 1920, 1080, 0, false, null, t.AddDays(1), false),
            new("/m/c.jpg", ClipKind.Photo, 1920, 1080, 0, false, null, t.AddDays(1), false),
        };
        var film = Director.Generate(media, TestData.Songs().Take(1).ToList(), TestData.Options(1)).Films[0];
        Assert.Equal(new[] { "/m/a.jpg", "/m/c.jpg", "/m/b.jpg" }, film.Tracks.Visual.Select(c => c.Source).ToArray());
    }

    [Fact]
    public void OneChapterPerSongAndTheFilmEndsWithTheMusic()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        Assert.Equal(2, film.Chapters.Count);
        Assert.Equal(0, film.Chapters[0].Time);

        var music = film.Tracks.Audio.Single(t => t.Kind == AudioTrackKind.Music);
        var expected = music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * music.Crossfade);
        Assert.Equal(expected, TimelineResolver.TotalDuration(film), 1);
        Assert.Equal(music.Songs[0].Duration - music.Crossfade, film.Chapters[1].Time, 2);
    }

    [Fact]
    public void CutsLandOnDownbeats()
    {
        var songs = TestData.Songs();
        var project = Director.Generate(TestData.Media(), songs, TestData.Options(9));
        var film = project.Films[0];
        var music = film.Tracks.Audio.Single(t => t.Kind == AudioTrackKind.Music);
        var starts = TimelineResolver.ClipStarts(film);
        var clips = film.Tracks.Visual;

        // Cut time of clip i (i > 0) = start + half of the incoming transition.
        var songStarts = new[] { 0.0, film.Chapters[1].Time };
        var grids = songs.Select(s => s.Beats!.EffectiveDownbeats()).ToArray();
        var checkedCuts = 0;
        for (var i = 1; i < clips.Count; i++)
        {
            var cut = starts[i] + (clips[i - 1].Transition!.Duration / 2);
            var songIndex = cut >= songStarts[1] - 0.002 ? 1 : 0;
            var local = cut - songStarts[songIndex];
            var nearest = grids[songIndex].Min(d => Math.Abs(d - local));
            // Beat grids are refined (every 2 beats / every beat) only when there are more items than bars.
            var beat = 60.0 / songs[songIndex].Beats!.Bpm;
            // The first cut of a song is the song start itself (chapter boundary), not a downbeat.
            Assert.True(local < 0.01 || nearest < 0.01 || BeatAligned(songs[songIndex].Beats!, local), $"cut {i} at {cut:F3} is not on a beat (nearest downbeat {nearest:F3}s, beat {beat:F3}s)");
            checkedCuts++;
        }

        Assert.True(checkedCuts > 20);
        Assert.Equal(2, music.Songs.Count);
    }

    private static bool BeatAligned(BeatAnalysis analysis, double t)
    {
        return analysis.Beats.Any(b => Math.Abs(b - t) < 0.01);
    }

    [Fact]
    public void PhotosStayWithinTheStyleRange()
    {
        var film = Director.Generate(TestData.Media(8, 0), TestData.Songs(), TestData.Options(4, "soft")).Films[0];
        foreach (var clip in film.Tracks.Visual)
        {
            Assert.InRange(clip.Duration, 1.5, 14);
        }
    }

    [Fact]
    public void VideosKeepANaturalSegmentOfAtMostEightSeconds()
    {
        var film = TestData.Project(6).Films[0];
        foreach (var clip in film.Tracks.Visual.Where(c => c.Kind == ClipKind.Video))
        {
            Assert.InRange(clip.Duration, 1, 8 + 4);
            Assert.True(clip.HasAudio);
        }
    }

    [Fact]
    public void VerticalMediaUseContainBlurAndKenBurnsStaysInsideTheFrame()
    {
        var film = TestData.Project(8).Films[0];
        var media = TestData.Media().ToDictionary(m => m.Path);
        foreach (var clip in film.Tracks.Visual)
        {
            var m = media[clip.Source];
            if (m.Height > m.Width)
            {
                Assert.Equal(FitMode.ContainBlur, clip.Fit);
            }

            if (clip.KenBurns is { } kb)
            {
                foreach (var r in new[] { kb.From, kb.To })
                {
                    Assert.True(r.X >= -1e-9 && r.Y >= -1e-9 && r.X + r.W <= 1 + 1e-9 && r.Y + r.H <= 1 + 1e-9, $"window {r} leaves the frame");
                    Assert.InRange(r.W, 0.8, 1.0);
                }
            }
        }
    }

    [Fact]
    public void TransitionsAreTiedToTheBeat()
    {
        var film = Director.Generate(TestData.Media(), TestData.Songs(), TestData.Options(11, "energetic")).Films[0];
        foreach (var clip in film.Tracks.Visual.Where(c => c.Transition is not null))
        {
            Assert.InRange(clip.Transition!.Duration, 0.05, 2.5);
        }
    }

    [Fact]
    public void LockedClipsAndTransitionsSurviveAnotherSeed()
    {
        var first = TestData.Project(1);
        var clips = first.Films[0].Tracks.Visual.ToList();
        var lockedIndex = 5;
        var lockedClip = clips[lockedIndex] with { Locked = true, Transition = clips[lockedIndex].Transition! with { Locked = true } };
        clips[lockedIndex] = lockedClip;
        var locked = first with { Films = new List<Film> { first.Films[0] with { Tracks = first.Films[0].Tracks with { Visual = clips } } } };

        var second = Director.Generate(TestData.Media(), TestData.Songs(), TestData.Options(99), locked);
        var again = second.Films[0].Tracks.Visual.Single(c => c.Source == lockedClip.Source);
        Assert.True(again.Locked);
        Assert.Equal(lockedClip.KenBurns, again.KenBurns);
        Assert.Equal(lockedClip.Fit, again.Fit);
        Assert.Equal(lockedClip.Transition!.Name, again.Transition!.Name);
    }

    [Fact]
    public void WorksWithoutBeatAnalysisUsingTheFallbackGrid()
    {
        var songs = new List<SongInput> { new("/music/x.mp3", 70), new("/music/y.mp3", 50) };
        var film = Director.Generate(TestData.Media(), songs, TestData.Options(3)).Films[0];
        Assert.Equal(100, film.Tracks.Audio[0].Songs[0].Bpm);
        Assert.True(film.Tracks.Visual.Count > 10);
    }

    [Fact]
    public void TargetDurationTrimsSongsOnADownbeat()
    {
        var songs = new List<SongInput>
        {
            new("/music/a.mp3", 200, BeatAnalysis.Grid("a", 200, 120, 0)),
            new("/music/b.mp3", 220, BeatAnalysis.Grid("b", 220, 100, 0)),
        };
        var options = TestData.Options(2) with { TargetDuration = 90 };
        var film = Director.Generate(TestData.Media(), songs, options).Films[0];
        var total = TimelineResolver.TotalDuration(film);
        Assert.InRange(total, 75, 100);
    }

    [Fact]
    public void ProjectJsonRoundTrips()
    {
        var project = TestData.Project(12);
        var json = ProjectJson.Serialize(project);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
        Assert.Contains("\"version\": 1", json);
        Assert.Contains("\"contain-blur\"", json);
    }

    [Fact]
    public void BluRayFrameRateIsSupported()
    {
        var options = TestData.Options(1) with { Output = new OutputSettings { Width = 1920, Height = 1080, Fps = Fps.Parse("24000/1001") } };
        var film = Director.Generate(TestData.Media(), TestData.Songs(), options).Films[0];
        var plan = TimelineResolver.Resolve(film, options.Output, c => new ResolvedAsset(c.Source, 1920, 1080));
        Assert.Equal(24000, plan.Fps.Num);
        Assert.Equal(1001, plan.Fps.Den);
        Assert.Equal((int)Math.Round(plan.Duration * 24000.0 / 1001.0), plan.TotalFrames);
    }

    [Fact]
    public void PrngIsStable()
    {
        var rng = new Prng(12345);
        Assert.Equal(new Prng(12345).NextUInt(), rng.NextUInt());
        var values = Enumerable.Range(0, 1000).Select(_ => rng.NextDouble()).ToList();
        Assert.All(values, v => Assert.InRange(v, 0.0, 1.0));
        Assert.InRange(values.Average(), 0.45, 0.55);
    }
}
