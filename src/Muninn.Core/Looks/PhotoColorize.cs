using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>Colourises black and white (or sepia) photos with AI (implemented in Muninn.Analysis with DDColor; Core only knows the contract).</summary>
public interface IPhotoColorizer
{
    /// <summary>True when the model is installed.</summary>
    bool Available { get; }

    /// <summary>The photo with colour added at <paramref name="amount"/> (0..1): the model works at its own size and only the colour is carried to the full-size picture, so the detail of the original stays. Cached by the implementation.</summary>
    Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct);
}

/// <summary>What a clip's <see cref="Look.Colorize"/> asks for.</summary>
public static class ColorizePolicy
{
    /// <summary>Strength used when the look does not say: a touch under the model's own, which leans to saturated colours.</summary>
    public const double DefaultAmount = 0.8;

    public static bool Wants(Clip clip)
    {
        return clip.Kind == ClipKind.Photo && clip.Look?.Colorize == true;
    }

    /// <summary>Strength of the colour, 0..1, quantised to 0.05 so cache keys stay stable.</summary>
    public static double Amount(Clip clip)
    {
        return Math.Round(Math.Clamp(clip.Look?.ColorizeAmount ?? DefaultAmount, 0, 1) * 20) / 20;
    }
}

/// <summary>Process-wide default colouriser, registered like <see cref="PhotoRestorers"/>.</summary>
public static class PhotoColorizers
{
    public static IPhotoColorizer? Default { get; set; }
}
