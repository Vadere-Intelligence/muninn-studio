using System.Diagnostics;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>ffmpeg / ffprobe wrappers: robust reading and cancellation (BE-22, BE-B11).</summary>
public class ChildToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-childtools-" + Guid.NewGuid().ToString("N"));

    public ChildToolsTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static bool Run(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
            info.ArgumentList.Add("-nostdin");
            foreach (var a in args)
            {
                info.ArgumentList.Add(a);
            }

            using var p = Process.Start(info)!;
            p.StandardInput.Close();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public void ReadAudio_returns_every_sample_read_in_blocks()
    {
        var wav = Path.Combine(_dir, "tone.wav");
        if (!Run("-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=3", "-ar", "16000", "-ac", "1", wav))
        {
            return;
        }

        var samples = Ffmpeg.ReadAudio(wav, 16000);
        Assert.InRange(samples.Length, 47000, 49000);
        Assert.Contains(samples, s => Math.Abs(s) > 0.1f);
    }

    [Fact]
    public void ReadAudio_stops_when_the_token_is_already_cancelled()
    {
        var wav = Path.Combine(_dir, "tone.wav");
        if (!Run("-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=3", "-ar", "16000", "-ac", "1", wav))
        {
            return;
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Ffmpeg.ReadAudio(wav, 16000, 0, cts.Token));
    }

    [Fact]
    public void ReadVideo_rejects_a_file_without_a_video_stream()
    {
        var wav = Path.Combine(_dir, "tone.wav");
        if (!Run("-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=1", wav))
        {
            return;
        }

        Assert.Throws<InvalidDataException>(() => MediaMetadata.ReadVideo(wav));
    }

    [Fact]
    public void ReadVideo_rejects_a_file_that_is_not_media()
    {
        var junk = Path.Combine(_dir, "junk.mp4");
        File.WriteAllText(junk, "not a video");
        Assert.ThrowsAny<Exception>(() => MediaMetadata.ReadVideo(junk));
    }

    [Fact]
    public void ReadVideo_reads_a_real_video()
    {
        var mp4 = Path.Combine(_dir, "v.mp4");
        if (!Run("-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=s=160x90:r=10:d=1", "-pix_fmt", "yuv420p", mp4))
        {
            return;
        }

        var info = MediaMetadata.ReadVideo(mp4);
        Assert.Equal(160, info.Width);
        Assert.Equal(90, info.Height);
    }

    private string? Video(string name = "two.mp4")
    {
        var mp4 = Path.Combine(_dir, name);
        return Run("-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=6", "-f", "lavfi", "-i", "sine=f=440:d=6", "-pix_fmt", "yuv420p", mp4) ? mp4 : null;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(double.MaxValue)] // on the graphics card, when there is one
    public void Two_series_from_one_decode_are_the_frames_of_two_decodes(double load)
    {
        if (Video() is not { } mp4)
        {
            return;
        }

        List<byte[]> small = new(), big = new(), smallAlone = new(), bigAlone = new();
        Ffmpeg.ReadFrames(mp4, 10, 96, 54, (_, b) => smallAlone.Add(b));
        Ffmpeg.ReadFrames(mp4, 1 / 1.5, 240, 134, (_, b) => bigAlone.Add(b));
        var counts = Ffmpeg.ReadTwoSeries(
            mp4,
            new Ffmpeg.FrameSeries(10, 96, 54, (i, b) =>
            {
                Assert.Equal(small.Count, i);
                small.Add(b);
            }),
            new Ffmpeg.FrameSeries(1 / 1.5, 240, 134, (_, b) => big.Add(b)),
            load);

        Assert.Equal((small.Count, big.Count), counts);
        Assert.True(small.Count >= 59);
        Assert.Equal(smallAlone, small);
        Assert.Equal(bigAlone, big);
    }

    [Theory]
    [InlineData("libx265", "yuv420p10le", 0)]
    [InlineData("libx264", "yuv420p", 90)]
    [InlineData("libx265", "yuv420p10le", 90)]
    public void Ten_bit_and_turned_videos_give_the_same_frames_too(string codec, string format, int turn)
    {
        var plain = Path.Combine(_dir, "plain.mp4");
        var mp4 = Path.Combine(_dir, "turned.mp4");
        if (!Run("-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=4", "-pix_fmt", format, "-c:v", codec, "-preset", "ultrafast", plain)
            || !Run("-v", "error", "-y", "-display_rotation", turn.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", plain, "-c", "copy", mp4))
        {
            return;
        }

        List<byte[]> small = new(), big = new(), smallAlone = new(), bigAlone = new();
        Ffmpeg.ReadFrames(mp4, 10, 96, 54, (_, b) => smallAlone.Add(b));
        Ffmpeg.ReadFrames(mp4, 1, 134, 240, (_, b) => bigAlone.Add(b));
        Ffmpeg.ReadTwoSeries(mp4, new Ffmpeg.FrameSeries(10, 96, 54, (_, b) => small.Add(b)), new Ffmpeg.FrameSeries(1, 134, 240, (_, b) => big.Add(b)), double.MaxValue);

        Assert.True(small.Count >= 39);
        Assert.Equal(smallAlone, small);
        Assert.Equal(bigAlone, big);
    }

    [Fact]
    public void Text_in_the_pipe_of_the_second_series_is_noticed_and_the_series_is_read_again()
    {
        if (OperatingSystem.IsWindows() || Video() is not { } mp4 || Muninn.Core.Platforms.ToolLocator.Find("ffmpeg") is not { } real)
        {
            return;
        }

        // an ffmpeg whose driver prints a line of its own, only when it gives two series
        var chatty = Path.Combine(_dir, "chatty.sh");
        File.WriteAllText(chatty, $"#!/bin/sh\ncase \"$*\" in *pipe:2*) echo 'driver: hello' >&2;; esac\nexec '{real}' \"$@\"\n");
        File.SetUnixFileMode(chatty, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        List<byte[]> small = new(), big = new(), smallAlone = new(), bigAlone = new();
        Ffmpeg.ReadFrames(mp4, 10, 96, 54, (_, b) => smallAlone.Add(b));
        Ffmpeg.ReadFrames(mp4, 1, 240, 134, (_, b) => bigAlone.Add(b));
        var restarts = 0;
        var counts = Ffmpeg.ReadTwoSeries(
            mp4,
            new Ffmpeg.FrameSeries(10, 96, 54, (_, b) => small.Add(b)),
            new Ffmpeg.FrameSeries(1, 240, 134, (_, b) => big.Add(b), () =>
            {
                restarts++;
                big.Clear();
            }),
            program: chatty);

        Assert.Equal(1, restarts);
        Assert.Equal((smallAlone.Count, bigAlone.Count), counts);
        Assert.Equal(smallAlone, small);
        Assert.Equal(bigAlone, big);
    }

    [Fact]
    public void A_consumer_that_fails_ends_the_reading_of_both_series()
    {
        if (Video() is not { } mp4)
        {
            return;
        }

        var ex = Assert.Throws<InvalidOperationException>(() => Ffmpeg.ReadTwoSeries(
            mp4,
            new Ffmpeg.FrameSeries(10, 96, 54, (_, _) => { }),
            new Ffmpeg.FrameSeries(10, 240, 134, (i, _) =>
            {
                if (i == 3)
                {
                    throw new InvalidOperationException("mine");
                }
            })));
        Assert.Equal("mine", ex.Message);
    }

    [Fact]
    public void Cancelling_ends_the_reading_of_both_series()
    {
        if (Video() is not { } mp4)
        {
            return;
        }

        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => Ffmpeg.ReadTwoSeries(
            mp4,
            new Ffmpeg.FrameSeries(10, 96, 54, (i, _) =>
            {
                if (i == 2)
                {
                    cts.Cancel();
                }
            }),
            new Ffmpeg.FrameSeries(10, 240, 134, (_, _) => { }),
            0,
            cts.Token));
    }

    [Fact]
    public void Sound_measured_in_blocks_gives_the_same_loudness()
    {
        var random = new Random(3);
        var audio = Enumerable.Range(0, 16000 * 5 + 5000).Select(i => (float)(random.NextDouble() - 0.5) * (i / 85000f)).ToArray();
        var whole = VideoAnalyzer.RmsPerHalfSecond(audio, 16000);
        var meter = new VideoAnalyzer.HalfSecondLoudness(16000);
        for (var i = 0; i < audio.Length; i += 777)
        {
            meter.Add(audio.AsSpan(i, Math.Min(777, audio.Length - i)));
        }

        Assert.Equal(10, whole.Length);
        Assert.Equal(whole, meter.Values);
    }

    [Fact]
    public void A_big_video_is_identified_without_reading_it_whole()
    {
        var path = Path.Combine(_dir, "big.mp4");
        using (var f = File.Create(path))
        {
            f.SetLength(AnalysisCache.WholeVideoBytes + 12345);
        }

        var empty = AnalysisCache.HashVideo(path);
        Assert.Matches("^[0-9a-f]{64}$", empty);
        Assert.NotEqual(AnalysisCache.HashFile(path), empty);
        Assert.Equal(empty, AnalysisCache.HashVideo(path));

        // the last byte and the length count
        using (var f = File.OpenWrite(path))
        {
            f.Position = f.Length - 1;
            f.WriteByte(1);
        }

        var changed = AnalysisCache.HashVideo(path);
        Assert.NotEqual(empty, changed);
        using (var f = File.OpenWrite(path))
        {
            f.SetLength(f.Length + 1);
        }

        Assert.NotEqual(changed, AnalysisCache.HashVideo(path));
    }

    [Fact]
    public void A_small_video_keeps_the_hash_of_all_its_content()
    {
        var path = Path.Combine(_dir, "small.mp4");
        File.WriteAllText(path, "short");
        Assert.Equal(AnalysisCache.HashFile(path), AnalysisCache.HashVideo(path));
    }
}
