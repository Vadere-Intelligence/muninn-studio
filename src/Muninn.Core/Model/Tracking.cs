namespace Muninn.Core.Model;

/// <summary>One position of a tracked object. <see cref="T"/> is in source seconds after <see cref="TrackSpec.SourceIn"/> (so trimming the scene later keeps the track right); X and Y are the centre of the object in the upright source picture, 0..1.</summary>
public sealed record TrackKeyframe
{
    public double T { get; init; }
    public double X { get; init; }
    public double Y { get; init; }

    /// <summary>Placed or moved by hand (the tracker does not touch it when tracking again).</summary>
    public bool Manual { get; init; }
}

/// <summary>
/// An object followed through a video scene. A text or an overlay with a <see cref="TrackSpec"/> keeps its centre on the object (plus
/// <see cref="OffsetX"/> / <see cref="OffsetY"/>, fractions of the frame): the resolver bakes the keyframes into <c>path</c> frame by frame.
/// </summary>
public sealed record TrackSpec
{
    /// <summary>Video scene the object is in.</summary>
    public string ClipId { get; init; } = string.Empty;

    /// <summary>Source time the keyframes count from.</summary>
    public double SourceIn { get; init; }

    public List<TrackKeyframe> Keyframes { get; init; } = new();

    /// <summary>Size of the box the user drew, as a fraction of the source picture (for showing it again).</summary>
    public double BoxW { get; init; } = 0.15;
    public double BoxH { get; init; } = 0.15;

    /// <summary>0 follows every wobble, 1 glides: width of the smoothing in a fraction of a second (0..1 of 0.8 s).</summary>
    public double Smoothing { get; init; } = 0.4;

    /// <summary>Distance between the object and the item, fractions of the frame.</summary>
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }

    /// <summary>Source seconds (after <see cref="SourceIn"/>) where the tracker lost the object, or null when it held on.</summary>
    public double? LostAt { get; init; }
}

/// <summary>One frame of a baked path: centre of the item in the frame, 0..1, `T` seconds after the item appears.</summary>
public sealed record TrackPoint(double T, double X, double Y);
