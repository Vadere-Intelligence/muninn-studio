using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// Makes the in-between pictures of a clip with a neural network (RIFE). The engine lives in Muninn.Analysis (it needs ONNX Runtime); Core only
/// knows this contract. The result is a "stage file": the clip's picture up to and including the scale step, already at the output frame rate and
/// already retimed (slow motion or frame-rate up-conversion), which the normal filter chain then finishes.
/// </summary>
public interface IMotionInterpolator
{
    /// <summary>True when the model file is present.</summary>
    bool Available { get; }

    /// <summary>Builds (or finds in the cache) the stage file of a clip. Null when the clip does not need one.</summary>
    Task<string?> RenderStageAsync(Clip clip, OutputSettings output, int frames, VideoPrep prep, string cacheDir, CancellationToken ct);
}

/// <summary>What one output frame of a stage file is made from.</summary>
/// <param name="Index">Source frame the position falls on or just after.</param>
/// <param name="T">How far towards the next source frame (0 = exactly <see cref="Index"/>). Snapped to 0 near the frames.</param>
public readonly record struct FramePosition(int Index, double T)
{
    public bool IsWhole => T <= 0;
}

public static class MotionInterpolation
{
    private const string StageVersion = "rife1";

    /// <summary>Slower than this (speed) the "automatic" quality uses RIFE when the model is present.</summary>
    public const double AutoBelowSpeed = 0.75;

    /// <summary>Within this distance of a source frame the source frame is used as it is (no network run, no softening).</summary>
    public const double SnapDistance = 0.04;

    private static readonly ConcurrentDictionary<string, double> RateCache = new(StringComparer.Ordinal);

    /// <summary>The engine of this process (set by the server and the CLI when the Analysis library is loaded).</summary>
    public static IMotionInterpolator? Current { get; set; }

    /// <summary>Raised while a stage file is computed: clip id and fraction 0..1.</summary>
    public static event Action<string, double>? Progress;

    public static bool Available => Current?.Available == true;

    public static void ReportProgress(string clipId, double fraction)
    {
        Progress?.Invoke(clipId, fraction);
    }

    /// <summary>Slowest speed of a clip (the constant one or the lowest key of its ramp).</summary>
    public static double SlowestSpeed(Clip clip)
    {
        var edit = VideoFx.EditOf(clip);
        if (VideoFx.RampOf(edit) is { } ramp)
        {
            return ramp.Min(k => k.Speed);
        }

        return Math.Clamp(edit.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed);
    }

    /// <summary>The quality that will really be used for a clip: "automatic" is RIFE for clips slowed below 0.75x when the model is present, blending otherwise.</summary>
    public static SlowMotionQuality Resolve(SlowMotionQuality wanted, double slowestSpeed, bool modelAvailable)
    {
        switch (wanted)
        {
            case SlowMotionQuality.Auto:
                return modelAvailable && slowestSpeed < AutoBelowSpeed ? SlowMotionQuality.Rife : SlowMotionQuality.Blend;
            case SlowMotionQuality.Rife:
                return modelAvailable ? SlowMotionQuality.Rife : SlowMotionQuality.Blend;
            default:
                return wanted;
        }
    }

    public static SlowMotionQuality Resolve(Clip clip)
    {
        return Resolve(VideoFx.EditOf(clip).SlowQuality, SlowestSpeed(clip), Available);
    }

    /// <summary>
    /// Whether a clip gets a stage file: slowed (below 0.95x, like the other qualities) with RIFE, or, when the export asks for it, a clip at normal speed
    /// whose source has clearly fewer frames per second than the output.
    /// </summary>
    public static bool NeedsStage(Clip clip, OutputSettings output, double sourceFps, bool modelAvailable)
    {
        if (clip.Kind != ClipKind.Video || VideoFx.IsFrozen(clip))
        {
            return false;
        }

        var edit = VideoFx.EditOf(clip);
        var slowest = SlowestSpeed(clip);
        if (slowest < 0.95)
        {
            return Resolve(edit.SlowQuality, slowest, modelAvailable) == SlowMotionQuality.Rife;
        }

        if (!output.SmoothFrames || !modelAvailable || sourceFps <= 0 || VideoFx.RampOf(edit) is not null)
        {
            return false;
        }

        var speed = VideoFx.SpeedOf(clip);
        return speed <= 1.05 && output.Fps.Value > (sourceFps * speed * 1.3);
    }

