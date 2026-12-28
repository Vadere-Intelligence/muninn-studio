using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Search;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Lot 6f: search of photos by content, date, place and person (the model-backed tests run only where the models and sample photos exist).</summary>
public class Lot6fTests
{
    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    [Fact]
    public void Tokenizer_matches_the_reference_ids_of_OpenAI_CLIP()
    {
        if (!ClipTextEncoder.Available)
        {
            return;
        }

        var tokenizer = new ClipTokenizer(ModelLocator.Model("clip_vocab.json"), ModelLocator.Model("clip_merges.txt"));
        // reference ids from open_clip's SimpleTokenizer
        Assert.Equal(new[] { 49406, 320, 1125, 539, 320, 1929, 49407 }, tokenizer.Encode("a photo of a dog"));
        Assert.Equal(new[] { 49406, 320, 1125, 539, 320, 1929, 49407 }, tokenizer.Encode("  A   Photo of a DOG "));
        Assert.Equal(77, tokenizer.Encode(string.Join(' ', Enumerable.Repeat("beach", 200))).Length);
    }

    [Theory]
    [InlineData("10 june 2026", 10, 6, 2026, "")]
    [InlineData("June 10th, 2026", 10, 6, 2026, "")]
    [InlineData("10 de junio de 2026", 10, 6, 2026, "")]
    [InlineData("2026-06-10", 10, 6, 2026, "")]
    [InlineData("perros el 3 de mayo", 3, 5, null, "perros")]
    [InlineData("2 perros en mayo", null, 5, null, "2 perros")]
    [InlineData("june 2026", null, 6, 2026, "")]
    [InlineData("2026", null, null, 2026, "")]
    [InlineData("40 june", null, 6, null, "40")]
    [InlineData("the 10th of june", 10, 6, null, "")]
    [InlineData("junio 10 de 2026", 10, 6, 2026, "")]
    [InlineData("persona 2 el 10 de junio", 10, 6, null, "")]
    [InlineData("junio 2 perros", null, 6, null, "2 perros")]
    [InlineData("2 perros el 10 de junio", 10, 6, null, "2 perros")]
    public void ADayIsUnderstoodBesideItsMonth(string text, int? day, int? month, int? year, string words)
    {
        var q = SpanishQuery.Parse(text, Array.Empty<string>());

        Assert.Equal((day, month, year), (q.Days.Cast<int?>().SingleOrDefault(), q.Months.Cast<int?>().SingleOrDefault(), q.Years.Cast<int?>().SingleOrDefault()));
        Assert.Equal(words, string.Join(' ', q.Words));
    }

    /// <summary>One of them would hide the photos of the others: the month has them all, and the numbers are words again.</summary>
    [Theory]
    [InlineData("del 10 al 11 de junio", "6", "10 11")]
    [InlineData("10 y 11 de junio de 2024", "6", "10 11")]
    [InlineData("10 to 11 june 2024", "6", "10 11")]
    [InlineData("june 10-11", "6", "10 11")]
    [InlineData("10-11 june", "6", "10 11")]
    [InlineData("10, 11 y 12 de junio", "6", "10 11 12")]
    [InlineData("desde el 10 hasta el 12 de junio", "6", "10 12")]
    [InlineData("june 10 to 12", "6", "10 12")]
    [InlineData("june 10 to june 12", "6", "10 12")]
    [InlineData("june 10, 2024 to 12", "6", "10 12")]
    [InlineData("10 de junio al 12", "6", "10 12")]
    [InlineData("10 de junio a 12 de junio", "6", "10 12")]
    [InlineData("june 28 - july 3", "6 7", "28 3")]
    [InlineData("2024-06-10 2024-06-12", "6", "10 12")]
    [InlineData("2024-06-10/12", "6", "10 12")]
    public void SeveralDaysAreTheirWholeMonth(string text, string months, string words)
    {
        var q = SpanishQuery.Parse(text, Array.Empty<string>());

        Assert.Empty(q.Days);
        Assert.Equal(months, string.Join(' ', q.Months));
        Assert.Equal(words, string.Join(' ', q.Words.Where(w => w.All(char.IsDigit))));
    }

    [Fact]
    public void TheSameDayOfTwoYearsIsOneDay()
    {
        var q = SpanishQuery.Parse("10 june 2023 and 10 june 2024", Array.Empty<string>());

        Assert.Equal(new[] { 10 }, q.Days);
        Assert.Equal(new[] { 2023, 2024 }, q.Years);
    }

