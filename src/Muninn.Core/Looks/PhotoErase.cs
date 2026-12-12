using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>Takes objects out of a normalised photo (implemented in Muninn.Analysis with an inpainting model; Core only knows the contract).</summary>
public interface IPhotoEraser
{
    /// <summary>True when the model that fills the holes is installed.</summary>
    bool Available { get; }

    /// <summary>The photo with every removal filled in, at the same size. Cached by the implementation.</summary>
    Task<NormalizedAsset> EraseAsync(NormalizedAsset source, IReadOnlyList<EraseOp> removals, string cacheDir, CancellationToken ct, Action<double>? progress = null);

    /// <summary>True when the diffusion engine of "Calidad alta" is installed.</summary>
    bool HighQualityAvailable => false;
}

/// <summary>Which removals of a clip count, and the key that says "same removals".</summary>
public static class ErasePolicy
{
    /// <summary>Default growth of the mask (pixels of a 1024 px long side): covers the fringe and soft shadow edge of the object.</summary>
    public const double DefaultGrow = 6;

    /// <summary>Smallest automatic growth (pixels of a 1024 px long side): enough to take the anti-aliased fringe of the object.</summary>
    public const double MinGrow = 3;

    /// <summary>
    /// Growth of the mask when the user did not choose one: 5% of the object's long side (in pixels of a 1024 px long side), between <see cref="MinGrow"/> and
    /// <see cref="DefaultGrow"/>. A big mask makes the fill worse, so a small object is not grown by as much as a big one.
    /// </summary>
    public static double AutoGrow(double objectLongSide) => Math.Clamp(0.05 * objectLongSide, MinGrow, DefaultGrow);

    /// <summary>Mask area (fraction of the photo) above which the result rarely looks natural.</summary>
    public const double BigMask = 0.35;

    private const string Version = "er4";

    public static IReadOnlyList<EraseOp> Active(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Look?.Erase is not { Count: > 0 } ops)
        {
            return Array.Empty<EraseOp>();
        }

        return ops.Where(IsUsable).ToList();
    }

    /// <summary>Largest side of a removal's mask grid: the editor bakes 1024; a project from elsewhere cannot make the engine allocate gigabytes.</summary>
    public const int MaxMaskSide = 4096;

    /// <summary>Largest growth, in pixels of a 1024 px long side.</summary>
    public const double MaxGrow = 64;

    /// <summary>A switched-on removal with a mask grid of a sane size (both sides 1 to <see cref="MaxMaskSide"/>) and a mask.</summary>
    public static bool IsUsable(EraseOp o)
    {
        return o.Enabled != false && o.MaskWidth is > 0 and <= MaxMaskSide && o.MaskHeight is > 0 and <= MaxMaskSide && o.Mask.Length > 0;
    }

    /// <summary>True when the removal asks for the diffusion engine ("Calidad alta").</summary>
    public static bool IsHigh(EraseOp op) => string.Equals(op.Quality, "high", StringComparison.OrdinalIgnoreCase);

    public static bool Wants(Clip clip) => Active(clip).Count > 0;

    /// <summary>Stable text of the active removals (masks, growth, order) mixed with the algorithm version; empty when there are none.</summary>
    public static string Key(IReadOnlyList<EraseOp> removals)
    {
        if (removals.Count == 0)
        {
            return "";
        }

        var text = new StringBuilder(Version);
        foreach (var o in removals)
        {
            text.Append('|').Append(o.MaskWidth).Append('x').Append(o.MaskHeight).Append(':').Append(o.Mask).Append(':').Append(o.Grow is { } grow ? grow.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "auto");
            if (IsHigh(o))
            {
                text.Append(":hq").Append(o.Seed ?? 0);
            }
        }

        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant()[..16];
    }

    public static string Key(Clip clip) => Key(Active(clip));
}

/// <summary>Process-wide default eraser, registered like <see cref="PhotoEnhancers"/>.</summary>
public static class PhotoErasers
{
    public static IPhotoEraser? Default { get; set; }
}
