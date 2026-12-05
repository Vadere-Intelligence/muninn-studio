using System.Globalization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Localization;

namespace Muninn.Core.Looks;

/// <summary>One artistic style: the id stored in <see cref="Look.ArtStyle"/>, its Spanish name and the model file that paints it.</summary>
public sealed record ArtStyle(string Id, string Label, string Hint, string ModelFile);

/// <summary>The styles Muninn can paint (fast neural style transfer, ONNX model zoo, BSD-3-Clause).</summary>
public static class ArtStyles
{
    public static IReadOnlyList<ArtStyle> All => new[]
    {
        new ArtStyle("mosaic", Loc.T("core.style.mosaic.label"), Loc.T("core.style.mosaic.hint"), "style_mosaic.onnx"),
        new ArtStyle("candy", Loc.T("core.style.candy.label"), Loc.T("core.style.candy.hint"), "style_candy.onnx"),
        new ArtStyle("udnie", Loc.T("core.style.udnie.label"), Loc.T("core.style.udnie.hint"), "style_udnie.onnx"),
        new ArtStyle("rain-princess", Loc.T("core.style.rainPrincess.label"), Loc.T("core.style.rainPrincess.hint"), "style_rain_princess.onnx"),
        new ArtStyle("pointilism", Loc.T("core.style.pointilism.label"), Loc.T("core.style.pointilism.hint"), "style_pointilism.onnx"),
    };

    public static ArtStyle? Find(string? id)
    {
        return All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
    }
}

/// <summary>Paints a photo in an artistic style (implemented in Muninn.Analysis with ONNX Runtime; Core only knows the contract).</summary>
public interface IPhotoStylizer
{
    /// <summary>True when the model of that style is installed.</summary>
    bool IsAvailable(string styleId);

    /// <summary>The photo painted in the style at <paramref name="amount"/> (0..1, how much of the painting is mixed with the original). Cached by the implementation.</summary>
    Task<NormalizedAsset> StyleAsync(NormalizedAsset source, string styleId, double amount, string cacheDir, CancellationToken ct);

    /// <summary>A small picture (long side <paramref name="side"/>) of the photo in the style at full strength, for the picker. Cached by the implementation; returns the JPEG path.</summary>
    Task<string> PreviewAsync(string sourcePath, string styleId, int side, string cacheDir, CancellationToken ct);
}

/// <summary>What a clip's <see cref="Look.ArtStyle"/> asks for.</summary>
public static class StylePolicy
{
    /// <summary>Strength used when the look does not say: most of the painting, a little of the real photo kept.</summary>
    public const double DefaultAmount = 0.85;

    public static bool Wants(Clip clip)
    {
        return clip.Kind == ClipKind.Photo && ArtStyles.Find(clip.Look?.ArtStyle) is not null;
    }

    /// <summary>Strength of the style, 0..1, quantised to 0.05 so cache keys stay stable.</summary>
    public static double Amount(Clip clip)
    {
        return Quantise(clip.Look?.ArtStyleAmount ?? DefaultAmount);
    }

    public static double Quantise(double amount)
    {
        return Math.Round(Math.Clamp(amount, 0, 1) * 20) / 20;
    }

    /// <summary>The part of the preview-marker key that depends on the style (empty when the clip has none, so older keys do not change).</summary>
    public static string MarkerKey(Clip clip)
    {
        return Wants(clip) ? string.Create(CultureInfo.InvariantCulture, $"|style:{clip.Look!.ArtStyle}:{Amount(clip)}") : string.Empty;
    }
}

/// <summary>Process-wide default stylizer, registered like <see cref="PhotoColorizers"/>.</summary>
public static class PhotoStylizers
{
    public static IPhotoStylizer? Default { get; set; }
}
