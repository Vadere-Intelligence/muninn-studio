using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 2: text layer, templates, chapter captions, credits and the travel map planner.</summary>
public class TextAndMapTests
{
    private static Clip Photo(string id, double seconds, string? town = null, double? lat = null, double? lon = null, string? taken = null)
    {
        return new Clip
        {
            Id = id,
            Kind = ClipKind.Photo,
            Source = $"/p/{id}.jpg",
            Duration = seconds,
            Place = town is null ? null : new ClipPlace(town, null, "ES", lat, lon),
            TakenAt = taken is null ? null : DateTimeOffset.Parse(taken, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    private static Film FilmOf(params Clip[] clips)
    {
        return new Film
        {
            Id = "f",
            Name = "f",
            Tracks = new FilmTracks { Visual = clips.ToList() },
            Chapters = new List<Chapter> { new("Uno", 0) },
        };
    }

    private static Film Trip()
    {
        return FilmOf(
            Photo("a1", 4, "Gijón", 43.5322, -5.6611, "2026-08-10T10:00:00Z"),
            Photo("a2", 4, "Gijón", 43.5410, -5.6700, "2026-08-10T12:00:00Z"),
            Photo("b1", 4, "Oviedo", 43.3603, -5.8448, "2026-08-11T10:00:00Z"),
            Photo("c1", 4, "Madrid", 40.4168, -3.7038, "2026-08-13T10:00:00Z"),
            Photo("c2", 4, "Madrid", 40.4180, -3.7000, "2026-08-13T18:00:00Z"));
    }

    // ---- model ----

    [Fact]
    public void TextItemsMapsAndPlacesSurviveJson()
    {
        var item = TextTemplates.Default.Create("lower-third-classic", "t001", "Hola\nmundo", TextAnchor.Clip, "a1", 0.5, 3);
        var map = MapPlanner.NewMapClip("m1", new MapSpec { Stops = MapPlanner.Stops(Trip().Tracks.Visual), Auto = true }, 8);
        var film = Trip() with { TextItems = new List<TextItem> { item }, Map = new MapSettings { Mode = "auto" } };
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Prepend(map).ToList() } };
        var project = new Project { Films = new List<Film> { film } };

        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"kind\": \"map\"", json, StringComparison.Ordinal);
        Assert.Contains("\"anchor\": \"clip\"", json, StringComparison.Ordinal);
        Assert.Contains("\"in\": \"slide-right\"", json, StringComparison.Ordinal);
        var back = ProjectJson.Deserialize<Project>(json).Films[0];
        Assert.Equal("Hola\nmundo", back.TextItems[0].Text);
        Assert.Equal("a1", back.TextItems[0].ClipId);
        Assert.Equal(ClipKind.Map, back.Tracks.Visual[0].Kind);
        Assert.Equal(3, back.Tracks.Visual[0].Map!.Stops.Count);
        Assert.Equal("Gijón", back.Tracks.Visual[1].Place!.Name);
        Assert.Equal(item.Animation.Easing, back.TextItems[0].Animation.Easing);
    }

    [Fact]
    public void OldProjectsWithoutTheNewFieldsStillOpen()
    {
        var json = "{\"version\":1,\"name\":\"x\",\"films\":[{\"id\":\"f\",\"name\":\"f\",\"tracks\":{\"visual\":[{\"id\":\"c001\",\"kind\":\"photo\",\"source\":\"/a.jpg\",\"duration\":3}],\"audio\":[]}}]}";
        var film = ProjectJson.Deserialize<Project>(json).Films[0];
        Assert.Empty(film.TextItems);
        Assert.False(film.AutoText.ChapterCaptions);
        Assert.Equal("off", film.Map.Mode);
        Assert.Null(film.Tracks.Visual[0].Place);
    }

    // ---- templates ----

