namespace Muninn.Core.Model;

/// <summary>The mask of the object on one frame the user marked (or corrected): <see cref="T"/> is source seconds, the mask a run-length text like <see cref="EraseOp.Mask"/>.</summary>
public sealed record VideoEraseKey(double T, int MaskWidth, int MaskHeight, string Mask);

/// <summary>
/// One removal of an object from a video clip ("Borrar objetos del vídeo"). The object is marked on <see cref="Keys"/> frames and followed in between;
/// <see cref="Start"/> and <see cref="End"/> (source seconds) are the part of the source that is filled. The filled picture is a cached file made by the
/// optional ProPainter pack (non-commercial licence); the preview and the export read the same file.
/// </summary>
public sealed record VideoEraseOp
{
    public string Id { get; init; } = "";

    /// <summary>False keeps the removal in the list but skips it. Null = true.</summary>
    public bool? Enabled { get; init; }

    public double Start { get; init; }

    public double End { get; init; }

    public List<VideoEraseKey> Keys { get; init; } = new();

    /// <summary>How far the mask is grown before filling, in pixels of the working picture (null: <see cref="VideoEraseSettings.DefaultGrow"/>).</summary>
    public double? Grow { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEnabled => Enabled != false;
}

/// <summary>Fixed tuning of the video removal; part of the cache key, so changing it never serves an old result.</summary>
public static class VideoEraseSettings
{
    public const string Version = "ve8";

    /// <summary>Width in pixels of the picture the object is followed and filled at (the result is pasted back into the full-size frames).</summary>
    public const int WorkWidth = 832;

    public const double DefaultGrow = 18;

    /// <summary>Share of the frame above which a mask is "large" (nothing behind it to recover).</summary>
    public const double LargeCoverage = 0.30;

    /// <summary>Longest stretch of video (seconds) one removal can cover: the tracker holds every frame in memory (about 12.6 MB each) and the run writes them raw.</summary>
    public const double MaxSeconds = 15;

    /// <summary>The same limit in frames, for high frame rates.</summary>
    public const int MaxFrames = 600;
}
