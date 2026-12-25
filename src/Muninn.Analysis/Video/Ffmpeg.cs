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

    /// <summary>One of the two series of frames of <see cref="ReadTwoSeries"/>.</summary>
    /// <param name="OnRestart">Forget every frame given so far: the series starts again from the first one. The second series needs it.</param>
    public sealed record FrameSeries(double Fps, int Width, int Height, Action<int, byte[]> OnFrame, Action? OnRestart = null);

    /// <summary>
    /// From this many picture dots times seconds on (two minutes of Full HD, half a minute of 4K) the graphics card decodes: starting it takes a
    /// moment that a short clip does not earn back.
    /// </summary>
    internal const double HardwareFrom = 1920.0 * 1080 * 120;

    /// <summary>One hardware decode at a time: the card's memory is for the models, and for the rest of the screen.</summary>
    private static readonly SemaphoreSlim HardwareSlot = new(1, 1);

    private static readonly Lazy<bool> CudaDecodes = new(ProbeCudaDecode);

    /// <summary>
    /// Two series of frames of one video from a single decode, each with the same filters as <see cref="ReadFrames"/> and so the same frames. Decoding is
    /// nearly all the work of a long or 4K video. The callbacks run on two threads, one per series. <paramref name="load"/> is dots times seconds (see
    /// <see cref="HardwareFrom"/>). The decoders of the standards give the same picture bit by bit, on the card or not; whatever the card cannot do is
    /// decoded by the processor. The second series shares its pipe with whatever a library or a driver may print on its own: that shifts every byte after
    /// it, shows as a piece of a frame left at the end, and then the series is read again alone, as <see cref="ReadFrames"/> does.
    /// </summary>
    /// <param name="program">The ffmpeg to run; tests put another in its place.</param>
    public static (int First, int Second) ReadTwoSeries(string path, FrameSeries first, FrameSeries second, double load = 0, CancellationToken ct = default, string program = "ffmpeg")
    {
        var counts = new int[2];
        var shifted = false;
        if (load >= HardwareFrom && CudaDecodes.Value && HardwareSlot.Wait(0, CancellationToken.None))
        {
            try
            {
                if (ReadTwoSeries(path, first, second, new[] { "-hwaccel", "cuda" }, counts, out shifted, program, ct))
                {
                    return (counts[0], shifted ? Again(path, second, ct) : counts[1]);
                }
            }
            finally
            {
                HardwareSlot.Release();
            }
        }

        // from the start, or from the frame at which the card gave up (what it gave of the second series counts only when it was in its place)
        var before = shifted;
        ReadTwoSeries(path, first, second, Array.Empty<string>(), counts, out shifted, program, ct);
        return (counts[0], before || shifted ? Again(path, second, ct) : counts[1]);
    }

    private static int Again(string path, FrameSeries series, CancellationToken ct)
    {
        (series.OnRestart ?? throw new InvalidOperationException("The second series has to be read again and cannot start over."))();
        return ReadFrames(path, series.Fps, series.Width, series.Height, series.OnFrame, ct: ct);
    }

    /// <summary>Runs one ffmpeg with both series and gives the frames after the first <paramref name="counts"/>, which it moves on. False when ffmpeg ended badly; <paramref name="shifted"/> when the second series did not end with a whole frame.</summary>
    private static bool ReadTwoSeries(string path, FrameSeries first, FrameSeries second, string[] decoder, int[] counts, out bool shifted, string program, CancellationToken ct)
    {
        var left = new int[2];
        var psi = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        // the second series goes through stderr (the only other pipe every system gives a child), so nothing else may be written there
        foreach (var a in new[] { "-loglevel", "quiet", "-nostats", "-nostdin" }.Concat(decoder).Concat(new[] { "-i", path }).Concat(SeriesArgs(first, "pipe:1")).Concat(SeriesArgs(second, "pipe:2")))
        {
            psi.ArgumentList.Add(a);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffmpeg not available");
        using var registration = KillOnCancel(proc, stop.Token);

        void Pump(Stream stream, FrameSeries series, int slot)
        {
            try
            {
                var skip = counts[slot];
                for (var i = 0; ; i++)
                {
                    var buf = new byte[series.Width * series.Height * 3];
                    var read = stream.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
                    if (read < buf.Length)
                    {
                        left[slot] = read;
                        return;
                    }

                    stop.Token.ThrowIfCancellationRequested();
                    if (i >= skip)
                    {
                        series.OnFrame(i, buf);
                        counts[slot] = i + 1;
                    }
                }
            }
            catch (Exception)
            {
                // this consumer threw or the caller cancelled: the other one must not wait for a pipe nobody empties
                stop.Cancel();
                throw;
            }
        }

        var other = Task.Factory.StartNew(() => Pump(proc.StandardOutput.BaseStream, first, 0), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        try
        {
            Pump(proc.StandardError.BaseStream, second, 1);
        }
        catch (Exception ex)
        {
            failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
        }

        try
        {
            other.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (failure is null || (failure.SourceException is OperationCanceledException && ex is not OperationCanceledException))
        {
            failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
        }
        catch (Exception)
        {
            // the first failure is the one reported
        }

        ct.ThrowIfCancellationRequested();
        failure?.Throw();
        proc.WaitForExit();
        shifted = left[1] != 0;
        return proc.ExitCode == 0;
    }

    private static string[] SeriesArgs(FrameSeries s, string output)
    {
        return new[]
        {
            "-an", "-sn", "-vf", $"fps={s.Fps.ToString(CultureInfo.InvariantCulture)},scale={s.Width}:{s.Height}:flags=area",
            "-pix_fmt", "rgb24", "-f", "rawvideo", output,
        };
    }

    private static bool ProbeCudaDecode()
    {
        if (Environment.GetEnvironmentVariable("MUNINN_HW_DECODE") == "0")
        {
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-loglevel", "quiet", "-nostdin", "-init_hw_device", "cuda", "-f", "lavfi", "-i", "color=s=16x16:d=0.1", "-f", "null", "-" })
            {
                psi.ArgumentList.Add(a);
            }

            using var proc = Muninn.Core.Processing.ChildProcesses.Start(psi);
            if (proc is null)
            {
                return false;
            }

            if (proc.WaitForExit(10_000))
            {
                return proc.ExitCode == 0;
            }

            KillQuietly(proc);
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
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
        var samples = new float[1 << 16];
        var count = 0;
        ReadAudioBlocks(path, sampleRate, block =>
        {
            if (count + block.Length > samples.Length)
            {
                Array.Resize(ref samples, Math.Max(samples.Length * 2, count + block.Length));
            }

            block.CopyTo(samples.AsSpan(count));
            count += block.Length;
        }, maxSeconds, ct);
        if (count != samples.Length)
        {
            Array.Resize(ref samples, count);
        }

        return samples;
    }

    /// <summary>The same sound as <see cref="ReadAudio"/> in blocks as they are decoded, for what is measured on the way: the sound of a long video is not kept.</summary>
    public static void ReadAudioBlocks(string path, int sampleRate, Action<ReadOnlySpan<float>> onBlock, double maxSeconds = 0, CancellationToken ct = default)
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
        var stream = proc.StandardOutput.BaseStream;
        var block = new byte[1 << 16];
        var carry = 0;
        int read;
        try
        {
            while ((read = stream.Read(block, carry, block.Length - carry)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                var available = carry + read;
                var whole = available / 4 * 4;
                onBlock(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(block.AsSpan(0, whole)));
                carry = available - whole;
                if (carry > 0)
                {
                    Buffer.BlockCopy(block, whole, block, 0, carry);
                }
            }
        }
        catch (Exception)
        {
            KillQuietly(proc);
            throw;
        }

        proc.WaitForExit();
        ct.ThrowIfCancellationRequested();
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
