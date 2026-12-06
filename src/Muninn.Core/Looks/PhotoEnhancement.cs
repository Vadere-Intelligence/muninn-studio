using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>Upscales a normalised photo with AI (implemented in Muninn.Analysis with Real-ESRGAN; Core only knows the contract).</summary>
public interface IPhotoEnhancer
{
    /// <summary>True when the model is installed.</summary>
    bool Available { get; }

    /// <summary>The photo enlarged 4x by the model and brought back to <paramref name="targetLongSide"/> pixels on its long side. Cached by the implementation.</summary>
    Task<NormalizedAsset> UpscaleAsync(NormalizedAsset source, int targetLongSide, string cacheDir, CancellationToken ct);
}

/// <summary>Decides when a photo is too small for the picture it is shown in.</summary>
public static class UpscalePolicy
{
    /// <summary>Longest side the upscaled photo is brought to (4K).</summary>
    public const int MaxLongSide = 3840;

    /// <summary>
    /// Scale needed so that the photo (after crop / rotation and the tightest Ken Burns window) has at least one source pixel per output pixel,
    /// or 1 when it is already big enough. Values below 1.2 are not worth a model run.
    /// </summary>
    public static double NeededScale(Clip clip, OutputSettings output, int assetWidth, int assetHeight)
    {
        if (clip.Kind != ClipKind.Photo || assetWidth <= 0 || assetHeight <= 0)
        {
            return 1;
        }

        var look = clip.Look;
        var rotated = look?.Rotate is { } r && (r / 90) % 2 != 0;
        double w = rotated ? assetHeight : assetWidth;
        double h = rotated ? assetWidth : assetHeight;
        if (look?.Perspective is { } fix && !PerspectiveMath.IsNeutral(fix))
        {
            // The corrected picture is enlarged to fill the frame: fewer source pixels cover it.
            var fitZoom = PerspectiveMath.Zoom(look.Straighten ?? 0, PerspectiveMath.Resolve(fix), w, h);
            w /= fitZoom;
            h /= fitZoom;
        }

        if (look?.Crop is { } crop)
        {
            w *= Math.Clamp(crop.W, 0.02, 1);
            h *= Math.Clamp(crop.H, 0.02, 1);
        }

        // The photo covers the frame: the shorter ratio decides which side is the tight one.
        var cover = clip.Fit == FitMode.Cover;
        var scaleW = output.Width / w;
        var scaleH = output.Height / h;
        var fit = cover ? Math.Max(scaleW, scaleH) : Math.Min(scaleW, scaleH);
        var zoom = 1.0;
        if (clip.KenBurns is { } kb)
        {
            var window = Math.Min(Math.Min(kb.From.W, kb.To.W), Math.Min(kb.From.H, kb.To.H));
            zoom = 1.0 / Math.Max(0.2, window);
        }

        return Math.Max(1, fit * zoom);
    }

    /// <summary>Whether this clip should go through the upscaler for this export.</summary>
    public static bool ShouldUpscale(Clip clip, OutputSettings output, int assetWidth, int assetHeight)
    {
        return (clip.Look?.Upscale ?? "auto") switch
        {
            "off" => false,
            "on" => true,
            _ => NeededScale(clip, output, assetWidth, assetHeight) >= 1.2,
        };
    }

    /// <summary>Long side to bring an upscaled photo to: what the frame needs (rounded up), never more than 4x the source nor <see cref="MaxLongSide"/>.</summary>
    public static int TargetLongSide(double neededScale, int assetWidth, int assetHeight)
    {
        var longSide = Math.Max(assetWidth, assetHeight);
        var scale = Math.Clamp(Math.Ceiling(neededScale * 10) / 10, 1.5, 4);
        return Math.Min(MaxLongSide, (int)Math.Round(longSide * scale / 2) * 2);
    }
}

/// <summary>Restores old or blurry portraits (implemented in Muninn.Analysis: classic dust / scratch removal and GFPGAN face restoration).</summary>
public interface IPhotoRestorer
{
    /// <summary>True when the face model is installed (cleaning needs no model).</summary>
    bool Available { get; }

    /// <summary>The photo without dust specks and thin scratches (classic filter, cached).</summary>
    Task<NormalizedAsset> CleanAsync(NormalizedAsset source, string cacheDir, CancellationToken ct);

    /// <summary>Every face found is restored by the model and pasted back with a soft mask (<paramref name="amount"/> 0..1, cached).</summary>
    Task<NormalizedAsset> RestoreFacesAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct);
}

/// <summary>What a clip's <see cref="Look.Restore"/> asks for.</summary>
public static class RestorePolicy
{
    public const string Faces = "faces";
    public const string Old = "old";

    public static bool Wants(Clip clip)
    {
        return clip.Kind == ClipKind.Photo && clip.Look?.Restore is Faces or Old;
    }

    /// <summary>"Restaurar foto antigua": clean first, enlarge unless the clip says never, then restore the faces.</summary>
    public static bool IsOld(Clip clip)
    {
        return clip.Look?.Restore == Old;
    }

    /// <summary>Blend of the restored faces, 0..1 (default 1), quantised to 0.05 so cache keys stay stable.</summary>
    public static double Amount(Clip clip)
    {
        return Math.Round(Math.Clamp(clip.Look?.RestoreAmount ?? 1, 0, 1) * 20) / 20;
    }
}

/// <summary>Process-wide default restorer, registered like <see cref="PhotoEnhancers"/>.</summary>
public static class PhotoRestorers
{
    public static IPhotoRestorer? Default { get; set; }
}

/// <summary>Process-wide default upscaler; the CLI and the app server register theirs at start-up.</summary>
public static class PhotoEnhancers
{
    public static IPhotoEnhancer? Default { get; set; }
}
