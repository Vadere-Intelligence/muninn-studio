using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>
/// What the depth map of a photo says about whether it is worth showing in 3D. All shares are fractions (0..1) of the photo.
/// </summary>
/// <param name="ForegroundShare">Share of the frame the foreground covers (the pixels nearer than the threshold that splits near from far).</param>
/// <param name="BorderShare">Share of the frame's border ring the foreground touches (a wall or a floor that fills the frame touches all of it).</param>
/// <param name="Separation">How well the depth splits in two: the between-class share of the variance (1 = two clean levels, near 0 = a smooth ramp).</param>
/// <param name="Gap">Mean depth of the foreground minus the mean depth of the background (0..1 of the photo's own depth range).</param>
/// <param name="MainShare">Share of the foreground that is its biggest connected piece (a subject, not scattered specks).</param>
/// <param name="Contrast">Depth range of the photo before it is stretched to 0..1, relative to the nearest thing (a flat wall, a document or a screenshot is near 0).</param>
public sealed record Depth3dFacts(double ForegroundShare, double BorderShare, double Separation, double Gap, double MainShare, double Contrast);

/// <summary>The baked layers of one photo.</summary>
/// <param name="Background">RGBA: the colours behind the foreground in the band the camera can uncover (alpha = where it replaces the photo).</param>
/// <param name="Depth">RGBA: R = depth of the foreground layer (carried on beyond its silhouette), G = depth of the background layer (carried on under the foreground), B = foreground opacity; alpha is opaque. Near is bright.</param>
/// <param name="Fill">How the uncovered band was filled: <c>lama</c> (inpainting model) or <c>stretch</c> (the colours of the edge are pulled in).</param>
public sealed record Depth3dBake(NormalizedAsset Background, NormalizedAsset Depth, string Fill, Depth3dFacts Facts);

/// <summary>Bakes the depth and the uncovered background of a photo (implemented in Muninn.Analysis with Depth Anything V2 and LaMa; Core only knows the contract).</summary>
public interface IPhotoDepth3d
{
    /// <summary>True when the depth model is installed.</summary>
    bool Available { get; }

    /// <summary>True when the inpainting model (pack <c>erase</c>) is installed; without it the uncovered band is filled with a plain edge stretch.</summary>
    bool FillAvailable { get; }

    /// <summary>The layers for a photo (any file the app reads, upright after EXIF). Cached by the implementation under the file's version.</summary>
    Task<Depth3dBake> BakeAsync(string sourcePath, string cacheDir, CancellationToken ct);

    /// <summary>Only the facts of the depth map (cheap: no filling). Null when the model is missing or the photo cannot be read.</summary>
    Task<Depth3dFacts?> AnalyseAsync(string sourcePath, string cacheDir, CancellationToken ct);
}

/// <summary>Process-wide default, registered like <see cref="PhotoErasers"/>.</summary>
public static class PhotoDepth3ds
{
    public static IPhotoDepth3d? Default { get; set; }
}

/// <summary>What a clip's <see cref="Clip.Depth3d"/> asks for, and the keys of its layers in the plan.</summary>
public static class Depth3dPolicy
{
    public const double DefaultAmount = 0.5;

    /// <summary>Peak parallax (fraction of the frame's width between the nearest and the farthest thing) at amount 1.</summary>
    public const double MaxShift = 0.06;

    /// <summary>Suffix of the key of the background layer of a scene (like <c>#pair</c>).</summary>
    public const string BackgroundSuffix = "#bg3d";

    /// <summary>Suffix of the key of the depth layer of a scene.</summary>
    public const string DepthSuffix = "#depth3d";

    public static bool Wants(Clip clip)
    {
        return clip.Depth3d is { Enabled: true } && Compatible(clip);
    }

    /// <summary>Photos shown whole, on their own: not in a diptych, not a panorama. Collages and videos are other kinds of clip.</summary>
    public static bool Compatible(Clip clip)
    {
        return clip.Kind == ClipKind.Photo && clip.Pair is null && (clip.Panorama is null || clip.Panorama == PanoramaModes.Off);
    }

    public static double Amount(Clip clip)
    {
        return Math.Clamp(clip.Depth3d?.Amount ?? DefaultAmount, 0, 1);
    }

    public static string Motion(Clip clip)
    {
        return Depth3dMotions.Normalize(clip.Depth3d?.Motion);
    }

    public static string BackgroundKey(string clipId) => clipId + BackgroundSuffix;

    public static string DepthKey(string clipId) => clipId + DepthSuffix;

    /// <summary>
    /// Bakes the layers of every scene of a film that asks for 3D and returns them under the keys <see cref="BackgroundKey"/> and <see cref="DepthKey"/>.
    /// Without the model, or when a photo fails, that scene is left out (the renderer plays it flat) and the failure is only logged.
    /// </summary>
    public static async Task<Dictionary<string, NormalizedAsset>> BakeAsync(Film film, string cacheDir, Action<string> log, CancellationToken ct)
    {
        var layers = new Dictionary<string, NormalizedAsset>(StringComparer.Ordinal);
        if (PhotoDepth3ds.Default is not { Available: true } baker)
        {
            return layers;
        }

        foreach (var clip in film.Tracks.Visual.Where(Wants))
        {
            if (!File.Exists(clip.Source))
            {
                continue;
            }

            try
            {
                var bake = await baker.BakeAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
                layers[BackgroundKey(clip.Id)] = bake.Background;
                layers[DepthKey(clip.Id)] = bake.Depth;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log($"[{film.Id}] 3D photo skipped for {Path.GetFileName(clip.Source)}: {ex.Message}");
            }
        }

        return layers;
    }
}
