using Muninn.Core.Directing;

namespace Muninn.Core.Tests;

public class PlaceFormatTests
{
    [Theory]
    [InlineData("Oviedo", "Asturias", "ES", "ES", "Oviedo (Asturias)")]
    [InlineData("Barcelona", "Catalonia", "ES", "ES", "Barcelona (Cataluña)")]
    [InlineData("Madrid", "Madrid", "ES", "ES", "Madrid")]
    [InlineData("Lyon", "Auvergne-Rhône-Alpes", "FR", "ES", "Lyon (Auvernia-Ródano-Alpes), Francia")]
    [InlineData("Maracaibo", "Zulia", "VE", "ES", "Maracaibo (Zulia), Venezuela")]
    [InlineData("Gijón", null, "ES", "ES", "Gijón")]
    [InlineData("Gijón", "Asturias", "ES", null, "Gijón (Asturias)")]
    public void PlacesAreWrittenForAPerson(string name, string? region, string country, string? usual, string expected)
    {
        Assert.Equal(expected, PlaceFormat.Display(name, region, country, usual));
    }

    [Fact]
    public void TheUsualCountryIsTheMostFrequentOne()
    {
        Assert.Equal("ES", PlaceFormat.UsualCountry(new string?[] { "ES", "fr", "ES", null, "" }));
        Assert.Null(PlaceFormat.UsualCountry(new string?[] { null }));
    }
}
