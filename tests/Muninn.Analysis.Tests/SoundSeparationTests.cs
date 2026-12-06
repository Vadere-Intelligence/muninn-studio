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

    // ---- long recordings go through in blocks ----

    private static string WriteRaw(string path, float[] mono)
    {
        using var stream = new FileStream(path, FileMode.Create);
        var bytes = new byte[mono.Length * 8];
        for (var i = 0; i < mono.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 8, 4), mono[i]);
            BitConverter.TryWriteBytes(bytes.AsSpan((i * 8) + 4, 4), mono[i] * 0.5f);
        }

        stream.Write(bytes);
        return path;
    }

    [Fact]
    public void ALongRecordingIsProcessedInBlocksAndComesBackWithoutSeams()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-blocks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var length = Rate * 23;
            var input = SteadyNoise(length, 0.1f, 5);
            for (var i = 0; i < length; i++)
            {
                input[i] += 0.3f * (float)Math.Sin(2 * Math.PI * 440 * i / Rate);
            }

            var raw = WriteRaw(Path.Combine(dir, "in.f32"), input);
            var largest = 0;
            var calls = 0;
            var (blocks, frames) = BlockwiseAudio.Run(
                raw,
                2,
                Rate,
                Path.Combine(dir, "v.wav"),
                Path.Combine(dir, "m.wav"),
                Path.Combine(dir, "n.wav"),
                (block, ct) =>
                {
                    calls++;
                    largest = Math.Max(largest, block[0].Length);
                    var empty = new[] { new float[block[0].Length], new float[block[0].Length] };
                    return (block, empty, new[] { new float[block[0].Length], new float[block[0].Length] });
                },
                blockSeconds: 6,
                overlapSeconds: 1,
                null,
                CancellationToken.None);
            Assert.Equal(length, frames);
            Assert.Equal(calls, blocks);
            Assert.Equal(5, blocks);
            Assert.True(largest <= 6 * Rate);
            var (voices, rate) = WavFile.Read(Path.Combine(dir, "v.wav"));
            Assert.Equal(Rate, rate);
            Assert.Equal(length, voices[0].Length);
            for (var i = 0; i < length; i += 7)
            {
                Assert.InRange(Math.Abs(input[i] - voices[0][i]), 0, 0.0005);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheRealSplitterAddsUpToTheInputAcrossBlocks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-blocks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var length = Rate * 14;
            var input = SteadyNoise(length, 0.1f, 9);
            var burst = Bursts(length, 0.2f);
            for (var i = 0; i < length; i++)
            {
                input[i] += burst[i];
            }

            var raw = WriteRaw(Path.Combine(dir, "in.f32"), input);
            var (blocks, _) = BlockwiseAudio.Run(
                raw,
                2,
                Rate,
                Path.Combine(dir, "v.wav"),
                Path.Combine(dir, "m.wav"),
                Path.Combine(dir, "n.wav"),
                (block, ct) =>
                {
                    var (music, noise) = AmbienceSplitter.Split(block, Rate, null, ct);
                    return (new[] { new float[block[0].Length], new float[block[0].Length] }, music, noise);
                },
                6,
                1,
                null,
                CancellationToken.None);
            Assert.True(blocks > 2);
            var music = WavFile.Read(Path.Combine(dir, "m.wav")).Channels;
            var noise = WavFile.Read(Path.Combine(dir, "n.wav")).Channels;
            for (var i = 0; i < length; i += 11)
            {
                Assert.InRange(Math.Abs(input[i] - (music[0][i] + noise[0][i])), 0, 0.001);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CancellingStopsALongRunAndTheSplitterItself()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-blocks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var raw = WriteRaw(Path.Combine(dir, "in.f32"), SteadyNoise(Rate * 20, 0.1f, 3));
            using var cts = new CancellationTokenSource();
            var calls = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => BlockwiseAudio.Run(
                raw,
                2,
                Rate,
                Path.Combine(dir, "v.wav"),
                Path.Combine(dir, "m.wav"),
                Path.Combine(dir, "n.wav"),
                (block, ct) =>
                {
                    calls++;
                    cts.Cancel();
                    var zero = new[] { new float[block[0].Length], new float[block[0].Length] };
                    return (zero, zero, zero);
                },
                6,
                1,
                null,
                cts.Token));
            Assert.Equal(1, calls);

            using var done = new CancellationTokenSource();
            done.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => AmbienceSplitter.Split(Stereo(SteadyNoise(Rate * 3, 0.1f, 1)), Rate, null, done.Token));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheRawReaderReadsAnyStretchOfAFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-blocks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var data = Enumerable.Range(0, 50000).Select(i => (float)i).ToArray();
            var raw = WriteRaw(Path.Combine(dir, "in.f32"), data);
            Assert.Equal(50000, WavFile.RawFrames(raw, 2));
            var part = WavFile.ReadRawFloat(raw, 2, 40000, 20000);
            Assert.Equal(10000, part[0].Length);
            Assert.Equal(40000f, part[0][0]);
            Assert.Equal(49999f * 0.5f, part[1][^1]);
            Assert.Equal(50000, WavFile.ReadRawFloat(raw, 2)[0].Length);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
