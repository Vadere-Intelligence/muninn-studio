using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Truncated files tell the truth (RB-26).</summary>
public class TruncatedMediaTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-trunc-" + Guid.NewGuid().ToString("N"));

    public TruncatedMediaTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<string> MakeMp3Async(string name, int seconds)
    {
        var path = Path.Combine(_dir, name);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}", "-b:a", "128k", path });
        return path;
    }

    [Fact]
    public async Task A_cut_off_mp3_reports_its_real_length_not_the_one_in_its_header()
    {
        var full = await MakeMp3Async("full.mp3", 40);
        var cut = Path.Combine(_dir, "cut.mp3");
        // 128 kbit/s = 16000 bytes per second: keep roughly the first 9 seconds, header included
        File.WriteAllBytes(cut, File.ReadAllBytes(full).Take(16000 * 9).ToArray());

        var tags = await MediaProbe.ProbeAudioTagsAsync(cut);
        Assert.InRange(tags.Duration, 8.0, 10.5);
        Assert.InRange(await MediaProbe.ProbeAudioDurationAsync(cut), 8.0, 10.5);
    }

    [Fact]
    public async Task A_complete_mp3_keeps_the_header_length()
    {
        var full = await MakeMp3Async("ok.mp3", 12);
        var tags = await MediaProbe.ProbeAudioTagsAsync(full);
        Assert.InRange(tags.Duration, 11.9, 12.2);
    }

    [Fact]
    public void Damaged_photos_have_their_own_plain_spanish_reason()
    {
        var described = ExcludedReasons.Describe("excluded: damaged (incomplete image data)");
        Assert.Equal("damaged", described.Code);
        Assert.Equal("Está dañada o incompleta", described.Text);
    }
}
