namespace Muninn.Core.Model;

/// <summary>A click given to the object selector: position in the upright source picture (0..1, top-left) and whether it adds to or removes from the selection.</summary>
public sealed record ErasePoint(double X, double Y, bool Add = true);

/// <summary>A brush stroke on the mask: a polyline of points (0..1), the brush radius as a fraction of the picture's long side, and whether it adds or erases.</summary>
public sealed record EraseStroke(List<double[]> Points, double Radius, bool Add = true);

/// <summary>
/// One removal ("Borrar objetos"): the mask of the thing to take out and how it was made. The mask is what the export uses (so a machine without
/// the selection model still renders it); the clicks, box and strokes are kept only so the editor can reopen the selection. Coordinates are in the
/// upright source picture (after the EXIF rotation, before crop and rotation of the look).
/// </summary>
public sealed record EraseOp
{
    public string Id { get; init; } = "";

    /// <summary>False keeps the removal in the list but skips it (the toggle of the inspector). Null = true.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Width and height of the mask grid (same aspect as the picture).</summary>
    public int MaskWidth { get; init; }

    public int MaskHeight { get; init; }

    /// <summary>Run lengths of the mask in row order, alternating "outside, inside, outside..." (starts with outside), separated by commas.</summary>
    public string Mask { get; init; } = "";

    /// <summary>How far the mask is grown before filling, in pixels of a 1024 px long side (null: <see cref="Muninn.Core.Looks.ErasePolicy.DefaultGrow"/>).</summary>
    public double? Grow { get; init; }

    /// <summary>"high" fills with the diffusion engine ("Calidad alta", slower); null or anything else uses LaMa.</summary>
    public string? Quality { get; init; }

    /// <summary>Which of the variants of the high quality fill (0, 1, 2...) the user picked; null = 0.</summary>
    public int? Seed { get; init; }

    public List<ErasePoint>? Points { get; init; }

    public Rect? Box { get; init; }

    public List<EraseStroke>? Strokes { get; init; }
}
