using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>The frames <c>videoErase.propagate</c> sends back.</summary>
public sealed class VideoEraseSampleTests
{
    [Fact]
    public void AFlaggedStretchReplacesTheFirstSampleToo()
    {
        // frames 0..9, two samples (0 and 9); the follow gave up on frames 1-2: the nearest sample, frame 0 at index 0, must make room
        var picks = AppMethods.SamplePicks(2, 10, new[] { 1, 2 });
        Assert.Contains(1, picks);
        Assert.Equal(2, picks.Count);
    }

    [Fact]
    public void InstallingThePackLaterTakesEffectWithoutARestart()
    {
        var previous = Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT");
        var root = Path.Combine(Path.GetTempPath(), "muninn-vepack-" + Guid.NewGuid().ToString("N"));
        try
        {
            Environment.SetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT", root);
            var before = AppMethods.VideoEraserNow();
            Assert.Same(before, AppMethods.VideoEraserNow());

            // the pack is installed: python, the script and the weights
            Directory.CreateDirectory(Path.Combine(root, "env", "bin"));
            File.WriteAllText(Path.Combine(root, "env", "bin", "python"), "");
            Directory.CreateDirectory(Path.Combine(root, "src", "weights"));
            File.WriteAllText(Muninn.Analysis.Erase.Video.VideoErasePack.Script(), "");
            foreach (var weight in Muninn.Analysis.Erase.Video.VideoErasePack.WeightFiles)
            {
                File.WriteAllText(Path.Combine(root, "src", "weights", weight), "");
            }

            Assert.True(Muninn.Analysis.Erase.Video.VideoErasePack.Installed);
            Assert.NotSame(before, AppMethods.VideoEraserNow());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT", previous);
            TestFiles.DeleteDirectory(root);
        }
    }
}
