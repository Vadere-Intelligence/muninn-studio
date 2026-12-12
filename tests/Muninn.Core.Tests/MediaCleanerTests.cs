using Muninn.Core.Media;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>«Limpiar un archivo»: the filter chains, the output names and a real clean of a short noisy sound.</summary>
[Collection("RnnoiseModel")]
public class MediaCleanerTests
{
    [Fact]
    public void Audio_chain_has_noise_before_loudness_and_nothing_when_off()
    {
        var chain = MediaCleaner.AudioFilter(new CleanOptions(AudioNoise: true, Normalize: true));
        Assert.NotNull(chain);
        Assert.Contains("loudnorm", chain, StringComparison.Ordinal);
        Assert.True(chain!.IndexOf("loudnorm", StringComparison.Ordinal) > 0);
        Assert.EndsWith(MediaCleaner.NormalizeFilter, chain);
        Assert.Equal(MediaCleaner.NormalizeFilter, MediaCleaner.AudioFilter(new CleanOptions(Normalize: true)));
        Assert.Null(MediaCleaner.AudioFilter(new CleanOptions(ImageNoise: "light")));
    }

    [Theory]
    [InlineData("light", "hqdn3d=2:1.5:3:2.5")]
    [InlineData("strong", "hqdn3d=5:4:8:6")]
    public void Picture_noise_uses_the_levels_of_a_scene(string level, string expected)
    {
        Assert.Equal(expected, MediaCleaner.VideoFilter(new CleanOptions(ImageNoise: level), null));
        Assert.Null(MediaCleaner.VideoFilter(new CleanOptions(AudioNoise: true), null));
    }

    [Fact]
    public void Stabilising_uses_the_motion_file_and_the_level_smoothing_then_denoises()
    {
        var chain = MediaCleaner.VideoFilter(new CleanOptions(Stabilize: "strong", ImageNoise: "light"), "/m/a:b.trf")!;
        Assert.Contains($"vidstabtransform=input={VideoFx.EscapeFilterPath("/m/a:b.trf")}:smoothing=30", chain, StringComparison.Ordinal);
        Assert.True(chain.IndexOf("vidstabtransform", StringComparison.Ordinal) < chain.IndexOf("hqdn3d", StringComparison.Ordinal));
        Assert.Contains("vidstabdetect", MediaCleaner.DetectFilter("/x/y.trf"), StringComparison.Ordinal);
    }

    [Fact]
    public void Output_goes_beside_the_original_and_never_overwrites()
    {
        // Full paths: on Windows "/m" would gain a drive letter.
        var m = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "m"));
        Assert.Equal(Path.Combine(m, "voz (limpio).wav"), MediaCleaner.OutputPath(Path.Combine(m, "voz.wav"), ".wav"));
        var taken = new HashSet<string> { Path.Combine(m, "clip (limpio).mp4") };
        Assert.Equal(Path.Combine(m, "clip (limpio 2).mp4"), MediaCleaner.OutputPath(Path.Combine(m, "clip.mov"), "mp4", taken.Contains));
    }

    [Theory]
    [InlineData("a.wav", ".wav")]
    [InlineData("a.MP3", ".mp3")]
    [InlineData("a.flac", ".flac")]
    [InlineData("a.wma", ".flac")]
    [InlineData("a.aac", ".m4a")]
    public void Sound_keeps_its_container_when_it_can(string file, string extension)
    {
        Assert.Equal(extension, MediaCleaner.AudioTarget(file).Extension);
    }

    [Fact]
    public void Video_arguments_keep_hevc_and_add_sound_only_when_there_is_some()
    {
        var hevc = MediaCleaner.BuildArguments("/v/a.mov", "/v/a (limpio).mp4", false, true, true, "hqdn3d=2:1.5:3:2.5", "loudnorm=I=-16");
        Assert.Contains("libx265", hevc);
        Assert.Contains("-af", hevc);
        Assert.Contains("aac", hevc);
        var silent = MediaCleaner.BuildArguments("/v/a.mp4", "/v/o.mp4", false, false, false, "hqdn3d=5:4:8:6", null);
        Assert.Contains("libx264", silent);
        Assert.Contains("-an", silent);
        Assert.DoesNotContain("-af", silent);
        Assert.DoesNotContain("-r", silent);
    }

    [Fact]
    public async Task A_noisy_wav_is_cleaned_to_a_new_file_and_a_run_with_no_options_is_refused()
    {
        if (ToolLocator.Find("ffmpeg") is null)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "muninn-clean-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "ruido.wav");
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=1.5", "-f", "lavfi", "-i", "anoisesrc=d=1.5:a=0.2", "-filter_complex", "amix=inputs=2:duration=first", "-ar", "44100", source });
            await Assert.ThrowsAsync<InvalidOperationException>(() => MediaCleaner.CleanAsync(source, new CleanOptions(), null, null, default));
            var fractions = new List<double>();
            var output = await MediaCleaner.CleanAsync(source, new CleanOptions(AudioNoise: true, Normalize: true), null, new SyncProgress(x => fractions.Add(x.Fraction)), default);
            Assert.Equal(Path.Combine(dir, "ruido (limpio).wav"), output);
            Assert.True(new FileInfo(output).Length > 1000);
            Assert.False(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(output)));
            var rate = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-show_entries", "stream=sample_rate", "-of", "csv=p=0", output });
            Assert.Equal("44100", rate.StdOut.Trim());
            Assert.Empty(Directory.GetFiles(dir, "*.partial*"));
            Assert.Equal(1, fractions.Last());
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    private sealed class SyncProgress(Action<(string Stage, double Fraction)> handler) : IProgress<(string Stage, double Fraction)>
    {
        public void Report((string Stage, double Fraction) value)
        {
            handler(value);
        }
    }
}