    [Fact]
    public void Query_words_are_translated_and_filters_are_taken_out()
    {
        var q = SpanishQuery.Parse("Fotos de perros en la playa de Lisboa en agosto 2024", new[] { "Lisboa", "Madrid" });
        Assert.Equal(new[] { "perros", "playa" }, q.Words);
        Assert.Equal(new[] { 2024 }, q.Years);
        Assert.Equal(new[] { 8 }, q.Months);
        Assert.Equal(new[] { "lisboa" }, q.Places);
        Assert.Equal("a photo of dogs beach", SpanishQuery.ToEnglish(q.Words));

        // letter by letter, so it also works where the server runs with invariant globalization (string.Normalize does nothing there)
        Assert.Equal("aeiou n u c", SpanishQuery.Normalize("ÁÉÍÓÚ Ñ ü ç"));
        Assert.Equal("agosto", SpanishQuery.MonthName(8));
        var accents = SpanishQuery.Parse("niños al atardécer", Array.Empty<string>());
        Assert.Equal("a photo of children sunset", SpanishQuery.ToEnglish(accents.Words));

        var person = SpanishQuery.Parse("persona 2 en verano", Array.Empty<string>());
        Assert.Equal(new[] { 2 }, person.People);
        Assert.Equal(new[] { 6, 7, 8 }, person.Months);
        Assert.Empty(person.Words);
        Assert.Null(SpanishQuery.ToEnglish(person.Words));

        // an unknown word goes through as it is, a plural finds its singular
        Assert.Equal("a photo of hotel flowers", SpanishQuery.ToEnglish(new[] { "hotel", "flores" }));
        Assert.Equal("a photo of cats", SpanishQuery.ToEnglish(new[] { "gatos" }));
    }

    [Fact]
    public void Text_embedding_lands_next_to_the_stored_label_embedding()
    {
        if (!ClipTextEncoder.Available || !ModelLocator.HasModel("clip_tags.json"))
        {
            return;
        }

        using var encoder = new ClipTextEncoder(new OnnxRuntimeFactory(ComputeMode.Cpu));
        var tags = new TagClassifier();
        var beach = tags.Tags.First(t => t.Id == "beach");
        var v = encoder.Encode("a photo of a beach with sand and sea.");
        double cos = 0;
        for (var i = 0; i < v.Length; i++)
        {
            cos += v[i] * beach.Embedding[i];
        }

        // the stored vector averages three prompt templates, so it is close but not identical; the same model gives 1.0 on a single template
        Assert.True(cos > 0.93, $"cosine with the stored 'beach' label was {cos:0.000}");
        var other = encoder.Encode("a photo of a pizza");
        double cosOther = 0;
        for (var i = 0; i < other.Length; i++)
        {
            cosOther += other[i] * beach.Embedding[i];
        }

        Assert.True(cosOther < cos - 0.2);
    }

    [Fact]
    public void Search_finds_photos_by_what_they_show_in_Spanish()
    {
        var photos = Path.Combine(MediaRoot, "photos");
        var wanted = new[]
        {
            "Sunset_at_Bang_Tao_beach_-_01.jpg", "Sunset_on_the_Aresquiers_beach.jpg", "Pizza_12.jpg", "Mountains_in_snow_Mountain_lake_Chola_Valley_Nepal_Himalayas.jpg",
            "New_York_Midtown_Skyline_at_night_-_Jan_2006_edit1.jpg", "Birthday_cake_-_August_2022_-_Sarah_Stierch.jpg", "Autumn_in_Delamere_Forest_-_geograph.org.uk_-_4719005.jpg",
            "Tram_on_Princes_Street_-_geograph.org.uk_-_6080981.jpg", "Smiling_woman_pink_shirt.jpg", "Mesquite_Sand_Dunes_in_Death_Valley.jpg",
        };
        if (!ClipTextEncoder.Available || !ModelLocator.HasModel("clip_vit_l14_image.onnx") || !wanted.All(f => File.Exists(Path.Combine(photos, f))))
        {
            return;
        }

        var work = Path.Combine(Path.GetTempPath(), "muninn-search-" + Guid.NewGuid().ToString("N"));
        var library = Path.Combine(work, "library");
        var cache = Path.Combine(work, "cache");
        Directory.CreateDirectory(library);
        try
        {
            foreach (var f in wanted)
            {
                File.CreateSymbolicLink(Path.Combine(library, f), Path.Combine(photos, f));
            }

            using (var analyzer = new LibraryAnalyzer(new AnalysisOptions { Mode = ComputeMode.Auto, CacheDirectory = cache, SkipVideos = true }))
            {
                analyzer.Analyze(library);
            }

            using var search = new MediaSearch(cache);
            var items = wanted.Select(f => new SearchCandidate(Path.Combine(library, f), null, true, null, null)).ToList();
            string Top(string query)
            {
                var r = search.Search(items, query);
                Assert.True(r.ContentSearch);
                Assert.NotEmpty(r.Hits);
                return Path.GetFileName(r.Hits[0].Source);
            }

            Assert.Contains("beach", Top("playa"));
            Assert.Contains("Sunset", Top("atardecer"));
            Assert.Equal("Pizza_12.jpg", Top("una pizza"));
            Assert.Contains("Mountains", Top("montañas con nieve"));
            Assert.Contains("Skyline", Top("ciudad de noche"));

            // an unrelated word does not fill the list with everything
            var nothing = search.Search(items, "elefante en la sabana");
            Assert.True(nothing.Hits.Count < items.Count);
        }
        finally
        {
            TestFiles.DeleteDirectory(work);
        }
    }
}
