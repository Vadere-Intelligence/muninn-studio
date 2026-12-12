using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class IntroTextTests
{
    private static PlaceInfo Town(string name, string? region = "Asturias")
    {
        return new PlaceInfo(name, region, "ES");
    }

    private static DateTime D(int y, int m, int d)
    {
        return new DateTime(y, m, d);
    }

    [Fact]
    public void PlaceIsTheMostFrequentTown()
    {
        Assert.Equal("Gijón", IntroText.Place(new[] { Town("Oviedo"), Town("Gijón"), Town("Gijón"), Town("Avilés") }));
    }

    [Fact]
    public void PlaceTiesGoToTheEarliestTown()
    {
        // 2 + 2 + 1 + 1: no majority, no region majority needed (regions differ), the two main towns cover 4 of 6
        var places = new[] { Town("Oviedo", "A"), Town("Gijón", "B"), Town("Avilés", "C"), Town("Llanes", "D"), Town("Gijón", "B"), Town("Oviedo", "A") };
        Assert.Equal("Oviedo · Gijón", IntroText.Place(places));
        Assert.Equal("Oviedo", IntroText.Place(new[] { Town("Oviedo", "A"), Town("Gijón", "B"), Town("Avilés", "C"), Town("Llanes", "D"), Town("Cabrales", "E") }));
    }

    [Fact]
    public void TwoTownsWithoutMajorityAreJoined()
    {
        Assert.Equal("Oviedo · Gijón", IntroText.Place(new[] { Town("Oviedo"), Town("Gijón") }));
        Assert.Equal("Oviedo · Gijón", IntroText.Place(new[] { Town("Oviedo"), Town("Gijón"), Town("Gijón"), Town("Oviedo") }));
    }

    [Fact]
    public void ManyTownsInOneRegionUseTheRegion()
    {
        var places = new[] { Town("Oviedo"), Town("Gijón"), Town("Avilés"), Town("Llanes"), Town("Cangas", "Asturias"), Town("Madrid", "Madrid") };
        Assert.Equal("Asturias", IntroText.Place(places));
    }

    [Fact]
    public void ScatteredPlacesFallBackToTheTopTown()
    {
        var places = new[] { Town("A", "X"), Town("B", "Y"), Town("C", "Z"), Town("D", "W"), Town("E", "V"), Town("C", "Z") };
        Assert.Equal("C", IntroText.Place(places));
        Assert.Null(IntroText.Place(Array.Empty<PlaceInfo>()));
    }

    private static IntroText.Located At(string town, double lat, double lon, string region = "X", int day = 1)
    {
        return new IntroText.Located(new PlaceInfo(town, region, "ES"), lat, lon, new DateTimeOffset(2026, 8, day, 10, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void ARouteSaysFromFirstToLast()
    {
        var items = new[] { At("Gijón", 43.53, -5.66, "Asturias", 1), At("Burgos", 42.34, -3.70, "Castilla y León", 2), At("Barcelona", 41.39, 2.17, "Cataluña", 4), At("Barcelona", 41.40, 2.15, "Cataluña", 5) };
        Assert.Equal("De Gijón a Barcelona", IntroText.Place(items));
    }

    [Fact]
    public void RouteOrderFollowsCaptureTimeNotFilmOrder()
    {
        var items = new[] { At("Barcelona", 41.39, 2.17, "Cataluña", 5), At("Gijón", 43.53, -5.66, "Asturias", 1), At("Burgos", 42.34, -3.70, "Castilla y León", 3) };
        Assert.Equal("De Gijón a Barcelona", IntroText.Place(items));
    }

    [Fact]
    public void ALoopSaysTheCountryOrRegion()
    {
        var items = new[] { At("Gijón", 43.53, -5.66, "Asturias", 1), At("Barcelona", 41.39, 2.17, "Cataluña", 3), At("Sevilla", 37.39, -5.98, "Andalucía", 5), At("Gijón", 43.54, -5.65, "Asturias", 7) };
        Assert.Equal("España", IntroText.Place(items));
    }

    [Fact]
    public void AStayKeepsTheTown()
    {
        var items = new[] { At("Gijón", 43.53, -5.66, "Asturias"), At("Gijón", 43.54, -5.67, "Asturias"), At("Oviedo", 43.36, -5.84, "Asturias") };
        Assert.Equal("Gijón", IntroText.Place(items));
    }

    [Fact]
    public void DatesAreFormattedInSpanish()
    {
        Assert.Equal("1 de diciembre de 2026", IntroText.Date(new[] { D(2026, 12, 1), D(2026, 12, 1) }));
        Assert.Equal("12–15 de agosto de 2025", IntroText.Date(new[] { D(2025, 8, 15), D(2025, 8, 12), D(2025, 8, 13) }));
        Assert.Equal("28 de julio – 3 de agosto de 2025", IntroText.Date(new[] { D(2025, 7, 28), D(2025, 8, 3) }));
        Assert.Equal("28 de diciembre de 2025 – 3 de enero de 2026", IntroText.Date(new[] { D(2025, 12, 28), D(2026, 1, 3) }));
        Assert.Equal("octubre de 2024 – febrero de 2025", IntroText.Date(new[] { D(2024, 10, 3), D(2025, 2, 20) }));
        Assert.Equal("2006–2020", IntroText.Date(new[] { D(2006, 1, 9), D(2020, 6, 13) }));
        Assert.Null(IntroText.Date(Array.Empty<DateTime>()));
    }
}

public class IntroDirectorTests
{
    private static string P(int i)
    {
        return $"/media/p{i:D2}.jpg";
    }

    private static DirectorInsights Insights(Func<int, PlaceInfo?> place, bool realDates = true)
    {
        var photos = Enumerable.Range(0, 24).Select(i => new PhotoInsight(P(i), 0.7, true, Array.Empty<string>(), Array.Empty<string>(), 0, null)).ToList();
        var start = new DateTimeOffset(2025, 8, 12, 10, 0, 0, TimeSpan.Zero);
        var meta = Enumerable.Range(0, 24).Select(i => new ChapterMeta(P(i), realDates ? start.AddHours(i * 3) : null, Array.Empty<string>(), place(i))).ToList();
        return new DirectorInsights(photos, Array.Empty<VideoInsight>(), null, meta);
    }

    private static Project Generate(DirectorInsights? insights, Func<DirectorOptions, DirectorOptions>? tweak = null)
    {
        var options = TestData.Options(5) with { Insights = insights };
        return Director.Generate(TestData.Media(), TestData.Songs(), tweak?.Invoke(options) ?? options);
    }

    private static Film WithIntro()
    {
        return Generate(Insights(i => new PlaceInfo(i % 4 == 0 ? "Oviedo" : "Gijón", "Asturias", "ES"))).Films[0];
    }

    [Fact]
    public void TheIntroTextComesFromTheMostFrequentTownAndTheRealDates()
    {
        var intro = WithIntro().Intro;
        Assert.NotNull(intro);
        Assert.True(intro!.Active);
        Assert.Equal("Gijón", intro.Place);
        Assert.Equal("12–15 de agosto de 2025", intro.Date);
        Assert.NotNull(intro.Transition);
        Assert.NotNull(intro.Backdrop);
    }

    [Fact]
    public void MtimeOnlyMediaNeverGivesADate()
    {
        var intro = Generate(Insights(_ => new PlaceInfo("Gijón", "Asturias", "ES"), realDates: false)).Films[0].Intro;
        Assert.Equal("Gijón", intro!.Place);
        Assert.Null(intro.Date);
    }

    [Fact]
    public void NoPlaceAndNoDateMeansNoIntro()
    {
        Assert.False(Generate(Insights(_ => null, realDates: false)).Films[0].Intro?.Active ?? false);
        Assert.False(Generate(null).Films[0].Intro?.Active ?? false);
        var film = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")), o => o with { Intro = false }).Films[0];
        Assert.False(film.Intro?.Active ?? false);
        Assert.Equal(0, TimelineResolver.ClipStarts(film)[0]);
    }

    [Fact]
    public void ManualTextOverridesTheAnalysis()
    {
        var intro = Generate(Insights(_ => new PlaceInfo("Gijón", null, "ES")), o => o with { IntroPlace = "Verano en Xixón", IntroDate = "Agosto" }).Films[0].Intro;
        Assert.Equal("Verano en Xixón", intro!.Place);
        Assert.Equal("Agosto", intro.Date);

        // manual text works without any analysis
        var manual = Generate(null, o => o with { IntroPlace = "Casa" }).Films[0].Intro;
        Assert.Equal("Casa", manual!.Place);
        Assert.Null(manual.Date);
    }

    [Fact]
    public void TheIntroShiftsTheFirstClipAndKeepsTheFilmOnTheMusic()
    {
        var withIntro = WithIntro();
        var without = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")), o => o with { Intro = false }).Films[0];
        var intro = withIntro.Intro!;
        var starts = TimelineResolver.ClipStarts(withIntro);

        Assert.InRange(intro.Duration, 4.3, 7.5);
        Assert.Equal(intro.Duration - intro.Transition!.Duration, starts[0], 3);
        // the first clip starts on a downbeat of the first song (120 BPM, offset 0.1: bars of 2 s) once its half transition is added back
        var lead = starts[0] + (intro.Transition.Duration / 2);
        Assert.InRange(((lead - 0.1) / 2.0) - Math.Round((lead - 0.1) / 2.0), -0.01, 0.01);
        // the film still ends with the music
        Assert.Equal(TimelineResolver.TotalDuration(without), TimelineResolver.TotalDuration(withIntro), 1);
        // the first chapter still starts at 0
        Assert.Equal(0, withIntro.Chapters[0].Time);
        // the first clip's own half-overlap is included in its duration
        Assert.True(withIntro.Tracks.Visual[0].Duration > 0);
    }

    [Fact]
    public void TheChapterCardWaitsForTheIntro()
    {
        var film = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")), o => o with { ChapterCards = true }).Films[0];
        Assert.True(film.Titles[0].Start >= film.Intro!.Duration);
    }

    [Fact]
    public void ResolverPutsTheIntroFirstWithATransitionIntoTheFirstClip()
    {
        var project = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")));
        var film = project.Films[0];
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("/cache/" + c.Id, 1920, 1080));

        Assert.Equal(TimelineResolver.IntroClipId, plan.Clips[0].Id);
        Assert.Equal(0, plan.Clips[0].StartFrame);
        Assert.Equal("Gijón", plan.Clips[0].Intro!.Place);
        Assert.Equal(film.Tracks.Visual[0].Id, plan.Clips[1].Id);
        var transition = plan.Transitions[0];
        Assert.Equal((TimelineResolver.IntroClipId, plan.Clips[1].Id), (transition.FromClip, transition.ToClip));
        Assert.Equal(plan.Clips[1].StartFrame, transition.StartFrame);
        Assert.Equal(plan.Clips[0].Frames, transition.StartFrame + transition.Frames);

        // frames of the intro show only the intro, then the cross-fade, then the first clip
        Assert.Equal(new[] { TimelineResolver.IntroClipId }, TimelineResolver.Describe(plan, 10).Layers.Select(l => l.ClipId));
        Assert.Equal(2, TimelineResolver.Describe(plan, transition.StartFrame + 1).Layers.Count);
        Assert.Equal(new[] { plan.Clips[1].Id }, TimelineResolver.Describe(plan, plan.Clips[0].Frames + 5).Layers.Select(l => l.ClipId));
        Assert.Equal(plan.Clips.Max(c => c.StartFrame + c.Frames), plan.TotalFrames);
    }

    [Fact]
    public void AnIntroWithNoPlaceShowsTheFilmNameAsItsBigLine()
    {
        var project = Generate(Insights(i => null));
        var film = project.Films[0] with { Name = "Verano · 2026" };
        Assert.True(string.IsNullOrEmpty(film.Intro!.Place));
        Assert.False(string.IsNullOrEmpty(film.Intro.Date));

        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("/cache/" + c.Id, 1920, 1080));
        Assert.Equal("Verano · 2026", plan.Clips[0].Intro!.Place);
        Assert.Equal(film.Intro.Date, plan.Clips[0].Intro!.Date);

        // a place, even a typed one, still wins; a default name is not a title
        Assert.Equal("Gijón", IntroText.BigLine(film.Intro with { Place = "Gijón" }, film.Name));
        Assert.Null(IntroText.BigLine(film.Intro, "Untitled"));
        Assert.Null(IntroText.BigLine(film.Intro, "  "));
    }

    [Fact]
    public void ADisabledOrHandEditedIntroIsHonoured()
    {
        var project = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")));
        var film = project.Films[0] with { Intro = project.Films[0].Intro! with { Enabled = false } };
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset("/cache/" + c.Id, 1920, 1080));
        Assert.DoesNotContain(plan.Clips, c => c.Intro is not null);
        Assert.Equal(0, TimelineResolver.ClipStarts(film)[0]);

        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"intro\"", json);
        Assert.Equal("Gijón", ProjectJson.Deserialize<Project>(json).Films[0].Intro!.Place);
    }

    [Fact]
    public void ALockedIntroSurvivesAnotherRun()
    {
        var first = Generate(Insights(i => new PlaceInfo("Gijón", null, "ES")));
        var edited = first with { Films = new List<Film> { first.Films[0] with { Intro = first.Films[0].Intro! with { Place = "A mano", Locked = true } } } };
        var options = TestData.Options(9) with { Insights = Insights(i => new PlaceInfo("Oviedo", null, "ES")) };
        var again = Director.Generate(TestData.Media(), TestData.Songs(), options, edited);
        Assert.Equal("A mano", again.Films[0].Intro!.Place);
    }
}

public class IntroTitleTests
{
    [Fact]
    public void TitleIsThePlaceOrElseTheDate()
    {
        Assert.Equal("Maracaibo", IntroText.Title(new Intro { Enabled = true, Place = "Maracaibo", Date = "2006–2026" }));
        Assert.Equal("2006–2026", IntroText.Title(new Intro { Enabled = true, Place = null, Date = "2006–2026" }));
        Assert.Equal("Gijón", IntroText.Title(new Intro { Enabled = true, Place = " Gijón ", Date = null }));
        Assert.Null(IntroText.Title(new Intro { Enabled = false, Place = "Gijón" }));
        Assert.Null(IntroText.Title(new Intro { Enabled = true }));
        Assert.Null(IntroText.Title(null));
    }
}
