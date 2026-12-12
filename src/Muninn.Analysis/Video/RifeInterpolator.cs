using System.Diagnostics;
using System.Globalization;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Runtime;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Analysis.Video;

/// <summary>
/// Frame interpolation with RIFE (Practical-RIFE 4.25 lite, MIT, ONNX export recorded in tools/export-models/MODELS.md) for smooth slow motion and
/// frame-rate up-conversion. ffmpeg decodes the clip's picture up to the scale step, every output frame is taken from the source at its exact
/// position (an in-between frame at timestep t, or a source frame untouched when it falls on one), and ffmpeg encodes the stage file. Scene cuts are
/// never interpolated across. Runs on CUDA when it loads, on the CPU otherwise.
/// </summary>
public sealed class RifeInterpolator : IMotionInterpolator
{
    public const string ModelFile = "rife_v425lite.onnx";

    private readonly OnnxRuntimeFactory _factory;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly IdleModel<InferenceSession> _model;

    public RifeInterpolator(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public bool Available => ModelLocator.HasModel(ModelFile);

    /// <summary>Output frames per second of the last stage that was computed (for the timing report).</summary>
    public double LastFps { get; private set; }

    public async Task<string?> RenderStageAsync(Clip clip, OutputSettings output, int frames, VideoPrep prep, string cacheDir, CancellationToken ct)
    {
        if (prep.Erased is { } erased)
        {
            // Retime the copy without the removed objects, not the original: the window is read from the same place the plain chain would read it.
            clip = clip with { Source = erased.File, In = erased.Offset };
        }

        var sourceFps = await MotionInterpolation.SourceFpsAsync(clip.Source, ct).ConfigureAwait(false);
        if (!MotionInterpolation.NeedsStage(clip, output, sourceFps, Available))
        {
            return null;
        }

        var stageFrames = MotionInterpolation.StageFrames(clip, frames);
        var chain = VideoFx.BuildFilter(clip, output, prep, stageOnly: true);
        var file = MotionInterpolation.StagePath(clip, output, stageFrames, chain, cacheDir);
        if (File.Exists(file))
        {
            return file;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await CacheFile.SingleFlightAsync(file, async token =>
        {
            if (File.Exists(file))
            {
                return true;
            }

            await _one.WaitAsync(token).ConfigureAwait(false);
            var partial = CacheFile.TempPath(file);
            try
            {
                await Task.Run(() => Render(clip, output, stageFrames, chain, sourceFps, partial, token), token).ConfigureAwait(false);
                File.Move(partial, file, overwrite: true);
            }
            finally
            {
                _one.Release();
                CacheFile.DeleteQuietly(partial);
            }

            return true;
        }, ct).ConfigureAwait(false);
        return file;
    }

    private static string F(double v)
    {
        return v.ToString("F3", CultureInfo.InvariantCulture);
    }

    private static Process StartFfmpeg(IEnumerable<string> args, bool input)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = !input, RedirectStandardInput = input, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        return ChildProcesses.Start(info) ?? throw new InvalidOperationException("Cannot start ffmpeg.");
    }

    private static void Kill(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static bool ReadFrame(Stream stream, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0)
            {
                return false;
            }

            read += n;
        }

        return true;
    }

