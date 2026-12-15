using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Model;

namespace Muninn.Core.Media;

/// <summary>A cleaned copy of part of a clip's source (objects removed): read it instead of the original, starting <see cref="Offset"/> seconds later than the clip's in point.</summary>
public sealed record ErasedSource(string File, double Offset, string Key);

/// <summary>What there is for the removals of a clip: nothing to do, a usable result, no result at all, or one that no longer covers what the clip shows.</summary>
public enum VideoEraseState
{
    None,
    Ready,
    Missing,
    OutOfDate,
}

/// <summary>The removals of a clip are switched on but their result is not there (or no longer fits), so the film would show the object. Never swallowed: the export stops.</summary>
public sealed class VideoEraseResultException : Exception
{
    public VideoEraseResultException(string message, VideoEraseState state)
        : base(message)
    {
        State = state;
    }

    public VideoEraseState State { get; }
}

/// <summary>Where the result of a video removal lives and how a clip finds it. The same file feeds the preview proxy and the export, so they match.</summary>
public static class VideoEraseResult
{
    private const double Tolerance = 0.25;

    /// <summary>The removals that are switched on and have a mask.</summary>
    public static List<VideoEraseOp> Active(Clip clip)
    {
        return Active(clip.Video?.Erase);
    }

    public static List<VideoEraseOp> Active(IEnumerable<VideoEraseOp>? ops)
    {
        return (ops ?? Array.Empty<VideoEraseOp>()).Where(o => o.IsEnabled && o.Keys.Count > 0 && o.End > o.Start).ToList();
    }

    /// <summary>The part of the source the removals cover together.</summary>
    public static (double Start, double End)? Range(IReadOnlyList<VideoEraseOp> ops)
    {
        return ops.Count == 0 ? null : (ops.Min(o => o.Start), ops.Max(o => o.End));
    }

    /// <summary>Hash of everything the filled picture depends on: the file, the removals (not their ids) and the tuning.</summary>
    public static string Key(string source, IReadOnlyList<VideoEraseOp> ops)
    {
        var info = new FileInfo(source);
        var sb = new StringBuilder();
        sb.Append(VideoEraseSettings.Version).Append('|').Append(VideoEraseSettings.WorkWidth).Append('|').Append(info.FullName).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
        AppendOps(sb, ops);
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant()[..20];
    }

    /// <summary>
    /// Hash of the removals and the tuning alone, without the file: tells whether a result kept in a project file still belongs to its clip when the
    /// video is not on disk to make the whole <see cref="Key"/> (an unplugged disk).
    /// </summary>
    public static string OpsKey(IReadOnlyList<VideoEraseOp> ops)
    {
        var sb = new StringBuilder();
        sb.Append(VideoEraseSettings.Version).Append('|').Append(VideoEraseSettings.WorkWidth);
        AppendOps(sb, ops);
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant()[..20];
    }

    private static void AppendOps(StringBuilder sb, IReadOnlyList<VideoEraseOp> ops)
    {
        foreach (var op in ops.OrderBy(o => o.Start).ThenBy(o => o.End))
        {
            sb.Append("|op:").Append(F(op.Start)).Append('-').Append(F(op.End)).Append(":g").Append(F(op.Grow ?? VideoEraseSettings.DefaultGrow));
            foreach (var k in op.Keys.OrderBy(k => k.T))
            {
                sb.Append("|k").Append(F(k.T)).Append(',').Append(k.MaskWidth).Append('x').Append(k.MaskHeight).Append(',').Append(k.Mask);
            }
        }
    }

    public static string FilePath(string cacheDir, string key)
    {
        return System.IO.Path.Combine(cacheDir, "video-erase", key + ".mp4");
    }

    /// <summary>The cleaned file for a clip, when its removals were run and the file covers the part of the source the clip shows.</summary>
    public static ErasedSource? Find(Clip clip, string cacheDir)
    {
        return Resolve(clip, cacheDir).Source;
    }

    /// <summary>Whether the removals of a clip have a usable result: none to look for, ready, never run (or the file is gone), or run for a different stretch than the clip shows now.</summary>
    public static VideoEraseState StateOf(Clip clip, string cacheDir)
    {
        return Resolve(clip, cacheDir).State;
    }

    /// <summary>The cleaned file and the state of the removals of a clip in one look (the file is only set when the state is <see cref="VideoEraseState.Ready"/>).</summary>
    public static (ErasedSource? Source, VideoEraseState State) Resolve(Clip clip, string cacheDir)
    {
        if (clip.Kind != ClipKind.Video || !File.Exists(clip.Source))
        {
            return (null, VideoEraseState.None);
        }

        var ops = Active(clip);
        if (Range(ops) is not { } range)
        {
            return (null, VideoEraseState.None);
        }

        var key = Key(clip.Source, ops);
        var file = FilePath(cacheDir, key);
        if (!File.Exists(file))
        {
            return (null, VideoEraseState.Missing);
        }

        var end = clip.In + (clip.Duration * VideoFx.SpeedOf(clip));
        return clip.In >= range.Start - 0.001 && end <= range.End + Tolerance ? (new ErasedSource(file, clip.In - range.Start, key), VideoEraseState.Ready) : (null, VideoEraseState.OutOfDate);
    }

    private static string F(double v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