    [Fact]
    public void EveryTemplateHasItsExampleInBothLanguages()
    {
        foreach (var t in TextTemplates.Default.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.TextEn), t.Id);
            Assert.NotEqual(t.Text, t.TextEn);
        }

        var congrats = TextTemplates.Default.Find("congrats")!;
        Assert.Equal("Congratulations!", congrats.TextEn);
        Assert.Equal("¡Felicidades!", (congrats with { TextEn = null }).Example);
    }

    [Fact]
    public void TheCatalogueHasAboutTwentyTemplatesInSpanishGroups()
    {
        var all = TextTemplates.Default.All;
        Assert.True(all.Count >= 20);
        var groups = all.Select(t => t.Group).Distinct().ToList();
        foreach (var g in new[] { "Viaje", "Familia", "Celebración", "Minimal", "Cine" })
        {
            Assert.Contains(g, groups);
        }

        Assert.Equal(all.Count, all.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void EveryTemplateBuildsAValidItem()
    {
        var fonts = new[] { "Plus Jakarta Sans", "Playfair Display", "Cormorant Garamond", "Cinzel", "Oswald", "Bebas Neue", "Dancing Script", "Caveat", "Special Elite" };
        foreach (var t in TextTemplates.Default.All)
        {
            var item = TextTemplates.Default.Create(t.Id, "x", null, TextAnchor.Time, null, 1, null);
            Assert.Contains(item.Font, fonts);
            Assert.True(item.Duration > 0 && item.Size is > 0.01 and < 0.3, t.Id);
            Assert.InRange(item.X, 0, 1);
            Assert.InRange(item.Y, 0, 1);
            Assert.False(string.IsNullOrWhiteSpace(item.Text));
            Assert.Equal(t.Id, item.Template);
        }
    }

    [Fact]
    public void RestylingKeepsTextAndTiming()
    {
        var item = TextTemplates.Default.Create("postcard", "t1", "Mi texto", TextAnchor.Clip, "c9", 1.5, 6);
        var other = TextTemplates.Default.Restyle(item, "big-title");
        Assert.Equal("Mi texto", other.Text);
        Assert.Equal("c9", other.ClipId);
        Assert.Equal(6, other.Duration);
        Assert.Equal("Bebas Neue", other.Font);
    }

    // ---- captions ----

    [Fact]
    public void CaptionIsTheMajorityTownAndTheDateRange()
    {
        var clips = Trip().Tracks.Visual.Take(3).ToList();
        Assert.Equal("Gijón", AutoText.MajorityTown(clips));
        Assert.Equal("Gijón · 10–11 de agosto de 2026", AutoText.CaptionText(clips, false));
        Assert.Equal("Gijón\n10–11 de agosto de 2026", AutoText.CaptionText(clips, true));
    }

    [Fact]
    public void CaptionNeedsOnlyOneOfPlaceOrDate()
    {
        Assert.Equal("Madrid", AutoText.CaptionText(new[] { Photo("x", 3, "Madrid", 40, -3) }, false));
        Assert.Equal("1 de enero de 2026", AutoText.CaptionText(new[] { Photo("x", 3, null, null, null, "2026-01-01T10:00:00Z") }, false));
        Assert.Null(AutoText.CaptionText(new[] { Photo("x", 3) }, false));
    }

    [Fact]
    public void MajorityTieGoesToTheEarliestTown()
    {
        var clips = new[] { Photo("1", 3, "León", 42, -5), Photo("2", 3, "Burgos", 42, -3) };
        Assert.Equal("León", AutoText.MajorityTown(clips));
    }

    [Fact]
    public void RefreshPutsACaptionOnTheFirstClipOfEveryChapter()
    {
        var film = Trip() with
        {
            Chapters = new List<Chapter> { new("Uno", 0), new("Dos", 12) },
            AutoText = new AutoTextSettings { ChapterCaptions = true },
        };
        var result = AutoText.Refresh(film);
        var captions = result.TextItems.Where(t => t.Auto == AutoText.ChapterCaption).ToList();
        Assert.Equal(2, captions.Count);
        Assert.Equal("a1", captions[0].ClipId);
        Assert.Equal("c1", captions[1].ClipId);
        Assert.StartsWith("Gijón", captions[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Madrid", captions[1].Text, StringComparison.Ordinal);
        Assert.All(captions, c => Assert.Equal(TextAnchor.Clip, c.Anchor));
    }

    [Fact]
    public void RefreshIsIdempotentAndSwitchingOffRemovesTheCaptions()
    {
        var on = Trip() with { AutoText = new AutoTextSettings { ChapterCaptions = true } };
        var once = AutoText.Refresh(on);
        var twice = AutoText.Refresh(once);
        Assert.Equal(once.TextItems.Select(t => t.Id), twice.TextItems.Select(t => t.Id));
        Assert.Empty(AutoText.Refresh(once with { AutoText = new AutoTextSettings() }).TextItems);
    }

    [Fact]
    public void AnEditedCaptionIsKeptAndAHandTypedTextIsNeverTouched()
    {
        var on = Trip() with { AutoText = new AutoTextSettings { ChapterCaptions = true } };
        var once = AutoText.Refresh(on);
        var edited = once.TextItems[0] with { Text = "Mi sitio", Locked = true };
        var mine = TextTemplates.Default.Create("subtitle", "t001", "Mío", TextAnchor.Time, null, 2, 3);
        var film = once with { TextItems = new List<TextItem> { edited, mine } };
        var refreshed = AutoText.Refresh(film);
        Assert.Contains(refreshed.TextItems, t => t.Text == "Mi sitio");
        Assert.Contains(refreshed.TextItems, t => t.Id == "t001");
        Assert.Equal(1, refreshed.TextItems.Count(t => t.ClipId == "a1" && t.Auto == AutoText.ChapterCaption));
    }

    [Fact]
    public void TheFirstCaptionIsSkippedWhenTheOpeningSlideSaysTheSame()
    {
        var film = Trip().Tracks.Visual.Take(2).ToList();
        var f = FilmOf(film.ToArray()) with
        {
            AutoText = new AutoTextSettings { ChapterCaptions = true },
            Intro = new Intro { Place = "Gijón", Date = "10 de agosto de 2026", Duration = 4 },
        };
        Assert.Empty(AutoText.Refresh(f).TextItems);
    }

    // ---- credits ----

    [Fact]
    public void CreditsListTheSongsFromTheirTagsAndTheCustomLines()
    {
        var film = Trip() with
        {
            Tracks = new FilmTracks
            {
                Visual = Trip().Tracks.Visual,
                Audio = new List<AudioTrack>
                {
                    new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "a.mp3", Duration = 30, Title = "Carefree", Artist = "Kevin MacLeod" }, new() { File = "b.mp3", Duration = 30, Title = "Sin artista" } } },
                },
            },
            AutoText = new AutoTextSettings { Credits = new CreditsSettings { Enabled = true, Lines = new List<string> { "Gracias a todos", "" } } },
        };
        var text = AutoText.CreditsText(film);
        Assert.Equal("Fin\n\n# Música\nCarefree · Kevin MacLeod\nSin artista\n\nGracias a todos", text);
        var item = AutoText.Refresh(film).TextItems.Single();
        Assert.Equal(TextAnchor.End, item.Anchor);
        Assert.Equal(AutoText.Credits, item.Auto);
        Assert.True(item.Scrim > 0);
    }

    // ---- timeline ----

    [Fact]
    public void TextIsPlacedByItsAnchorAndFollowsItsClip()
    {
        var film = Trip();
        var items = new List<TextItem>
        {
            TextTemplates.Default.Create("subtitle", "on-clip", "x", TextAnchor.Clip, "b1", 1, 2),
            TextTemplates.Default.Create("subtitle", "absolute", "y", TextAnchor.Time, null, 3, 2),
            TextTemplates.Default.Create("subtitle", "ending", "z", TextAnchor.End, null, 0, 4),
            TextTemplates.Default.Create("subtitle", "orphan", "w", TextAnchor.Clip, "gone", 0, 2),
        };
        film = film with { TextItems = items };
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Fps = new Fps(25) }, c => new ResolvedAsset("/a", 100, 100));
        Assert.Equal(new[] { "on-clip", "absolute", "ending" }, plan.Texts.Select(t => t.Id).ToArray());
        Assert.Equal((8 + 1) * 25, plan.Texts[0].StartFrame);
        Assert.Equal(3 * 25, plan.Texts[1].StartFrame);
        Assert.Equal(plan.TotalFrames, plan.Texts[2].StartFrame + plan.Texts[2].Frames);

        var moved = film with { Tracks = film.Tracks with { Visual = new[] { film.Tracks.Visual[2], film.Tracks.Visual[0], film.Tracks.Visual[1], film.Tracks.Visual[3], film.Tracks.Visual[4] }.ToList() } };
        var again = TimelineResolver.Resolve(moved, new OutputSettings { Fps = new Fps(25) }, c => new ResolvedAsset("/a", 100, 100));
        Assert.Equal(1 * 25, again.Texts.Single(t => t.Id == "on-clip").StartFrame);
    }

    [Fact]
    public void AMapClipIsAPlanClipWithoutAssetsAndItsLengthCountsInTheFilm()
    {
        var map = MapPlanner.NewMapClip("m1", new MapSpec { Stops = MapPlanner.Stops(Trip().Tracks.Visual) }, 8);
        var film = Trip();
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Prepend(map).ToList() } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Fps = new Fps(25) }, c => c.Kind == ClipKind.Map ? throw new InvalidOperationException("no asset for a map") : new ResolvedAsset("/a", 100, 100));
        Assert.Equal(ClipKind.Map, plan.Clips[0].Kind);
        Assert.Equal(string.Empty, plan.Clips[0].Asset);
        Assert.NotNull(plan.Clips[0].Map);
        Assert.Equal(8 * 25, plan.Clips[0].Frames);
        Assert.Equal((8 + 20) * 25, plan.TotalFrames);
    }

    // ---- map planner ----

    [Fact]
    public void DistanceBetweenGijonAndMadridIsAbout380Km()
    {
        Assert.InRange(MapPlanner.DistanceKm(43.5322, -5.6611, 40.4168, -3.7038), 370, 395);
        Assert.Equal(0, MapPlanner.DistanceKm(10, 10, 10, 10), 6);
    }

    [Fact]
    public void StopsFollowTheTripInOrderAndNameThemByTheirMajorityTown()
    {
        var stops = MapPlanner.Stops(Trip().Tracks.Visual);
        Assert.Equal(new[] { "Gijón", "Oviedo", "Madrid" }, stops.Select(s => s.Label).ToArray());
        Assert.Equal(new[] { 2, 1, 2 }, stops.Select(s => s.Photos).ToArray());
    }

    [Fact]
    public void StopsAreOrderedByCaptureTimeEvenWhenTheFilmIsNot()
    {
        var clips = Trip().Tracks.Visual.AsEnumerable().Reverse().ToList();
        var stops = MapPlanner.Stops(clips);
        Assert.Equal(new[] { "Gijón", "Oviedo", "Madrid" }, stops.Select(s => s.Label).ToArray());
    }

    [Fact]
    public void ComingBackToAPlaceIsANewStopSoTheRouteCanReturn()
    {
        var clips = new[]
        {
            Photo("1", 3, "Gijón", 43.53, -5.66, "2026-08-01T10:00:00Z"),
            Photo("2", 3, "Madrid", 40.41, -3.70, "2026-08-02T10:00:00Z"),
            Photo("3", 3, "Gijón", 43.53, -5.66, "2026-08-03T10:00:00Z"),
        };
        Assert.Equal(new[] { "Gijón", "Madrid", "Gijón" }, MapPlanner.Stops(clips).Select(s => s.Label).ToArray());
    }

    [Fact]
    public void TooManyStopsAreMergedToTheLimit()
    {
        var clips = Enumerable.Range(0, 30).Select(i => Photo($"c{i}", 3, $"T{i}", 40 + (i * 0.15), -3, $"2026-08-{(i % 28) + 1:D2}T10:00:00Z")).ToList();
        Assert.True(MapPlanner.Stops(clips).Count <= MapPlanner.MaxStops);
    }

    [Fact]
    public void AMapIsOnlySuggestedWhenPlacesAreFarApart()
    {
        Assert.NotNull(MapPlanner.Suggest(Trip()));
        var near = FilmOf(Photo("1", 3, "Gijón", 43.53, -5.66), Photo("2", 3, "Xixón", 43.55, -5.70), Photo("3", 3, "Gijón", 43.54, -5.65));
        Assert.Null(MapPlanner.Suggest(near));
        Assert.Null(MapPlanner.Suggest(FilmOf(Photo("1", 3))));
        Assert.Null(MapPlanner.Suggest(FilmOf(Photo("1", 3, "Gijón", 43.53, -5.66))));
    }

    [Fact]
    public void RefreshAddsTheMapAtTheStartKeepsItUpToDateAndRemovesItWhenOff()
    {
        var film = Trip() with { Map = new MapSettings { Mode = "auto" }, Chapters = new List<Chapter> { new("Uno", 0), new("Dos", 12) } };
        var added = MapPlanner.Refresh(film);
        Assert.Equal(ClipKind.Map, added.Tracks.Visual[0].Kind);
        Assert.True(added.Tracks.Visual[0].DurationLocked);
        Assert.Equal(6, added.Tracks.Visual.Count);
        // the second chapter moved with its clip: the map made everything after it later
        Assert.Equal(12 + added.Tracks.Visual[0].Duration, added.Chapters[1].Time, 2);

        var restyled = MapPlanner.Refresh(added with { Map = added.Map with { Style = "dark" } });
        Assert.Equal(6, restyled.Tracks.Visual.Count);
        Assert.Equal("dark", restyled.Tracks.Visual[0].Map!.Style);

        var gone = MapPlanner.Refresh(added with { Map = added.Map with { Mode = "off" } });
        Assert.Equal(5, gone.Tracks.Visual.Count);
    }

    [Fact]
    public void AMapEditedByHandIsNotTouched()
    {
        var film = Trip() with { Map = new MapSettings { Mode = "auto" } };
        var added = MapPlanner.Refresh(film);
        var mine = added.Tracks.Visual[0] with { Map = added.Tracks.Visual[0].Map! with { Auto = false, Title = "Mi ruta" } };
        var edited = added with { Tracks = added.Tracks with { Visual = added.Tracks.Visual.Skip(1).Prepend(mine).ToList() } };
        var off = MapPlanner.Refresh(edited with { Map = edited.Map with { Mode = "off" } });
        Assert.Equal(ClipKind.Map, off.Tracks.Visual[0].Kind);
        Assert.Equal("Mi ruta", off.Tracks.Visual[0].Map!.Title);
    }
}
