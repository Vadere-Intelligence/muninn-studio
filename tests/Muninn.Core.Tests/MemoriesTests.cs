using Muninn.Core.Library;
using Muninn.Core.Localization;

namespace Muninn.Core.Tests;

/// <summary>«Recuerdos»: the suggestions computed from a synthetic library (no files, no models) and what the library file remembers about them.</summary>
[Collection("Language")]
public sealed class MemoriesTests : IDisposable
{
    private readonly string _oldLang = Loc.Current;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-memories-tests-" + Guid.NewGuid().ToString("N"));
    private long _next = 1;

    public MemoriesTests()
    {
        Loc.Current = Loc.Spanish;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Loc.Current = _oldLang;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    private static long At(int y, int m, int d, int h = 12, int min = 0) => new DateTimeOffset(y, m, d, h, min, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private MemoryItem Item(long takenAt, double? lat = null, double? lon = null, string? place = null, string? country = null, double? aesthetic = 5.5, string kind = "photo", int faces = 0, long[]? people = null, string[]? tags = null, int rating = 0)
    {
        var id = _next++;
        return new MemoryItem(id, $"/photos/{id}.jpg", kind, takenAt, lat, lon, place, country, rating, aesthetic, faces, people ?? Array.Empty<long>(), tags ?? Array.Empty<string>());
    }

    private const double HomeLat = 43.36;
    private const double HomeLon = -5.84;
    private const string Home = "Oviedo, Asturias, Spain";

    /// <summary>Eighty photos at home over 2024 and 2025, a few days apart, so every other test has a home to be far from and no big day.</summary>
    private List<MemoryItem> HomeLibrary()
    {
        var list = new List<MemoryItem>();
        var start = new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 80; i++)
        {
            var t = new DateTimeOffset(start.AddDays(i * 9)).ToUnixTimeSeconds();
            list.Add(Item(t, HomeLat + (i % 3 * 0.01), HomeLon, Home, "Spain"));
        }

        return list;
    }

    private List<MemoryItem> Run(int y, int m, int d, int count, int hourFrom, int hourStep, double lat, double lon, string? place, string? country, double? aesthetic = 5.5, int perDay = 6)
    {
        var list = new List<MemoryItem>();
        for (var i = 0; i < count; i++)
        {
            var day = d + (i / perDay);
            var hour = hourFrom + ((i % perDay) * hourStep);
            list.Add(Item(At(y, m, 1, 0) + ((day - 1) * 86400L) + (hour * 3600L), lat, lon, place, country, aesthetic));
        }

        return list;
    }

    private List<MemoryItem> LisbonTrip(int day = 10, int count = 30, double? aesthetic = 5.5) => Run(2025, 5, day, count, 9, 2, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", aesthetic);

    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0);

    private static MemoryOptions Opts(IReadOnlyDictionary<long, string>? people = null, IReadOnlyList<MemoryDismissal>? dismissed = null, MemoryLabeler? labeler = null, DateTime? now = null)
    {
        return new MemoryOptions { Now = now ?? Now, People = people ?? new Dictionary<long, string>(), Dismissed = dismissed ?? Array.Empty<MemoryDismissal>(), Labeler = labeler };
    }

    // ---------- trips ----------

    [Fact]
    public void HomeIsTheMostCommonPlaceOfTheWholeLibrary()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        var home = MemoryEngine.InferHome(items);
        Assert.NotNull(home);
        Assert.InRange(home!.Value.Lat, HomeLat - 0.05, HomeLat + 0.05);
        Assert.InRange(home.Value.Lon, HomeLon - 0.05, HomeLon + 0.05);
    }

    [Fact]
    public void TooFewLocatedPhotosCannotSayWhereHomeIs()
    {
        var items = LisbonTrip(count: 10);
        Assert.Null(MemoryEngine.InferHome(items));
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
    }

