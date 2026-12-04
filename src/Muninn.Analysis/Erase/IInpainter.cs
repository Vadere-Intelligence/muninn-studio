using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Erase;

/// <summary>
/// Fills the hole of a picture with plausible content. The seam for other engines (a diffusion "high quality" one, video removal): the
/// <see cref="EraseEngine"/> crops, scales, blends and matches grain around it, so an engine only has to fill a square of <see cref="InputSize"/> pixels.
/// </summary>
public interface IInpainter
{
    /// <summary>Side of the square picture the engine works at.</summary>
    int InputSize { get; }

    /// <summary>
    /// Fills the pixels where <paramref name="mask"/> is 1. <paramref name="image"/> is <see cref="InputSize"/> x <see cref="InputSize"/>, the mask has the same size
    /// (one byte per pixel). Returns the whole filled picture, same size.
    /// </summary>
    RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct);
}
