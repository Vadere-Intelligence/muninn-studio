using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Models are optional: where they are looked for, what a missing one does, and that the analysis goes on without the optional ones.</summary>
public sealed class ModelFallbackTests : IDisposable
{
    private static readonly string[] EnvNames = { "MUNINN_MODELS", "PHOTOSTORY_MODELS", "MUNINN_TOOLS" };
    private readonly Dictionary<string, string?> _saved = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-models-" + Guid.NewGuid().ToString("N"));

    public ModelFallbackTests()
    {
        Directory.CreateDirectory(_dir);
        foreach (var name in EnvNames)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        Directory.Delete(_dir, true);
    }

    [Fact]
    public void The_tools_folder_gives_the_models_folder_when_no_models_variable_is_set()
    {
        Environment.SetEnvironmentVariable("MUNINN_TOOLS", _dir);
        Assert.Equal(Path.Combine(_dir, "models"), ModelLocator.ModelsDirectory());
        Environment.SetEnvironmentVariable("MUNINN_MODELS", Path.Combine(_dir, "mine"));
        Assert.Equal(Path.Combine(_dir, "mine"), ModelLocator.ModelsDirectory());
    }

    [Fact]
    public void The_tools_folder_gives_the_geonames_folder()
    {
        Environment.SetEnvironmentVariable("MUNINN_TOOLS", _dir);
        var saved = Environment.GetEnvironmentVariable("MUNINN_GEONAMES");
        var savedOld = Environment.GetEnvironmentVariable("PHOTOSTORY_GEONAMES");
        Environment.SetEnvironmentVariable("MUNINN_GEONAMES", null);
        Environment.SetEnvironmentVariable("PHOTOSTORY_GEONAMES", null);
        try
        {
            Assert.Equal(Path.Combine(_dir, "geonames"), Muninn.Analysis.Places.ReverseGeocoder.DataDirectory());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_GEONAMES", saved);
            Environment.SetEnvironmentVariable("PHOTOSTORY_GEONAMES", savedOld);
        }
    }

    [Fact]
    public void A_missing_model_is_a_file_not_found_that_names_the_file_and_the_downloader()
    {
        Environment.SetEnvironmentVariable("MUNINN_MODELS", _dir);
        var ex = Assert.Throws<ModelMissingException>(() => ModelLocator.Model("yunet.onnx"));
        Assert.IsAssignableFrom<FileNotFoundException>(ex);
        Assert.Equal("yunet.onnx", ex.ModelFile);
        Assert.Contains("under Extras", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Features_say_which_files_they_lack_and_switch_on_when_they_arrive()
    {
        Environment.SetEnvironmentVariable("MUNINN_MODELS", _dir);
        var faces = ModelFeatures.Get(ModelFeatures.Faces);
        Assert.False(faces.Available);
        Assert.Equal(new[] { "yunet.onnx", "sface.onnx" }, faces.Missing);
        File.WriteAllBytes(Path.Combine(_dir, "yunet.onnx"), new byte[1]);
        Assert.Equal(new[] { "sface.onnx" }, faces.Missing);
        File.WriteAllBytes(Path.Combine(_dir, "sface.onnx"), new byte[1]);
        Assert.True(faces.Available);
        Assert.All(ModelFeatures.All().Where(f => f.Id != ModelFeatures.Faces && f.Id != ModelFeatures.Restore), f => Assert.False(f.Available, f.Id));
    }

    // Needs the CLIP models (tools/export-models/setup_models.sh): CI filters it out with --filter "Requires!=Models".
    [Fact]
    [Trait("Requires", "Models")]
    public void A_photo_is_analysed_without_the_face_models()
    {
        var real = ModelLocator.ModelsDirectory();
        var clip = new[] { "clip_vit_l14_image.onnx", "aesthetic_l14.onnx" };
        if (!clip.All(f => File.Exists(Path.Combine(real, f))))
        {
            return;
        }

        var only = Path.Combine(_dir, "only-clip");
        Directory.CreateDirectory(only);
        foreach (var f in clip)
        {
            File.CreateSymbolicLink(Path.Combine(only, f), Path.Combine(real, f));
        }

        Environment.SetEnvironmentVariable("MUNINN_MODELS", only);
        var photo = Path.Combine(_dir, "teal.jpg");
        using (var bmp = new SKBitmap(320, 240))
        {
            bmp.Erase(SKColors.Teal);
            using var image = SKImage.FromBitmap(bmp);
            File.WriteAllBytes(photo, image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        }

        using var analyzer = new PhotoAnalyzer(new OnnxRuntimeFactory(ComputeMode.Cpu));
        Assert.Null(analyzer.Faces);
        var prepared = analyzer.Prepare(photo, AnalysisCache.HashFile(photo));
        Assert.Empty(prepared.Raw.Faces);
        analyzer.Encode(new[] { prepared });
        Assert.NotEmpty(prepared.Raw.Embedding);
    }
}
