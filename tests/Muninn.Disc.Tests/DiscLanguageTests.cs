using Muninn.Core.Localization;
using Xunit;

namespace Muninn.Disc.Tests;

[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection
{
}

/// <summary>The sound tracks of a disc carry the language the app is used in, not always Spanish (review 02, M-7).</summary>
[Collection("Language")]
public sealed class DiscLanguageTests : IDisposable
{
    private readonly string _previous = Loc.Current;

    public void Dispose()
    {
        Loc.Current = _previous;
    }

    [Theory]
    [InlineData("en", "eng", "en")]
    [InlineData("es", "spa", "es")]
    public void TheTracksAreLabelledInTheLanguageOfTheApp(string locale, string iso3, string iso2)
    {
        Loc.Current = locale;
        Assert.Equal(iso3, DiscAudioTrack.DefaultLanguage);
        var films = new[] { Lot5Fixtures.Film("film1", "A", 2, duration: 60) };
        Assert.Contains($"lang={iso3}", AvchdBuilder.Meta(films, 25, AvchdBuilder.ChapterTimes(films)), StringComparison.Ordinal);
        Assert.Equal(iso2, DiscAudioTrack.DefaultLanguage2);
    }

    [Fact]
    public void TheNamesOfTheMediaAreInNoLanguage()
    {
        Assert.All(Enum.GetValues<DiscFormat>().SelectMany(DiscSizing.MediaFor), m => Assert.Matches("^(BD|DVD)-[0-9]+$", m.Name));
    }
}
