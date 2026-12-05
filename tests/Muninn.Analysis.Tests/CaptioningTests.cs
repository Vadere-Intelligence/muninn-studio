using Muninn.Analysis.Captioning;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace Muninn.Analysis.Tests;

public class CaptioningTests
{
    private readonly ITestOutputHelper _output;

    public CaptioningTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void PreprocessSquashesToTheModelSizeAndNormalises()
    {
        var white = new RgbImage(40, 20, Enumerable.Repeat((byte)255, 40 * 20 * 3).ToArray());
        var data = FlorenceCaptioner.Preprocess(white);
        Assert.Equal(3 * FlorenceCaptioner.ImageSize * FlorenceCaptioner.ImageSize, data.Length);
        Assert.Equal((1f - 0.485f) / 0.229f, data[0], 3);
        Assert.Equal((1f - 0.406f) / 0.225f, data[(2 * FlorenceCaptioner.ImageSize * FlorenceCaptioner.ImageSize) + 5], 3);
    }

    [Fact]
    [Trait("Requires", "Models")]
    public void TheTokenizerRoundTripsThePrompt()
    {
        if (!FlorenceCaptioner.Available)
        {
            return;
        }

        var tokenizer = new ByteLevelBpe(ModelLocator.Model(FlorenceCaptioner.Files[4]), ModelLocator.Model(FlorenceCaptioner.Files[5]));
        var ids = tokenizer.Encode(FlorenceCaptioner.Prompt(false));
        Assert.Equal(0, ids[0]);
        Assert.Equal(2, ids[^1]);
        Assert.Equal(FlorenceCaptioner.Prompt(false), tokenizer.Decode(ids));
        Assert.Equal("Cafetería ñandú", tokenizer.Decode(tokenizer.Encode("Cafetería ñandú")));
    }

    [Fact]
    [Trait("Requires", "Models")]
    public void CaptionsRealPhotos()
    {
        if (!FlorenceCaptioner.Available)
        {
            return;
        }

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory", "out", "e2e", "_media", "short");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.jp*g").Order().Take(6).ToList() : new List<string>();
        using var captioner = new FlorenceCaptioner(new OnnxRuntimeFactory());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var file in files)
        {
            var text = captioner.Caption(ImageLoader.Load(file, FlorenceCaptioner.ImageSize));
            _output.WriteLine($"{Path.GetFileName(file)}: {text}");
            Assert.False(string.IsNullOrWhiteSpace(text));
        }

        _output.WriteLine($"{watch.ElapsedMilliseconds / Math.Max(1, files.Count)} ms per photo");
    }
}