    /// <summary>Source position of a moment (seconds into the source window) as a frame index and the timestep towards the next frame. Snapped to whole frames near them.</summary>
    public static FramePosition Position(double sourceSeconds, double sourceFps, int sourceFrameCount)
    {
        var raw = Math.Max(0, sourceSeconds * sourceFps);
        var index = (int)Math.Floor(raw);
        var t = raw - index;
        if (t < SnapDistance)
        {
            t = 0;
        }
        else if (t > 1 - SnapDistance)
        {
            index++;
            t = 0;
        }

        if (sourceFrameCount > 0 && index >= sourceFrameCount - 1)
        {
            return new FramePosition(Math.Max(0, sourceFrameCount - 1), 0);
        }

        return new FramePosition(index, t);
    }

    /// <summary>Frames a stage file is made with: rounded up to a multiple of 30 so small length changes reuse it, exact for a reversed clip (its window is flipped).</summary>
    public static int StageFrames(Clip clip, int frames)
    {
        var reversed = VideoFx.EditOf(clip) is { Reverse: true, Freeze: false };
        return reversed ? frames : (int)(Math.Ceiling(frames / 30.0) * 30);
    }

    /// <summary>Cache path of the stage file (file version, where the clip starts, the retiming, the picture chain, the rate and the model version).</summary>
    public static string StagePath(Clip clip, OutputSettings output, int stageFrames, string chain, string cacheDir)
    {
        var info = new FileInfo(clip.Source);
        var edit = VideoFx.EditOf(clip);
        var ramp = VideoFx.RampOf(edit) is { } keys ? string.Join(';', keys.Select(k => $"{k.At.ToString("0.####", CultureInfo.InvariantCulture)}:{k.Speed.ToString("0.####", CultureInfo.InvariantCulture)}")) : "-";
        var text = string.Join(
            '|',
            StageVersion,
            info.FullName,
            info.Length,
            info.LastWriteTimeUtc.Ticks,
            clip.In.ToString("F3", CultureInfo.InvariantCulture),
            VideoFx.SpeedOf(clip).ToString("0.####", CultureInfo.InvariantCulture),
            ramp,
            clip.Duration.ToString("F3", CultureInfo.InvariantCulture),
            output.Fps,
            stageFrames,
            chain);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "rife", key + ".mp4");
    }

    /// <summary>Frame rate of the first video stream (ffprobe, cached per file).</summary>
    public static async Task<double> SourceFpsAsync(string source, CancellationToken ct)
    {
        var info = new FileInfo(source);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (RateCache.TryGetValue(key, out var known))
        {
            return known;
        }

        var result = await ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=avg_frame_rate", "-of", "csv=p=0", source }, cancellationToken: ct).ConfigureAwait(false);
        var fps = 0.0;
        var text = result.StdOut.Trim();
        var parts = text.Split('/');
        if (result.ExitCode == 0 && parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0)
        {
            fps = n / d;
        }
        else if (result.ExitCode == 0 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain))
        {
            fps = plain;
        }

        RateCache[key] = fps;
        return fps;
    }

    /// <summary>Adds the stage file to the preparation of a clip when it needs one (a failure of the engine leaves the clip with the classic filters).</summary>
    public static async Task<VideoPrep> PrepareAsync(Clip clip, OutputSettings output, int frames, string cacheDir, VideoPrep prep, CancellationToken ct)
    {
        var engine = Current;
        if (engine is null || !engine.Available || clip.Kind != ClipKind.Video)
        {
            return prep;
        }

        try
        {
            var stage = await engine.RenderStageAsync(clip, output, frames, prep, cacheDir, ct).ConfigureAwait(false);
            return stage is null ? prep : prep with { StageFile = stage };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"[rife] {ex.Message}; using the classic interpolation.");
            return prep;
        }
    }
}
