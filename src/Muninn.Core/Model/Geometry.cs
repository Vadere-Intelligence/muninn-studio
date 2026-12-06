namespace Muninn.Core.Model;

/// <summary>
/// Perspective correction and lens distortion («Perspectiva»), applied to the photo before the straighten angle and the crop. Every field is -1..1 and 0 means
/// "off". The maths is <see cref="Muninn.Core.Looks.PerspectiveMath"/>, mirrored in <c>renderer/src/geometry.ts</c>.
/// </summary>
public sealed record PerspectiveFix
{
    /// <summary>Vertical keystone: positive widens the top of the picture (a building shot from below), negative the bottom.</summary>
    public double? Vertical { get; init; }

    /// <summary>Horizontal keystone: positive widens the left side, negative the right.</summary>
    public double? Horizontal { get; init; }

    /// <summary>Lens distortion: positive pushes the corners in (barrel look), negative pulls them out (pincushion look).</summary>
    public double? Distortion { get; init; }
}

/// <summary>
/// «Desenfoque de fondo»: the portrait-mode blur of what is behind the subject. The subject is the baked ISNet selection (<see cref="Raster"/>, the same format as
/// the «Sujeto» mask), so the preview, the thumbnails and the export blur exactly the same pixels without the model. Drawn by the renderer's layer shader.
/// </summary>
public sealed record BackgroundBlur
{
    /// <summary>The switch. Null or false = nothing happens.</summary>
    public bool? Enabled { get; init; }

    /// <summary>0..1, how strong the blur gets far behind the subject (null: 0.5).</summary>
    public double? Amount { get; init; }

    /// <summary>0..1, how soft the border between the subject and the blurred background is (null: 0.4).</summary>
    public double? Softness { get; init; }

    /// <summary>0..1, how much the bright spots of the background bloom into discs (null: 0).</summary>
    public double? Bloom { get; init; }

    /// <summary>The baked subject selection (long side 768).</summary>
    public MaskRaster? Raster { get; init; }
}
