using Muninn.Core.Directing;
using Muninn.Core.Directing.Suggest;
using Xunit;

namespace Muninn.Core.Tests;

public class SuggestTests
{
    private static DateTimeOffset At(int y, int m, int d, int h = 11)
    {
        return new DateTimeOffset(y, m, d, h, 0, 0, TimeSpan.Zero);
    }

    private static SuggestPhoto Photo(string id, DateTimeOffset? at, string? town = "Gijón", string region = "Asturias", string? caption = null, string[]? tags = null, int faces = 0, double lat = 43.53, double lon = -5.66)
    {
        return new SuggestPhoto(id, caption, tags ?? Array.Empty<string>(), at, town is null ? null : new PlaceInfo(town, region, "ES"), town is null ? null : lat, town is null ? null : lon, faces);
    }

    private static List<SuggestPhoto> Summer()
    {
        return Enumerable.Range(0, 6).Select(i => Photo("p" + i, At(2019, 8, 12 + (i / 2)), caption: "A view of a beach at sunset", tags: new[] { "playa", "atardecer" })).ToList();
    }

    [Fact]
    public void SummerAtTheBeachGetsSeasonPlaceAndYear()
    {
        var titles = TextSuggester.Film(Summer()).Select(s => s.Text).ToList();
        Assert.Equal("Verano en Gijón · 2019", titles[0]);
        Assert.Equal(3, titles.Count);
        Assert.Contains(titles, t => t.Contains("playa", StringComparison.Ordinal));
    }

    [Fact]
    public void ChristmasIsRecognisedAcrossTheNewYear()
    {
        var photos = new[] { At(2019, 12, 24), At(2019, 12, 25), At(2020, 1, 1) }.Select((d, i) => Photo("p" + i, d, "Oviedo")).ToList();
        var titles = TextSuggester.Film(photos).Select(s => s.Text).ToList();
        Assert.Contains("Navidad en Oviedo · 2019–2020", titles);
    }

    [Fact]
    public void HolyWeekFollowsEaster()
    {
        Assert.Equal(new DateTime(2023, 4, 9), Signals.EasterSunday(2023));
        Assert.Equal("Semana Santa", Signals.HolidayOf(new DateTime(2023, 4, 5), new DateTime(2023, 4, 9)));
        Assert.Null(Signals.HolidayOf(new DateTime(2023, 5, 5), new DateTime(2023, 5, 9)));
    }

    [Fact]
    public void SeasonsFlipInTheSouthernHemisphere()
    {
        Assert.Equal("verano", Signals.SeasonOf(new DateTime(2020, 1, 15), true));
        Assert.Equal("invierno", Signals.SeasonOf(new DateTime(2020, 1, 15), false));
        Assert.Equal("primavera", Signals.SeasonOf(new DateTime(2020, 3, 21), false));
        Assert.Equal("otoño", Signals.SeasonOf(new DateTime(2020, 9, 23), false));
    }

    [Fact]
    public void AWeekendAwayIsNamedAsOne()
    {
        var photos = new[] { At(2021, 5, 15), At(2021, 5, 16) }.Select((d, i) => Photo("p" + i, d, "Madrid", "Community of Madrid")).ToList();
        Assert.Equal("Fin de semana en Madrid", TextSuggester.Film(photos)[0].Text);
    }

