using Muninn.Disc;

namespace Muninn.Disc.Tests;

/// <summary>What the disc simulator says (bluray/openbdauth/simulate.py).</summary>
public class SimulationReportTests
{
    [Fact]
    public void AComputerThatCannotOpenTheIsoSaysNothingAgainstTheDisc()
    {
        var lines = new List<string>();
        var report = OpenBdAuthTools.ParseSimulation("""{"cannot_open": "org.freedesktop.UDisks2.Error.NotAuthorizedCanObtain"}""", lines.Add);
        Assert.Null(report);
        Assert.Contains("NotAuthorized", Assert.Single(lines));
    }

    [Fact]
    public void AFaultOfTheDiscIsStillAFault()
    {
        var report = OpenBdAuthTools.ParseSimulation("""{"states": 0, "titles": 0, "titles_reached": [], "errors": ["index.bdmv is missing"], "warnings": [], "hints": []}""", _ => { });
        Assert.Equal("index.bdmv is missing", Assert.Single(report!.Errors));
    }
}
