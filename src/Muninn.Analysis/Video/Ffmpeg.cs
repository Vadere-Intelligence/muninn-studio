using System.Diagnostics;
using System.Globalization;

namespace Muninn.Analysis.Video;

/// <summary>Thin wrapper around ffmpeg child processes (raw pipes, no temp files).</summary>
public static class Ffmpeg
{
    /// <summary>Streams raw RGB24 frames sampled at <paramref name="fps"/> scaled to the given size. Invokes callback(frameIndex, buffer).</summary>
    public static int ReadFrames(string path, double fps, int width, int height, Action<int, byte[]> onFrame, double startSeconds = 0, double durationSeconds = 0, CancellationToken ct = default)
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
        using var registration = KillOnCancel(proc, ct);
        var err = proc.StandardError.ReadToEndAsync();
        var size = width * height * 3;
        var stream = proc.StandardOutput.BaseStream;
        var idx = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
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
        }
        catch (Exception)
        {
            // the consumer threw or the caller cancelled: do not leave ffmpeg decoding for nobody
            KillQuietly(proc);
            throw;
        }

        proc.WaitForExit();
        ct.ThrowIfCancellationRequested();
        return idx;
    }

    private static CancellationTokenRegistration KillOnCancel(Process proc, CancellationToken ct)
    {
        return ct.Register(() => KillQuietly(proc));
    }

    private static void KillQuietly(Process proc)
    {
        try
        {
            proc.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }

    /// <summary>
    /// Decode audio to mono float32 at the given sample rate. Returns empty when there is no audio stream.
    /// <paramref name="maxSeconds"/> &gt; 0 decodes only that much from the start (a two-hour recording would need gigabytes).
    /// </summary>
    public static float[] ReadAudio(string path, int sampleRate, double maxSeconds = 0, CancellationToken ct = default)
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
        using var registration = KillOnCancel(proc, ct);
        var err = proc.StandardError.ReadToEndAsync();

        // Read in blocks straight into the float buffer: no second copy of the whole audio in a MemoryStream.
        var stream = proc.StandardOutput.BaseStream;
        var block = new byte[1 << 16];
        var samples = new float[1 << 16];
        var count = 0;
        var carry = 0;
        int read;
        while ((read = stream.Read(block, carry, block.Length - carry)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            var available = carry + read;
            var whole = available / 4;
            if (count + whole > samples.Length)
            {
                Array.Resize(ref samples, Math.Max(samples.Length * 2, count + whole));
            }

            Buffer.BlockCopy(block, 0, samples, count * 4, whole * 4);
            count += whole;
            carry = available - (whole * 4);
            if (carry > 0)
            {
                Buffer.BlockCopy(block, whole * 4, block, 0, carry);
            }
        }

        proc.WaitForExit();
        ct.ThrowIfCancellationRequested();
        if (count != samples.Length)
        {
            Array.Resize(ref samples, count);
        }

        return samples;
    }

    /// <summary>Extract one JPEG thumbnail at <paramref name="seconds"/>.</summary>
    public static bool Thumbnail(string path, double seconds, string outFile, int width = 320, CancellationToken ct = default)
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
        using var registration = KillOnCancel(proc, ct);
        proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        ct.ThrowIfCancellationRequested();
        return proc.ExitCode == 0 && File.Exists(outFile);
    }
}