    /// <summary>Size of the picture the chain produces (one frame through ffmpeg).</summary>
    private static async Task<(int Width, int Height)> ProbeSizeAsync(Clip clip, string chain, string probeFile, CancellationToken ct)
    {
        try
        {
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[] { "-v", "error", "-y", "-ss", F(clip.In), "-i", clip.Source, "-an", "-sn", "-vf", chain, "-frames:v", "1", "-compression_level", "0", probeFile },
                cancellationToken: ct).ConfigureAwait(false);
            var size = Muninn.Core.Media.PhotoNormalizer.ReadPngSize(probeFile);
            return (size.Width, size.Height);
        }
        finally
        {
            CacheFile.DeleteQuietly(probeFile);
        }
    }

    private void Render(Clip clip, OutputSettings output, int stageFrames, string chain, double sourceFps, string partial, CancellationToken ct)
    {
        var edit = VideoFx.EditOf(clip);
        // The stage is made forward; a reversed clip is flipped by the tail of the filter chain.
        var forward = clip with { Video = edit with { Reverse = false }, Speed = null, Stabilize = null, Freeze = null };
        var (width, height) = ProbeSizeAsync(clip, chain, partial + ".probe.png", ct).GetAwaiter().GetResult();
        var rate = $"{output.Fps.Num}/{output.Fps.Den}";
        var last = VideoFx.SourceTimeAt(forward, Math.Max(0, (stageFrames - 1) / output.Fps.Value)) - clip.In;
        var window = Math.Max(1.0, last + 1.0);

        using var decoder = StartFfmpeg(
            new[] { "-v", "error", "-ss", F(clip.In), "-t", F(window), "-i", clip.Source, "-an", "-sn", "-vf", chain, "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1" },
            input: false);
        using var encoder = StartFfmpeg(
            new[]
            {
                "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", $"{width}x{height}", "-framerate", rate, "-i", "pipe:0",
                "-vf", "scale=out_color_matrix=bt709:out_range=tv:flags=lanczos,format=yuv420p",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "10", "-pix_fmt", "yuv420p",
                "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                "-movflags", "+faststart", "-f", "mp4", partial,
            },
            input: true);
        var decoderErrors = decoder.StandardError.ReadToEndAsync(ct);
        var encoderErrors = encoder.StandardError.ReadToEndAsync(ct);
        using var registration = ct.Register(() =>
        {
            Kill(decoder);
            Kill(encoder);
        });

        var lease = _model.Use();
        try
        {
            var ranOut = false;
            var session = lease.Value;
            var tiles = RifeMath.Tiles(width, height);
            var size = width * height * 3;
            var input = decoder.StandardOutput.BaseStream;
            var sink = encoder.StandardInput.BaseStream;

            // Window of two source frames: previous (index prevIndex) and next; cutBefore says whether a scene cut lies between them.
            byte[]? previous = null;
            byte[]? next = null;
            var nextIndex = -1;
            var cut = false;
            var ended = false;
            var timer = Stopwatch.StartNew();

            bool Advance()
            {
                if (ended)
                {
                    return false;
                }

                var buffer = previous ?? new byte[size];
                if (!ReadFrame(input, buffer))
                {
                    ended = true;
                    return false;
                }

                // Slide the window: what was next becomes previous, the new frame is next (the old previous buffer is reused for it).
                previous = next;
                next = buffer;
                nextIndex++;
                cut = previous is not null && RifeMath.IsCut(RifeMath.Difference(previous, next, width, height));
                return true;
            }

            var work = new byte[size];
            for (var j = 0; j < stageFrames; j++)
            {
                ct.ThrowIfCancellationRequested();
                var seconds = VideoFx.SourceTimeAt(forward, j / output.Fps.Value) - clip.In;
                var position = MotionInterpolation.Position(seconds, sourceFps, 0);
                // Read until the window holds the frame at position.Index (previous) and the one after it (next).
                while (nextIndex < position.Index + 1 && Advance())
                {
                }

                byte[] frame;
                if (nextIndex < position.Index + 1)
                {
                    // The source ran out: hold its last frame (checked below: a decoder that died is an error, not a frozen ending).
                    ranOut = true;
                    frame = next ?? previous ?? work;
                }
                else if (position.IsWhole)
                {
                    frame = previous!;
                }
                else if (cut)
                {
                    frame = position.T < 0.5 ? previous! : next!;
                }
                else
                {
                    try
                    {
                        Interpolate(session, tiles, previous!, next!, width, height, (float)position.T, work);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && Failures.IsGpuOutOfMemory(ex) && !_model.OnCpu)
                    {
                        // The card ran out half way (another job took it): the rest of the stage runs on the processor instead of failing the export.
                        Console.Error.WriteLine("[rife] no room on the graphics card, going on on the CPU");
                        lease.Dispose();
                        lease = _model.FallBackToCpu();
                        session = lease.Value;
                        Interpolate(session, tiles, previous!, next!, width, height, (float)position.T, work);
                    }

                    frame = work;
                }

                try
                {
                    sink.Write(frame, 0, size);
                }
                catch (IOException)
                {
                    // The encoder died (a full disk, a missing encoder): its own words say why, not «Broken pipe».
                    Kill(decoder);
                    encoder.WaitForExit(5000);
                    throw new ToolFailedException("ffmpeg", encoder.HasExited ? encoder.ExitCode : -1, "ffmpeg (slow-motion encoder)", Tail(encoderErrors), clip.Source);
                }

                if (j % 4 == 3 || j == stageFrames - 1)
                {
                    MotionInterpolation.ReportProgress(clip.Id, (j + 1) / (double)stageFrames);
                }
            }

            if (ranOut && decoder.WaitForExit(5000) && decoder.ExitCode != 0)
            {
                Kill(encoder);
                throw new ToolFailedException("ffmpeg", decoder.ExitCode, "ffmpeg (slow-motion decoder)", Tail(decoderErrors), clip.Source);
            }

            sink.Flush();
            encoder.StandardInput.Close();
            // Stop the decoder (it may have more frames than the stage needs) and wait for the encoder to finish the file.
            Kill(decoder);
            encoder.WaitForExit();
            LastFps = stageFrames / Math.Max(0.001, timer.Elapsed.TotalSeconds);
            Console.Error.WriteLine($"[rife] {stageFrames} frames {width}x{height} in {timer.Elapsed.TotalSeconds:F1} s ({LastFps:F1} fps) on {_factory.DeviceDescription}{(_factory.UsesGpu ? string.Empty : " (" + _factory.CudaUnavailableReason + ")")}");
            if (encoder.ExitCode != 0)
            {
                throw new ToolFailedException("ffmpeg", encoder.ExitCode, "ffmpeg (slow-motion encoder)", Tail(encoderErrors), clip.Source);
            }

            _ = decoderErrors;
        }
        finally
        {
            lease.Dispose();
        }
    }

    /// <summary>What a finished ffmpeg wrote on its error output (empty when it cannot be read).</summary>
    private static string Tail(Task<string> errors)
    {
        try
        {
            return errors.Wait(TimeSpan.FromSeconds(5)) ? errors.Result.Trim() : string.Empty;
        }
        catch (AggregateException)
        {
            return string.Empty;
        }
    }

    private static void Interpolate(InferenceSession session, IReadOnlyList<RifeTile> tiles, byte[] a, byte[] b, int width, int height, float t, byte[] result)
    {
        var timestep = new float[] { t };
        foreach (var tile in tiles)
        {
            var pw = RifeMath.PadTo(tile.InWidth);
            var ph = RifeMath.PadTo(tile.InHeight);
            var plane = pw * ph;
            var first = RifeMath.ToPlanar(a, width, height, tile.InX, tile.InY, tile.InWidth, tile.InHeight, pw, ph);
            var second = RifeMath.ToPlanar(b, width, height, tile.InX, tile.InY, tile.InWidth, tile.InHeight, pw, ph);
            using var img0 = OrtValue.CreateTensorValueFromMemory(first, new long[] { 1, 3, ph, pw });
            using var img1 = OrtValue.CreateTensorValueFromMemory(second, new long[] { 1, 3, ph, pw });
            using var step = OrtValue.CreateTensorValueFromMemory(timestep, new long[] { 1, 1, 1, 1 });
            using var runOptions = new RunOptions();
            using var outputs = session.Run(runOptions, new[] { "img0", "img1", "timestep" }, new[] { img0, img1, step }, new[] { "frame" });
            var span = outputs[0].GetTensorDataAsSpan<float>();
            for (var y = 0; y < tile.CoreHeight; y++)
            {
                var sy = tile.CoreY - tile.InY + y;
                for (var x = 0; x < tile.CoreWidth; x++)
                {
                    var sx = tile.CoreX - tile.InX + x;
                    var o = (sy * pw) + sx;
                    var d = (((tile.CoreY + y) * width) + tile.CoreX + x) * 3;
                    result[d] = RifeMath.ToByte(span[o]);
                    result[d + 1] = RifeMath.ToByte(span[plane + o]);
                    result[d + 2] = RifeMath.ToByte(span[(2 * plane) + o]);
                }
            }
        }
    }
}
