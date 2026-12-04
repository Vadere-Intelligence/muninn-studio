using Muninn.Analysis.Contract;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Places;
using Xunit;

namespace Muninn.Analysis.Tests;

public class ReverseGeocoderTests
{
    // geonameid, name, ascii, alternates, lat, lon, class, code, country, cc2, admin1, admin2, admin3, admin4, population
    private static string Line(string name, double lat, double lon, string code, string country, string admin1, int population)
    {
        return string.Join('\t', "1", name, name, "", lat.ToString(System.Globalization.CultureInfo.InvariantCulture), lon.ToString(System.Globalization.CultureInfo.InvariantCulture), "P", code, country, "", admin1, "", "", "", population.ToString(System.Globalization.CultureInfo.InvariantCulture), "", "0", "", "2020-01-01");
    }

    private static ReverseGeocoder Small()
    {
        return ReverseGeocoder.FromLines(
            new[]
            {
                Line("Oviedo", 43.36029, -5.84476, "PPLA", "ES", "34", 220000),
                Line("Gijón", 43.53573, -5.66152, "PPLA3", "ES", "34", 270000),
                Line("Pumarín", 43.5300, -5.6300, "PPLX", "ES", "34", 3000),
                Line("Granda", 43.5150, -5.6000, "PPL", "ES", "34", 1500),
                Line("Lisbon", 38.71667, -9.13333, "PPLC", "PT", "14", 517802),
            },
            new[] { "ES.34\tAsturias\tAsturias\t3114710", "PT.14\tLisbon\tLisbon\t2267056" },
            new[] { "#comment", "ES\tESP\t724\tSP\tSpain\tMadrid\t505992\t46505963", "PT\tPRT\t620\tPO\tPortugal\tLisbon\t92391\t10839514" });
    }

    [Fact]
    public void FindsTheNearestTownWithRegionAndCountry()
    {
        var oviedo = Small().Find(43.3614, -5.8494);
        Assert.NotNull(oviedo);
        Assert.Equal("Oviedo", oviedo!.Name);
        Assert.Equal("Asturias", oviedo.Region);
        Assert.Equal("ES", oviedo.CountryCode);
        Assert.Equal("Spain", oviedo.Country);
        Assert.Equal("Lisbon", Small().Find(38.7223, -9.1393)!.Name);
    }

    [Fact]
    public void NeighbourhoodsAreSkippedAndFarPointsHaveNoPlace()
    {
        var geocoder = Small();
        // right next to the PPLX "Pumarín": the answer is the town, not the neighbourhood
        Assert.Equal("Gijón", geocoder.Find(43.5300, -5.6300)!.Name);
        Assert.Null(geocoder.Find(40.0, -3.0));
        Assert.Null(geocoder.Find(double.NaN, 0));
    }

    [Fact]
    public void ABiggerTownNearbyBeatsATinyHamlet()
    {
        // Granda (1.5 k) is the nearest, but Gijón (270 k) is within 6 km: the picture is "in Gijón"
        Assert.Equal("Gijón", Small().Find(43.5300, -5.6200)!.Name);
        // far enough from Gijón: the hamlet it is
        Assert.Equal("Granda", Small().Find(43.5100, -5.5900)!.Name);
    }

    [Fact]
    public void WorksAcrossTheDateLine()
    {
        var geocoder = ReverseGeocoder.FromLines(new[] { Line("Taveuni", -16.9, 179.98, "PPL", "FJ", "01", 5000) });
        Assert.Equal("Taveuni", geocoder.Find(-16.9, -179.98)!.Name);
    }

    [Fact]
    public void TheRealDumpResolvesKnownCoordinates()
    {
        var geocoder = ReverseGeocoder.TryLoad();
        if (geocoder is null)
        {
            return; // GeoNames data not installed on this machine (tools/export-models/setup_models.sh)
        }

        var oviedo = geocoder.Find(43.3614, -5.8494);
        Assert.Equal("Oviedo", oviedo!.Name);
        Assert.Equal("Asturias", oviedo.Region);
        Assert.Equal("ES", oviedo.CountryCode);
        Assert.Equal("Gijón", geocoder.Find(43.5453, -5.6619)!.Name);
        Assert.Contains("Lisbon", geocoder.Find(38.7139, -9.1394)!.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBridgePassesThePlaceToTheDirector()
    {
        var doc = new AnalysisDocument
        {
            Photos = { new PhotoEntry { Id = "p1", Path = "/m/a.jpg", Include = true, Place = new PlaceDto { Name = "Gijón", Region = "Asturias", Country = "ES" } } },
        };
        var meta = DirectorBridge.ToInsights(doc).Meta(Path.GetFullPath("/m/a.jpg"));
        Assert.Equal("Gijón", meta!.Place!.Name);
        Assert.Equal("Asturias", meta.Place.Region);
    }
}
