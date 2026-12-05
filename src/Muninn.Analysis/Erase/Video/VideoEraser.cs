using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Muninn.Analysis.Imaging;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using SkiaSharp;
using Muninn.Core.Localization;

namespace Muninn.Analysis.Erase.Video;

/// <summary>What ffprobe says about the source, as far as the removal needs it.</summary>
public sealed record VideoProbe(int Width, int Height, string FrameRate, double Fps, double Duration, string Codec, long BitRate, string? AudioCodec, string? ColorSpace, string? ColorPrimaries, string? ColorTransfer, string? ColorRange);

public sealed record VideoEraseProgress(string Stage, double Fraction, double? EtaSeconds);

/// <summary>The masks of a removal over the frames of its range, at the working size.</summary>
public sealed record VideoMasks(int Width, int Height, double Fps, int FrameCount, byte[][] Frames)
{
    /// <summary>Share of the frame the object covers: the average, and the share of the frames where it covers more than <see cref="VideoEraseSettings.LargeCoverage"/>.</summary>
    public (double Mean, double LargeShare, double Peak) Coverage()
    {
        if (Frames.Length == 0)
        {
            return (0, 0, 0);
        }

        var area = (double)Width * Height;
        var shares = Frames.Select(f => MaskOps.Count(f) / area).ToList();
        return (shares.Average(), shares.Count(s => s > VideoEraseSettings.LargeCoverage) / (double)shares.Count, shares.Max());
    }
}

public sealed record VideoEraseOutcome(string File, bool Cached, double Seconds, double VideoSeconds, int FrameCount, int Chunks, double MeanCoverage, double LargeShare);

/// <summary>
/// Removes objects from a video without flicker: follows them (<see cref="MaskTracker"/>), fills the holes in overlapping chunks at a working size with
/// <see cref="IVideoFillRunner"/> (ProPainter propagates what is behind the object along the motion, so the fill agrees from frame to frame) and pastes only
/// the masked region, feathered, into the full-size frames, which are then re-encoded with the source's codec family, frame rate and colour tags and its sound.
/// The result is cached by file, range and masks (<see cref="VideoEraseResult.Key"/>).
/// </summary>
public sealed class VideoEraser
{
    public const int ChunkLength = 48;
    public const int ChunkOverlap = 8;

    private readonly int _chunkLength;
    private readonly int _chunkOverlap;

    private readonly IVideoFillRunner _runner;
    private readonly FrameSegmenter _segment;
    private readonly Action? _releaseSegmenter;

    /// <param name="releaseSegmenter">Called when the object has been followed and before the fill starts, to give the graphics memory back.</param>
    public VideoEraser(IVideoFillRunner runner, FrameSegmenter segment, Action? releaseSegmenter = null, int chunkLength = ChunkLength, int chunkOverlap = ChunkOverlap)
    {
        _chunkLength = chunkLength;
        _chunkOverlap = chunkOverlap;
        _runner = runner;
        _segment = segment;
        _releaseSegmenter = releaseSegmenter;
    }

    public static async Task<VideoProbe> ProbeAsync(string source, CancellationToken ct)
    {
        var result = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-print_format", "json", "-show_streams", "-show_format", source }, cancellationToken: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(result.StdOut);
        var streams = doc.RootElement.GetProperty("streams").EnumerateArray().ToList();
        var video = streams.First(s => s.GetProperty("codec_type").GetString() == "video");
        var audio = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "audio");
        var width = video.GetProperty("width").GetInt32();
        var height = video.GetProperty("height").GetInt32();
        var rotation = 0;
        if (video.TryGetProperty("side_data_list", out var sideData))
        {
            foreach (var item in sideData.EnumerateArray())
            {
                if (item.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Number)
                {
                    rotation = (int)r.GetDouble();
                }
            }
        }

        if (Math.Abs(rotation) % 180 == 90)
        {
            (width, height) = (height, width);
        }

