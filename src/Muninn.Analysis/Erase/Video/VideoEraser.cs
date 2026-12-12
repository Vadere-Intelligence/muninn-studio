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
public sealed record VideoMasks(int Width, int Height, double Fps, int FrameCount, byte[][] Frames, bool[]? Flagged = null)
{
    /// <summary>Frames where the identity check gave up following the object (it looked like somebody else): their mask is empty.</summary>
    public IReadOnlyList<int> FlaggedFrames => Flagged is null ? Array.Empty<int>() : Enumerable.Range(0, Flagged.Length).Where(i => Flagged[i]).ToList();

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

/// <param name="QualityFlagged">Frames (0-based within the range) whose fill the quality gate could not make good: the interface tells the user to look at them.</param>
/// <param name="GatedFrames">Frames where the gate replaced part of the fill by a better one.</param>
public sealed record VideoEraseOutcome(string File, bool Cached, double Seconds, double VideoSeconds, int FrameCount, int Chunks, double MeanCoverage, double LargeShare, bool UsedProPainter = false, IReadOnlyList<int>? QualityFlagged = null, int GatedFrames = 0);

/// <summary>
/// Removes objects from a video without flicker: follows them (<see cref="MaskTracker"/>), fills the holes in overlapping chunks at a working size with
/// <see cref="IVideoFillRunner"/> (ProPainter propagates what is behind the object along the motion, so the fill agrees from frame to frame) and pastes only
/// the masked region, feathered, into the full-size frames, which are then re-encoded with the source's codec family, frame rate and colour tags and its sound.
/// The result is cached by file, range and masks (<see cref="VideoEraseResult.Key"/>).
/// </summary>
public sealed class VideoEraser
{
    /// <summary>Largest camera travel over the range (share of the frame width) for which the clean plate is trusted.</summary>
    public const double StaticTravel = 0.10;

    /// <summary>Largest camera travel (share of the width) for which the clean plate is trusted when every person is cut out and the camera is followed with a homography.</summary>
    public const double WarpedTravel = 0.45;

    public const int ChunkLength = 48;
    public const int ChunkOverlap = 8;

    private readonly int _chunkLength;
    private readonly int _chunkOverlap;

    private readonly IVideoFillRunner? _runner;
    private readonly FrameSegmenter _segment;
    private readonly Action? _releaseSegmenter;
    private readonly bool _videoTracker;
    private readonly ISceneAnalyzer? _scene;
    private readonly IVideoFillRunner? _alternate;