    [Fact]
    public void ARouteKeepsItsShape()
    {
        var photos = new List<SuggestPhoto>
        {
            Photo("a", At(2019, 7, 1), "Aveiro", "Aveiro", lat: 40.64, lon: -8.65),
            Photo("b", At(2019, 7, 4), "Sonoma", "California", lat: 38.29, lon: -122.46),
        };
        var titles = TextSuggester.Film(photos).Select(s => s.Text).ToList();
        Assert.Contains("De Aveiro a Sonoma", titles);
        Assert.Contains(titles, t => t.StartsWith("De Aveiro a Sonoma", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutDatesOrPlacesThereAreNoClaims()
    {
        Assert.Empty(TextSuggester.Film(new[] { Photo("a", null, null) }));
        Assert.Empty(TextSuggester.Film(Array.Empty<SuggestPhoto>()));
    }

    [Fact]
    public void SameSeedSameAnswerAndOtherSeedsVary()
    {
        var a = TextSuggester.Film(Summer(), 3).Select(s => s.Text).ToList();
        var b = TextSuggester.Film(Summer(), 3).Select(s => s.Text).ToList();
        Assert.Equal(a, b);
        var seen = new HashSet<string>(Enumerable.Range(0, 8).SelectMany(seed => TextSuggester.Film(Summer(), seed).Select(s => s.Text)));
        Assert.True(seen.Count >= 5, string.Join(" | ", seen));
    }

    [Fact]
    public void ExcludedTextsAreNeverOfferedAgain()
    {
        var first = TextSuggester.Film(Summer()).Select(s => s.Text).ToList();
        var next = TextSuggester.Film(Summer(), 0, 3, first).Select(s => s.Text).ToList();
        Assert.Empty(next.Intersect(first, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void NothingSuggestedContainsABannedWord()
    {
        var sets = new List<List<SuggestPhoto>>
        {
            Summer(),
            new[] { At(2019, 12, 24), At(2019, 12, 26) }.Select((d, i) => Photo("p" + i, d, "Oviedo", caption: "A person cutting a cake", tags: new[] { "fiesta", "familia" }, faces: 4)).ToList(),
            new[] { At(2022, 2, 5) }.Select((d, i) => Photo("s" + i, d, "Sierra Nevada", caption: "A group of people on a snow covered mountain", tags: new[] { "nieve", "montaña" })).ToList(),
        };
        foreach (var set in sets)
        {
            for (var seed = 0; seed < 12; seed++)
            {
                foreach (var s in TextSuggester.Film(set, seed, 8).Concat(TextSuggester.Chapter(set, seed, 8)).Concat(TextSuggester.Photo(set[0], seed, 8)))
                {
                    Assert.False(BannedWords.Contains(s.Text), s.Text);
                }
            }
        }
    }

    [Theory]
    [InlineData("Un día inolvidable")]
    [InlineData("Momentos únicos en Gijón")]
    [InlineData("Mágico verano")]
    [InlineData("Una experiencia especial")]
    public void TheBannedListCatchesTheClichés(string text)
    {
        Assert.True(BannedWords.Contains(text));
    }

    [Fact]
    public void PlainTitlesAreNotBanned()
    {
        Assert.False(BannedWords.Contains("Verano en Asturias · 2019"));
        Assert.False(BannedWords.Contains("Carretera y manta"));
    }

    [Fact]
    public void ChaptersDoNotRepeatTheSameName()
    {
        var days = Enumerable.Range(0, 4).Select(d => (IReadOnlyList<SuggestPhoto>)new List<SuggestPhoto> { Photo("d" + d, At(2021, 5, 14 + d, 15), "Madrid", caption: "A city street with tall buildings", tags: new[] { "ciudad" }) }).ToList();
        var lists = TextSuggester.Chapters(days);
        var firsts = lists.Select(l => l[0].Text).ToList();
        Assert.Equal(firsts.Count, firsts.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void AChapterOfOneDayUsesTheWeekdayAndTheDayPart()
    {
        var photos = new List<SuggestPhoto> { Photo("a", At(2021, 5, 15, 17), "Madrid"), Photo("b", At(2021, 5, 15, 18), "Madrid") };
        var titles = TextSuggester.Chapter(photos, 0, 5).Select(s => s.Text).ToList();
        Assert.Contains("Tarde de sábado en Madrid", titles);
        Assert.Contains("Sábado en Madrid", titles);
    }

    [Fact]
    public void ABeachChapterAtNightIsNotAfternoon()
    {
        var photos = new List<SuggestPhoto> { Photo("a", At(2021, 8, 1, 23), "Gijón", caption: "A beach at night", tags: new[] { "playa" }) };
        var titles = TextSuggester.Chapter(photos, 0, 8).Select(s => s.Text).ToList();
        Assert.DoesNotContain("Tarde de playa en Gijón", titles);
    }

    [Fact]
    public void PhotoCaptionsNameWhatTheDescriptionSays()
    {
        var cake = TextSuggester.Photo(Photo("a", At(2022, 8, 26), "Sonoma", caption: "A person cutting a cake with a knife.")).Select(s => s.Text).ToList();
        Assert.Contains("Hora de la tarta", cake);
        var beer = TextSuggester.Photo(Photo("b", At(2022, 8, 26), "Sevilla", caption: "Two glasses of beer on a table")).Select(s => s.Text).ToList();
        Assert.Contains("Unas cañas en Sevilla", beer);
    }

    [Fact]
    public void AnUnconfirmedGuessFromTagsDoesNotBecomeAWedding()
    {
        var photo = Photo("a", At(2022, 8, 26), "Sevilla", caption: "A table with plates of food", tags: new[] { "boda", "comida" });
        var all = TextSuggester.Photo(photo, 0, 8).Select(s => s.Text).ToList();
        Assert.DoesNotContain(all, t => t.Contains("boda", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ABackgroundMountainDoesNotLeadTheCaption()
    {
        var photo = Photo("a", At(2019, 6, 1), "Cangas", caption: "A field of wildflowers with a mountain in the background.");
        Assert.NotEqual("Montaña en Cangas", TextSuggester.Photo(photo)[0].Text);
    }

    [Fact]
    public void AutoTitleUsesPlacesAndDates()
    {
        var film = new Muninn.Core.Model.Film { Id = "f", Name = "x" };
        Assert.Null(AutoTitle.ForFilm(film));
    }
}
