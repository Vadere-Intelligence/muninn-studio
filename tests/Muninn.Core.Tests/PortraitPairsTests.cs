using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class PortraitPairsTests
{
    private static readonly OutputSettings Landscape = new() { Width = 1920, Height = 1080 };
    private static readonly DateTimeOffset T0 = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);

    private static PairCandidate Portrait(string path, double minutes = 0, int chapter = 0, double aspect = 0.75, bool photo = true, bool pinned = false, float[]? embedding = null)
    {
        return new PairCandidate(path, aspect, photo, pinned, chapter, T0.AddMinutes(minutes), embedding);
    }

    // ---- the rule ----

    [Fact]
    public void TwoPortraitsCloseInTimeAreOneScene()
    {
        var starts = PortraitPairs.Choose(new[] { Portrait("a", 0), Portrait("b", 3) }, Landscape);
        Assert.Equal(new[] { 0 }, starts);
    }

    [Theory]
    [InlineData(1080, 1920)]
    [InlineData(1080, 1080)]
    [InlineData(1080, 1350)]
    public void NeverOnAVerticalOrSquareCanvas(int width, int height)
    {
        var canvas = new OutputSettings { Width = width, Height = height };
        Assert.False(PortraitPairs.Enabled(canvas, true));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a"), Portrait("b", 1) }, canvas).Where(_ => PortraitPairs.Enabled(canvas, true)));
    }

    [Theory]
    [InlineData(1920, 1080, true)]
    [InlineData(2520, 1080, true)]
    [InlineData(1440, 1080, true)]
    [InlineData(1080, 1920, false)]
    [InlineData(1080, 1080, false)]
    [InlineData(864, 1080, false)]
    public void LandscapeCanvasesOnly(int width, int height, bool expected)
    {
        Assert.Equal(expected, PairLayout.IsLandscape(new OutputSettings { Width = width, Height = height }));
        Assert.Equal(expected, PortraitPairs.Enabled(new OutputSettings { Width = width, Height = height }, true));
        Assert.False(PortraitPairs.Enabled(new OutputSettings { Width = width, Height = height }, false));
        Assert.False(PortraitPairs.Enabled(new OutputSettings { Width = width, Height = height }, null));
    }

    [Fact]
    public void LandscapePhotosAndTooWidePortraitsAreNotPaired()
    {
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", aspect: 1.5), Portrait("b", 1) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", aspect: 0.9), Portrait("b", 1, aspect: 0.9) }, Landscape));
        Assert.Single(PortraitPairs.Choose(new[] { Portrait("a", aspect: 0.85), Portrait("b", 1, aspect: 0.5625) }, Landscape));
    }

    [Fact]
    public void AVeryTallPhotoIsNotCroppedToTheHalfOfAnUltraWideFrame()
    {
        var ultraWide = new OutputSettings { Width = 2520, Height = 1080 };
        Assert.False(PortraitPairs.IsPortrait(0.5625, ultraWide));
        Assert.True(PortraitPairs.IsPortrait(0.75, ultraWide));
        Assert.True(PortraitPairs.IsPortrait(0.5625, Landscape));
    }

    [Fact]
    public void VideosPanoramasAndMotionClipsAreNeverPaired()
    {
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", photo: false), Portrait("b", 1) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a"), Portrait("b", 1, photo: false) }, Landscape));
    }

    [Fact]
    public void PhotosFurtherApartThanFifteenMinutesStaySingle()
    {
        Assert.Single(PortraitPairs.Choose(new[] { Portrait("a", 0), Portrait("b", 15) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", 0), Portrait("b", 15.5) }, Landscape));
        // the order of the pair is the film's, whichever of the two is older
        Assert.Single(PortraitPairs.Choose(new[] { Portrait("a", 10), Portrait("b", 2) }, Landscape));
    }

    [Fact]
    public void NeverAcrossAChapterOrAPinnedScene()
    {
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", 0, chapter: 0), Portrait("b", 1, chapter: 1) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", pinned: true), Portrait("b", 1) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a"), Portrait("b", 1, pinned: true) }, Landscape));
    }

    [Fact]
    public void WithEmbeddingsSimilarContentPairsAndDifferentContentDoesNot()
    {
        float[] x = { 1, 0, 0 };
        float[] nearX = { 0.95f, 0.31f, 0 };
        float[] y = { 0, 1, 0 };
        Assert.Single(PortraitPairs.Choose(new[] { Portrait("a", embedding: x), Portrait("b", 1, embedding: nearX) }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { Portrait("a", embedding: x), Portrait("b", 1, embedding: y) }, Landscape));
    }

    [Fact]
    public void WithoutModelsOnlyTimeDecides()
    {
        float[] y = { 0, 1, 0 };
        // one photo without an embedding: the content is not compared
        Assert.Single(PortraitPairs.Choose(new[] { Portrait("a", embedding: null), Portrait("b", 1, embedding: y) }, Landscape));
    }

    [Fact]
    public void UnknownTimesPairOnlyWhenBothAreUnknown()
    {
        var unknownA = new PairCandidate("a", 0.75, true, false, 0, null, null);
        var unknownB = new PairCandidate("b", 0.75, true, false, 0, null, null);
        Assert.Single(PortraitPairs.Choose(new[] { unknownA, unknownB }, Landscape));
        Assert.Empty(PortraitPairs.Choose(new[] { unknownA, Portrait("b") }, Landscape));
    }

    [Fact]
    public void NoMoreThanTwoPairsInARowAndTheOddOneStaysSingle()
    {
        var photos = Enumerable.Range(0, 11).Select(i => Portrait("p" + i, i)).ToList();
        var starts = PortraitPairs.Choose(photos, Landscape);
        // pair, pair, a single photo, pair, pair, a single photo, one left over
        Assert.Equal(new[] { 0, 2, 5, 7 }, starts);
        for (var i = 1; i < starts.Count; i++)
        {
            Assert.True(starts[i] - starts[i - 1] >= 2);
        }
    }

    [Fact]
    public void AFilmOfOnlyPortraitsIsNeverOnlyPairs()
    {
        for (var n = 3; n <= 40; n++)
        {
            var photos = Enumerable.Range(0, n).Select(i => Portrait("p" + i, i)).ToList();
            var starts = PortraitPairs.Choose(photos, Landscape);
            var scenes = n - starts.Count;
            Assert.True(scenes - starts.Count >= 1 || n < 5, $"{n} photos made {starts.Count} pairs in {scenes} scenes");
            // never three scenes of two photos in a row
            var run = 0;
            var i = 0;
            while (i < n)
            {
                if (starts.Contains(i))
                {
                    run++;
                    Assert.True(run <= PortraitPairs.MaxPairsInARow);
                    i += 2;
                }
                else
                {
                    run = 0;
                    i++;
                }
            }
        }
    }

    [Theory]
    [InlineData(1200, 1800, null, null, 0.667)]
    [InlineData(1800, 1200, 90, null, 0.667)]
    [InlineData(1800, 1200, 270, null, 0.667)]
    [InlineData(1800, 1200, 180, null, 1.5)]
    [InlineData(1800, 1200, null, 0.5, 0.75)]
    public void TheAspectIsTheOneAfterRotationAndCrop(int w, int h, int? rotate, double? cropWidth, double expected)
    {
        var look = rotate is null && cropWidth is null ? null : new Look { Rotate = rotate, Crop = cropWidth is { } cw ? new Rect(0, 0, cw, 1) : null };
        Assert.Equal(expected, PortraitPairs.EffectiveAspect(w, h, look), 2);
    }

    // ---- the director ----

    private static List<MediaItem> Portraits(int count, int minutesApart = 2, int landscapeEvery = 0)
    {
        var list = new List<MediaItem>();
        for (var i = 0; i < count; i++)
        {
            var taken = T0.AddMinutes(i * minutesApart);
            var landscape = landscapeEvery > 0 && i % landscapeEvery == landscapeEvery - 1;
            list.Add(new MediaItem($"/media/q{i:D2}.jpg", ClipKind.Photo, landscape ? 1920 : 1200, landscape ? 1080 : 1800, 0, false, taken, taken, false));
        }

        return list;
    }

    private static Project Make(List<MediaItem> media, OutputSettings? output = null, bool? pair = null, Project? previous = null, DirectorInsights? insights = null)
    {
        var options = new DirectorOptions { Seed = 7, Style = "soft", Output = output ?? Landscape, PairPortraits = pair, Intro = false, Insights = insights };
        return Director.Generate(media, TestData.Songs(), options, previous);
    }

    [Fact]
    public void TheDirectorPairsPortraitsOnALandscapeFilm()
    {
        var project = Make(Portraits(12));
        var film = project.Films[0];
        Assert.True(film.PairPortraits);
        var pairs = film.Tracks.Visual.Where(c => c.Pair is not null).ToList();
        Assert.NotEmpty(pairs);
        // every photo is shown exactly once, in date order, and the left one is the earlier
        var shown = film.Tracks.Visual.SelectMany(c => c.Pair is { } p ? new[] { c.Source, p.Source } : new[] { c.Source }).ToList();
        Assert.Equal(Enumerable.Range(0, 12).Select(i => $"/media/q{i:D2}.jpg"), shown);
        Assert.All(pairs, c =>
        {
            Assert.Equal(FitMode.Cover, c.Fit);
            Assert.Equal(FitMode.Cover, c.Pair!.Fit);
            Assert.NotNull(c.KenBurns);
            Assert.NotNull(c.Pair.KenBurns);
            Assert.Contains(PortraitPairs.PairedWhy, c.Why);
        });
        // the film still has single scenes: it is not only pairs
        Assert.Contains(film.Tracks.Visual, c => c.Pair is null);
    }

    [Fact]
    public void ADiptychLastsLongerThanASinglePhoto()
    {
        var film = Make(Portraits(12)).Films[0];
        var visible = ClipTimes.Visible(film);
        var pairSeconds = film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Pair is not null).Select(x => visible[x.i]).Average();
        var singleSeconds = film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Pair is null).Select(x => visible[x.i]).Average();
        Assert.True(pairSeconds > singleSeconds, $"pair {pairSeconds:F2}s, single {singleSeconds:F2}s");
    }

    [Fact]
    public void TheCutOfADiptychLandsOnTheBeat()
    {
        var project = Make(Portraits(12));
        var film = project.Films[0];
        var starts = TimelineResolver.ClipStarts(film);
        var checkedCuts = 0;
        for (var i = 1; i < starts.Length; i++)
        {
            // The cut between two scenes is the middle of the transition that overlaps them. The first song beats every 0.5 s from 0.1 s.
            var overlap = film.Tracks.Visual[i - 1].Transition?.Duration ?? 0;
            var cut = starts[i] + (overlap / 2);
            if (cut > 50)
            {
                break;
            }

            var beats = (cut - 0.1) / 0.5;
            Assert.True(Math.Abs(beats - Math.Round(beats)) < 0.03, $"scene {i} starts at {cut:F3}");
            checkedCuts++;
        }

        // the diptychs are among the cuts that were checked
        Assert.True(checkedCuts >= 4);
        Assert.Contains(film.Tracks.Visual.Take(checkedCuts), c => c.Pair is not null);
    }

    [Fact]
    public void NoPairsWhenTheSettingIsOffOrTheCanvasIsVertical()
    {
        Assert.All(Make(Portraits(12), pair: false).Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.False(Make(Portraits(12), pair: false).Films[0].PairPortraits);
        var vertical = Make(Portraits(12), new OutputSettings { Width = 1080, Height = 1920 });
        Assert.All(vertical.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.False(vertical.Films[0].PairPortraits);
        Assert.All(Make(Portraits(12), new OutputSettings { Width = 1080, Height = 1080 }).Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
    }

    [Fact]
    public void LandscapePhotosAreNeverPairedAndBreakARun()
    {
        var film = Make(Portraits(12, landscapeEvery: 3)).Films[0];
        Assert.All(film.Tracks.Visual, c =>
        {
            if (c.SourceWidth > c.SourceHeight)
            {
                Assert.Null(c.Pair);
            }
        });
    }

    [Fact]
    public void PhotosFarApartInTimeStaySingle()
    {
        var film = Make(Portraits(12, minutesApart: 60)).Films[0];
        Assert.All(film.Tracks.Visual, c => Assert.Null(c.Pair));
    }

    [Fact]
    public void AChapterBoundaryIsNeverCrossed()
    {
        var media = Portraits(8);
        // chapters of 1 photo each: nothing can be paired
        var chapters = media.Select((m, i) => new ChapterInsight("c" + i, new[] { m.Path })).ToList();
        var insights = new DirectorInsights(media.Select(m => new PhotoInsight(m.Path, 0.8, true, Array.Empty<string>(), Array.Empty<string>(), 0, null)), Array.Empty<VideoInsight>(), chapters);
        Assert.All(Make(media, insights: insights).Films[0].Tracks.Visual, c => Assert.Null(c.Pair));

        // two chapters of four: pairs inside each, none across
        var two = new[] { new ChapterInsight("a", media.Take(4).Select(m => m.Path).ToList()), new ChapterInsight("b", media.Skip(4).Select(m => m.Path).ToList()) };
        var split = new DirectorInsights(media.Select(m => new PhotoInsight(m.Path, 0.8, true, Array.Empty<string>(), Array.Empty<string>(), 0, null)), Array.Empty<VideoInsight>(), two);
        var visual = Make(media, insights: split).Films[0].Tracks.Visual;
        Assert.Contains(visual, c => c.Pair is not null);
        foreach (var c in visual.Where(c => c.Pair is not null))
        {
            var a = media.FindIndex(m => m.Path == c.Source) < 4;
            var b = media.FindIndex(m => m.Path == c.Pair!.Source) < 4;
            Assert.Equal(a, b);
        }
    }

    [Fact]
    public void ALockedSceneIsNeverPairedAndKeepsItsPlace()
    {
        var first = Make(Portraits(12));
        var film = first.Films[0];
        var single = film.Tracks.Visual.First(c => c.Pair is null);
        var lockedFilm = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == single.Id ? c with { Locked = true } : c).ToList() } };
        var again = Make(Portraits(12), previous: first with { Films = new List<Film> { lockedFilm } });
        var clip = again.Films[0].Tracks.Visual.Single(c => c.Source == single.Source);
        Assert.Null(clip.Pair);
        Assert.True(clip.Locked);
    }

    [Fact]
    public void AnEarlierLockedDiptychIsSplitWhenTheFilmShowsNoDiptychs()
    {
        // With the setting off (or a vertical canvas) the locked diptych survived while the film said pairPortraits = false.
        var first = Make(Portraits(12));
        var film = first.Films[0];
        var pair = film.Tracks.Visual.First(c => c.Pair is not null);
        var lockedFilm = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == pair.Id ? c with { Locked = true } : c).ToList() } };
        var previous = first with { Films = new List<Film> { lockedFilm } };

        foreach (var again in new[] { Make(Portraits(12), pair: false, previous: previous), Make(Portraits(12), new OutputSettings { Width = 1080, Height = 1920 }, previous: previous) })
        {
            var clips = again.Films[0].Tracks.Visual;
            Assert.All(clips, c => Assert.Null(c.Pair));
            Assert.Contains(clips, c => c.Source == pair.Source && c.Locked);
            Assert.Contains(clips, c => c.Source == pair.Pair!.Source);
            Assert.Equal(12, clips.Count);
        }
    }

    [Fact]
    public void AnEarlierLockedDiptychKeepsItsCompanionAndTheCompanionIsNotShownTwice()
    {
        var first = Make(Portraits(12));
        var film = first.Films[0];
        var pair = film.Tracks.Visual.First(c => c.Pair is not null);
        var lockedFilm = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == pair.Id ? c with { Locked = true } : c).ToList() } };
        var again = Make(Portraits(12), previous: first with { Films = new List<Film> { lockedFilm } }).Films[0];
        var shown = again.Tracks.Visual.SelectMany(c => c.Pair is { } p ? new[] { c.Source, p.Source } : new[] { c.Source }).ToList();
        Assert.Equal(shown.Count, shown.Distinct().Count());
        Assert.Equal(pair.Pair!.Source, again.Tracks.Visual.Single(c => c.Source == pair.Source).Pair?.Source);
    }

    [Fact]
    public void FixedPhotoTimeLengthensADiptych()
    {
        var options = new DirectorOptions { Seed = 7, Style = "soft", Output = Landscape, Intro = false, Timing = new Timing { PhotoSeconds = new TimeSetting { Seconds = 3 } } };
        var film = Director.Generate(Portraits(12), TestData.Songs(), options).Films[0];
        var visible = ClipTimes.Visible(film);
        var singles = film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Pair is null).Select(x => visible[x.i]).ToList();
        var pairs = film.Tracks.Visual.Select((c, i) => (c, i)).Where(x => x.c.Pair is not null).Select(x => visible[x.i]).ToList();
        Assert.NotEmpty(pairs);
        Assert.True(pairs.Average() > singles.Average());
    }

    // ---- projects that are already made ----

    [Fact]
    public void AnOldProjectHasNoPairAndWritesNone()
    {
        var project = Make(Portraits(12), pair: false);
        var json = ProjectJson.Serialize(project);
        Assert.DoesNotContain("\"pair\":", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.All(back.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        var withoutSetting = json.Replace("\"pairPortraits\": false,", string.Empty, StringComparison.Ordinal);
        Assert.Null(ProjectJson.Deserialize<Project>(withoutSetting).Films[0].PairPortraits);
    }

    [Fact]
    public void ADiptychSurvivesTheJsonRoundTrip()
    {
        var project = Make(Portraits(12));
        var back = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(project));
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => c.Pair?.Source), back.Films[0].Tracks.Visual.Select(c => c.Pair?.Source));
        Assert.Equal(project.Films[0].Tracks.Visual.First(c => c.Pair is not null).Pair!.KenBurns, back.Films[0].Tracks.Visual.First(c => c.Pair is not null).Pair!.KenBurns);
    }

    private static Project Singles()
    {
        return Make(Portraits(12), pair: false);
    }

    /// <summary>Capture times of the photos of <see cref="Portraits"/> (what the server reads from the files for a film made without analysis).</summary>
    private static Func<string, DateTimeOffset?> TakenOf(int count = 12, int minutesApart = 2)
    {
        var times = Portraits(count, minutesApart).ToDictionary(m => m.Path, m => m.CapturedAt);
        return source => times.GetValueOrDefault(source);
    }

    [Fact]
    public void PairAllThenUnpairAllKeepsEveryPhotoAndTheLength()
    {
        var single = Singles();
        var paired = PortraitPairs.PairAll(single, null, TakenOf());
        Assert.True(paired.Films[0].PairPortraits);
        Assert.Contains(paired.Films[0].Tracks.Visual, c => c.Pair is not null);
        Assert.Equal(TimelineResolver.TotalDuration(single.Films[0]), TimelineResolver.TotalDuration(paired.Films[0]), 2);
        var back = PortraitPairs.UnpairAll(paired, null);
        Assert.False(back.Films[0].PairPortraits);
        Assert.All(back.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.Equal(single.Films[0].Tracks.Visual.Select(c => c.Source), back.Films[0].Tracks.Visual.Select(c => c.Source));
        Assert.Equal(TimelineResolver.TotalDuration(single.Films[0]), TimelineResolver.TotalDuration(back.Films[0]), 2);
        Assert.Equal(back.Films[0].Tracks.Visual.Count, back.Films[0].Tracks.Visual.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void PairAllLeavesLockedAndFarApartScenesAlone()
    {
        var single = Singles();
        var film = single.Films[0];
        var locked = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => i < 2 ? c with { Locked = true } : c).ToList() } };
        var paired = PortraitPairs.PairAll(single with { Films = new List<Film> { locked } }, null);
        Assert.All(paired.Films[0].Tracks.Visual.Take(2), c => Assert.Null(c.Pair));
    }

    [Fact]
    public void PairAllNeverPairsPhotosItKnowsNothingAboutOrThatAreFarApart()
    {
        // A film made without analysis has no capture times on its scenes: «both unknown» used to count as compatible, so photos a day apart were paired.
        var media = Portraits(20, minutesApart: 24 * 60);
        var generated = Make(media);
        Assert.All(generated.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));

        var again = PortraitPairs.PairAll(PortraitPairs.UnpairAll(generated, null), null);
        Assert.All(again.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));

        var withTimes = PortraitPairs.PairAll(PortraitPairs.UnpairAll(generated, null), null, TakenOf(20, 24 * 60));
        Assert.All(withTimes.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));

        // close in time, the same rule as the director's
        var close = PortraitPairs.PairAll(Singles(), null, TakenOf());
        Assert.Contains(close.Films[0].Tracks.Visual, c => c.Pair is not null);
    }

    [Fact]
    public void JoiningKeepsTheTextsAndOverlaysOfTheSecondSceneWhereTheyWere()
    {
        // The texts of the absorbed scene were left pointing at an id that no longer existed (not drawn), and came back over another photo once a split reused that id.
        var single = Singles();
        var film = single.Films[0];
        var a = film.Tracks.Visual[1];
        var b = film.Tracks.Visual[2];
        var text = new TextItem { Id = "t1", Text = "Hola", Anchor = TextAnchor.Clip, ClipId = b.Id, Start = 0.5, Duration = 2 };
        var overlay = new OverlayItem { Id = "o1", Source = "sticker:heart", Anchor = TextAnchor.Clip, ClipId = b.Id, Start = 0.25 };
        single = single with { Films = new List<Film> { film with { TextItems = new List<TextItem> { text }, Overlays = new List<OverlayItem> { overlay } } } };
        var before = single.Films[0];
        var startsBefore = TimelineResolver.ClipStarts(before);
        var textAt = TimelineResolver.TextStart(text, before, startsBefore, TimelineResolver.TotalDuration(before));

        var joined = PortraitPairs.Join(single, a.Id, null)!;

        var after = joined.Films[0];
        var movedText = Assert.Single(after.TextItems);
        Assert.Equal(a.Id, movedText.ClipId);
        Assert.Equal(textAt!.Value, TimelineResolver.TextStart(movedText, after, TimelineResolver.ClipStarts(after), TimelineResolver.TotalDuration(after))!.Value, 2);
        var movedOverlay = Assert.Single(after.Overlays);
        Assert.Equal(a.Id, movedOverlay.ClipId);
        Assert.Equal(0.25 + startsBefore[2] - startsBefore[1], movedOverlay.Start, 2);
    }

    [Fact]
    public void AFreedIdIsNeverGivenToANewScene()
    {
        var single = Singles();
        var film = single.Films[0];
        var absorbed = film.Tracks.Visual[2].Id;
        var orphan = new TextItem { Id = "t1", Text = "Hola", Anchor = TextAnchor.Clip, ClipId = "c099", Start = 0, Duration = 2 };
        single = single with { Films = new List<Film> { film with { TextItems = new List<TextItem> { orphan } } } };

        var joined = PortraitPairs.Join(single, film.Tracks.Visual[1].Id, null)!;
        var later = joined.Films[0].Tracks.Visual[4].Id;
        var again = PortraitPairs.Split(PortraitPairs.Join(joined, later, null)!, later, null)!;

        var ids = again.Films[0].Tracks.Visual.Select(c => c.Id).ToList();
        Assert.DoesNotContain(absorbed, ids);
        Assert.DoesNotContain("c099", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal("c004", ProjectEditor.NextClipId(new[] { "c001", "c003" }));
    }

    [Fact]
    public void JoiningAndSplittingGivesTheSecondPhotoItsMotionClipAndMiniMapBack()
    {
        var single = Singles();
        var film = single.Films[0];
        var motion = new MotionSpec { Kind = MotionKinds.Samsung, Offset = 100, Length = 2000, Mode = MotionModes.Still };
        var miniMap = new MiniMapSpec { Corner = MiniMapCorners.BottomRight };
        var visual = film.Tracks.Visual.Select((c, i) => i == 2 ? c with { Motion = motion, MiniMap = miniMap } : c).ToList();
        single = single with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };

        var joined = PortraitPairs.Join(single, visual[1].Id, null)!;
        var split = PortraitPairs.Split(joined, visual[1].Id, null)!;

        var second = split.Films[0].Tracks.Visual[2];
        Assert.Equal(visual[2].Source, second.Source);
        Assert.Equal(motion, second.Motion);
        Assert.Equal(miniMap, second.MiniMap);
        Assert.Null(split.Films[0].Tracks.Visual[1].Motion);
    }

    [Fact]
    public void JoinMakesOneSceneOfTwoAndKeepsEveryCut()
    {
        var single = Singles();
        var film = single.Films[0];
        var a = film.Tracks.Visual[1];
        var b = film.Tracks.Visual[2];
        var joined = PortraitPairs.Join(single, a.Id, null);
        Assert.NotNull(joined);
        var visual = joined!.Films[0].Tracks.Visual;
        Assert.Equal(film.Tracks.Visual.Count - 1, visual.Count);
        var scene = visual[1];
        Assert.Equal(a.Id, scene.Id);
        Assert.Equal(a.Source, scene.Source);
        Assert.Equal(b.Source, scene.Pair!.Source);
        Assert.Equal(b.Transition, scene.Transition);
        Assert.Equal(TimelineResolver.TotalDuration(film), TimelineResolver.TotalDuration(joined.Films[0]), 2);
        Assert.Equal(TimelineResolver.ClipStarts(film)[3], TimelineResolver.ClipStarts(joined.Films[0])[2], 2);
    }

    [Fact]
    public void JoinNeedsTwoPortraitPhotosOnALandscapeCanvas()
    {
        var media = Portraits(6, landscapeEvery: 2);
        var single = Make(media, pair: false);
        var film = single.Films[0];
        var landscapeIndex = film.Tracks.Visual.FindIndex(c => c.SourceWidth > c.SourceHeight);
        Assert.Null(PortraitPairs.Join(single, film.Tracks.Visual[landscapeIndex].Id, null));
        Assert.Null(PortraitPairs.Join(single, film.Tracks.Visual[^1].Id, null));
        var vertical = Make(Portraits(6), new OutputSettings { Width = 1080, Height = 1920 });
        Assert.Null(PortraitPairs.Join(vertical, vertical.Films[0].Tracks.Visual[0].Id, null));
    }

    [Fact]
    public void SplitGivesTwoScenesThatTogetherLastAsLong()
    {
        var paired = Make(Portraits(12));
        var film = paired.Films[0];
        var scene = film.Tracks.Visual.First(c => c.Pair is not null);
        var split = PortraitPairs.Split(paired, scene.Id, null);
        Assert.NotNull(split);
        var visual = split!.Films[0].Tracks.Visual;
        Assert.Equal(film.Tracks.Visual.Count + 1, visual.Count);
        var index = visual.FindIndex(c => c.Id == scene.Id);
        Assert.Equal(scene.Source, visual[index].Source);
        Assert.Equal(scene.Pair!.Source, visual[index + 1].Source);
        Assert.Null(visual[index].Pair);
        Assert.Null(visual[index + 1].Pair);
        Assert.Equal(0, visual[index].Transition!.Duration);
        Assert.Equal(scene.Transition, visual[index + 1].Transition);
        Assert.Equal(TimelineResolver.TotalDuration(film), TimelineResolver.TotalDuration(split.Films[0]), 2);
        Assert.Equal(visual.Count, visual.Select(c => c.Id).Distinct().Count());
        Assert.Null(PortraitPairs.Split(split, visual[index].Id, null));
    }

    [Fact]
    public void SwapExchangesTheSidesWithTheirFramingAndTwiceIsTheSame()
    {
        var paired = Make(Portraits(12));
        var scene = paired.Films[0].Tracks.Visual.First(c => c.Pair is not null);
        var swapped = PortraitPairs.Swap(paired, scene.Id)!.Films[0].Tracks.Visual.Single(c => c.Id == scene.Id);
        Assert.Equal(scene.Pair!.Source, swapped.Source);
        Assert.Equal(scene.Source, swapped.Pair!.Source);
        Assert.Equal(scene.Pair.KenBurns, swapped.KenBurns);
        Assert.Equal(scene.KenBurns, swapped.Pair.KenBurns);
        var back = PortraitPairs.Swap(PortraitPairs.Swap(paired, scene.Id)!, scene.Id)!.Films[0].Tracks.Visual.Single(c => c.Id == scene.Id);
        Assert.Equal(ProjectJson.Serialize(scene), ProjectJson.Serialize(back));
    }

    [Fact]
    public void ChangingTheCanvasToVerticalSplitsEveryPair()
    {
        var paired = Make(Portraits(12));
        var pairs = paired.Films[0].Tracks.Visual.Count(c => c.Pair is not null);
        Assert.True(pairs > 0);
        var target = paired.Output.WithCanvas("9:16");
        var vertical = OutputReframer.Reframe(paired, target);
        var film = vertical.Films[0];
        Assert.All(film.Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.Equal(paired.Films[0].Tracks.Visual.Count + pairs, film.Tracks.Visual.Count);
        Assert.False(film.PairPortraits);
        Assert.Equal(film.Tracks.Visual.Count, film.Tracks.Visual.Select(c => c.Id).Distinct().Count());
        Assert.Equal(TimelineResolver.TotalDuration(paired.Films[0]), TimelineResolver.TotalDuration(film), 2);
    }

    [Fact]
    public void ChangingToAnotherLandscapeCanvasKeepsThePairsAndFramesTheHalvesAgain()
    {
        var paired = Make(Portraits(12));
        var wide = OutputReframer.Reframe(paired, paired.Output.WithCanvas("21:9"));
        Assert.Equal(paired.Films[0].Tracks.Visual.Count, wide.Films[0].Tracks.Visual.Count);
        Assert.Equal(paired.Films[0].Tracks.Visual.Count(c => c.Pair is not null), wide.Films[0].Tracks.Visual.Count(c => c.Pair is not null));
        Assert.True(wide.Films[0].PairPortraits);
    }

    [Fact]
    public void TheAutomaticMoveOfAPhotoComesBackForTheChosenOnesOnly()
    {
        var paired = Make(Portraits(12));
        var clips = paired.Films[0].Tracks.Visual;
        var pair = clips.First(c => c.Pair is not null);
        var alone = clips.Select((c, i) => c with { Id = c.Id + "x", Pair = null }).First(c => c.Id == pair.Id + "x");
        // as a new film has it for its own frame
        var film = paired.Films[0] with { Tracks = paired.Films[0].Tracks with { Visual = new List<Clip> { pair, alone } } };
        var before = OutputReframer.Reframe(paired with { Films = new List<Film> { film } }, paired.Output);
        var stopped = before with
        {
            Films = new List<Film>
            {
                before.Films[0] with { Tracks = before.Films[0].Tracks with { Visual = before.Films[0].Tracks.Visual.Select(c => c with { KenBurns = null, Locked = true, Pair = c.Pair is null ? null : c.Pair with { KenBurns = null } }).ToList() } },
            },
        };

        var some = OutputReframer.FrameAgain(stopped, new[] { pair.Id + "#pair" }).Films[0].Tracks.Visual;
        Assert.Null(some[0].KenBurns);
        Assert.NotNull(some[0].Pair!.KenBurns);
        Assert.Null(some[1].KenBurns);

        var all = OutputReframer.FrameAgain(stopped, new[] { pair.Id, pair.Id + "#pair", alone.Id }).Films[0].Tracks.Visual;
        Assert.Equal(before.Films[0].Tracks.Visual.Select(c => (c.KenBurns!.From, c.KenBurns.To, c.Pair?.KenBurns?.From, c.Fit)), all.Select(c => (c.KenBurns!.From, c.KenBurns.To, c.Pair?.KenBurns?.From, c.Fit)));
        Assert.All(all, c => Assert.True(c.Locked));
    }

    // ---- the plan ----

    [Fact]
    public void ThePlanCarriesBothHalvesAndTheirPixels()
    {
        var paired = Make(Portraits(12));
        var film = paired.Films[0];
        var plan = TimelineResolver.Resolve(film, paired.Output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        var planned = plan.Clips.Where(c => c.Pair is not null).ToList();
        Assert.Equal(film.Tracks.Visual.Count(c => c.Pair is not null), planned.Count);
        foreach (var clip in planned)
        {
            var pair = clip.Pair!;
            Assert.Equal(paired.Output.Width, pair.LeftWidth + pair.Gutter + pair.RightWidth);
            Assert.InRange(pair.Gutter, 4, 40);
            Assert.True(pair.LeftWidth > 0 && pair.RightWidth > 0);
            Assert.NotEmpty(pair.Asset);
        }

        Assert.All(plan.Clips.Where(c => c.Pair is null), c => Assert.Null(c.Pair));
    }

    [Fact]
    public void HalvesAreFramedForTheHalfFrame()
    {
        var half = PairLayout.HalfOutput(Landscape);
        var (left, right) = PairLayout.HalfWidths(1920);
        Assert.Equal(left, half.Width);
        Assert.Equal(1080, half.Height);
        Assert.Equal(1920, left + PairLayout.GutterPixels(1920) + right);
        Assert.Equal(0, PairLayout.GutterPixels(1920) % 2);
        Assert.InRange((double)half.Width / half.Height, 0.85, 0.92);
    }
}
