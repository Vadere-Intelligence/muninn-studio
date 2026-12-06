using System.Globalization;
using System.Text.Json;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// Cheap frame differencing of the clip of a motion photo: is something really moving, or is the clip almost static or just the hand shaking?
/// And, when the file does not say which second is the still photo, which frame of the clip looks most like it.
/// Works on tiny grey frames (48 x 32, ten per second): a whole clip costs a few milliseconds once it is decoded.
/// </summary>
public static class MotionAnalysis
{
    public const int FrameWidth = 48;
    public const int FrameHeight = 32;
    public const int FramesPerSecond = 10;

    /// <summary>Share of the pixels that change in a way the shake cannot explain, above which the clip counts as moving.</summary>
    public const double ActivityThreshold = 0.008;

    /// <summary>Net drift of the picture (pixels of a 48-wide frame) above which the clip counts as a deliberate camera move.</summary>
    public const double DriftThreshold = 6.0;

    /// <summary>Largest shift searched between two frames, in pixels of the tiny frame (in steps of half a pixel).</summary>
    private const int MaxShift = 5;

    /// <param name="Moving">The clip really moves.</param>
    /// <param name="Activity">Share (0..1) of the pixels whose change the shake of the camera cannot explain, averaged over the clip.</param>
    /// <param name="RawDifference">Mean grey-level difference between consecutive frames, as they are.</param>
    /// <param name="Drift">Net shift of the picture over the clip, in pixels of the tiny frame (a pan or a walk, not a shake).</param>
    public sealed record Result(bool Moving, double Activity, double RawDifference, double Drift);

    /// <summary>
    /// Each frame is compared with the one before it after the best shift of the picture (half a pixel steps), so a shaking hand cancels out. What is left is judged
    /// against how much the picture changes from place to place there: a leftover next to a sharp edge is the shift not being exact, a leftover on a flat area
    /// (or far above what the edge can explain) is something that moved. A clip moves when enough of its pixels change that way, or when the picture as a whole
    /// really goes somewhere (a pan).
    /// </summary>
    public static Result Evaluate(IReadOnlyList<byte[]> frames)
    {
        if (frames.Count < 3)
        {
            return new Result(false, 0, 0, 0);
        }

        double raw = 0;
        double unexplained = 0;
        double driftX = 0;
        double driftY = 0;
        var pairs = 0;
        for (var i = 1; i < frames.Count; i++)
        {
            var a = frames[i - 1];
            var b = frames[i];
            if (a.Length != FrameWidth * FrameHeight || b.Length != a.Length)
            {
                continue;
            }

            var best = double.MaxValue;
            var bestDx = 0;
            var bestDy = 0;
            for (var dy = -2 * MaxShift; dy <= 2 * MaxShift; dy++)
            {
                for (var dx = -2 * MaxShift; dx <= 2 * MaxShift; dx++)
                {
                    var d = Difference(a, b, dx, dy);
                    if (d < best - 1e-9 || (Math.Abs(d - best) <= 1e-9 && (Math.Abs(dx) + Math.Abs(dy)) < (Math.Abs(bestDx) + Math.Abs(bestDy))))
                    {
                        best = d;
                        bestDx = dx;
                        bestDy = dy;
                    }
                }
            }

            raw += Difference(a, b, 0, 0);
            unexplained += UnexplainedShare(a, b, bestDx, bestDy);
            driftX += bestDx / 2.0;
            driftY += bestDy / 2.0;
            pairs++;
        }

        if (pairs == 0)
        {
            return new Result(false, 0, 0, 0);
        }

        var activity = unexplained / pairs;
        var drift = Math.Sqrt((driftX * driftX) + (driftY * driftY));
        return new Result(activity >= ActivityThreshold || drift >= DriftThreshold, activity, raw / pairs, drift);
    }

    /// <summary>Share of the central pixels whose change after the shift is more than the local detail of the picture explains.</summary>
    private static double UnexplainedShare(byte[] a, byte[] b, int dx, int dy)
    {
        var ix = dx >> 1;
        var iy = dy >> 1;
        var fx = dx & 1;
        var fy = dy & 1;
        var margin = MaxShift + 2;
        var odd = 0;
        var count = 0;
        for (var y = margin; y < FrameHeight - margin; y++)
        {
            for (var x = margin; x < FrameWidth - margin; x++)
            {
                var p = ((y + iy) * FrameWidth) + x + ix;
                var v = fx == 0 && fy == 0
                    ? b[p] * 4
                    : fx == 1 && fy == 0
                        ? (b[p] + b[p + 1]) * 2
                        : fx == 0
                            ? (b[p] + b[p + FrameWidth]) * 2
                            : b[p] + b[p + 1] + b[p + FrameWidth] + b[p + FrameWidth + 1];
                var residual = Math.Abs((a[(y * FrameWidth) + x] * 4) - v) / 4.0;
                var q = (y * FrameWidth) + x;
                var detail = (Math.Abs(a[q + 1] - a[q - 1]) + Math.Abs(a[q + FrameWidth] - a[q - FrameWidth])) / 2.0;
                // a leftover of up to about a third of the local detail is what half a pixel of error leaves behind; the floor keeps the noise of flat areas quiet
                if (residual > (0.5 * detail) + 12)
                {
                    odd++;
                }

                count++;
            }
        }

        return (double)odd / count;
    }

