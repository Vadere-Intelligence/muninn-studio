using Muninn.Core.Media;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>The RAW developer never hangs and reads grey output; RAW and HEIC tools are found like ffmpeg.</summary>
public sealed class RawAndHeifToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-raw-tests-" + Guid.NewGuid().ToString("N"));

    public RawAndHeifToolTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void AMonochromeRawIsDevelopedFromGreyOutput()
    {
        // a 4x2 P5 (grey) picture: what LibRaw writes for a monochrome sensor
        var header = System.Text.Encoding.ASCII.GetBytes("P5\n4 2\n255\n");
        var pgm = new MemoryStream(header.Concat(new byte[] { 0, 64, 128, 255, 10, 20, 30, 40 }).ToArray());
        var jpeg = Path.Combine(_dir, "mono.jpg");
        Assert.True(RawDeveloper.WritePpmAsJpeg(pgm, jpeg));
        using var bitmap = SKBitmap.Decode(jpeg);
        Assert.Equal(4, bitmap.Width);
        Assert.Equal(2, bitmap.Height);
        var corner = bitmap.GetPixel(3, 0);
        Assert.True(corner.Red > 200 && Math.Abs(corner.Red - corner.Green) < 8 && Math.Abs(corner.Red - corner.Blue) < 8);

        // anything else (P4 bitmap, text) is refused, not half read
        Assert.False(RawDeveloper.WritePpmAsJpeg(new MemoryStream(System.Text.Encoding.ASCII.GetBytes("P4\n4 2\n")), Path.Combine(_dir, "no.jpg")));
    }

    [UnixFact]
    public void AnOutputThatIsNotReadDoesNotHangTheDeveloper()
    {
        // a developer that writes an unexpected header and then far more than a pipe holds
        var fake = Script("odd-dcraw", "printf 'P4\\n'\nhead -c 4000000 /dev/zero\nsleep 30\n");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(RawDeveloper.DevelopWithLibRaw("/nowhere.dng", Path.Combine(_dir, "a.jpg"), fake));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
    }

    [UnixFact]
    public void ADeveloperThatStallsIsStoppedByTheTimeout()
    {
        var fake = Script("stalled-dcraw", "sleep 60\n");
        var previous = RawDeveloper.Timeout;
        RawDeveloper.Timeout = TimeSpan.FromSeconds(1);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.False(RawDeveloper.DevelopWithLibRaw("/nowhere.dng", Path.Combine(_dir, "b.jpg"), fake));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
        }
        finally
        {
            RawDeveloper.Timeout = previous;
        }
    }

    [Fact]
    public void RawToolsAreFoundThroughTheToolLocator()
    {
        var name = "muninn-test-raw-tool-" + Guid.NewGuid().ToString("N")[..8];
        Assert.False(PhotoNormalizer.HasTool(name));
        var file = Path.Combine(_dir, OperatingSystem.IsWindows() ? name + ".exe" : name);
        File.WriteAllText(file, string.Empty);
        var variable = Muninn.Core.Platforms.ToolLocator.EnvName(name);
        Environment.SetEnvironmentVariable(variable, file);
        try
        {
            Assert.True(PhotoNormalizer.HasTool(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    private string Script(string name, string body)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