        var rate = Str(video, "avg_frame_rate");
        if (rate is null or "0/0")
        {
            rate = Str(video, "r_frame_rate") ?? "25/1";
        }

        var parts = rate.Split('/');
        var fps = double.Parse(parts[0], CultureInfo.InvariantCulture) / (parts.Length > 1 ? Math.Max(1, double.Parse(parts[1], CultureInfo.InvariantCulture)) : 1);
        var format = doc.RootElement.GetProperty("format");
        var duration = double.Parse(Str(video, "duration") ?? Str(format, "duration") ?? "0", CultureInfo.InvariantCulture);
        _ = long.TryParse(Str(video, "bit_rate") ?? Str(format, "bit_rate"), CultureInfo.InvariantCulture, out var bitRate);
        return new VideoProbe(width, height, rate, fps, duration, Str(video, "codec_name") ?? "h264", bitRate, audio.ValueKind == JsonValueKind.Undefined ? null : Str(audio, "codec_name"), Str(video, "color_space"), Str(video, "color_primaries"), Str(video, "color_transfer"), Str(video, "color_range"));
    }

    private static string? Str(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
    }

    /// <summary>Working size of a frame: at most <see cref="VideoEraseSettings.WorkWidth"/> wide and both sides multiples of 8 (what the filling network wants).</summary>
    public static (int Width, int Height) WorkSize(int width, int height)
    {
        var w = Math.Min(VideoEraseSettings.WorkWidth, width);
        w = Math.Max(64, w / 8 * 8);
        var h = Math.Max(64, (int)Math.Round(w * (double)height / width / 8.0) * 8);
        return (w, h);
    }

    public static int FrameCountOf(double start, double end, double fps, double sourceDuration)
    {
        var last = sourceDuration > 0 ? Math.Min(end, sourceDuration) : end;
        return Math.Max(1, (int)Math.Floor(((last - start) * fps) + 1e-6));
    }

    private static string Work(string cacheDir, string key)
    {
        return System.IO.Path.Combine(cacheDir, "video-erase", "work-" + key);
    }

    /// <summary>Extracts the working-size frames of the range as <c>frames/00000.jpg</c> and returns the folder.</summary>
    private static async Task<string> ExtractWorkFramesAsync(string source, VideoProbe probe, double start, int frames, int w, int h, string dir, CancellationToken ct)
    {
        var target = System.IO.Path.Combine(dir, "frames");
        if (Directory.Exists(target) && Directory.GetFiles(target, "*.jpg").Length == frames)
        {
            return target;
        }

        Directory.CreateDirectory(target);
        await ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[]
            {
                "-v", "error", "-y", "-ss", Sec(start), "-i", source, "-an", "-sn", "-vf", $"fps={probe.FrameRate},scale={w}:{h}:flags=lanczos", "-frames:v", frames.ToString(CultureInfo.InvariantCulture),
                "-q:v", "2", System.IO.Path.Combine(target, "%05d.jpg"),
            },
            cancellationToken: ct).ConfigureAwait(false);

        // ffmpeg numbers from 1; the chunks and ProPainter want 0-based, gap-free names.
        foreach (var file in Directory.GetFiles(target, "*.jpg").OrderBy(f => f, StringComparer.Ordinal))
        {
            var n = int.Parse(System.IO.Path.GetFileNameWithoutExtension(file), CultureInfo.InvariantCulture) - 1;
            File.Move(file, System.IO.Path.Combine(target, n.ToString("D5", CultureInfo.InvariantCulture) + ".jpg"), overwrite: true);
        }

        return target;
    }

    /// <summary>One frame of the source at the working size (cached), for marking the object on it. Returns the file and its size.</summary>
    public static async Task<(string Path, int Width, int Height)> ExtractFrameAsync(string source, double time, string cacheDir, CancellationToken ct)
    {
        var info = new FileInfo(source);
        var probe = await ProbeAsync(source, ct).ConfigureAwait(false);
        var (w, h) = WorkSize(probe.Width, probe.Height);
        var name = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{Sec(time)}|{w}x{h}"));
        var file = System.IO.Path.Combine(cacheDir, "video-erase", "frames", Convert.ToHexString(name).ToLowerInvariant()[..20] + ".jpg");
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            var partial = CacheFile.TempPath(file);
            try
            {
                await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", Sec(Math.Max(0, time)), "-i", source, "-an", "-frames:v", "1", "-vf", $"scale={w}:{h}:flags=lanczos", "-q:v", "2", "-f", "image2", partial }, cancellationToken: ct).ConfigureAwait(false);
                File.Move(partial, file, overwrite: true);
            }
            finally
            {
                CacheFile.DeleteQuietly(partial);
            }
        }

        return (file, w, h);
    }

    private static string Sec(double v)
    {
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The object's masks over the range of <paramref name="ops"/>, one per frame at the working size: followed from the marked frames, all removals together.
    /// Cached next to the result (so the preview's check and the run share it).
    /// </summary>
    public async Task<VideoMasks> TrackAsync(string source, IReadOnlyList<VideoEraseOp> ops, string cacheDir, Action<VideoEraseProgress>? progress, CancellationToken ct)
    {
        var range = VideoEraseResult.Range(ops) ?? throw new ArgumentException("No removals.", nameof(ops));
        var key = VideoEraseResult.Key(source, ops);
        var store = System.IO.Path.Combine(cacheDir, "video-erase", key + ".masks");
        var probe = await ProbeAsync(source, ct).ConfigureAwait(false);
        var frames = FrameCountOf(range.Start, range.End, probe.Fps, probe.Duration);
        var (w, h) = WorkSize(probe.Width, probe.Height);
        if (MaskStore.Load(store, w, h, probe.Fps, frames) is { } known)
        {
            return known;
        }

        var dir = Work(cacheDir, key);
        try
        {
            progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.preparing"), 0, null));
            var framesDir = await ExtractWorkFramesAsync(source, probe, range.Start, frames, w, h, dir, ct).ConfigureAwait(false);
            var paths = Enumerable.Range(0, frames).Select(i => System.IO.Path.Combine(framesDir, i.ToString("D5", CultureInfo.InvariantCulture) + ".jpg")).ToList();
            var union = new byte[frames][];
            var watch = Stopwatch.StartNew();
            for (var o = 0; o < ops.Count; o++)
            {
                var op = ops[o];
                var first = Math.Clamp((int)Math.Round((op.Start - range.Start) * probe.Fps), 0, frames - 1);
                var last = Math.Clamp(((int)Math.Round((op.End - range.Start) * probe.Fps)) - 1, first, frames - 1);
                var keys = op.Keys.Select(k => (Frame: Math.Clamp((int)Math.Round((k.T - range.Start) * probe.Fps), first, last) - first, Mask: Fit(k, w, h))).ToList();
                var slice = paths.GetRange(first, last - first + 1);
                var tracked = MaskTracker.Track(
                    slice,
                    w,
                    h,
                    keys,
                    _segment,
                    (done, total) => progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.tracking"), (o + (done / (double)Math.Max(1, total))) / ops.Count, Eta(watch, (o + (done / (double)Math.Max(1, total))) / ops.Count))),
                    ct);
                for (var i = 0; i < tracked.Length; i++)
                {
                    var target = union[first + i] ??= new byte[w * h];
                    for (var p = 0; p < target.Length; p++)
                    {
                        target[p] |= tracked[i][p];
                    }
                }
            }

            for (var i = 0; i < frames; i++)
            {
                union[i] ??= new byte[w * h];
            }

            var masks = new VideoMasks(w, h, probe.Fps, frames, union);
            MaskStore.Save(store, masks);
            return masks;
        }
        finally
        {
            // The working frames stay for the run that follows (the cache folder is cleaned when the run ends).
        }
    }

    private static byte[] Fit(VideoEraseKey key, int w, int h)
    {
        var mask = MaskOps.Decode(key.Mask, key.MaskWidth, key.MaskHeight);
        return key.MaskWidth == w && key.MaskHeight == h ? mask : MaskOps.Resize(mask, key.MaskWidth, key.MaskHeight, w, h);
    }

    private static double? Eta(Stopwatch watch, double fraction)
    {
        return fraction > 0.02 ? watch.Elapsed.TotalSeconds * (1 - fraction) / fraction : null;
    }

    /// <summary>Runs the removals and returns the cleaned file (cached). <paramref name="progress"/> reports the stage, the overall fraction and an estimate of the seconds left.</summary>
    public async Task<VideoEraseOutcome> RunAsync(string source, IReadOnlyList<VideoEraseOp> ops, string cacheDir, Action<VideoEraseProgress>? progress, CancellationToken ct)
    {
        var range = VideoEraseResult.Range(ops) ?? throw new ArgumentException("No removals.", nameof(ops));
        var key = VideoEraseResult.Key(source, ops);
        var output = VideoEraseResult.FilePath(cacheDir, key);
        var total = Stopwatch.StartNew();
        if (File.Exists(output))
        {
            progress?.Invoke(new VideoEraseProgress("Listo", 1, 0));
            return new VideoEraseOutcome(output, true, 0, range.End - range.Start, 0, 0, 0, 0);
        }

        return await CacheFile.SingleFlightAsync<VideoEraseOutcome>(output, async token =>
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output)!);
            var probe = await ProbeAsync(source, token).ConfigureAwait(false);
            var frames = FrameCountOf(range.Start, range.End, probe.Fps, probe.Duration);
            var dir = Work(cacheDir, key);
            Directory.CreateDirectory(dir);
            var partial = CacheFile.TempPath(output);
            try
            {
                var masks = await TrackAsync(source, ops, cacheDir, p => progress?.Invoke(p with { Fraction = p.Fraction * 0.2 }), token).ConfigureAwait(false);
                _releaseSegmenter?.Invoke();
                var (w, h) = (masks.Width, masks.Height);
                var framesDir = await ExtractWorkFramesAsync(source, probe, range.Start, frames, w, h, dir, token).ConfigureAwait(false);
                var grow = ops.Max(o => o.Grow ?? VideoEraseSettings.DefaultGrow);
                var grown = Grown(masks.Frames, w, h, grow);
                var masked = grown.Select(m => MaskOps.Count(m) > 0).ToList();
                var chunks = VideoChunks.Plan(frames, _chunkLength, _chunkOverlap);
                var outputs = new string[chunks.Count][];
                var fill = Stopwatch.StartNew();
                var worked = 0;
                var toDo = chunks.Count(c => VideoChunks.HasMask(c, masked));
                for (var c = 0; c < chunks.Count; c++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!VideoChunks.HasMask(chunks[c], masked))
                    {
                        continue;
                    }

                    progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.filling", ("done", worked + 1), ("total", toDo)), 0.2 + (0.65 * worked / Math.Max(1, toDo)), Eta(fill, worked / (double)Math.Max(1, toDo)) is { } eta ? eta + 20 : null));
                    outputs[c] = await FillChunkAsync(dir, framesDir, chunks[c], c, grown, w, h, probe.Fps, token).ConfigureAwait(false);
                    worked++;
                }

                progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.pasting"), 0.86, null));
                await PasteAndEncodeAsync(source, probe, range.Start, frames, chunks, outputs, grown, w, h, grow, partial, f => progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.pasting"), 0.86 + (0.14 * f), null)), token).ConfigureAwait(false);
                File.Move(partial, output, overwrite: true);
                var coverage = masks.Coverage();
                progress?.Invoke(new VideoEraseProgress("Listo", 1, 0));
                return new VideoEraseOutcome(output, false, total.Elapsed.TotalSeconds, frames / probe.Fps, frames, chunks.Count, coverage.Mean, coverage.LargeShare);
            }
            finally
            {
                CacheFile.DeleteQuietly(partial);
                try
                {
                    if (Environment.GetEnvironmentVariable("MUNINN_KEEP_WORK") != "1")
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                }
                catch (IOException)
                {
                    // best effort: the folder is rebuilt on the next run
                }
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The masks the fill uses: each frame's mask joined with its neighbours' (a moving limb leaves a blur and the follower lags a little) and then grown.
    /// Frames without an object stay empty.
    /// </summary>
    public static byte[][] Grown(IReadOnlyList<byte[]> masks, int w, int h, double grow)
    {
        var result = new byte[masks.Count][];
        for (var i = 0; i < masks.Count; i++)
        {
            if (MaskOps.Count(masks[i]) == 0)
            {
                result[i] = masks[i];
                continue;
            }

            var joined = (byte[])masks[i].Clone();
            foreach (var j in new[] { i - 1, i + 1 })
            {
                if (j < 0 || j >= masks.Count)
                {
                    continue;
                }

                for (var p = 0; p < joined.Length; p++)
                {
                    joined[p] |= masks[j][p];
                }
            }

            result[i] = MaskOps.Dilate(joined, w, h, grow);
        }

        return result;
    }

    private async Task<string[]> FillChunkAsync(string dir, string framesDir, VideoChunk chunk, int index, byte[][] grown, int w, int h, double fps, CancellationToken ct)
    {
        var chunkDir = System.IO.Path.Combine(dir, $"chunk{index:D3}");
        var inFrames = System.IO.Path.Combine(chunkDir, "frames");
        var inMasks = System.IO.Path.Combine(chunkDir, "masks");
        var outDir = System.IO.Path.Combine(chunkDir, "out");
        Directory.CreateDirectory(inFrames);
        Directory.CreateDirectory(inMasks);
        for (var i = 0; i < chunk.Length; i++)
        {
            var name = i.ToString("D5", CultureInfo.InvariantCulture);
            File.Copy(System.IO.Path.Combine(framesDir, (chunk.Start + i).ToString("D5", CultureInfo.InvariantCulture) + ".jpg"), System.IO.Path.Combine(inFrames, name + ".jpg"), overwrite: true);
            WriteMask(System.IO.Path.Combine(inMasks, name + ".png"), grown[chunk.Start + i], w, h);
        }

        var files = await _runner.FillAsync(inFrames, inMasks, outDir, chunk.Length, fps, ct).ConfigureAwait(false);
        if (files.Count != chunk.Length)
        {
            throw new InvalidOperationException($"El relleno ha devuelto {files.Count} fotogramas en vez de {chunk.Length}.");
        }

        return files.ToArray();
    }

    private static void WriteMask(string path, byte[] mask, int w, int h)
    {
        var gray = new byte[w * h];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = mask[i] != 0 ? (byte)255 : (byte)0;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        Marshal.Copy(gray, 0, bitmap.GetPixels(), gray.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static byte[] ReadRgb(string path, int w, int h)
    {
        using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidOperationException("No se puede leer " + path);
        using var rgba = bitmap.Width == w && bitmap.Height == h && bitmap.ColorType == SKColorType.Rgba8888 ? bitmap.Copy() : bitmap.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888), SKSamplingOptions.Default) ?? throw new InvalidOperationException("No se puede ajustar " + path);
        var bytes = new byte[w * h * 4];
        Marshal.Copy(rgba.GetPixels(), bytes, 0, bytes.Length);
        var rgb = new byte[w * h * 3];
        for (int i = 0, s = 0, d = 0; i < w * h; i++, s += 4, d += 3)
        {
            rgb[d] = bytes[s];
            rgb[d + 1] = bytes[s + 1];
            rgb[d + 2] = bytes[s + 2];
        }

        return rgb;
    }

    /// <summary>ffmpeg arguments that encode raw RGB frames read from stdin the way the source was (codec family, frame rate, colour tags) and copy its sound.</summary>
    public static List<string> EncodeArguments(VideoProbe probe, string source, double start, double duration, int width, int height, string output)
    {
        var hevc = probe.Codec is "hevc" or "h265";
        var args = new List<string>
        {
            "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", $"{width}x{height}", "-r", probe.FrameRate, "-i", "-",
            "-ss", Sec(start), "-t", Sec(duration), "-i", source, "-map", "0:v", "-map", "1:a:0?",
            "-c:v", hevc ? "libx265" : "libx264", "-preset", "medium", "-crf", hevc ? "17" : "14", "-pix_fmt", "yuv420p",
        };
        if (hevc)
        {
            args.AddRange(new[] { "-tag:v", "hvc1", "-x265-params", "log-level=error" });
        }

        AddTag(args, "-colorspace", probe.ColorSpace);
        AddTag(args, "-color_primaries", probe.ColorPrimaries);
        AddTag(args, "-color_trc", probe.ColorTransfer);
        AddTag(args, "-color_range", probe.ColorRange);
        if (probe.AudioCodec is "aac" or "mp3" or "ac3")
        {
            args.AddRange(new[] { "-c:a", "copy" });
        }
        else if (probe.AudioCodec is not null)
        {
            args.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
        }

        args.AddRange(new[] { "-sn", "-movflags", "+faststart", "-f", "mp4", output });
        return args;
    }

    private static void AddTag(List<string> args, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && value is not ("unknown" or "unspecified"))
        {
            args.Add(name);
            args.Add(value);
        }
    }

    private static async Task PasteAndEncodeAsync(string source, VideoProbe probe, double start, int frames, List<VideoChunk> chunks, string[][] outputs, byte[][] masks, int w, int h, double grow, string target, Action<double> progress, CancellationToken ct)
    {
        var decoder = Start("ffmpeg", new[] { "-v", "error", "-nostdin", "-ss", Sec(start), "-i", source, "-an", "-sn", "-vf", $"fps={probe.FrameRate}", "-frames:v", frames.ToString(CultureInfo.InvariantCulture), "-f", "rawvideo", "-pix_fmt", "rgb24", "-" }, redirectIn: false);
        var encoder = Start("ffmpeg", EncodeArguments(probe, source, start, frames / probe.Fps, probe.Width, probe.Height, target), redirectIn: true);
        var decoderErr = decoder.StandardError.ReadToEndAsync(ct);
        var encoderErr = encoder.StandardError.ReadToEndAsync(ct);
        using var registration = ct.Register(() =>
        {
            Kill(decoder);
            Kill(encoder);
        });
        try
        {
            var frameBytes = probe.Width * probe.Height * 3;
            var buffer = new byte[frameBytes];
            var feather = Math.Max(2.0, 0.75 * grow);
            var cache = new Dictionary<string, byte[]>();
            var input = decoder.StandardOutput.BaseStream;
            var sink = encoder.StandardInput.BaseStream;
            for (var f = 0; f < frames; f++)
            {
                ct.ThrowIfCancellationRequested();
                var read = 0;
                while (read < frameBytes)
                {
                    var n = await input.ReadAsync(buffer.AsMemory(read, frameBytes - read), ct).ConfigureAwait(false);
                    if (n == 0)
                    {
                        break;
                    }

                    read += n;
                }

                if (read < frameBytes)
                {
                    throw new InvalidOperationException($"El vídeo ha terminado en el fotograma {f} de {frames}.");
                }

                if (MaskOps.Count(masks[f]) > 0 && VideoPasteBack.Prepare(masks[f], w, h, feather) is { } prepared)
                {
                    var filled = BlendedFill(chunks, outputs, f, w, h, cache);
                    VideoPasteBack.Blend(buffer, probe.Width, probe.Height, filled, prepared);
                }

                await sink.WriteAsync(buffer.AsMemory(0, frameBytes), ct).ConfigureAwait(false);
                if (f % 8 == 0)
                {
                    progress(f / (double)frames);
                }
            }

            encoder.StandardInput.Close();
            await encoder.WaitForExitAsync(ct).ConfigureAwait(false);
            if (encoder.ExitCode != 0)
            {
                throw new InvalidOperationException("ffmpeg no ha podido codificar el resultado: " + (await encoderErr.ConfigureAwait(false)).Trim());
            }
        }
        finally
        {
            Kill(decoder);
            Kill(encoder);
            decoder.Dispose();
            encoder.Dispose();
            _ = decoderErr;
        }
    }

    private static byte[] BlendedFill(List<VideoChunk> chunks, string[][] outputs, int frame, int w, int h, Dictionary<string, byte[]> cache)
    {
        var parts = VideoChunks.Weights(chunks, frame).Where(p => outputs[p.Chunk] is not null).ToList();
        if (parts.Count == 0)
        {
            throw new InvalidOperationException($"Ningún relleno cubre el fotograma {frame}.");
        }

        var sum = parts.Sum(p => p.Weight);
        var layers = parts.Select(p => (Data: Load(outputs[p.Chunk][frame - chunks[p.Chunk].Start], w, h, cache), Weight: p.Weight / sum)).ToList();
        if (layers.Count == 1)
        {
            return layers[0].Data;
        }

        var result = new byte[w * h * 3];
        for (var i = 0; i < result.Length; i++)
        {
            double v = 0;
            foreach (var (data, weight) in layers)
            {
                v += data[i] * weight;
            }

            result[i] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }

        return result;
    }

    private static byte[] Load(string path, int w, int h, Dictionary<string, byte[]> cache)
    {
        if (cache.TryGetValue(path, out var known))
        {
            return known;
        }

        // Overlapping chunks are read twice in a row; keep only the few most recent frames.
        if (cache.Count > 24)
        {
            cache.Clear();
        }

        return cache[path] = ReadRgb(path, w, h);
    }

    private static Process Start(string tool, IEnumerable<string> arguments, bool redirectIn)
    {
        var info = new ProcessStartInfo(Muninn.Core.Platforms.ToolLocator.Resolve(tool))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (!redirectIn)
        {
            info.RedirectStandardInput = true;
        }

        foreach (var a in arguments)
        {
            info.ArgumentList.Add(a);
        }

        return Process.Start(info) ?? throw new InvalidOperationException("No se puede iniciar " + tool);
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // already gone
        }
    }
}

/// <summary>Masks of a tracked removal kept as run-length text next to the result.</summary>
public static class MaskStore
{
    public static void Save(string path, VideoMasks masks)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var partial = CacheFile.TempPath(path);
        File.WriteAllLines(partial, new[] { $"{masks.Width} {masks.Height} {masks.Fps.ToString("0.####", CultureInfo.InvariantCulture)} {masks.FrameCount}" }.Concat(masks.Frames.Select(MaskOps.Encode)));
        File.Move(partial, path, overwrite: true);
    }

    public static VideoMasks? Load(string path, int w, int h, double fps, int frames)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var lines = File.ReadAllLines(path);
        var head = lines.FirstOrDefault()?.Split(' ');
        if (head is not { Length: 4 } || int.Parse(head[0], CultureInfo.InvariantCulture) != w || int.Parse(head[1], CultureInfo.InvariantCulture) != h || int.Parse(head[3], CultureInfo.InvariantCulture) != frames || lines.Length != frames + 1)
        {
            return null;
        }

        return new VideoMasks(w, h, fps, frames, lines.Skip(1).Select(l => MaskOps.Decode(l, w, h)).ToArray());
    }
}
