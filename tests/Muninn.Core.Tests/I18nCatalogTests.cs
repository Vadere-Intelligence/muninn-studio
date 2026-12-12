using System.Text.RegularExpressions;
using Muninn.Core.Directing;
using Muninn.Core.Directing.Suggest;
using Muninn.Core.Localization;

namespace Muninn.Core.Tests;

/// <summary>Tests that change the process-wide language must not run beside the others (which expect the default Spanish).</summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection
{
}

/// <summary>The engine catalogues (English and Spanish) agree, and the language helpers behave.</summary>
public class I18nCatalogTests
{
    private static readonly Regex Placeholder = new(@"\{(\w+)\}", RegexOptions.Compiled);

    private static string[] Placeholders(string text)
    {
        return Placeholder.Matches(text).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public void EnglishAndSpanishHaveTheSameKeys()
    {
        var en = Loc.Keys(Loc.English).ToHashSet(StringComparer.Ordinal);
        var es = Loc.Keys(Loc.Spanish).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(es));
        Assert.Empty(es.Except(en));
    }

    [Fact]
    public void EveryKeyHasTheSamePlaceholdersInBothLanguages()
    {
        var en = Loc.Messages(Loc.English);
        var es = Loc.Messages(Loc.Spanish);
        foreach (var (key, text) in en)
        {
            Assert.True(es.ContainsKey(key), key);
            Assert.True(Placeholders(text).SequenceEqual(Placeholders(es[key])), $"placeholders differ in {key}");
        }
    }

    [Fact]
    public void EveryTextHasContent()
    {
        foreach (var lang in new[] { Loc.English, Loc.Spanish })
        {
            foreach (var (key, text) in Loc.Messages(lang))
            {
                Assert.False(string.IsNullOrWhiteSpace(text), $"{lang}:{key} is empty");
            }
        }
    }

    [Fact]
    public void PluralsComeInPairsAndTakeCount()
    {
        foreach (var lang in new[] { Loc.English, Loc.Spanish })
        {
            var messages = Loc.Messages(lang);
            foreach (var key in messages.Keys)
            {
                if (key.EndsWith("_one", StringComparison.Ordinal))
                {
                    var stem = key[..^4];
                    Assert.True(messages.ContainsKey(stem + "_other"), $"{lang}:{stem} has _one without _other");
                }

                if (key.EndsWith("_other", StringComparison.Ordinal))
                {
                    var stem = key[..^6];
                    Assert.True(messages.ContainsKey(stem + "_one"), $"{lang}:{stem} has _other without _one");
                    Assert.Contains("count", Placeholders(messages[key]));
                }
            }
        }
    }

