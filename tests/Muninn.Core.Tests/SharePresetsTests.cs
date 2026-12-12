using System.Diagnostics;
using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

/// <summary>The maths of the one-click exports (WhatsApp, Telegram, TV) and a real encode of each on a tiny synthetic clip.</summary>
public sealed class SharePresetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-share-" + Guid.NewGuid().ToString("N")[..8]);

    public SharePresetsTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void WhatsAppKeepsTheFileUnder64MbByComputingTheBitrateFromTheDuration()
    {
        foreach (var seconds in new[] { 30.0, 120, 300, 480 })
        {
            var plan = SharePresets.Plan(SharePresets.WhatsApp, 1920, 1080, 25, seconds);
            Assert.False(plan.Blocked);
            Assert.True(plan.TwoPass);
            Assert.True(plan.EstimatedBytes <= SharePresets.WhatsAppLimitBytes, $"{seconds}s -> {plan.EstimatedBytes}");
            Assert.True(plan.Seconds * (plan.VideoKbps + plan.AudioKbps) * 1000 / 8 <= SharePresets.WhatsAppTargetBytes);
        }

        // Short films do not waste bits: the rate is capped at 720p.
        var small = SharePresets.Plan(SharePresets.WhatsApp, 1920, 1080, 25, 20);
        Assert.Equal((1280, 720), (small.Width, small.Height));
        Assert.Equal(3500, small.VideoKbps);
    }

    [Fact]
    public void WhatsAppStepsDownTo480pAndRefusesWhatIsTooLong()
    {
        var mid = SharePresets.Plan(SharePresets.WhatsApp, 1920, 1080, 25, 10 * 60);
        Assert.Equal((854, 480), (mid.Width, mid.Height));
        Assert.False(mid.Blocked);
        Assert.Contains(mid.Warnings, w => w.Code == "whatsapp.steppedDown");
        Assert.True(mid.VideoKbps >= 450);

        var long_ = SharePresets.Plan(SharePresets.WhatsApp, 1920, 1080, 25, 25 * 60);
        Assert.True(long_.Blocked);
        var warning = Assert.Single(long_.Warnings, w => w.Code == "whatsapp.tooLong");
        Assert.Equal("25", warning.Values["minutes"]);
        Assert.InRange(int.Parse(warning.Values["maxMinutes"]), 10, 20);
    }

    [Fact]
    public void WhatsAppKeepsTheAspectAndCapsTheShortSideAndTheFrameRate()
    {
        var vertical = SharePresets.Plan(SharePresets.WhatsApp, 1080, 1920, 60, 60);
        Assert.Equal((720, 1280), (vertical.Width, vertical.Height));
        Assert.Equal(30, vertical.Fps);

        var square = SharePresets.Plan(SharePresets.WhatsApp, 1080, 1080, 24, 60);
        Assert.Equal((720, 720), (square.Width, square.Height));
        Assert.Equal(24, square.Fps);

        // A small film is not enlarged.
        var small = SharePresets.Plan(SharePresets.WhatsApp, 640, 360, 25, 60);
        Assert.Equal((640, 360), (small.Width, small.Height));
    }

    [Theory]
    [InlineData(24, 24)]
    [InlineData(25, 25)]
    [InlineData(29.97, 29.97)]
    [InlineData(30, 30)]
    [InlineData(50, 25)]
    [InlineData(59.94, 29.97)]
    [InlineData(60, 30)]
    [InlineData(40, 30)]
    public void FrameRateIsCappedAtThirtyAndFastFilmsAreHalved(double film, double expected)
    {
        Assert.Equal(expected, SharePresets.CapFps(film, 30), 2);
    }

    [Fact]
    public void BitrateMathsLeavesRoomForSoundAndContainer()
    {
        // 60 MiB over 10 minutes: 62914560 * 8 * 0.97 / 600 s = 813.7 kbit/s in all, minus 96 of sound.
        Assert.Equal(717, SharePresets.VideoKbpsFor(SharePresets.WhatsAppTargetBytes, 600, 96));
        Assert.Equal(0, SharePresets.VideoKbpsFor(1_000_000, 3600, 192));

        var seconds = SharePresets.MaxSecondsFor(SharePresets.WhatsAppTargetBytes, 450, 96);
        Assert.InRange(seconds, 14 * 60, 16 * 60);
    }

    [Fact]
    public void TelegramGoesToFullHdWithAQualityTargetAndAnUnbreakableCeiling()
    {
        var plan = SharePresets.Plan(SharePresets.Telegram, 3840, 2160, 30, 20 * 60);
        Assert.Equal((1920, 1080), (plan.Width, plan.Height));
        Assert.False(plan.TwoPass);
        Assert.Equal(20, plan.Crf);
        Assert.True(plan.EstimatedBytes < SharePresets.TelegramLimitBytes);

        // Two hours: 2 GB at 1080p would be under 3 Mbit/s, so it steps down to 720p; a three-hour film is refused.
        var long_ = SharePresets.Plan(SharePresets.Telegram, 1920, 1080, 25, 2 * 3600);
        Assert.False(long_.Blocked);
        Assert.Equal((1280, 720), (long_.Width, long_.Height));
        Assert.Contains(long_.Warnings, w => w.Code == "telegram.steppedDown");
        Assert.True(long_.EstimatedBytes < SharePresets.TelegramLimitBytes);
        Assert.True(SharePresets.Plan(SharePresets.Telegram, 1920, 1080, 25, 3 * 3600).Blocked);
    }

    [Fact]
    public void TvIsHighLevel41WithNoPyramidAndStaysUnderFat32()
    {
        var plan = SharePresets.Plan(SharePresets.Tv, 3840, 2160, 60, 30 * 60);
        Assert.Equal((1920, 1080), (plan.Width, plan.Height));
        Assert.Equal(30, plan.Fps);
        Assert.Equal("4.1", plan.Level);
        Assert.True(plan.ForbidPyramid);
        Assert.Equal(48000, plan.AudioRate);
        Assert.True(plan.EstimatedBytes < SharePresets.TvLimitBytes);

        var args = plan.VideoArgs();
        Assert.Contains("high", args);
        Assert.Contains("yuv420p", args);
        Assert.Contains(args, a => a.Contains("b-pyramid=none"));

        // A film that cannot hold its 1080p rate in 4 GB steps down and warns; one that cannot at all says so.
        var long_ = SharePresets.Plan(SharePresets.Tv, 1920, 1080, 25, 4 * 3600);
        Assert.Contains(long_.Warnings, w => w.Code == "tv.steppedDown");
        Assert.True(long_.EstimatedBytes < SharePresets.TvLimitBytes);
        var huge = SharePresets.Plan(SharePresets.Tv, 1920, 1080, 25, 12 * 3600);
        Assert.Contains(huge.Warnings, w => w.Code == "tv.tooLong");
    }

    [Theory]
    [InlineData("Boda de Ana: día 1?", "Boda de Ana día 1")]
    [InlineData("a/b\\c*d\"e<f>g|h", "a b c d e f g h")]
    [InlineData("  Verano...  ", "Verano")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("???", "Film")]
    public void FileNamesAvoidWhatFat32Rejects(string name, string expected)
    {
        Assert.Equal(expected, SharePresets.SafeFileName(name));
    }

    [Fact]
    public void LongFileNamesAreCut()
    {
        Assert.True(SharePresets.SafeFileName(new string('x', 300)).Length <= 100);
    }

    [Fact]
    public void UnknownPresetIsRefused()
    {
        Assert.Throws<ArgumentException>(() => SharePresets.Plan("vimeo", 1920, 1080, 25, 60));
        Assert.False(SharePresets.IsPreset("vimeo"));
    }

    private static string Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{tool} failed: {err.Result}");
        return output;
    }

    [Theory]
    [InlineData(SharePresets.WhatsApp)]
    [InlineData(SharePresets.Telegram)]
    [InlineData(SharePresets.Tv)]
    public void EachPresetProducesTheRightFileOnASyntheticClip(string preset)
    {
        var video = Path.Combine(_dir, "v.mp4");
        var audio = Path.Combine(_dir, "a.wav");
        var meta = Path.Combine(_dir, "m.txt");
        Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=3", "-c:v", "libx264", "-crf", "15", "-pix_fmt", "yuv420p", video);
        Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=3", "-ar", "48000", "-ac", "2", audio);
        File.WriteAllText(meta, ";FFMETADATA1\ntitle=Prueba\n");

        var plan = SharePresets.Plan(preset, 640, 360, 25, 3);
        var output = Path.Combine(_dir, preset + ".mp4");
        var passLog = Path.Combine(_dir, "pass");
        if (plan.TwoPass)
        {
            var first = new List<string> { "-v", "error", "-y", "-i", video, "-an" };
            first.AddRange(plan.VideoArgs(1, passLog));
            first.AddRange(new[] { "-f", "null", "-" });
            Run("ffmpeg", first.ToArray());
        }

        Run("ffmpeg", RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = video }, audio, meta, output, "mp4", plan, passLog).ToArray());

        var probe = Run("ffprobe", "-v", "error", "-show_entries", "stream=codec_type,codec_name,profile,level,pix_fmt,width,height,r_frame_rate,channels,sample_rate,has_b_frames", "-of", "default=nw=1", output);
        Assert.Contains("codec_name=h264", probe);
        Assert.Contains("profile=High", probe);
        Assert.Contains("pix_fmt=yuv420p", probe);
        Assert.Contains("codec_name=aac", probe);
        Assert.Contains("channels=2", probe);
        Assert.Contains("width=640", probe);
        Assert.Contains("r_frame_rate=25/1", probe);
        Assert.Contains($"sample_rate={plan.AudioRate}", probe);
        if (preset == SharePresets.Tv)
        {
            Assert.Contains("level=41", probe);
        }

        if (preset == SharePresets.WhatsApp)
        {
            Assert.Contains("level=31", probe);
        }

        // faststart: the index (moov) comes before the media data (mdat).
        var head = File.ReadAllBytes(output).Take(4096).ToArray();
        var text = System.Text.Encoding.Latin1.GetString(head);
        Assert.True(text.IndexOf("moov", StringComparison.Ordinal) is var moov and >= 0 && text.IndexOf("mdat", StringComparison.Ordinal) is var mdat && (mdat < 0 || moov < mdat), "moov must come first");
        Assert.True(new FileInfo(output).Length < plan.LimitBytes);
    }

    [Fact]
    public void AWideFilmFitsTheBoxSoItsPictureStaysInsideTheLevelTheFileClaims()
    {
        Assert.Equal((1280, 548), SharePresets.Fit(2520, 1080, 720));
        Assert.Equal((1920, 822), SharePresets.Fit(2520, 1080, 1080));
        Assert.Equal((854, 480), SharePresets.Fit(1920, 1080, 480));
        Assert.Equal((720, 1280), SharePresets.Fit(1080, 1920, 720));

        // Level 3.1 allows 3,600 macroblocks a frame and level 4.1 8,192: a 21:9 canvas used to claim them at 4,725 and 10,744.
        static int Macroblocks(SharePlan p) => ((p.Width + 15) / 16) * ((p.Height + 15) / 16);
        Assert.True(Macroblocks(SharePresets.Plan(SharePresets.WhatsApp, 2520, 1080, 25, 60)) <= 3600);
        Assert.True(Macroblocks(SharePresets.Plan(SharePresets.Tv, 2520, 1080, 25, 60)) <= 8192);
    }
}
