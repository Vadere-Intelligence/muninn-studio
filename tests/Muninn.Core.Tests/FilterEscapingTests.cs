using Muninn.Core.Media;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Paths with colons, apostrophes and filtergraph characters survive an ffmpeg filter argument (BE-B03).</summary>
public class FilterEscapingTests
{
    public static TheoryData<string> Folders => new() { "plain", "colon C:x", "comma,x", "semi;x", "brack[et]", "O'Brien", "eq=x" };

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task AnAudioFilterWritesToAPathWithAnyOfTheseCharacters(string folder)
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-esc-" + Guid.NewGuid().ToString("N"), folder);
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, "meta.txt");
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono", "-t", "0.1", "-af", $"ametadata=mode=print:file={VideoFx.EscapeFilterPath(target)}", "-f", "null", "-" });
            Assert.True(File.Exists(target));
        }
        finally
        {
            TestFiles.DeleteDirectory(Path.GetDirectoryName(dir)!);
        }
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task TheDenoiserReachesItsModelWhateverTheFolderIsCalled(string folder)
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-esc-" + Guid.NewGuid().ToString("N"), folder);
        Directory.CreateDirectory(dir);
        var previous = AudioFx.RnnoiseModel;
        try
        {
            // Not a real model: ffmpeg must get as far as reading it (and reject it as invalid data), not stop on the filter text.
            var model = Path.Combine(dir, "rnnoise-bd.rnnn");
            File.WriteAllText(model, "not a model");
            AudioFx.RnnoiseModel = () => model;
            var denoise = AudioFx.Denoise();
            Assert.Equal($"arnndn=m={VideoFx.EscapeFilterPath(model)}:mix=0.95", denoise);
            var run = await ProcessRunner.RunAsync("ffmpeg", new[] { "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono", "-t", "0.1", "-af", denoise, "-f", "null", "-" });
            Assert.NotEqual(0, run.ExitCode);
            Assert.DoesNotContain("No option name", run.StdErr, StringComparison.Ordinal);
            Assert.DoesNotContain("Trailing garbage", run.StdErr, StringComparison.Ordinal);
            Assert.DoesNotContain("Error parsing", run.StdErr, StringComparison.Ordinal);
            Assert.DoesNotContain("No such filter", run.StdErr, StringComparison.Ordinal);
            Assert.Contains("Invalid data", run.StdErr, StringComparison.Ordinal);
        }
        finally
        {
            AudioFx.RnnoiseModel = previous;
            TestFiles.DeleteDirectory(Path.GetDirectoryName(dir)!);
        }
    }
}