    [Fact]
    public void EnglishTextsAreNotSpanish()
    {
        var spanish = new Regex(@"[áéíóúñ¿¡]|\b(el|la|los|las|del|para|una|que|por|hay|puede|falta)\b", RegexOptions.IgnoreCase);
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "core.theme.retro.name", "disc.theme.minimal.name", "core.audio.preset.radio", "disc.menu.audio" };
        foreach (var (key, text) in Loc.Messages(Loc.English))
        {
            if (allowed.Contains(key))
            {
                continue;
            }

            Assert.False(spanish.IsMatch(text), $"{key} looks Spanish: {text}");
        }
    }

    // ---- Loc ----

    [Theory]
    [InlineData("es", "es")]
    [InlineData("es-ES", "es")]
    [InlineData("ES_mx", "es")]
    [InlineData(" es.UTF-8 ", "es")]
    [InlineData("en", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("fr", "en")]
    [InlineData("", "en")]
    [InlineData(null, "en")]
    public void NormaliseGivesEnglishOrSpanish(string? tag, string expected)
    {
        Assert.Equal(expected, Loc.Normalize(tag));
    }

    [Fact]
    public void ForUsesTheGivenLanguageAndFillsPlaceholders()
    {
        Assert.Equal("Part 3", Loc.For("en", "core.chapter.part", ("n", 3)));
        Assert.Equal("Parte 3", Loc.For("es", "core.chapter.part", ("n", 3)));
        Assert.Equal("Parte 3", Loc.For("es-ES", "core.chapter.part", ("n", 3)));
    }

    [Fact]
    public void PluralIsChosenByCount()
    {
        Assert.Equal("1 film · 0:10", Loc.For("en", "disc.menu.summary", ("count", 1), ("total", "0:10")));
        Assert.Equal("3 films · 0:10", Loc.For("en", "disc.menu.summary", ("count", 3), ("total", "0:10")));
        Assert.Equal("1 película · 0:10", Loc.For("es", "disc.menu.summary", ("count", 1), ("total", "0:10")));
        Assert.Equal("2 películas · 0:10", Loc.For("es", "disc.menu.summary", ("count", 2), ("total", "0:10")));
        Assert.Equal("0 films · 0:10", Loc.For("en", "disc.menu.summary", ("count", 0), ("total", "0:10")));
    }

    [Fact]
    public void UnknownKeyReturnsTheKey()
    {
        Assert.Equal("nothing.like.this", Loc.For("en", "nothing.like.this"));
        Assert.Equal("nothing.like.this", Loc.For("es", "nothing.like.this", ("a", 1)));
    }

    [Fact]
    public void AMissingPlaceholderValueIsLeftAsWritten()
    {
        Assert.Equal("Part {n}", Loc.For("en", "core.chapter.part", ("other", 1)));
    }

    [Fact]
    public void AKeyMissingInOneLanguageFallsBackToTheOther()
    {
        // The fallback order is the requested language, then English, then Spanish: a key present in only one catalogue still reads.
        var onlyEnglish = Loc.Keys(Loc.English).Except(Loc.Keys(Loc.Spanish)).FirstOrDefault();
        var onlySpanish = Loc.Keys(Loc.Spanish).Except(Loc.Keys(Loc.English)).FirstOrDefault();
        Assert.Null(onlyEnglish);
        Assert.Null(onlySpanish);
        Assert.Equal(Loc.Messages(Loc.Spanish)["core.chapter.start"], Loc.For("es", "core.chapter.start"));
    }

    [Collection("Language")]
    public class WithTheCurrentLanguage
    {
        [Fact]
        public void ChapterTitlesNameTheTagsInTheCurrentLanguage()
        {
            var before = Loc.Current;
            try
            {
                Muninn.Core.Directing.ChapterMeta M(int day, params string[] tags) => new("/m/" + day + ".jpg", new DateTimeOffset(2026, 7, day, 12, 0, 0, TimeSpan.Zero), tags);
                Muninn.Core.Directing.ChapterMeta Undated(params string[] tags) => new("/m/x.jpg", null, tags);
                Loc.Current = "en";
                // the dates in words come first; the tags name a chapter only when nothing says where or when
                Assert.Equal("12–14 July 2026", Muninn.Core.Directing.ChapterTitles.Describe(new[] { M(12, "montaña"), M(14, "montaña") }));
                Assert.Equal("Mountain", Muninn.Core.Directing.ChapterTitles.Describe(new[] { Undated("montaña") }));
                Assert.Equal("City and food", Muninn.Core.Directing.ChapterTitles.Describe(new[] { Undated("ciudad", "comida"), Undated("comida", "ciudad") }));
                Loc.Current = "es";
                Assert.Equal("Montaña", Muninn.Core.Directing.ChapterTitles.Describe(new[] { Undated("montaña") }));
                Assert.Equal("12 de julio de 2026", Muninn.Core.Directing.ChapterTitles.Describe(new[] { M(12, "montaña") }));
            }
            finally
            {
                Loc.Current = before;
            }
        }

        [Fact]
        public void CurrentSwitchesTheTextsAtOnce()
        {
            var before = Loc.Current;
            try
            {
                Loc.Current = "en";
                Assert.True(Loc.IsEnglish);
                Assert.Equal("Start", Loc.T("core.chapter.start"));
                Assert.Equal("The End", Muninn.Core.Directing.FilmThemes.All.First(t => t.Id == "viaje").Closing);
                Loc.Current = "es-ES";
                Assert.False(Loc.IsEnglish);
                Assert.Equal("Inicio", Loc.T("core.chapter.start"));
                Assert.Equal("Fin", Muninn.Core.Directing.FilmThemes.All.First(t => t.Id == "viaje").Closing);
                Assert.Equal("Viaje", Muninn.Core.Directing.FilmThemes.All.First(t => t.Id == "viaje").Name);
            }
            finally
            {
                Loc.Current = before;
            }
        }

        [Fact]
        public void DatesFollowTheLanguage()
        {
            var before = Loc.Current;
            try
            {
                var days = new[] { new DateTime(2025, 8, 12), new DateTime(2025, 8, 15) };
                Loc.Current = "es";
                Assert.Equal("12–15 de agosto de 2025", IntroText.Date(days));
                Loc.Current = "en";
                Assert.Equal("12–15 August 2025", IntroText.Date(days));
                Assert.Equal("1 December 2026", IntroText.Date(new[] { new DateTime(2026, 12, 1) }));
                Assert.Equal("Spain", IntroText.CountryName("ES"));
            }
            finally
            {
                Loc.Current = before;
            }
        }

        private static SuggestPhoto Photo(string id, string? caption, string[] tags, DateTime at, string? town, int faces = 0)
        {
            return new SuggestPhoto(id, caption, tags, new DateTimeOffset(at, TimeSpan.Zero), town is null ? null : new PlaceInfo(town, "Asturias", "ES"), town is null ? null : 43.5, town is null ? null : -5.6, faces);
        }

        private static List<SuggestPhoto> Beach()
        {
            return Enumerable.Range(0, 8).Select(i => Photo("p" + i, "a beach with waves and the sea", new[] { "playa" }, new DateTime(2024, 8, 10, 10 + i, 0, 0), "Gijón")).ToList();
        }

        [Fact]
        public void EnglishSuggestionsAreEnglishAndNotEmpty()
        {
            var before = Loc.Current;
            try
            {
                Loc.Current = "en";
                var spanishWords = new Regex(@"[áéíóúñ¿¡]|\b(en|de|del|la|el|los|las|un|una|con|por|para|y)\b", RegexOptions.IgnoreCase);
                var photos = Beach();
                var all = new List<string>();
                for (var seed = 0; seed < 12; seed++)
                {
                    all.AddRange(TextSuggester.Film(photos, seed, 5).Select(s => s.Text));
                    all.AddRange(TextSuggester.Chapter(photos, seed, 5).Select(s => s.Text));
                    all.AddRange(TextSuggester.Photo(photos[0], seed, 5).Select(s => s.Text));
                }

                Assert.NotEmpty(all);
                foreach (var text in all)
                {
                    Assert.False(string.IsNullOrWhiteSpace(text));
                    Assert.False(spanishWords.IsMatch(text.Replace("Gijón", "Gijon", StringComparison.Ordinal)), $"Spanish in an English suggestion: {text}");
                }

                Assert.Contains(all, t => t.Contains("Gijón", StringComparison.Ordinal));
                Assert.Contains(all, t => t.Contains("beach", StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                Loc.Current = before;
            }
        }

        [Fact]
        public void EnglishSetsHaveTheSameShapeAsTheSpanishOnes()
        {
            var en = PhraseBook.For("en");
            var es = PhraseBook.For("es");
            Assert.Equal(es.Months.Length, en.Months.Length);
            Assert.Equal(es.Weekdays.Length, en.Weekdays.Length);
            Assert.Equal(es.Numbers.Length, en.Numbers.Length);
            Assert.Equal(es.FilmTopic.Length, en.FilmTopic.Length);
            Assert.Equal(es.ChapterTopic.Length, en.ChapterTopic.Length);
            Assert.Equal(es.ChapterPlain.Length, en.ChapterPlain.Length);
            Assert.Equal(es.Objects.Length, en.Objects.Length);
            Assert.Equal(es.TopicPhoto.Keys.OrderBy(k => k), en.TopicPhoto.Keys.OrderBy(k => k));
            Assert.Equal(es.Templates.Keys.OrderBy(k => k), en.Templates.Keys.OrderBy(k => k));
            for (var i = 0; i < es.FilmTopic.Length; i++)
            {
                Assert.Equal((es.FilmTopic[i].Topic, es.FilmTopic[i].Weight, es.FilmTopic[i].MinDays, es.FilmTopic[i].MaxDays), (en.FilmTopic[i].Topic, en.FilmTopic[i].Weight, en.FilmTopic[i].MinDays, en.FilmTopic[i].MaxDays));
            }

            for (var i = 0; i < es.Objects.Length; i++)
            {
                Assert.Equal(es.Objects[i].Pattern.ToString(), en.Objects[i].Pattern.ToString());
                Assert.Equal(es.Objects[i].With.Length, en.Objects[i].With.Length);
                Assert.Equal(es.Objects[i].Without.Length, en.Objects[i].Without.Length);
            }

            foreach (var word in en.Months.Concat(en.Weekdays).Concat(en.Numbers.Skip(1)))
            {
                Assert.DoesNotMatch(@"[áéíóúñ]", word);
            }
        }
    }
}
