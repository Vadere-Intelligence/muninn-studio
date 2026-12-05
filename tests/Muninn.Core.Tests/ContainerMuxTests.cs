using System.Diagnostics;
using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

/// <summary>Runs the real ffmpeg final step for every container this machine can encode, then checks the streams with ffprobe.</summary>
public sealed class ContainerMuxTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-mux-" + Guid.NewGuid().ToString("N")[..8]);

    public ContainerMuxTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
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

    [Fact]
    public void EveryAvailableFormatProducesAFileWithTheRightCodecs()
    {
        var video = Path.Combine(_dir, "v.mp4");
        var audio = Path.Combine(_dir, "a.wav");
        var meta = Path.Combine(_dir, "m.txt");
        var srt = Path.Combine(_dir, "s.srt");
        Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", video);
        Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=2", "-ar", "48000", "-ac", "2", audio);
        File.WriteAllText(meta, ";FFMETADATA1\ntitle=Prueba\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=2000\ntitle=Uno\n");
        File.WriteAllText(srt, "1\n00:00:00,200 --> 00:00:01,500\nHola\n\n");

        var expected = new Dictionary<string, (string Video, string Audio, string? Subtitle)>
        {
            ["mp4"] = ("h264", "aac", "mov_text"),
            ["mkv"] = ("h264", "aac", "subrip"),
            ["mov"] = ("h264", "aac", "mov_text"),
            ["prores"] = ("prores", "pcm_s16le", "mov_text"),
            ["webm"] = ("vp9", "opus", "webvtt"),
            ["webm-av1"] = ("av1", "opus", "webvtt"),
            ["mpeg2"] = ("mpeg2video", "mp2", null),
            ["avi"] = ("mpeg4", "mp3", null),
            ["avi-mjpeg"] = ("mjpeg", "pcm_s16le", null),
            ["wmv"] = ("wmv2", "wmav2", null),
        };
        var made = 0;
        foreach (var format in OutputFormats.All)
        {
            if (!OutputFormats.IsAvailable(format))
            {
                continue;
            }

            var output = Path.Combine(_dir, "out-" + format.Id + format.Extension);
            Run("ffmpeg", RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = video, SoftSrt = srt, Language = "spa" }, audio, meta, output, format.Id).ToArray());
            var streams = Run("ffprobe", "-v", "error", "-show_entries", "stream=codec_type,codec_name", "-of", "csv=p=0", output).Trim().Split('\n').Select(l => l.Trim().Split(',')).ToList();
            var (v, a, s) = expected[format.Id];
            Assert.Contains(streams, x => x[1] == "video" && x[0] == v);
            Assert.Contains(streams, x => x[1] == "audio" && x[0] == a);
            Assert.Equal(s is not null, streams.Any(x => x[1] == "subtitle"));
            if (s is not null)
            {
                Assert.Contains(streams, x => x[1] == "subtitle" && x[0] == s);
            }

            made++;
        }

        Assert.True(made >= 3, "mp4, mkv and mov need nothing but the renderer's own codecs");
    }
}
