namespace Muninn.Core.Model;

/// <summary>
/// One stroke of the spot healing and clone brush («Retoque»). Positions are fractions of the upright source picture (after the EXIF rotation, before the
/// crop and rotation of the look), so the operation follows the photo whatever its size. One operation is one stroke, which is what the editor undoes.
/// </summary>
public sealed record SpotOp
{
    public string Id { get; init; } = "";

    /// <summary>False keeps the operation in the list but skips it. Null = true.</summary>
    public bool? Enabled { get; init; }

    /// <summary><c>heal</c> (fills from the surroundings and keeps the lighting and the texture) or <c>clone</c> (copies from <see cref="Source"/>).</summary>
    public string Kind { get; init; } = "heal";

    /// <summary>The brushed polyline (0..1, top-left origin). A single point is a click.</summary>
    public List<CurvePoint> Points { get; init; } = [];

    /// <summary>Brush radius as a fraction of the picture's long side.</summary>
    public double Radius { get; init; } = 0.01;

    /// <summary>
    /// Where the first brushed point is copied from (the whole stroke is shifted by the same amount). Needed by <c>clone</c>; for <c>heal</c> a null source means
    /// "find the best match around" and a point means "heal from here".
    /// </summary>
    public CurvePoint? Source { get; init; }

    /// <summary>0..1, softness of the brush edge (null: 0.5).</summary>
    public double? Feather { get; init; }

    /// <summary>0..1, strength of the operation (null: 1).</summary>
    public double? Opacity { get; init; }
}

/// <summary>
/// Portrait retouching: skin smoothing that keeps the pores, eye brightening and teeth whitening on the faces YuNet finds. <see cref="Amount"/> is the
/// master strength of the «Retoque de retrato» switch; <see cref="Skin"/>, <see cref="Eyes"/> and <see cref="Teeth"/> scale it for each tool.
/// </summary>
public sealed record PortraitRetouch
{
    /// <summary>The switch. Null or false = nothing happens.</summary>
    public bool? Enabled { get; init; }

    /// <summary>0..1, master strength (null: 0.6).</summary>
    public double? Amount { get; init; }

    /// <summary>0..1, share of the master strength given to skin smoothing (null: 1).</summary>
    public double? Skin { get; init; }

    /// <summary>0..1, share of the master strength given to eye brightening (null: 1).</summary>
    public double? Eyes { get; init; }

    /// <summary>0..1, share of the master strength given to teeth whitening (null: 1).</summary>
    public double? Teeth { get; init; }

    /// <summary>
    /// Which faces to retouch, by their order from left to right in the photo (0 is the leftmost). Null = every face. Older projects only: the order
    /// changes when an erasure removes a face, so the editor writes <see cref="Centers"/> instead, which wins when both are present.
    /// </summary>
    public List<int>? Faces { get; init; }

    /// <summary>
    /// The chosen faces by where they are: the centre of each face box as fractions of the upright source picture. At render time every centre picks the
    /// nearest detected face (within the size of that face); a centre with no face near it retouches nobody. Null or empty = use <see cref="Faces"/>.
    /// </summary>
    public List<CurvePoint>? Centers { get; init; }
}