    /// <summary>Mean absolute difference of the central part of two frames when the second is shifted by (dx, dy) half pixels.</summary>
    private static double Difference(byte[] a, byte[] b, int dx, int dy)
    {
        var ix = dx >> 1;
        var iy = dy >> 1;
        var fx = dx & 1;
        var fy = dy & 1;
        var margin = MaxShift + 1;
        long sum = 0;
        var count = 0;
        for (var y = margin; y < FrameHeight - margin; y++)
        {
            var row = y * FrameWidth;
            var shifted = (y + iy) * FrameWidth;
            for (var x = margin; x < FrameWidth - margin; x++)
            {
                var p = shifted + x + ix;
                // four times the grey level of the shifted picture (the sum of two or four neighbours, scaled), so everything stays an integer
                var v = fx == 0 && fy == 0
                    ? b[p] * 4
                    : fx == 1 && fy == 0
                        ? (b[p] + b[p + 1]) * 2
                        : fx == 0
                            ? (b[p] + b[p + FrameWidth]) * 2
                            : b[p] + b[p + 1] + b[p + FrameWidth] + b[p + FrameWidth + 1];
                sum += Math.Abs((a[row + x] * 4) - v);
                count++;
            }
        }

        return sum / 4.0 / count;
    }

    /// <summary>The frame that looks most like the still photo (<paramref name="score"/> is its mean grey difference: small is a match), or -1 without frames.</summary>
    public static int BestMatch(byte[] still, IReadOnlyList<byte[]> frames, out double score)
    {
        score = double.MaxValue;
        var best = -1;
        for (var i = 0; i < frames.Count; i++)
        {
            if (frames[i].Length != still.Length)
            {
                continue;
            }

            long sum = 0;
            for (var k = 0; k < still.Length; k++)
            {
                sum += Math.Abs(still[k] - frames[i][k]);
            }

            var d = (double)sum / still.Length;
            if (d < score)
            {
                score = d;
                best = i;
            }
        }

        return best;
    }

    /// <summary>Cuts raw grey bytes into frames.</summary>
    public static List<byte[]> Split(byte[] raw)
    {
        var size = FrameWidth * FrameHeight;
        var frames = new List<byte[]>();
        for (var at = 0; at + size <= raw.Length; at += size)
        {
            frames.Add(raw.AsSpan(at, size).ToArray());
        }

        return frames;
    }

    private sealed record Cached(bool Moving, double Activity, double KeyTime);

