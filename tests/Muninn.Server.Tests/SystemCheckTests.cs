using Muninn.Disc.Burning;
using Muninn.Server;

namespace Muninn.Server.Tests;

public class SystemCheckTests
{
    private sealed class Probe : ISystemProbe
    {
        public HashSet<string> Commands { get; init; } = new() { "ffmpeg", "ffprobe", "heif-convert" };
        public HashSet<string> Models { get; init; } = new(SystemCheck.RequiredModels);
        public bool Cuda { get; init; } = true;
        public bool Geo { get; init; } = true;
        public string? Renderer { get; init; }
        public string? Disc { get; init; }
        public string? Hardware { get; init; } = "nvenc";
        public BurnTools Burn { get; init; } = new(true, false, false);

        public bool CommandWorks(string command) => Commands.Contains(command);

        public string ModelsDirectory => "/models";

        public bool HasModel(string file) => Models.Contains(file);

        public bool CudaLibrariesFound() => Cuda;

        public bool GeoNamesFound() => Geo;

        public string? RendererProblem() => Renderer;

        public string? DiscToolsProblem() => Disc;

        public string? HardwareEncoder() => Hardware;

        public BurnTools BurnTools() => Burn;

        public bool DvdToolsFound() => true;
    }

    [Fact]
    public void EverythingThereMeansNothingToFix()
    {
        var items = SystemCheck.Run(new Probe());
        Assert.True(SystemCheck.AllRequiredOk(items));
        Assert.All(items, i => Assert.True(i.Ok, i.Id));
        Assert.All(items, i => Assert.Null(i.Hint));
    }

    [Fact]
    public void MissingRequiredThingsComeWithAHowToFix()
    {
        var probe = new Probe { Commands = new() { "ffprobe" }, Models = new() { "yunet.onnx" } };
        var items = SystemCheck.Run(probe);
        Assert.False(SystemCheck.AllRequiredOk(items));
        var ffmpeg = items.Single(i => i.Id == "ffmpeg");
        Assert.False(ffmpeg.Ok);
        Assert.True(ffmpeg.Required);
        Assert.Contains("sudo pacman -S ffmpeg", ffmpeg.Hint);
        var models = items.Single(i => i.Id == "models");
        Assert.Contains("Faltan 7 de 8", models.Detail);
        Assert.Contains("MUNINN_MODELS", models.Hint);
    }

    [Fact]
    public void OptionalPartsDoNotBlockTheApp()
    {
        var probe = new Probe { Cuda = false, Geo = false, Hardware = null, Disc = "OpenBDAuth no está", Burn = new BurnTools(false, false, false), Commands = new() { "ffmpeg", "ffprobe" } };
        var items = SystemCheck.Run(probe);
        Assert.True(SystemCheck.AllRequiredOk(items));
        Assert.All(items.Where(i => !i.Required && !i.Ok), i => Assert.False(string.IsNullOrWhiteSpace(i.Hint), i.Id));
        Assert.Contains("sudo pacman -S dvd+rw-tools", items.Single(i => i.Id == "burn").Hint);
        Assert.Contains("sudo pacman -S libheif", items.Single(i => i.Id == "heif-convert").Hint);
    }

    [Fact]
    public void ARendererProblemIsRequired()
    {
        var items = SystemCheck.Run(new Probe { Renderer = "no está" });
        Assert.False(SystemCheck.AllRequiredOk(items));
    }
}
