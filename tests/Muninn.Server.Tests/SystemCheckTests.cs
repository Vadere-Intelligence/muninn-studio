using Muninn.Core.Platforms;
using Muninn.Disc.Burning;
using Muninn.Server;

namespace Muninn.Server.Tests;

public class SystemCheckTests
{
    private sealed class Probe : ISystemProbe
    {
        public HashSet<string> Commands { get; init; } = new() { "ffmpeg", "ffprobe", "heif-convert" };
        public HashSet<string> Models { get; init; } = new(SystemCheck.CoreModels);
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
        Assert.Contains(InstallCommand.For("ffmpeg", "ffmpeg", "ffmpeg"), ffmpeg.Hint);
    }

    [Theory]
    [InlineData("pacman", "sudo pacman -S dvd+rw-tools")]
    [InlineData("apt", "sudo apt install growisofs")]
    [InlineData("dnf", "sudo dnf install dvd+rw-tools")]
    [InlineData("zypper", "sudo pacman -S dvd+rw-tools")]
    public void AHintIsTheCommandOfThisLinux(string installer, string command)
    {
        Assert.Equal(command, InstallCommand.For("dvd+rw-tools", "growisofs", "dvd+rw-tools", tool => tool == installer));
    }

    [Fact]
    public void WithoutAnyModelTheAppStillStarts()
    {
        var items = SystemCheck.Run(new Probe { Models = new() });
        Assert.True(SystemCheck.AllRequiredOk(items));
        var models = items.Where(i => i.Id.StartsWith("models-", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, models.Count);
        Assert.All(models, m =>
        {
            Assert.False(m.Required, m.Id);
            Assert.False(m.Ok, m.Id);
            Assert.False(string.IsNullOrWhiteSpace(m.Detail), m.Id);
            Assert.False(string.IsNullOrWhiteSpace(m.Hint), m.Id);
        });
        Assert.DoesNotContain(items, i => i.Required && i.Id.StartsWith("models", StringComparison.Ordinal));
    }

    [Fact]
    public void EachModelLineSaysOnlyWhatItsOwnFilesCover()
    {
        // only the face models are there: that line is fine, the other three still say what is lost
        var items = SystemCheck.Run(new Probe { Models = new() { "yunet.onnx", "sface.onnx" } });
        Assert.True(items.Single(i => i.Id == "models-faces").Ok);
        Assert.False(items.Single(i => i.Id == "models-photos").Ok);
        Assert.False(items.Single(i => i.Id == "models-speech").Ok);
        Assert.False(items.Single(i => i.Id == "models-beats").Ok);
        Assert.Contains("clip_tags.json", items.Single(i => i.Id == "models-photos").Hint);
    }

    [Fact]
    public void OptionalPartsDoNotBlockTheApp()
    {
        var probe = new Probe { Cuda = false, Geo = false, Hardware = null, Disc = "OpenBDAuth no está", Burn = new BurnTools(false, false, false), Commands = new() { "ffmpeg", "ffprobe" } };
        var items = SystemCheck.Run(probe);
        Assert.True(SystemCheck.AllRequiredOk(items));
        Assert.All(items.Where(i => !i.Required && !i.Ok), i => Assert.False(string.IsNullOrWhiteSpace(i.Hint), i.Id));
        Assert.Contains(BurnTools.InstallHint, items.Single(i => i.Id == "burn").Hint);
        Assert.Contains(InstallCommand.For("libheif", "libheif-examples", "libheif-tools"), items.Single(i => i.Id == "heif-convert").Hint);
    }

    [Fact]
    public void ARendererProblemIsRequired()
    {
        var items = SystemCheck.Run(new Probe { Renderer = "no está" });
        Assert.False(SystemCheck.AllRequiredOk(items));
    }

    [Fact]
    public void AMissingModelIsExplainedWithAPointerToTheDownloader()
    {
        var e = ErrorCatalog.Translate(new Muninn.Analysis.Runtime.ModelMissingException("lama_fp32.onnx", "/models", "/models/lama_fp32.onnx"));
        var data = Assert.IsType<ErrorData>(e.Data);
        Assert.Equal("model-missing", data.Code);
        Assert.Contains("lama_fp32.onnx", e.Message, StringComparison.Ordinal);
        Assert.Contains("lama_fp32.onnx", data.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("not found", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ModelsStatusListsEveryFeatureWithItsMissingFiles()
    {
        var json = System.Text.Json.JsonSerializer.SerializeToNode(AppMethods.ModelsStatus())!;
        Assert.False(string.IsNullOrWhiteSpace(json["dir"]!.GetValue<string>()));
        var features = json["features"]!.AsArray();
        Assert.Contains(features, f => f!["id"]!.GetValue<string>() == "faces");
        Assert.Contains(features, f => f!["id"]!.GetValue<string>() == "erase-hq");
        Assert.Contains(features, f => f!["id"]!.GetValue<string>() == "select");
        Assert.All(features, f => Assert.Equal(f!["available"]!.GetValue<bool>(), f["missing"]!.AsArray().Count == 0));
    }
}