    [Fact]
    public void ARunFarFromHomeIsATripNamedAfterItsPlace()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal("Viaje a Lisboa · mayo 2025", trip.Title);
        Assert.Equal("trip:2025-05-10..2025-05-14", trip.Key);
        Assert.Equal(new DateOnly(2025, 5, 10), trip.From);
        Assert.Equal(new DateOnly(2025, 5, 14), trip.To);
        Assert.Equal(30, trip.Photos);
        Assert.Equal("viaje", trip.Theme);
        Assert.Matches(@"^A unos \d+ km de casa, durante 5 días\.$", trip.Reason);
    }

    [Fact]
    public void TheTripIsNamedInEnglishWhenTheLanguageIsEnglish()
    {
        Loc.Current = Loc.English;
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal("Trip to Lisbon · May 2025", trip.Title);
        Assert.Contains("days", trip.Reason);
    }

    [Fact]
    public void PhotosAtHomeAndNearHomeAreNotATrip()
    {
        var items = HomeLibrary();
        // Gijón is 27 km from Oviedo: a day out, not a trip
        items.AddRange(Run(2025, 3, 1, 30, 9, 2, 43.53, -5.66, "Gijón, Asturias, Spain", "Spain"));
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
    }

    [Fact]
    public void MoreThan36HoursWithoutPhotosBreaksATrip()
    {
        var items = HomeLibrary();
        // 12:00 + 4 days of six photos is a trip; the second run starts 69 hours after the first ends
        items.AddRange(Run(2025, 5, 10, 12, 9, 2, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 5.5, 12));
        items.AddRange(Run(2025, 5, 13, 12, 9, 2, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 5.5, 12));
        var trips = MemoryEngine.Compute(items, Opts()).Where(m => m.Kind == "trip").OrderBy(m => m.From).ToList();
        Assert.Equal(2, trips.Count);
        Assert.Equal(new DateOnly(2025, 5, 10), trips[0].From);
        Assert.Equal(new DateOnly(2025, 5, 13), trips[1].From);
    }

    [Fact]
    public void ASmallGapKeepsOneTrip()
    {
        var items = HomeLibrary();
        // 20:00 of the 10th to 08:00 of the 11th is twelve hours: one trip
        items.AddRange(Run(2025, 5, 10, 12, 8, 1, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 5.5, 12));
        items.AddRange(Run(2025, 5, 11, 12, 8, 1, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 5.5, 12));
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal(24, trip.Photos);
    }

    [Fact]
    public void PhotosWithoutGpsTakenDuringATripJoinIt()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        items.Add(Item(At(2025, 5, 11, 15)));
        items.Add(Item(At(2025, 5, 12, 15)));
        items.Add(Item(At(2025, 6, 20, 15)));
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal(32, trip.Photos + trip.Videos);
    }

    [Fact]
    public void ATooSmallRunFarFromHomeIsNotATrip()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip(count: 8));
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
    }

    [Fact]
    public void ATripThroughSeveralCountriesIsNamedAfterTwoOfThem()
    {
        var items = HomeLibrary();
        items.AddRange(Run(2025, 8, 1, 10, 9, 2, 41.9, 12.5, "Rome, Lazio, Italy", "Italy", 5.5, 5));
        items.AddRange(Run(2025, 8, 3, 10, 9, 2, 48.85, 2.35, "Paris, Île-de-France, France", "France", 5.5, 5));
        items.AddRange(Run(2025, 8, 5, 10, 9, 2, 52.52, 13.4, "Berlin, Berlin, Germany", "Germany", 5.5, 5));
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.StartsWith("Viaje por ", trip.Title);
        Assert.EndsWith("· agosto 2025", trip.Title);
    }

    [Fact]
    public void ATripOverChristmasUsesTheChristmasTheme()
    {
        var items = HomeLibrary();
        items.AddRange(Run(2025, 12, 22, 30, 9, 2, 48.85, 2.35, "Paris, Île-de-France, France", "France"));
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal("navidad", trip.Theme);
    }

    // ---------- this week in past years ----------

    [Fact]
    public void ThisWeekOfPastYearsIsOfferedWhenThereAreEnoughPhotos()
    {
        var items = HomeLibrary();
        // today is Wednesday 9 December 2026: the week is Monday 7 to Sunday 13, and a year ago it was 7 to 13 December 2025
        items.AddRange(Run(2025, 12, 8, 24, 9, 2, HomeLat, HomeLon, Home, "Spain", 5.5, 6));
        var ago = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "ago");
        Assert.Equal("Hace un año", ago.Title);
        Assert.Equal("ago:2025-12-07..2025-12-13", ago.Key);
        Assert.Equal("retro", ago.Theme);
        Assert.Equal("Lo que hacías esta semana hace un año.", ago.Reason);
    }

    [Fact]
    public void ThisWeekOfPastYearsNeedsEnoughGoodPhotos()
    {
        var items = HomeLibrary();
        items.AddRange(Run(2025, 12, 8, 10, 9, 2, HomeLat, HomeLon, Home, "Spain"));
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "ago");
        var poor = HomeLibrary();
        poor.AddRange(Run(2025, 12, 8, 24, 9, 2, HomeLat, HomeLon, Home, "Spain", 3.2));
        Assert.DoesNotContain(MemoryEngine.Compute(poor, Opts()), m => m.Kind == "ago");
    }

    [Fact]
    public void ThisWeekTwoYearsAgoSaysSo()
    {
        var items = HomeLibrary();
        items.AddRange(Run(2024, 12, 9, 24, 9, 2, HomeLat, HomeLon, Home, "Spain", 5.5, 6));
        var ago = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "ago");
        Assert.Equal("Hace 2 años", ago.Title);
        Assert.Equal("Lo que hacías esta semana hace 2 años.", ago.Reason);
        Loc.Current = Loc.English;
        var english = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "ago");
        Assert.Equal("2 years ago", english.Title);
        Assert.Equal("What you were doing this week 2 years ago.", english.Reason);
    }

    // ---------- big days ----------

    private List<MemoryItem> BigDay(int y, int m, int d, int count = 45, string[]? tags = null)
    {
        var list = new List<MemoryItem>();
        for (var i = 0; i < count; i++)
        {
            list.Add(Item(At(y, m, d, 11) + (i * 17 * 60L), HomeLat, HomeLon, Home, "Spain", 5.6, tags: tags));
        }

        return list;
    }

    [Fact]
    public void ADayWithUnusuallyManyPhotosIsABigDay()
    {
        var items = HomeLibrary();
        items.AddRange(BigDay(2025, 6, 14));
        var day = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "day");
        Assert.Equal("Un gran día · 14 de junio de 2025", day.Title);
        // a sentence for a person, never a statistic («unas 35 veces lo normal»)
        Assert.Equal("Un día con muchas más fotos de lo normal.", day.Reason);
        Assert.Null(day.Season);
        Assert.Equal("day:2025-06-14..2025-06-14", day.Key);
        Assert.Equal("familia", day.Theme);
    }

    [Fact]
    public void WeddingLabelsMakeItAWeddingWithTheWeddingTheme()
    {
        var items = HomeLibrary();
        items.AddRange(BigDay(2025, 6, 14));
        MemoryLabeler labeler = ids => ids.ToDictionary(id => id, id => (IReadOnlyList<string>)new[] { "wedding", "group" });
        var day = Assert.Single(MemoryEngine.Compute(items, Opts(labeler: labeler)), m => m.Kind == "day");
        Assert.Equal("Una boda · 14 de junio de 2025", day.Title);
        Assert.Equal("boda", day.Theme);
    }

    [Fact]
    public void PartyLabelsAndTagsGiveTheBirthdayTheme()
    {
        var items = HomeLibrary();
        items.AddRange(BigDay(2025, 6, 14));
        MemoryLabeler party = ids => ids.ToDictionary(id => id, id => (IReadOnlyList<string>)new[] { "party" });
        Assert.Equal("cumpleanos", Assert.Single(MemoryEngine.Compute(items, Opts(labeler: party)), m => m.Kind == "day").Theme);

        var tagged = HomeLibrary();
        tagged.AddRange(BigDay(2025, 6, 14, tags: new[] { "Cumpleaños" }));
        var day = Assert.Single(MemoryEngine.Compute(tagged, Opts()), m => m.Kind == "day");
        Assert.Equal("cumpleanos", day.Theme);
        Assert.StartsWith("Una fiesta", day.Title);
    }

    [Fact]
    public void BusyButNotUnusualDaysAreNotBigDays()
    {
        var items = HomeLibrary();
        items.AddRange(BigDay(2025, 6, 14, 20));
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "day");
    }

    // ---------- people ----------

    private List<MemoryItem> YearWith(long person, int year, int count = 60)
    {
        var list = new List<MemoryItem>();
        for (var i = 0; i < count; i++)
        {
            var t = new DateTimeOffset(new DateTime(year, 1, 5, 17, 0, 0, DateTimeKind.Utc).AddDays(i * 6)).ToUnixTimeSeconds();
            list.Add(Item(t, HomeLat, HomeLon, Home, "Spain", 5.4, faces: 1, people: new[] { person }));
        }

        return list;
    }

    [Fact]
    public void ANamedPersonWithManyPhotosInAYearGetsAYearWithThem()
    {
        var items = HomeLibrary();
        items.AddRange(YearWith(7, 2025));
        var people = new Dictionary<long, string> { [7] = "Ana" };
        var m = Assert.Single(MemoryEngine.Compute(items, Opts(people)), m => m.Kind == "person");
        Assert.Equal("Un año con Ana · 2025", m.Title);
        Assert.Equal("Tus fotos con Ana a lo largo de 2025.", m.Reason);
        Assert.Equal("person:7:2025-01-01..2025-12-31", m.Key);
        Assert.Equal("familia", m.Theme);
        Loc.Current = Loc.English;
        Assert.Equal("A year with Ana · 2025", Assert.Single(MemoryEngine.Compute(items, Opts(people)), m => m.Kind == "person").Title);
    }

    [Fact]
    public void APersonWithoutAGoodSpreadOrANameGetsNothing()
    {
        var items = HomeLibrary();
        var cluster = new List<MemoryItem>();
        for (var i = 0; i < 60; i++)
        {
            cluster.Add(Item(At(2025, 3, 1) + (i * 3600L), HomeLat, HomeLon, Home, "Spain", 5.4, faces: 1, people: new[] { 9L }));
        }

        items.AddRange(cluster);
        items.AddRange(YearWith(7, 2025));
        var named = new Dictionary<long, string> { [9] = "Luis" };
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts(named)), m => m.Kind == "person");
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "person");
    }

    // ---------- seasons ----------

    private List<MemoryItem> Summer(int year, int count = 50)
    {
        var list = new List<MemoryItem>();
        for (var i = 0; i < count; i++)
        {
            var t = new DateTimeOffset(new DateTime(year, 6, 2, 16, 0, 0, DateTimeKind.Utc).AddDays(i * 1.7)).ToUnixTimeSeconds();
            list.Add(Item(t, HomeLat, HomeLon, Home, "Spain", 5.4));
        }

        return list;
    }

    [Fact]
    public void AFinishedSeasonWithAGoodSpreadIsOffered()
    {
        var items = HomeLibrary();
        items.AddRange(Summer(2025));
        var summer = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "season" && m.From.Year == 2025 && m.From.Month == 6);
        Assert.Equal("El verano de 2025", summer.Title);
        Assert.Equal("Tus fotos de junio a agosto.", summer.Reason);
        Assert.Equal("summer", summer.Season);
        Assert.Equal("season:2025-06-01..2025-08-31", summer.Key);
        Loc.Current = Loc.English;
        var english = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "season" && m.From.Year == 2025 && m.From.Month == 6);
        Assert.Equal("Summer 2025", english.Title);
        Assert.Equal("Your photos from June to August.", english.Reason);
    }

    [Fact]
    public void ASeasonJustStartedIsNotOfferedYet()
    {
        var items = HomeLibrary();
        items.AddRange(Summer(2025));
        var july = MemoryEngine.Compute(items, Opts(now: new DateTime(2025, 7, 15)));
        Assert.DoesNotContain(july, m => m.Kind == "season" && m.From.Month == 6 && m.From.Year == 2025);
    }

    [Fact]
    public void AllPhotosOfOneWeekOfASeasonAreNotASeason()
    {
        var items = new List<MemoryItem>();
        for (var i = 0; i < 60; i++)
        {
            items.Add(Item(At(2025, 7, 1, 8) + (i * 7200L), HomeLat, HomeLon, Home, "Spain"));
        }

        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts()), m => m.Kind == "season" && m.From.Year == 2025 && m.From.Month == 6);
    }

    [Fact]
    public void WinterIsNamedForBothYearsAndTheSouthernHemisphereTurnsTheSeasonsRound()
    {
        var items = new List<MemoryItem>();
        for (var i = 0; i < 60; i++)
        {
            var t = new DateTimeOffset(new DateTime(2024, 12, 3, 16, 0, 0, DateTimeKind.Utc).AddDays(i * 1.4)).ToUnixTimeSeconds();
            items.Add(Item(t, HomeLat, HomeLon, Home, "Spain", 5.4));
        }

        var winter = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "season");
        Assert.Equal("El invierno de 2024-25", winter.Title);
        Assert.Equal("Tus fotos de diciembre a febrero.", winter.Reason);
        Assert.Equal("winter", winter.Season);

        var south = new List<MemoryItem>();
        for (var i = 0; i < 60; i++)
        {
            var t = new DateTimeOffset(new DateTime(2024, 12, 3, 16, 0, 0, DateTimeKind.Utc).AddDays(i * 1.4)).ToUnixTimeSeconds();
            south.Add(Item(t, -34.6, -58.4, "Buenos Aires, Buenos Aires, Argentina", "Argentina", 5.4));
        }

        var southern = Assert.Single(MemoryEngine.Compute(south, Opts()), m => m.Kind == "season");
        Assert.Equal("El verano de 2024", southern.Title);
        Assert.Equal("summer", southern.Season);
    }

    // ---------- ranking, keys, the row ----------

    [Fact]
    public void BetterTripsComeFirst()
    {
        var items = HomeLibrary();
        items.AddRange(Run(2025, 4, 1, 60, 9, 2, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 6.6, 10));
        items.AddRange(Run(2025, 9, 1, 14, 9, 1, 41.9, 12.5, "Rome, Lazio, Italy", "Italy", 4.9, 7));
        var trips = MemoryEngine.Compute(items, Opts()).Where(m => m.Kind == "trip").ToList();
        Assert.Equal(2, trips.Count);
        Assert.StartsWith("Viaje a Lisboa", trips[0].Title);
        Assert.True(trips[0].Score > trips[1].Score);
        var all = MemoryEngine.Compute(items, Opts());
        Assert.Equal(all.OrderByDescending(m => m.Score).Select(m => m.Key), all.Select(m => m.Key));
    }

    [Fact]
    public void ARowHasAtMostEightSuggestionsAndNotOnlyOneKind()
    {
        var items = HomeLibrary();
        for (var k = 0; k < 12; k++)
        {
            items.AddRange(Run(2025, 1 + (k % 12), 3, 20, 9, 2, 38.72 + k, -9.14, $"Place{k}, Region, Portugal", "Portugal", 5.5 + (k * 0.05), 5));
        }

        items.AddRange(BigDay(2024, 6, 14));
        var result = MemoryEngine.Compute(items, Opts());
        Assert.Equal(8, result.Count);
        Assert.Contains(result, m => m.Kind == "day");
        Assert.Equal(result.Count, result.Select(m => m.Key).Distinct().Count());
    }

    [Fact]
    public void TheSameLibraryAlwaysGivesTheSameKeysWhateverTheOrder()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        items.AddRange(BigDay(2025, 6, 14));
        items.AddRange(Summer(2025));
        var a = MemoryEngine.Compute(items, Opts()).Select(m => m.Key).ToList();
        var b = MemoryEngine.Compute(Enumerable.Reverse(items).ToList(), Opts()).Select(m => m.Key).ToList();
        Assert.Equal(a, b);
        Assert.NotEmpty(a);
    }

    [Fact]
    public void ACoverAndThreeOrFourThumbnailsSpreadOverTheTime()
    {
        var items = HomeLibrary();
        var trip = LisbonTrip();
        var best = trip[17];
        trip[17] = best with { Aesthetic = 7.4 };
        items.AddRange(trip);
        var memory = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        Assert.Equal(best.Id, memory.Cover.Id);
        Assert.InRange(memory.Thumbs.Count, 3, 4);
        Assert.Equal(memory.Cover.Id, memory.Thumbs[0].Id);
        Assert.Equal(memory.Thumbs.Count, memory.Thumbs.Select(t => t.Id).Distinct().Count());
        Assert.True(memory.Thumbs.All(t => memory.ItemIds.Contains(t.Id)));
    }

    [Fact]
    public void TheTwoSuggestionsOfTheSamePhotosAreOnlyOne()
    {
        // one big day that is the whole trip
        var items = HomeLibrary();
        items.AddRange(Run(2025, 5, 10, 45, 8, 1, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal", 5.6, 45));
        var result = MemoryEngine.Compute(items, Opts());
        Assert.Single(result, m => m.Kind == "trip" || m.Kind == "day");
    }

    [Fact]
    public void AnEmptyLibraryProposesNothing()
    {
        Assert.Empty(MemoryEngine.Compute(Array.Empty<MemoryItem>(), Opts()));
        Assert.Empty(MemoryEngine.Compute(HomeLibrary().Take(3).ToList(), Opts()));
    }

    [Fact]
    public void AFilmFromABigSuggestionStartsWithTheBestFourHundred()
    {
        var items = new List<MemoryItem>();
        for (var i = 0; i < 900; i++)
        {
            items.Add(Item(At(2025, 6, 2, 9) + (i * 6300L), HomeLat, HomeLon, Home, "Spain", 4.0 + (i % 40 * 0.1)));
        }

        var season = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "season");
        Assert.Equal(900, season.Photos);
        Assert.Equal(MemoryEngine.MaxFilmItems, season.ItemIds.Count);
        Assert.Equal(season.ItemIds.OrderBy(id => id), season.ItemIds);
    }

    // ---------- «No me interesa» ----------

    [Fact]
    public void AHiddenSuggestionStaysHiddenEvenWhenARescanMovesItsEdges()
    {
        var items = HomeLibrary();
        items.AddRange(LisbonTrip());
        var trip = Assert.Single(MemoryEngine.Compute(items, Opts()), m => m.Kind == "trip");
        var dismissal = new MemoryDismissal(trip.Key, trip.Kind, trip.Subject, trip.From, trip.To);
        Assert.DoesNotContain(MemoryEngine.Compute(items, Opts(dismissed: new[] { dismissal })), m => m.Kind == "trip");

        // another day of photos is added at the end of the trip: the key changes, the memory is the same
        var longer = HomeLibrary();
        longer.AddRange(LisbonTrip(count: 36));
        var again = MemoryEngine.Compute(longer, Opts());
        Assert.Contains(again, m => m.Kind == "trip");
        Assert.DoesNotContain(MemoryEngine.Compute(longer, Opts(dismissed: new[] { dismissal })), m => m.Kind == "trip");
    }

    [Fact]
    public void HidingOneSuggestionLetsTheNextOneIn()
    {
        var items = HomeLibrary();
        for (var k = 0; k < 10; k++)
        {
            items.AddRange(Run(2025, 1 + k, 3, 20, 9, 2, 38.72 + k, -9.14, $"Place{k}, Region, Portugal", "Portugal", 5.5, 5));
        }

        var first = MemoryEngine.Compute(items, Opts());
        Assert.Equal(8, first.Count);
        var hidden = first[0];
        var next = MemoryEngine.Compute(items, Opts(dismissed: new[] { new MemoryDismissal(hidden.Key, hidden.Kind, hidden.Subject, hidden.From, hidden.To) }));
        Assert.Equal(8, next.Count);
        Assert.DoesNotContain(next, m => m.Key == hidden.Key);
    }

    [Fact]
    public void DismissalsAreKeptInTheLibraryFileAndSurviveARescan()
    {
        var folder = Path.Combine(_dir, "photos");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(folder, $"p{i}.jpg");
            File.WriteAllBytes(path, new byte[] { 1, 2, (byte)i });
            File.SetLastWriteTimeUtc(path, new DateTime(2025, 5, 10 + i, 12, 0, 0, DateTimeKind.Utc));
        }

        var file = Path.Combine(_dir, "library.db");
        using (var store = new LibraryStore(file))
        {
            var id = store.AddFolder(folder);
            store.ScanFolder(id);
            store.DismissMemory(new MemoryDismissal("trip:2025-05-10..2025-05-14", "trip", null, new DateOnly(2025, 5, 10), new DateOnly(2025, 5, 14)));
            store.DismissMemory(new MemoryDismissal("trip:2025-05-10..2025-05-14", "trip", null, new DateOnly(2025, 5, 10), new DateOnly(2025, 5, 14)));
            store.ScanFolder(id);
            File.WriteAllBytes(Path.Combine(folder, "p9.jpg"), new byte[] { 9 });
            store.ScanFolder(id);
            var kept = Assert.Single(store.DismissedMemories());
            Assert.Equal(new DateOnly(2025, 5, 14), kept.To);
        }

        using var reopened = new LibraryStore(file);
        Assert.Single(reopened.DismissedMemories());
        Assert.Equal(1, reopened.ClearDismissedMemories());
        Assert.Empty(reopened.DismissedMemories());
    }

    // ---------- the library file ----------

    [Fact]
    public void TheStoreGivesTheItemsPeopleAndAestheticScoresTheEngineNeeds()
    {
        var folder = Path.Combine(_dir, "photos");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 3; i++)
        {
            File.WriteAllBytes(Path.Combine(folder, $"p{i}.jpg"), new byte[] { 1, 2, (byte)i });
        }

        using var store = new LibraryStore(Path.Combine(_dir, "library.db"));
        store.ScanFolder(store.AddFolder(folder));
        Assert.DoesNotContain(store.MemoryItems(), i => i.Aesthetic is not null);
        var pending = store.PendingMetadata(10);
        store.SetMetadata(pending.Select((p, n) => new LibraryStore.Metadata(p.Id, At(2025, 5, 10 + n), "exif", 100, 80, 0, 38.72, -9.14, "Lisbon, Lisbon, Portugal", "Portugal")));
        var before = store.Revision();
        store.SetAnalysis(pending[0].Id, "hash0", null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, new float[] { 1, 0 }) });
        var face = store.UnassignedFaces().Single();
        var person = store.AssignFaces(null, new[] { face.Id }, new float[] { 1, 0 }, 1);
        store.NamePerson(person, "Ana");
        store.ChangeTags(new[] { pending[0].Id }, new[] { "boda" }, Array.Empty<string>());
        store.SetAnalysis(pending[2].Id, "hash2", null, Array.Empty<FaceInput>());
        store.SetAesthetics(new[] { (pending[0].Id, 6.1), (pending[1].Id, double.NaN) });
        Assert.NotEqual(before, store.Revision());

        var items = store.MemoryItems();
        Assert.Equal(3, items.Count);
        var first = items.Single(i => i.Id == pending[0].Id);
        Assert.Equal(6.1, first.Aesthetic);
        Assert.Equal(1, first.Faces);
        Assert.Single(first.People);
        Assert.Contains("boda", first.Tags);
        Assert.Equal("Lisbon, Lisbon, Portugal", first.Place);
        Assert.Equal(At(2025, 5, 10), first.TakenAt);
        Assert.Equal("Ana", Assert.Single(store.NamedPeople()).Value);
        // «no score» is stored as 0 so the photo is not asked for again
        Assert.Equal(0, items.Single(i => i.Id == pending[1].Id).Aesthetic);
        Assert.Equal(pending[2].Id, Assert.Single(store.PendingAesthetics(10)).Id);
    }

    [Fact]
    public void AnEmptyLibraryFileHasNoItems()
    {
        using var store = new LibraryStore(Path.Combine(_dir, "empty.db"));
        Assert.Empty(store.MemoryItems());
        Assert.Empty(store.NamedPeople());
        Assert.Empty(MemoryEngine.Compute(store.MemoryItems(), Opts()));
    }

    [Fact]
    public void AnOldLibraryFileGainsTheNewColumnAndTable()
    {
        var file = Path.Combine(_dir, "old.db");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE folders(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, added_at INTEGER NOT NULL, scanned_at INTEGER);
                CREATE TABLE items(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, folder_id INTEGER REFERENCES folders(id) ON DELETE CASCADE,
                  kind TEXT NOT NULL, size INTEGER NOT NULL, mtime INTEGER NOT NULL, added_at INTEGER NOT NULL,
                  taken_at INTEGER, taken_source TEXT, width INTEGER NOT NULL DEFAULT 0, height INTEGER NOT NULL DEFAULT 0, duration REAL NOT NULL DEFAULT 0,
                  lat REAL, lon REAL, place TEXT, place_norm TEXT, country TEXT,
                  rating INTEGER NOT NULL DEFAULT 0, hash TEXT, meta INTEGER NOT NULL DEFAULT 0, ai INTEGER NOT NULL DEFAULT 0,
                  embedding BLOB, missing INTEGER NOT NULL DEFAULT 0, description TEXT, takeout INTEGER NOT NULL DEFAULT 0, motion INTEGER NOT NULL DEFAULT 0);
                INSERT INTO items(path, kind, size, mtime, added_at, taken_at) VALUES('/a.jpg', 'photo', 1, 1, 1, 1700000000);
                PRAGMA user_version = 3;
                """;
            cmd.ExecuteNonQuery();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var store = new LibraryStore(file);
        var item = Assert.Single(store.MemoryItems());
        Assert.Null(item.Aesthetic);
        store.DismissMemory(new MemoryDismissal("day:2025-06-14..2025-06-14", "day", null, new DateOnly(2025, 6, 14), new DateOnly(2025, 6, 14)));
        Assert.Single(store.DismissedMemories());
    }
}