    /// <param name="runner">The fill that follows motion (ProPainter), or null: then static backgrounds are rebuilt from other frames only and what no frame shows is smoothed over.</param>
    /// <param name="releaseSegmenter">Called when the object has been followed and before the fill starts, to give the graphics memory back.</param>
    public VideoEraser(IVideoFillRunner? runner, FrameSegmenter segment, Action? releaseSegmenter = null, int chunkLength = ChunkLength, int chunkOverlap = ChunkOverlap, bool videoTracker = true, ISceneAnalyzer? scene = null, IVideoFillRunner? alternate = null)
    {
        _alternate = alternate;
        _scene = scene;
        _videoTracker = videoTracker;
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

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> PacketCounts = new(StringComparer.Ordinal);

    /// <summary>Frames of the video stream itself (ffprobe counts its packets), or 0 when it cannot be told. The container's duration also covers a longer audio track, so it cannot be trusted for this.</summary>
    public static async Task<int> CountVideoFramesAsync(string source, CancellationToken ct)
    {
        var info = new FileInfo(source);
        var cacheKey = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (PacketCounts.TryGetValue(cacheKey, out var known))
        {
            return known;
        }

        var result = await ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-count_packets", "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", source }, cancellationToken: ct).ConfigureAwait(false);
        var count = result.ExitCode == 0 && int.TryParse(result.StdOut.Trim().Split(',')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        PacketCounts[cacheKey] = count;
        return count;
    }

    /// <summary>Frames of the range that the video stream really has: <see cref="FrameCountOf"/>, clamped to what is left of the stream after the start.</summary>
    public static async Task<int> FramesInRangeAsync(string source, VideoProbe probe, double start, double end, CancellationToken ct)
    {
        var frames = FrameCountOf(start, end, probe.Fps, probe.Duration);
        var total = await CountVideoFramesAsync(source, ct).ConfigureAwait(false);
        if (total > 0)
        {
            frames = Math.Max(1, Math.Min(frames, total - (int)Math.Round(start * probe.Fps)));
        }

        return frames;
    }

    /// <summary>Stops before the work starts when the range is longer than a removal can cover or the disk cannot hold its temporary frames.</summary>
    public static void EnsureCanRun(VideoProbe probe, int frames, string cacheDir)
    {
        var allowed = Math.Min(VideoEraseSettings.MaxSeconds, VideoEraseSettings.MaxFrames / Math.Max(1.0, probe.Fps));
        if (frames > VideoEraseSettings.MaxFrames || (frames / probe.Fps) > VideoEraseSettings.MaxSeconds + 0.3)
        {
            throw new InvalidOperationException(Loc.T("analysis.erase.tooLong", ("seconds", (frames / probe.Fps).ToString("0.#", CultureInfo.InvariantCulture)), ("max", allowed.ToString("0.#", CultureInfo.InvariantCulture))));
        }

        // The raw copy of the range (RGB at the source's size) is the big file; the plate, the extra frames and the result need about as much again.
        var needed = (long)(frames * (double)probe.Width * probe.Height * 3 * 1.5) + (200L << 20);
        long? free = null;
        try
        {
            Directory.CreateDirectory(cacheDir);
            free = new DriveInfo(System.IO.Path.GetFullPath(cacheDir)).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // cannot tell: go on
        }

        if (free is { } available && available < needed)
        {
            throw new InvalidOperationException(Loc.T("analysis.erase.noDisk", ("needed", ((needed >> 20) / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)), ("free", ((available >> 20) / 1024.0).ToString("0.#", CultureInfo.InvariantCulture))));
        }
    }

    /// <summary>Deletes the temporary work folders and half-written files left behind (a killed backend, a closed dialog). <paramref name="keep"/> is the key of the job about to use its folder; folders newer than <paramref name="minAge"/> are left alone.</summary>
    public static void SweepOrphans(string cacheDir, string? keep = null, TimeSpan? minAge = null)
    {
        var root = System.IO.Path.Combine(cacheDir, "video-erase");
        if (!Directory.Exists(root))
        {
            return;
        }

        var limit = DateTime.UtcNow - (minAge ?? TimeSpan.Zero);
        foreach (var dir in Directory.GetDirectories(root, "work-*"))
        {
            if (keep is not null && System.IO.Path.GetFileName(dir) == "work-" + keep)
            {
                continue;
            }

            // A job of another window (another backend process) that is still running: never pulled from under it, however old its files.
            if (OwnedByAnotherLiveProcess(ReadOwner(dir)))
            {
                continue;
            }

            try
            {
                var newest = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => File.GetLastWriteTimeUtc(f)).DefaultIfEmpty(Directory.GetLastWriteTimeUtc(dir)).Max();
                if (newest < limit)
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // in use or locked: leave it
            }
        }

        foreach (var file in Directory.EnumerateFiles(root, "*.part*"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < limit && !OwnedByAnotherLiveProcess(PartOwner(file)))
                {
                    File.Delete(file);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // in use: leave it
            }
        }
    }

    private const string OwnerFile = "owner.pid";

    /// <summary>The work folder of a job, created and marked with the id of this process (so another window's sweep leaves it alone).</summary>
    private static string Work(string cacheDir, string key)
    {
        var dir = System.IO.Path.Combine(cacheDir, "video-erase", "work-" + key);
        Directory.CreateDirectory(dir);
        File.WriteAllText(System.IO.Path.Combine(dir, OwnerFile), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        return dir;
    }

    private static int? ReadOwner(string dir)
    {
        try
        {
            var file = System.IO.Path.Combine(dir, OwnerFile);
            return File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ? pid : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The process that writes a half-written file (<see cref="CacheFile.TempPath"/>: <c>name.pid.guid.part.ext</c>).</summary>
    private static int? PartOwner(string file)
    {
        var name = System.IO.Path.GetFileName(file);
        var at = name.LastIndexOf(".part", StringComparison.Ordinal);
        var parts = at > 0 ? name[..at].Split('.') : Array.Empty<string>();
        return parts.Length >= 3 && int.TryParse(parts[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ? pid : null;
    }

    /// <summary>True when <paramref name="pid"/> is another process that is still running. This process's own jobs are guarded by the callers' gate.</summary>
    internal static bool OwnedByAnotherLiveProcess(int? pid)
    {
        if (pid is not { } id || id == Environment.ProcessId || id <= 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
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

        if (Directory.GetFiles(target, "*.jpg").Length < frames)
        {
            throw new InvalidOperationException(Loc.T("analysis.erase.fewFrames", ("expected", frames.ToString(CultureInfo.InvariantCulture)), ("found", Directory.GetFiles(target, "*.jpg").Length.ToString(CultureInfo.InvariantCulture))));
        }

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
        var frames = await FramesInRangeAsync(source, probe, range.Start, range.End, ct).ConfigureAwait(false);
        var (w, h) = WorkSize(probe.Width, probe.Height);
        if (MaskStore.Load(store, w, h, probe.Fps, frames) is { } known)
        {
            return known;
        }

        EnsureCanRun(probe, frames, cacheDir);
        var dir = Work(cacheDir, key);
        try
        {
            progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.preparing"), 0, null));
            var framesDir = await ExtractWorkFramesAsync(source, probe, range.Start, frames, w, h, dir, ct).ConfigureAwait(false);
            var paths = Enumerable.Range(0, frames).Select(i => System.IO.Path.Combine(framesDir, i.ToString("D5", CultureInfo.InvariantCulture) + ".jpg")).ToList();
            var union = new byte[frames][];
            var flagged = new bool[frames];
            var watch = Stopwatch.StartNew();
            for (var o = 0; o < ops.Count; o++)
            {
                var op = ops[o];
                var first = Math.Clamp((int)Math.Round((op.Start - range.Start) * probe.Fps), 0, frames - 1);
                var last = Math.Clamp(((int)Math.Round((op.End - range.Start) * probe.Fps)) - 1, first, frames - 1);
                var keys = op.Keys.Select(k => (Frame: Math.Clamp((int)Math.Round((k.T - range.Start) * probe.Fps), first, last) - first, Mask: Fit(k, w, h))).ToList();
                var slice = paths.GetRange(first, last - first + 1);
                var keyFrames = keys.Select(k => k.Frame).ToList();
                byte[][] tracked;
                Func<byte[][]> followFrameByFrame = () => MaskTracker.Track(
                    slice,
                    w,
                    h,
                    keys,
                    _segment,
                    (done, total) => progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.tracking"), (o + (done / (double)Math.Max(1, total))) / ops.Count, Eta(watch, (o + (done / (double)Math.Max(1, total))) / ops.Count))),
                    ct);
                if (_videoTracker && Sam2VideoTracker.Available)
                {
                    progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.tracking"), o / (double)ops.Count, null));
                    try
                    {
                        tracked = await Sam2VideoTracker.TrackAsync(slice, w, h, keys, System.IO.Path.Combine(dir, "sam2-" + o.ToString(CultureInfo.InvariantCulture)), ct).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException) when (!ct.IsCancellationRequested)
                    {
                        // The SAM 2 process died (out of memory on a long range, a broken environment): follow the object frame by frame instead of failing the whole removal.
                        TryDelete(System.IO.Path.Combine(dir, "sam2-" + o.ToString(CultureInfo.InvariantCulture)));
                        tracked = followFrameByFrame();
                    }
                }
                else
                {
                    tracked = followFrameByFrame();
                }

                // Whatever tracked it, never go on with a cut-out that looks like somebody else.
                var sliceRef = slice;
                var guard = IdentityGuard.Check(i => ReadRgb(sliceRef[i], w, h), tracked, w, h, keyFrames);
                // The frames the check gave up are not left alone: the person must stay gone. The tracker's own cut-out is used where it is where the object was and about as big (the check
                // distrusts a person who is half hidden because he no longer looks like himself), else the nearest accepted mask is carried over, grown.
                tracked = IdentityGuard.Bridge(guard.Masks, guard.Flagged, w, h, tracked);
                for (var i = 0; i < guard.Flagged.Length; i++)
                {
                    flagged[first + i] |= guard.Flagged[i];
                }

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

            var masks = new VideoMasks(w, h, probe.Fps, frames, union, flagged);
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
            progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.done"), 1, 0));
            return new VideoEraseOutcome(output, true, 0, range.End - range.Start, 0, 0, 0, 0, QualityFlagged: ReadFlags(output));
        }

        return await CacheFile.SingleFlightAsync<VideoEraseOutcome>(output, async token =>
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output)!);
            var probe = await ProbeAsync(source, token).ConfigureAwait(false);
            var frames = await FramesInRangeAsync(source, probe, range.Start, range.End, token).ConfigureAwait(false);
            EnsureCanRun(probe, frames, cacheDir);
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
                var grown = MaskShaper.Grown(masks.Frames, w, h, grow);
                var masked = grown.Select(m => MaskOps.Count(m) > 0).ToList();

                // 1. Rebuild the background from the other frames at the full size of the source.
                progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.rebuilding"), 0.2, null));
                var rawPath = System.IO.Path.Combine(dir, "full.rgb");
                await ExtractFullFramesAsync(source, probe, range.Start, frames, rawPath, token).ConfigureAwait(false);
                using var rangeStore = new RawFrameStore(rawPath, probe.Width, probe.Height, frames);
                var scale = probe.Width / (double)w;
                var extras = new List<int>();
                SceneModel? model = null;
                RawFrameStore? extraStore = null;
                IFrameStore store = rangeStore;
                var first = (int)Math.Round(range.Start * probe.Fps);
                if (_scene is not null && frames >= 2)
                {
                    progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.scene"), 0.2, null));
                    var prepared = await PrepareSceneAsync(source, probe, range.Start, first, frames, grown, w, h, dir, token).ConfigureAwait(false);
                    model = prepared.Model;
                    if (model is not null)
                    {
                        extras = prepared.Extras;
                        if (extras.Count > 0)
                        {
                            extraStore = new RawFrameStore(prepared.ExtraRaw!, probe.Width, probe.Height, extras.Count);
                            store = new ConcatFrameStore(rangeStore, extraStore);
                        }
                    }
                }

                using var extraDisposer = extraStore;
                IFrameWarp warp;
                double travel;
                if (model is not null)
                {
                    var homography = model.Warp();
                    warp = homography;
                    travel = HomographyTravel(homography, frames, probe.Width, probe.Height);
                }
                else
                {
                    var shift = (await MotionAsync(framesDir, grown, frames, w, h, token).ConfigureAwait(false)).Select(s => (X: s.X * scale, Y: s.Y * scale)).ToArray();
                    warp = new TranslationWarp(shift);
                    travel = shift.Length == 0 ? 0 : Math.Max(shift.Max(s => s.X) - shift.Min(s => s.X), shift.Max(s => s.Y) - shift.Min(s => s.Y));
                }

                // Rebuilding from other frames is only trusted when the camera hardly moves (v3: translation only): on a pan the people who walk along with it are in most of the frames at the same
                // place relative to the picture and would be taken for background. With every person cut out and a full homography the limit is far wider. Then the fill that follows motion does the whole
                // hole (when it is not installed the plate is still the best there is).
                var limit = model is not null ? WarpedTravel : StaticTravel;
                var useSamples = _runner is null || travel <= limit * probe.Width;
                if (Environment.GetEnvironmentVariable("MUNINN_DEBUG") == "1")
                {
                    Console.Error.WriteLine($"camera travel {travel:0.0}px of {probe.Width}; clean plate {(useSamples ? "on" : "off")}; scene model {(model is not null ? "on" : "off")}; extra frames {extras.Count}");
                }

                // Frames the identity check gave up: the guess of the object's mask must never cover somebody else. The people next to the object on the last accepted frame
                // are followed through the run by their detected cut-outs (the cut-out that overlaps the previous place of each most, a big person moves little from frame to
                // frame) and taken out of the hole: the object hides behind them, what shows of him is all there is to erase.
                if (model is not null && masks.Flagged is { } givenUp && givenUp.Any(x => x))
                {
                    var f0 = 0;
                    while (f0 < frames)
                    {
                        if (!givenUp[f0])
                        {
                            f0++;
                            continue;
                        }

                        var f1 = f0;
                        while (f1 + 1 < frames && givenUp[f1 + 1])
                        {
                            f1++;
                        }

                        int anchor;
                        IEnumerable<int> order;
                        if (f0 > 0 && !givenUp[f0 - 1] && MaskOps.Count(masks.Frames[f0 - 1]) > 0)
                        {
                            anchor = f0 - 1;
                            order = Enumerable.Range(f0, f1 - f0 + 1);
                        }
                        else if (f1 + 1 < frames && !givenUp[f1 + 1] && MaskOps.Count(masks.Frames[f1 + 1]) > 0)
                        {
                            anchor = f1 + 1;
                            order = Enumerable.Range(f0, f1 - f0 + 1).Reverse();
                        }
                        else
                        {
                            f0 = f1 + 1;
                            continue;
                        }

                        var strangers = new List<byte[]>();
                        foreach (var person in model.PeopleWork(anchor, w, h))
                        {
                            var size = 0;
                            var overlap = 0;
                            for (var p = 0; p < person.Length; p++)
                            {
                                if (person[p] != 0)
                                {
                                    size++;
                                    overlap += masks.Frames[anchor][p] != 0 ? 1 : 0;
                                }
                            }

                            if (size >= 400 && overlap < 0.4 * size)
                            {
                                strangers.Add(person);
                            }
                        }

                        foreach (var f in order)
                        {
                            var labels = model.PeopleWork(f, w, h);
                            var cleared = (byte[])grown[f].Clone();
                            var core = (byte[])masks.Frames[f].Clone();
                            for (var k = 0; k < strangers.Count; k++)
                            {
                                byte[]? best = null;
                                var bestIou = 0.25;
                                var previousSize = MaskOps.Count(strangers[k]);
                                foreach (var label in labels)
                                {
                                    var inter = 0;
                                    var labelSize = 0;
                                    for (var p = 0; p < label.Length; p++)
                                    {
                                        if (label[p] != 0)
                                        {
                                            labelSize++;
                                            inter += strangers[k][p] != 0 ? 1 : 0;
                                        }
                                    }

                                    var iou = inter / (double)Math.Max(1, previousSize + labelSize - inter);
                                    if (iou > bestIou)
                                    {
                                        bestIou = iou;
                                        best = label;
                                    }
                                }

                                if (best is not null)
                                {
                                    strangers[k] = best;
                                }

                                var keep = MaskOps.Dilate(strangers[k], w, h, 2);
                                for (var p = 0; p < keep.Length; p++)
                                {
                                    if (keep[p] != 0)
                                    {
                                        cleared[p] = 0;
                                        core[p] = 0;
                                    }
                                }
                            }

                            grown[f] = cleared;
                            masks.Frames[f] = core;
                        }

                        f0 = f1 + 1;
                    }
                }

                var plate = new CleanPlate(
                    store,
                    i => MaskOps.Resize(grown[i], w, h, probe.Width, probe.Height),
                    warp,
                    new PlateOptions { KeepDistance = (int)Math.Round(0.6 * grow * scale) },
                    i => MaskOps.Resize(masks.Frames[i], w, h, probe.Width, probe.Height),
                    model is null ? null : model.Persons,
                    model is null ? null : (i => model.Others(i, MaskOps.Resize(grown[i], w, h, probe.Width, probe.Height))),
                    frames,
                    model is null ? -1 : frames / 2);
                var plateDir = System.IO.Path.Combine(dir, "plate");
                Directory.CreateDirectory(plateDir);
                var unresolved = new byte[frames][];
                var needsFill = new bool[frames];
                for (var f = 0; f < frames; f++)
                {
                    token.ThrowIfCancellationRequested();
                    if (masked[f] && plate.Fill(f, useSamples) is { } region)
                    {
                        unresolved[f] = _runner is null ? new byte[w * h] : UnresolvedMask(region, probe.Width, probe.Height, w, h);
                        needsFill[f] = MaskOps.Count(unresolved[f]) > 0;
                        if (!needsFill[f])
                        {
                            Array.Clear(unresolved[f] ?? Array.Empty<byte>());
                        }

                        PlateFile.Write(PlatePath(plateDir, f), region);
                    }

                    progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.rebuilding"), 0.2 + (0.3 * (f + 1) / frames), null));
                }

                // 2. What no other frame shows, or what is next to moving background, goes to the fill that follows motion.
                var chunks = VideoChunks.Plan(frames, _chunkLength, _chunkOverlap);
                var outputs = new string[chunks.Count][];
                var usedProPainter = false;
                if (_runner is not null && needsFill.Any(x => x))
                {
                    var composites = System.IO.Path.Combine(dir, "composites");
                    Directory.CreateDirectory(composites);
                    var fill = Stopwatch.StartNew();
                    var worked = 0;
                    var toDo = chunks.Count(c => VideoChunks.HasMask(c, needsFill));
                    for (var c = 0; c < chunks.Count; c++)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!VideoChunks.HasMask(chunks[c], needsFill))
                        {
                            continue;
                        }

                        progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.filling", ("done", worked + 1), ("total", toDo)), 0.5 + (0.35 * worked / Math.Max(1, toDo)), Eta(fill, worked / (double)Math.Max(1, toDo)) is { } eta ? eta + 20 : null));
                        outputs[c] = await FillChunkAsync(dir, composites, store, plateDir, chunks[c], c, unresolved, w, h, probe.Fps, token).ConfigureAwait(false);
                        worked++;
                        usedProPainter = true;
                    }
                }

                var primaryFellBack = (_runner as FallbackRunner)?.FirstBroken == true;
                if (_runner is IReleasable releasable)
                {
                    await releasable.ReleaseAsync().ConfigureAwait(false);
                }

                // 3. Quality gate: score the fill, try the second engine and the soft fill where it is bad, keep the best per cell.
                progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.checking"), 0.8, null));
                var blendCache = new Dictionary<string, byte[]>();
                var altOutputs = new string[chunks.Count][];
                var altCache = new Dictionary<string, byte[]>();
                PlateRegion? Region(int f, string[][] outs, Dictionary<string, byte[]> cache)
                {
                    if (MaskOps.Count(grown[f]) == 0 || !File.Exists(PlatePath(plateDir, f)))
                    {
                        return null;
                    }

                    var region = PlateFile.Read(PlatePath(plateDir, f));
                    CleanPlate.Diffuse(region);
                    if (outs.Length > 0 && unresolved[f] is { } open && MaskOps.Count(open) > 0 && VideoChunks.Weights(chunks, f).Any(p => outs[p.Chunk] is not null))
                    {
                        VideoPasteBack.MergeMotionFill(region, store.Width, store.Height, BlendedFill(chunks, outs, f, w, h, cache), open, w, h);
                    }

                    return region;
                }

                var selection = new FrameSelection?[frames];
                if (Environment.GetEnvironmentVariable("MUNINN_NO_GATE") != "1" && needsFill.Any(x => x))
                {
                    var gateSource = new GateSource
                    {
                        Frames = frames,
                        Width = store.Width,
                        Height = store.Height,
                        Warp = warp,
                        Current = f => needsFill[f] ? Region(f, outputs, blendCache) : null,
                        Alternate = f => needsFill[f] && altOutputs.Length > 0 && VideoChunks.Weights(chunks, f).Any(p => altOutputs[p.Chunk] is not null) ? Region(f, altOutputs, altCache) : null,
                        Persons = model is null ? null : model.Persons,
                        RunAlternate = async triggered =>
                        {
                            // The second engine only joins when asked for (MUNINN_GATE_ALT=1): on the snow clip its pieces scored well yet copied the clothes of the people next to the hole,
                            // so with the scores the gate has today it did more harm than the soft fill alone.
                            if (_alternate is null || primaryFellBack || Environment.GetEnvironmentVariable("MUNINN_GATE_ALT") != "1")
                            {
                                return false;
                            }

                            try
                            {
                                var composites = System.IO.Path.Combine(dir, "composites");
                                var ran = false;
                                for (var c = 0; c < chunks.Count; c++)
                                {
                                    if (!triggered.Any(f => f >= chunks[c].Start && f < chunks[c].End) || !VideoChunks.HasMask(chunks[c], needsFill))
                                    {
                                        continue;
                                    }

                                    token.ThrowIfCancellationRequested();
                                    progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.tryingOther"), 0.82, null));
                                    var chunkDir = System.IO.Path.Combine(dir, $"chunk{c:D3}");
                                    var altDir = System.IO.Path.Combine(chunkDir, "alt");
                                    var files = await _alternate.FillAsync(System.IO.Path.Combine(chunkDir, "frames"), System.IO.Path.Combine(chunkDir, "masks"), altDir, chunks[c].Length, probe.Fps, token).ConfigureAwait(false);
                                    if (files.Count == chunks[c].Length)
                                    {
                                        altOutputs[c] = files.ToArray();
                                        ran = true;
                                    }
                                }

                                return ran;
                            }
                            catch (InvalidOperationException)
                            {
                                // the second engine is a bonus: without it the soft fill is the fallback
                                return false;
                            }
                        },
                    };
                    selection = await FillGateRunner.RunAsync(gateSource, token).ConfigureAwait(false);
                    if (_alternate is IReleasable second)
                    {
                        await second.ReleaseAsync().ConfigureAwait(false);
                    }
                }

                progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.pasting"), 0.86, null));
                await PasteAndEncodeAsync(
                    probe,
                    source,
                    range.Start,
                    frames,
                    store,
                    f =>
                    {
                        var region = Region(f, outputs, blendCache);
                        if (region is not null && selection[f] is { Changed: true } sel)
                        {
                            var alt = sel.Alternate.Any(v => v > 0) && altOutputs.Length > 0 && VideoChunks.Weights(chunks, f).Any(p => altOutputs[p.Chunk] is not null) ? Region(f, altOutputs, altCache) : null;
                            var soft = sel.Soft.Any(v => v > 0) ? FillQuality.SoftFill(region, store.Width, model?.Persons(f)) : null;
                            FillGateRunner.Apply(region, alt, soft, sel, store.Width, store.Height);
                            if (sel.SpeckPixels is { } specks)
                            {
                                FillGateRunner.RemoveSpecks(region, specks);
                            }
                        }

                        return region;
                    },
                    f => model?.Persons(f),
                    grown,
                    w,
                    h,
                    grow,
                    partial,
                    f => progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.pasting"), 0.86 + (0.14 * f), null)),
                    token).ConfigureAwait(false);
                File.Move(partial, output, overwrite: true);
                var coverage = masks.Coverage();
                progress?.Invoke(new VideoEraseProgress(Loc.T("analysis.erase.done"), 1, 0));
                var flagged = Enumerable.Range(0, frames).Where(f => selection[f] is { Flagged: true }).ToList();
                File.WriteAllText(output + ".quality", string.Join(',', flagged));
                if (Environment.GetEnvironmentVariable("MUNINN_DEBUG") == "1")
                {
                    Console.Error.WriteLine($"quality gate: {selection.Count(s => s is { Changed: true })} frames changed, {flagged.Count} flagged; second engine {(altOutputs.Any(a => a is not null) ? "used" : "not used")}");
                }

                return new VideoEraseOutcome(output, false, total.Elapsed.TotalSeconds, frames / probe.Fps, frames, chunks.Count, coverage.Mean, coverage.LargeShare, usedProPainter, flagged, selection.Count(s => s is { Changed: true }));
            }
            finally
            {
                CacheFile.DeleteQuietly(partial);
                if (_runner is IReleasable engine)
                {
                    await engine.ReleaseAsync().ConfigureAwait(false);
                }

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

    private sealed record PreparedScene(SceneModel? Model, List<int> Extras, string? ExtraRaw);

    /// <summary>
    /// Extracts the analysis pictures of the range and of up to <see cref="SceneExtras.MaxExtra"/> frames of the rest of the source (full size raw for the plate, small
    /// JPEGs for the analysis), runs the scene analysis and returns the model (people and camera) or null when it is not available or failed.
    /// </summary>
    private async Task<PreparedScene> PrepareSceneAsync(string source, VideoProbe probe, double start, int firstFrame, int frames, byte[][] grown, int w, int h, string dir, CancellationToken ct)
    {
        var totalFrames = (int)Math.Floor((probe.Duration * probe.Fps) + 1e-6);
        var streamFrames = await CountVideoFramesAsync(source, ct).ConfigureAwait(false);
        if (streamFrames > 0)
        {
            totalFrames = Math.Min(totalFrames, streamFrames);
        }

        var extras = SceneExtras.Plan(firstFrame, frames, totalFrames);
        var aw = Math.Min(1280, probe.Width) / 2 * 2;
        var ah = Math.Max(2, (int)Math.Round(aw * (double)probe.Height / probe.Width / 2.0) * 2);
        var an = System.IO.Path.Combine(dir, "scene");
        var analysisFrames = System.IO.Path.Combine(an, "frames");
        var excludeDir = System.IO.Path.Combine(an, "exclude");
        Directory.CreateDirectory(analysisFrames);
        Directory.CreateDirectory(excludeDir);

        // Small pictures of the range, then of the extras, numbered as ffmpeg writes them.
        var rangeTemp = System.IO.Path.Combine(an, "range");
        Directory.CreateDirectory(rangeTemp);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", Sec(start), "-i", source, "-an", "-sn", "-vf", $"fps={probe.FrameRate},scale={aw}:{ah}:flags=area", "-frames:v", frames.ToString(CultureInfo.InvariantCulture), "-q:v", "2", System.IO.Path.Combine(rangeTemp, "%05d.jpg") }, cancellationToken: ct).ConfigureAwait(false);
        string? extraRaw = null;
        var extraTemp = System.IO.Path.Combine(an, "extra");
        if (extras.Count > 0)
        {
            Directory.CreateDirectory(extraTemp);
            var select = "select='" + string.Join('+', extras.Select(f => $"eq(n,{f})")) + "'";
            extraRaw = System.IO.Path.Combine(dir, "extra.rgb");
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-nostdin", "-i", source, "-an", "-sn", "-vf", select, "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", extraRaw }, cancellationToken: ct).ConfigureAwait(false);
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-nostdin", "-i", source, "-an", "-sn", "-vf", select + $",scale={aw}:{ah}:flags=area", "-fps_mode", "passthrough", "-q:v", "2", System.IO.Path.Combine(extraTemp, "%05d.jpg") }, cancellationToken: ct).ConfigureAwait(false);
            var gotRaw = new FileInfo(extraRaw).Length / ((long)probe.Width * probe.Height * 3);
            var gotJpg = Directory.GetFiles(extraTemp, "*.jpg").Length;
            var got = (int)Math.Min(gotRaw, gotJpg);
            extras = extras.Take(got).ToList();
        }

        // Analysis order is time order: extras before the range, the range, extras after it. Store order is the range first, then the extras.
        var order = new List<(int Source, int Store, string File)>();
        for (var i = 0; i < frames; i++)
        {
            order.Add((firstFrame + i, i, System.IO.Path.Combine(rangeTemp, (i + 1).ToString("D5", CultureInfo.InvariantCulture) + ".jpg")));
        }

        for (var k = 0; k < extras.Count; k++)
        {
            order.Add((extras[k], frames + k, System.IO.Path.Combine(extraTemp, (k + 1).ToString("D5", CultureInfo.InvariantCulture) + ".jpg")));
        }

        order = order.OrderBy(o => o.Source).ThenBy(o => o.Store).ToList();
        var toAnalysis = new int[order.Count];
        var sourceIndex = new List<int>();
        for (var a = 0; a < order.Count; a++)
        {
            toAnalysis[order[a].Store] = a;
            sourceIndex.Add(order[a].Source);
            File.Move(order[a].File, System.IO.Path.Combine(analysisFrames, a.ToString("D5", CultureInfo.InvariantCulture) + ".jpg"), overwrite: true);
            if (order[a].Store < frames && MaskOps.Count(grown[order[a].Store]) > 0)
            {
                WriteMask(System.IO.Path.Combine(excludeDir, a.ToString("D5", CultureInfo.InvariantCulture) + ".png"), MaskOps.Resize(grown[order[a].Store], w, h, aw, ah), aw, ah);
            }
        }

        var reference = toAnalysis[frames / 2];
        SceneAnalysis? analysis = null;
        try
        {
            analysis = await _scene!.AnalyzeAsync(analysisFrames, excludeDir, sourceIndex, reference, System.IO.Path.Combine(an, "out"), ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // best effort: without the analysis the v3 method (translation, colour-based exclusion) still works
        }

        TryDelete(rangeTemp);
        TryDelete(extraTemp);
        if (analysis is null)
        {
            return new PreparedScene(null, new List<int>(), null);
        }

        return new PreparedScene(new SceneModel(analysis, probe.Width, probe.Height, toAnalysis), extras, extraRaw);
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }

    /// <summary>How far the picture travels over the range under the camera model: the biggest extent, over the corners and the centre, of where a point of the reference lands, in pixels.</summary>
    public static double HomographyTravel(IFrameWarp warp, int frames, int width, int height)
    {
        var points = new[] { (0.0, 0.0), (width, 0.0), (width, (double)height), (0.0, height), (width / 2.0, height / 2.0) };
        var travel = 0.0;
        foreach (var (px, py) in points)
        {
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            for (var f = 0; f < frames; f++)
            {
                var (x, y) = warp.ToFrame(f, px, py);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            travel = Math.Max(travel, Math.Max(maxX - minX, maxY - minY));
        }

        return travel;
    }

    /// <summary>The frames the quality gate flagged on the run that made <paramref name="output"/> (kept next to it), or none.</summary>
    private static IReadOnlyList<int> ReadFlags(string output)
    {
        try
        {
            return File.Exists(output + ".quality") ? File.ReadAllText(output + ".quality").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToList() : Array.Empty<int>();
        }
        catch (Exception e) when (e is IOException or FormatException)
        {
            return Array.Empty<int>();
        }
    }

    private static string PlatePath(string dir, int frame)
    {
        return System.IO.Path.Combine(dir, frame.ToString("D5", CultureInfo.InvariantCulture) + ".plate");
    }

    /// <summary>Extracts every frame of the range at the full size of the source as raw RGB into one file (what <see cref="RawFrameStore"/> reads).</summary>
    private static async Task ExtractFullFramesAsync(string source, VideoProbe probe, double start, int frames, string path, CancellationToken ct)
    {
        await ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[] { "-v", "error", "-y", "-nostdin", "-ss", Sec(start), "-i", source, "-an", "-sn", "-vf", $"fps={probe.FrameRate}", "-frames:v", frames.ToString(CultureInfo.InvariantCulture), "-f", "rawvideo", "-pix_fmt", "rgb24", path },
            cancellationToken: ct).ConfigureAwait(false);
        var expected = (long)frames * probe.Width * probe.Height * 3;
        if (new FileInfo(path).Length < expected)
        {
            throw new InvalidOperationException("The video ended earlier than expected.");
        }
    }

    /// <summary>The camera motion of every frame in working pixels, found on grey copies of the working frames (the object's own pixels are ignored).</summary>
    private static Task<(double X, double Y)[]> MotionAsync(string framesDir, byte[][] grown, int frames, int w, int h, CancellationToken ct)
    {
        return Task.Run(
            () =>
            {
                var grey = new List<byte[]>(frames);
                for (var i = 0; i < frames; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var rgb = ReadRgb(System.IO.Path.Combine(framesDir, i.ToString("D5", CultureInfo.InvariantCulture) + ".jpg"), w, h);
                    var g = new byte[w * h];
                    for (var p = 0; p < g.Length; p++)
                    {
                        g[p] = (byte)(((rgb[p * 3] * 77) + (rgb[(p * 3) + 1] * 150) + (rgb[(p * 3) + 2] * 29)) >> 8);
                    }

                    grey.Add(g);
                }

                // Moving people other than the removed one are outvoted by the static rest of the picture; the hole itself is excluded.
                return GlobalMotion.Estimate(grey, grown, w, h);
            },
            ct);
    }

    /// <summary>The working-size mask of what the clean plate could not settle (status 0 or 2), grown a little so the fill that follows motion has room to blend.</summary>
    private static byte[] UnresolvedMask(PlateRegion region, int fullW, int fullH, int w, int h)
    {
        var mask = new byte[w * h];
        var sx = w / (double)fullW;
        var sy = h / (double)fullH;
        var count = 0;
        for (var y = 0; y < region.Height; y++)
        {
            var wy = Math.Min(h - 1, (int)((region.Y0 + y) * sy));
            for (var x = 0; x < region.Width; x++)
            {
                var st = region.Status[(y * region.Width) + x];
                if (st is 0 or 2)
                {
                    mask[(wy * w) + Math.Min(w - 1, (int)((region.X0 + x) * sx))] = 1;
                    count++;
                }
            }
        }

        // A few stray pixels are not worth a run of the slow fill: the plate's own diffusion covers them.
        return count < 0.0003 * fullW * fullH ? new byte[w * h] : MaskOps.Dilate(mask, w, h, 3);
    }

    private async Task<string[]> FillChunkAsync(string dir, string composites, IFrameStore store, string plateDir, VideoChunk chunk, int index, byte[][] unresolved, int w, int h, double fps, CancellationToken ct)
    {
        var chunkDir = System.IO.Path.Combine(dir, $"chunk{index:D3}");
        var inFrames = System.IO.Path.Combine(chunkDir, "frames");
        var inMasks = System.IO.Path.Combine(chunkDir, "masks");
        var outDir = System.IO.Path.Combine(chunkDir, "out");
        Directory.CreateDirectory(inFrames);
        Directory.CreateDirectory(inMasks);
        for (var i = 0; i < chunk.Length; i++)
        {
            var f = chunk.Start + i;
            var name = i.ToString("D5", CultureInfo.InvariantCulture);
            var composite = System.IO.Path.Combine(composites, f.ToString("D5", CultureInfo.InvariantCulture) + ".jpg");
            if (!File.Exists(composite))
            {
                WriteComposite(composite, store, f, PlatePath(plateDir, f), w, h);
            }

            File.Copy(composite, System.IO.Path.Combine(inFrames, name + ".jpg"), overwrite: true);
            WriteMask(System.IO.Path.Combine(inMasks, name + ".png"), unresolved[f] ?? new byte[w * h], w, h);
        }

        var files = await _runner!.FillAsync(inFrames, inMasks, outDir, chunk.Length, fps, ct).ConfigureAwait(false);
        if (files.Count != chunk.Length)
        {
            throw new InvalidOperationException($"The fill returned {files.Count} frames instead of {chunk.Length}.");
        }

        return files.ToArray();
    }

    /// <summary>The frame with what the clean plate rebuilt already in place (the rest of the hole still holds the object), at the working size: the fill that follows motion sees a clean background around the part it has to invent.</summary>
    private static void WriteComposite(string path, IFrameStore store, int frame, string platePath, int w, int h)
    {
        var rgb = (byte[])store.Read(frame).Clone();
        if (File.Exists(platePath))
        {
            var region = PlateFile.Read(platePath);
            for (var y = 0; y < region.Height; y++)
            {
                for (var x = 0; x < region.Width; x++)
                {
                    if (region.Status[(y * region.Width) + x] == 1)
                    {
                        Buffer.BlockCopy(region.Rgb, ((y * region.Width) + x) * 3, rgb, ((((region.Y0 + y) * store.Width) + region.X0 + x) * 3), 3);
                    }
                }
            }
        }

        var small = new RgbImage(store.Width, store.Height, rgb).ResizeArea(w, h);
        Muninn.Analysis.Enhance.FaceRestorer.SaveJpeg(small, path, 95);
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
        using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidOperationException("Cannot read " + path);
        using var rgba = bitmap.Width == w && bitmap.Height == h && bitmap.ColorType == SKColorType.Rgba8888 ? bitmap.Copy() : bitmap.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888), SKSamplingOptions.Default) ?? throw new InvalidOperationException("Cannot resize " + path);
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

        if ((width % 2 != 0) || (height % 2 != 0))
        {
            // yuv420p needs even sides: drop the odd last column or row (one pixel at the edge) rather than failing after the whole run.
            args.AddRange(new[] { "-vf", "crop=trunc(iw/2)*2:trunc(ih/2)*2" });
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

    private static async Task PasteAndEncodeAsync(VideoProbe probe, string source, double start, int frames, IFrameStore store, Func<int, PlateRegion?> regionOf, Func<int, byte[]?> peopleOf, byte[][] masks, int w, int h, double grow, string target, Action<double> progress, CancellationToken ct)
    {
        var encoder = Start("ffmpeg", EncodeArguments(probe, source, start, frames / probe.Fps, probe.Width, probe.Height, target), redirectIn: true);
        var encoderErr = encoder.StandardError.ReadToEndAsync(ct);
        using var registration = ct.Register(() => Kill(encoder));
        try
        {
            var feather = Math.Max(2.0, 0.75 * grow);
            var sink = encoder.StandardInput.BaseStream;
            for (var f = 0; f < frames; f++)
            {
                ct.ThrowIfCancellationRequested();
                var buffer = (byte[])store.Read(f).Clone();
                if (MaskOps.Count(masks[f]) > 0 && VideoPasteBack.Prepare(masks[f], w, h, feather) is { } prepared && regionOf(f) is { } region)
                {
                    VideoFinish.Compose(buffer, store.Width, store.Height, region, prepared, f * 7919, people: peopleOf(f));
                }

                await sink.WriteAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                if (f % 8 == 0)
                {
                    progress(f / (double)frames);
                }
            }

            encoder.StandardInput.Close();
            await encoder.WaitForExitAsync(ct).ConfigureAwait(false);
            if (encoder.ExitCode != 0)
            {
                throw new InvalidOperationException("ffmpeg could not encode the result: " + (await encoderErr.ConfigureAwait(false)).Trim());
            }
        }
        finally
        {
            Kill(encoder);
            encoder.Dispose();
        }
    }

    private static byte[] BlendedFill(List<VideoChunk> chunks, string[][] outputs, int frame, int w, int h, Dictionary<string, byte[]> cache)
    {
        var parts = VideoChunks.Weights(chunks, frame).Where(p => outputs[p.Chunk] is not null).ToList();
        if (parts.Count == 0)
        {
            throw new InvalidOperationException($"No fill covers frame {frame}.");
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

        // tracked, so the backend's shutdown ends it too
        return ChildProcesses.Start(info) ?? throw new InvalidOperationException("Cannot start " + tool);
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
        var lines = new[] { $"{masks.Width} {masks.Height} {masks.Fps.ToString("0.####", CultureInfo.InvariantCulture)} {masks.FrameCount}" }.Concat(masks.Frames.Select(MaskOps.Encode)).ToList();
        lines.Add("flags " + string.Join(',', masks.FlaggedFrames));
        File.WriteAllLines(partial, lines);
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
        if (head is not { Length: 4 } || int.Parse(head[0], CultureInfo.InvariantCulture) != w || int.Parse(head[1], CultureInfo.InvariantCulture) != h || int.Parse(head[3], CultureInfo.InvariantCulture) != frames || lines.Length < frames + 1)
        {
            return null;
        }

        var flagged = new bool[frames];
        if (lines.Length > frames + 1 && lines[frames + 1].StartsWith("flags", StringComparison.Ordinal))
        {
            foreach (var part in lines[frames + 1][5..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                flagged[int.Parse(part, CultureInfo.InvariantCulture)] = true;
            }
        }

        return new VideoMasks(w, h, fps, frames, lines.Skip(1).Take(frames).Select(l => MaskOps.Decode(l, w, h)).ToArray(), flagged);
    }
}
