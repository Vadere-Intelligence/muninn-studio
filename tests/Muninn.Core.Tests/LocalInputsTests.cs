using System.Diagnostics;
using Muninn.Core.Processing;

namespace Muninn.Core.Tests;

/// <summary>What the agent server adds to ffmpeg so that a file cannot bring in another one. Off, as in the app, nothing is added.</summary>
public class LocalInputsTests
{
    private static IReadOnlyList<string> Mark(string? format, string? input)
    {
        return new[] { "<" + format + ">" };
    }

    [Fact]
    public void EachInputGetsTheLimitsWithTheFormatItIsForcedTo()
    {
        var args = new[] { "-v", "error", "-ss", "1", "-i", "a.mp4", "-f", "concat", "-safe", "0", "-i", "list", "-i", "b.mp4", "-f", "mp4", "out.mp4" };

        Assert.Equal(new[] { "-v", "error", "-ss", "1", "<>", "-i", "a.mp4", "-f", "concat", "-safe", "0", "<concat>", "-i", "list", "<>", "-i", "b.mp4", "-f", "mp4", "out.mp4" }, LocalInputs.Limited("ffmpeg", args, Mark));
        Assert.Equal(new[] { "<>", "-v", "error", "a.mp4" }, LocalInputs.Limited("ffprobe", new[] { "-v", "error", "a.mp4" }, Mark));
    }

    [Fact]
    public void TheFormatsThatNameOtherFilesAreLeftOut()
    {
        const string Table = """
            File formats:
             D. = Demuxing supported
             --
             D  concat          Virtual concatenation script
             D  dash            Dynamic Adaptive Streaming over HTTP
             D  hls,applehttp   Apple HTTP Live Streaming
             D d x11grab        X11 screen capture
             D  mov,mp4,m4a     QuickTime / MOV
             D  wav             WAV / WAVE
            """;

        Assert.Equal("mov,mp4,m4a,wav", LocalInputs.Allowed(Table));
    }

    [Fact]
    public void WithoutTheAgentServerNothingChanges()
    {
        var info = new ProcessStartInfo("ffmpeg", new[] { "-i", "a.mp4" });
        LocalInputs.Limit(info);
        Assert.Equal(new[] { "-i", "a.mp4" }, info.ArgumentList);
        Assert.False(info.Environment.ContainsKey(LocalInputs.Variable));
    }
}