    /// <summary>
    /// Decodes the clip small, measures it and, when the file does not say where the still photo is, finds the frame that matches it.
    /// The answer is kept next to the extracted clip, so a photo is measured once. Returns <paramref name="spec"/> with <see cref="MotionSpec.Moving"/> and
    /// <see cref="MotionSpec.KeyTime"/> filled in; a clip that cannot be decoded comes back as it was (not moving: the scene stays a still).
    /// </summary>
    public static async Task<MotionSpec> AnalyseAsync(string photoPath, MotionSpec spec, string cacheDir, CancellationToken cancellationToken = default)
    {
        var video = MotionPhotos.EnsureVideo(photoPath, spec, cacheDir);
        if (video is null)
        {
            return spec with { Moving = false };
        }

        var videoInfo = new FileInfo(video);
        // an embedded clip is named after the verified hash of its photo (EnsureVideo made it so); the stored hash is never used as a file name
        var key = spec.Kind != MotionKinds.Apple && MotionPhotos.IsValidHash(System.IO.Path.GetFileNameWithoutExtension(video)) ? System.IO.Path.GetFileNameWithoutExtension(video) : Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{videoInfo.FullName}|{videoInfo.Length}|{videoInfo.LastWriteTimeUtc.Ticks}"))).ToLowerInvariant()[..24];
        var memo = System.IO.Path.Combine(cacheDir, "motion", $"{key}.{(spec.KeyTime >= 0 ? "k" : "u")}.json");
        try
        {
            if (File.Exists(memo) && JsonSerializer.Deserialize<Cached>(File.ReadAllText(memo)) is { } known)
            {
                return spec with { Moving = known.Moving, KeyTime = spec.KeyTime >= 0 ? spec.KeyTime : known.KeyTime };
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // measure again
        }

        List<byte[]> frames;
        try
        {
            frames = await DecodeAsync(video, System.IO.Path.Combine(cacheDir, "motion"), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return spec with { Moving = false };
        }

        var result = Evaluate(frames);
        var keyTime = spec.KeyTime;
        if (keyTime < 0 && frames.Count >= 3)
        {
            keyTime = await MatchStillAsync(photoPath, frames, cacheDir, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(memo)!);
            File.WriteAllText(memo, JsonSerializer.Serialize(new Cached(result.Moving, result.Activity, keyTime)));
        }
        catch (IOException)
        {
            // measured again next time
        }

        return spec with { Moving = result.Moving, KeyTime = keyTime };
    }

    /// <summary>The second of the clip whose frame looks like the still photo, or -1 when nothing looks like it (a different crop, a night shot).</summary>
    private static async Task<double> MatchStillAsync(string photoPath, List<byte[]> frames, string cacheDir, CancellationToken cancellationToken)
    {
        try
        {
            var proxy = await PhotoNormalizer.NormalizeAsync(photoPath, 256, cacheDir, cancellationToken, jpeg: true).ConfigureAwait(false);
            Directory.CreateDirectory(System.IO.Path.Combine(cacheDir, "motion"));
            var raw = System.IO.Path.Combine(cacheDir, "motion", $"still-{Guid.NewGuid():N}.raw");
            try
            {
                await ProcessRunner.RunCheckedAsync(
                    "ffmpeg",
                    new[] { "-v", "error", "-y", "-i", proxy.Path, "-frames:v", "1", "-vf", $"scale={FrameWidth}:{FrameHeight}:flags=area,format=gray", "-f", "rawvideo", raw },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                var still = File.ReadAllBytes(raw);
                var index = BestMatch(still, frames, out var score);
                // a real match is close; a photo that is cropped or graded differently matches nothing and the file's own idea (none) stands
                return index >= 0 && score < 14 ? index / (double)FramesPerSecond : -1;
            }
            finally
            {
                CacheFile.DeleteQuietly(raw);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return -1;
        }
    }

    internal static async Task<List<byte[]>> DecodeAsync(string video, string dir, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(dir);
        var raw = System.IO.Path.Combine(dir, $"{Guid.NewGuid():N}.raw");
        try
        {
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[]
                {
                    "-v", "error", "-y", "-t", "6", "-i", video, "-an", "-sn",
                    "-vf", $"fps={FramesPerSecond.ToString(CultureInfo.InvariantCulture)},scale={FrameWidth}:{FrameHeight}:flags=area,format=gray",
                    "-f", "rawvideo", raw,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return Split(File.ReadAllBytes(raw));
        }
        finally
        {
            CacheFile.DeleteQuietly(raw);
        }
    }

    /// <summary>The media items with their motion photos measured (a few at a time; the answers are cached on disk).</summary>
    public static async Task<List<Directing.MediaItem>> AnalyseItemsAsync(IReadOnlyList<Directing.MediaItem> items, string cacheDir, CancellationToken cancellationToken)
    {
        var result = items.ToList();
        var indexes = Enumerable.Range(0, items.Count).Where(i => items[i].Motion is not null && items[i].Kind == ClipKind.Photo).ToList();
        await Parallel.ForEachAsync(indexes, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (i, token) =>
        {
            var measured = await AnalyseAsync(items[i].Path, items[i].Motion!, cacheDir, token).ConfigureAwait(false);
            lock (result)
            {
                result[i] = items[i] with { Motion = measured };
            }
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// The film with the clips of its motion photos measured, for the scenes that play them and have not been measured: the second of the still decides where the clip
    /// ends. Nothing is written to the project; the measures are cached by file.
    /// </summary>
    public static async Task<Film> PrepareAsync(Film film, string cacheDir, CancellationToken cancellationToken)
    {
        var clips = film.Tracks.Visual.ToList();
        var changed = false;
        for (var i = 0; i < clips.Count; i++)
        {
            if (clips[i].Motion is not { } spec || !Timeline.MotionScenes.IsActive(film, clips[i]) || !File.Exists(clips[i].Source))
            {
                continue;
            }

            // the clip is cut out of the photo now (once, named after the hash of the photo) and every later step reads it from there
            var video = MotionPhotos.EnsureVideo(clips[i].Source, spec, cacheDir);
            if (video is null)
            {
                continue;
            }

            if (spec.Kind != MotionKinds.Apple)
            {
                spec = spec with { Hash = System.IO.Path.GetFileNameWithoutExtension(video) };
            }

            spec = spec with { Video = video };
            if (spec.Moving is null)
            {
                spec = await AnalyseAsync(clips[i].Source, spec, cacheDir, cancellationToken).ConfigureAwait(false);
            }

            clips[i] = clips[i] with { Motion = spec };
            changed = true;
        }

        return changed ? film with { Tracks = film.Tracks with { Visual = clips } } : film;
    }
}
