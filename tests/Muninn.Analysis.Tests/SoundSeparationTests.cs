using Muninn.Analysis.Audio;
using Muninn.Analysis.Runtime;
using Muninn.Core.Media;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class SoundSeparationTests
{
    private const int Rate = 44100;

    private static float[][] Stereo(float[] mono)
    {
        return new[] { (float[])mono.Clone(), (float[])mono.Clone() };
    }

    private static float[] SteadyNoise(int length, float level, int seed)
    {
        var random = new Random(seed);
        var data = new float[length];
        for (var i = 0; i < length; i++)
        {
            // roughly gaussian: the sum of four uniforms
            data[i] = level * (float)((random.NextDouble() + random.NextDouble() + random.NextDouble() + random.NextDouble() - 2) * 1.7);
        }

        return data;
    }

    /// <summary>A tone that comes and goes, standing in for music: it is not steady, so it must stay out of the noise.</summary>
    private static float[] Bursts(int length, float level)
    {
        var data = new float[length];
        for (var i = 0; i < length; i++)
        {
            var on = ((i / (Rate / 2)) % 2) == 0;
            data[i] = on ? level * (float)(Math.Sin(2 * Math.PI * 880 * i / Rate) + (0.5 * Math.Sin(2 * Math.PI * 1320 * i / Rate))) : 0;
        }

        return data;
    }

    [Fact]
    public void TheFftFindsTheToneAndComesBack()
    {
        const int n = 1024;
        var fft = new Fft(n);
        var re = new float[n];
        var im = new float[n];
        for (var i = 0; i < n; i++)
        {
            re[i] = (float)Math.Sin(2 * Math.PI * 64 * i / n);
        }

        var original = (float[])re.Clone();
        fft.Transform(re, im, false);
        var peak = Enumerable.Range(0, n / 2).MaxBy(k => (re[k] * re[k]) + (im[k] * im[k]));
        Assert.Equal(64, peak);
        fft.Transform(re, im, true);
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(original[i], re[i] / n, 3);
        }

        Assert.Throws<ArgumentException>(() => new Fft(1000));
    }

    [Fact]
    public void MusicAndNoiseAlwaysAddUpToTheInput()
    {
        var length = Rate * 5;
        var input = Stereo(SteadyNoise(length, 0.05f, 1).Zip(Bursts(length, 0.2f), (a, b) => a + b).ToArray());
        var (music, noise) = AmbienceSplitter.Split(input, Rate);
        double error = 0;
        double energy = 0;
        for (var i = 0; i < length; i++)
        {
            var d = music[0][i] + noise[0][i] - input[0][i];
            error += d * d;
            energy += input[0][i] * input[0][i];
        }

        Assert.True(10 * Math.Log10(energy / (error + 1e-18)) > 60, "the two parts must add up to the input");
    }

    [Fact]
    public void SteadyNoiseGoesToTheNoiseAndTheMovingToneStaysInTheMusic()
    {
        var length = Rate * 8;
        var noiseTruth = SteadyNoise(length, 0.05f, 7);
        var musicTruth = Bursts(length, 0.2f);
        var input = Stereo(noiseTruth.Zip(musicTruth, (a, b) => a + b).ToArray());
        var (music, noise) = AmbienceSplitter.Split(input, Rate);
        var musicGain = SeparationMetrics.SiSdr(music, Stereo(musicTruth));
        var noiseGain = SeparationMetrics.SiSdr(noise, Stereo(noiseTruth));
        var mixBaseline = SeparationMetrics.SiSdr(input, Stereo(musicTruth));
        Assert.True(musicGain > mixBaseline + 3, $"music {musicGain:0.0} dB against {mixBaseline:0.0} dB for the untouched mix");
        Assert.True(noiseGain > 0, $"noise {noiseGain:0.0} dB");
    }

    [Fact]
    public void ARecordingTooShortToKnowWhatIsSteadyIsAllMusic()
    {
        var (music, noise) = AmbienceSplitter.Split(Stereo(SteadyNoise(1000, 0.1f, 3)), Rate);
        Assert.All(noise[0], v => Assert.Equal(0, v));
        Assert.Equal(1000, music[0].Length);
    }

    [Fact]
    public void TheMetricsKnowAPerfectAScaledAndANoisyEstimate()
    {
        var truth = Stereo(Bursts(Rate, 0.3f));
        var scaled = truth.Select(c => c.Select(v => v * 0.5f).ToArray()).ToArray();
        var noisy = new[] { truth[0].Zip(SteadyNoise(Rate, 0.1f, 5), (a, b) => a + b).ToArray(), truth[1].Zip(SteadyNoise(Rate, 0.1f, 6), (a, b) => a + b).ToArray() };
        Assert.True(SeparationMetrics.SiSdr(truth, truth) > 100);
        // SI-SDR ignores the level, SDR does not
        Assert.True(SeparationMetrics.SiSdr(scaled, truth) > 100);
        Assert.InRange(SeparationMetrics.Sdr(scaled, truth), 5.5, 6.5);
        Assert.InRange(SeparationMetrics.SiSdr(noisy, truth), 3, 12);
    }

    [Fact]
    public void AWavFileComesBackAsItWentOut()
    {
        var path = Path.Combine(Path.GetTempPath(), "muninn-wav-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
        try
        {
            var data = new[] { new[] { 0f, 0.5f, -0.5f, 1.2f }, new[] { 0.25f, -1.4f, 0f, 0.1f } };
            WavFile.Write16(path, data, Rate);
            var (back, rate) = WavFile.Read(path);
            Assert.Equal(Rate, rate);
            Assert.Equal(2, back.Length);
            Assert.Equal(0.5f, back[0][1], 3);
            Assert.Equal(-0.5f, back[0][2], 3);
            Assert.Equal(1f, back[0][3], 3);
            Assert.Equal(-1f, back[1][1], 3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheSeparationModelIsListedAsAnOptionalFeature()
    {
        var feature = ModelFeatures.Get(ModelFeatures.SoundSeparation);
        Assert.Equal(new[] { DemucsSeparator.ModelFile }, feature.Files);
    }

    [Fact]
    [Trait("Requires", "Models")]
    public async Task ARealSeparationGivesThreePartsThatAddUpToTheRecording()
    {
        if (!ModelLocator.HasModel(DemucsSeparator.ModelFile) || !ToolOnPath("ffmpeg"))
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "muninn-sep-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            // 4 s of a chord that moves, with a steady hiss under it
            var source = Path.Combine(dir, "clip.wav");
            var length = Rate * 4;
            var mono = SteadyNoise(length, 0.03f, 11).Zip(Bursts(length, 0.15f), (a, b) => a + b).ToArray();
            WavFile.Write16(source, Stereo(mono), Rate);

            using var separator = new DemucsSeparator();
            var output = Path.Combine(dir, "stems");
            var seen = 0.0;
            var outcome = await separator.SeparateAsync(source, 0, 4, output, f => seen = Math.Max(seen, f), CancellationToken.None);
            Assert.Equal(1, seen, 3);
            Assert.InRange(outcome.AudioSeconds, 3.9, 4.1);

            var (voices, _) = WavFile.Read(Path.Combine(output, SoundStems.VoicesFile));
            var (music, _) = WavFile.Read(Path.Combine(output, SoundStems.MusicFile));
            var (noise, _) = WavFile.Read(Path.Combine(output, SoundStems.NoiseFile));
            var (original, _) = WavFile.Read(source);
            Assert.Equal(original[0].Length, voices[0].Length);
            Assert.Equal(original[0].Length, music[0].Length);
            Assert.Equal(original[0].Length, noise[0].Length);

            double error = 0;
            double energy = 0;
            for (var i = 0; i < original[0].Length; i++)
            {
                var d = voices[0][i] + music[0][i] + noise[0][i] - original[0][i];
                error += d * d;
                energy += original[0][i] * original[0][i];
            }

            // 16-bit files: the sum is the recording to within the rounding
            Assert.True(10 * Math.Log10(energy / (error + 1e-18)) > 35, "voices + music + noise must be the recording");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static bool ToolOnPath(string name)
    {
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(d => File.Exists(Path.Combine(d, name)));
    }
}
