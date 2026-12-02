using System.Diagnostics;
using System.Globalization;

namespace Muninn.Analysis.Video;

/// <summary>Thin wrapper around ffmpeg child processes (raw pipes, no temp files).</summary>
public static class Ffmpeg
{
    /// <summary>Streams raw RGB24 frames sampled at <paramref name="fps"/> scaled to the given size. Invokes callback(frameIndex, buffer).</summary>
    public static int ReadFrames(string path, double fps, int width, int height, Action<int, byte[]> onFrame, double startSeconds = 0, double durationSeconds = 0)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        var args = new List<string> { "-v", "error", "-nostdin" };
        if (startSeconds > 0)
        {
            args.AddRange(new[] { "-ss", startSeconds.ToString(CultureInfo.InvariantCulture) });
        }

        args.AddRange(new[] { "-i", path });
        if (durationSeconds > 0)
        {
            args.AddRange(new[] { "-t", durationSeconds.ToString(CultureInfo.InvariantCulture) });
        }

        args.AddRange(new[]
        {
            "-an", "-sn", "-vf",
            $"fps={fps.ToString(CultureInfo.InvariantCulture)},scale={width}:{height}:flags=area",
            "-pix_fmt", "rgb24", "-f", "rawvideo", "-",
        });
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffmpeg not available");
        var err = proc.StandardError.ReadToEndAsync();
        var size = width * height * 3;
        var stream = proc.StandardOutput.BaseStream;
        var idx = 0;
        while (true)
        {
            var buf = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = stream.Read(buf, read, size - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }

            if (read < size)
            {
                break;
            }

            onFrame(idx++, buf);
        }

        proc.WaitForExit();
        return idx;
    }

    /// <summary>
    /// Decode audio to mono float32 at the given sample rate. Returns empty when there is no audio stream.
    /// <paramref name="maxSeconds"/> &gt; 0 decodes only that much from the start (a two-hour recording would need gigabytes).
    /// </summary>
    public static float[] ReadAudio(string path, int sampleRate, double maxSeconds = 0)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[]
                 {
                     "-v", "error", "-nostdin", "-i", path, "-vn", "-sn", "-ac", "1", "-ar", sampleRate.ToString(CultureInfo.InvariantCulture),
                 })
        {
            psi.ArgumentList.Add(a);
        }

        if (maxSeconds > 0)
        {
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(maxSeconds.ToString(CultureInfo.InvariantCulture));
        }

        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("f32le");
        psi.ArgumentList.Add("-");

        using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffmpeg not available");
        var err = proc.StandardError.ReadToEndAsync();
        using var ms = new MemoryStream();
        proc.StandardOutput.BaseStream.CopyTo(ms);
        proc.WaitForExit();
        var bytes = ms.GetBuffer();
        var count = (int)ms.Length / 4;
        var samples = new float[count];
        Buffer.BlockCopy(bytes, 0, samples, 0, count * 4);
        return samples;
    }

    /// <summary>Extract one JPEG thumbnail at <paramref name="seconds"/>.</summary>
    public static bool Thumbnail(string path, double seconds, string outFile, int width = 320)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[]
                 {
                     "-v", "error", "-nostdin", "-y", "-ss", seconds.ToString(CultureInfo.InvariantCulture), "-i", path, "-frames:v", "1",
                     "-vf", $"scale={width}:-2", "-q:v", "4", outFile,
                 })
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffmpeg not available");
        proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return proc.ExitCode == 0 && File.Exists(outFile);
    }
}
