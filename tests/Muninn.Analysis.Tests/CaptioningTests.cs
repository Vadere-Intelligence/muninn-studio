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
