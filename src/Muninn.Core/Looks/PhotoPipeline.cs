using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>
/// The AI chain a photo goes through before it is drawn: clean (old photos), enlarge (AI, when the photo is too small or "old" asks for it),
/// restore faces, colourise and, last, paint in an artistic style. It always runs on the same reduced photo (<see cref="WorkSide"/>); the editor runs it in the background and
/// shows the result as the clip's picture once it is ready, and the export starts from that same result, so both share the caches under <c>photos-*</c> and nothing is
/// computed twice. <see cref="FullPhoto"/> carries what it did to the photo at its own resolution.
/// </summary>
public static class PhotoPipeline
{
    // pp2: the reduced photo comes from a better filter, and a photo that is already big is not sent to the enlarger
    private const string PreviewVersion = "pp2";

    /// <summary>Long side of the reduced photo the steps work on: what they decide (faces, the fill of a removal, the colour) is the same in the preview and in the export.</summary>
    public const int WorkSide = 3840;

    /// <summary>The photo the steps of a clip start from: whole, upright and no bigger than <see cref="WorkSide"/>.</summary>
    public static Task<NormalizedAsset> WorkPhotoAsync(string source, string cacheDir, CancellationToken ct) => PhotoNormalizer.NormalizeAsync(source, WorkSide, cacheDir, ct);

    /// <summary>Clean, enlarge, restore faces and colourise, in that order: each model sees the cleanest pixels the previous one made, faces are pasted at the final size and the colour is carried to the finished picture.</summary>
    public static async Task<NormalizedAsset> EnhanceAsync(
        Clip clip,
        NormalizedAsset asset,
        OutputSettings output,
        IPhotoEnhancer? enhancer,
        IPhotoRestorer? restorer,
        IPhotoColorizer? colorizer,
        string filmId,
        string cacheDir,
        Action<string> log,
        CancellationToken token,
        PhotoStages? stages = null)
    {
        var restore = RestorePolicy.Wants(clip);
        var old = restore && RestorePolicy.IsOld(clip);
        var name = System.IO.Path.GetFileName(clip.Source);
        if (PhotoErasers.Default is { Available: true } eraser && ErasePolicy.Active(clip) is { Count: > 0 } removals)
        {
            log($"[{filmId}] removing {removals.Count} object(s) from {name}");
            asset = await eraser.EraseAsync(asset, removals, cacheDir, token).ConfigureAwait(false);
        }
        else if (ErasePolicy.Active(clip) is { Count: > 0 } skipped)
        {
            // never in silence: the removed object is back in this picture
            log($"[{filmId}] WARNING: {skipped.Count} removal(s) of {name} skipped: the model for removing objects is not installed");
        }

        stages?.Erased = asset;

        if (PhotoRetouchers.Default is { } retoucher && RetouchPolicy.ActiveSpots(clip) is { Count: > 0 } spots)
        {
            log($"[{filmId}] retouching {spots.Count} spot(s) of {name}");
            asset = await retoucher.SpotsAsync(asset, spots, cacheDir, token).ConfigureAwait(false);
        }

        stages?.Spotted = asset;

        if (old && restorer is { } cleaner)
        {
            log($"[{filmId}] cleaning dust and scratches of {name}");
            asset = await cleaner.CleanAsync(asset, cacheDir, token).ConfigureAwait(false);
        }

        stages?.Cleaned = asset;
        // a photo at the enlarger's own limit has nothing to win: it would come back at the size it went in (the film takes what is missing from the original)
        var upscale = enhancer is { Available: true } && Math.Max(asset.Width, asset.Height) < UpscalePolicy.MaxLongSide && (UpscalePolicy.ShouldUpscale(clip, output, asset.Width, asset.Height) || (old && clip.Look?.Upscale != "off"));
        if (upscale)
        {
            var needed = Math.Max(UpscalePolicy.NeededScale(clip, output, asset.Width, asset.Height), old ? 2 : 1.5);
            log($"[{filmId}] upscaling {name} ({asset.Width}x{asset.Height}) with AI");
            asset = await enhancer!.UpscaleAsync(asset, UpscalePolicy.TargetLongSide(needed, asset.Width, asset.Height), cacheDir, token).ConfigureAwait(false);
        }

        if (restore && restorer is { Available: true } faces)
        {
            log($"[{filmId}] restoring faces of {name}");
            asset = await faces.RestoreFacesAsync(asset, RestorePolicy.Amount(clip), cacheDir, token).ConfigureAwait(false);
        }

        if (PhotoRetouchers.Default is { PortraitAvailable: true } portraitRetoucher && RetouchPolicy.ActivePortrait(clip) is { } portrait)
        {
            log($"[{filmId}] retouching the portraits of {name}");
            asset = await portraitRetoucher.PortraitAsync(asset, portrait, cacheDir, token).ConfigureAwait(false);
        }

        if (ColorizePolicy.Wants(clip) && colorizer is { Available: true } painter)
        {
            log($"[{filmId}] colourising {name}");
            stages?.Colourised = true;
            asset = await painter.ColorizeAsync(asset, ColorizePolicy.Amount(clip), cacheDir, token).ConfigureAwait(false);
        }

        if (StylePolicy.Wants(clip) && PhotoStylizers.Default is { } stylizer && stylizer.IsAvailable(clip.Look!.ArtStyle!))
        {
            log($"[{filmId}] painting {name} in the style {clip.Look!.ArtStyle}");
            stages?.Painted = StylePolicy.Amount(clip);
            asset = await stylizer.StyleAsync(asset, clip.Look.ArtStyle!, StylePolicy.Amount(clip), cacheDir, token).ConfigureAwait(false);
        }

        stages?.Final = asset;
        return asset;
    }

    /// <summary>
    /// Any part of the finished photo at the resolution asked for, up to the photo's own (see <see cref="FullPhoto"/>): what the editor shows when it is enlarged and what
    /// the export draws. <paramref name="region"/> is 0..1 of the whole upright photo.
    /// </summary>
    public static Task<FullRegion> FullRegionAsync(Clip clip, OutputSettings output, Rect region, int width, int height, string cacheDir, Action<string>? log, CancellationToken ct)
    {
        return FullPhoto.RegionAsync(clip, output, region, width, height, cacheDir, log, ct);
    }

    /// <summary>True when the clip asks for a step the editor preview shows (restoration or colour) and the model for it is installed.</summary>
    public static bool NeedsPreviewProcessing(Clip clip, IPhotoRestorer? restorer, IPhotoColorizer? colorizer)
    {
        return (ErasePolicy.Wants(clip) && PhotoErasers.Default is { Available: true })
            || (RetouchPolicy.WantsSpots(clip) && PhotoRetouchers.Default is not null)
            || (RetouchPolicy.WantsPortrait(clip) && PhotoRetouchers.Default is { PortraitAvailable: true })
            || (RestorePolicy.Wants(clip) && restorer is { Available: true })
            || (ColorizePolicy.Wants(clip) && colorizer is { Available: true })
            || (StylePolicy.Wants(clip) && PhotoStylizers.Default?.IsAvailable(clip.Look!.ArtStyle!) == true);
    }

    /// <summary>True when the look changes the photo itself and what it needs is installed: what is drawn is then not the file of the clip.</summary>
    public static bool Changes(Clip clip) => NeedsPreviewProcessing(clip, PhotoRestorers.Default, PhotoColorizers.Default);

    /// <summary>Marker file that says where the processed photo of this clip (for this look and this frame size) is: its content is the path of the finished picture.</summary>
    public static string PreviewMarkerPath(Clip clip, OutputSettings output, string cacheDir)
    {
        var look = clip.Look;
        var needed = Math.Round(UpscalePolicy.NeededScale(clip, output, clip.SourceWidth, clip.SourceHeight), 1);
        var settings = string.Create(
            CultureInfo.InvariantCulture,
            $"{look?.Restore}|{RestorePolicy.Amount(clip)}|{look?.Upscale}|{(ColorizePolicy.Wants(clip) ? ColorizePolicy.Amount(clip) : -1)}|{needed}|{output.Width}x{output.Height}|{PreviewVersion}{StylePolicy.MarkerKey(clip)}|{ErasePolicy.Key(clip)}{RetouchMarkerKey(clip)}");
        var dir = System.IO.Path.Combine(cacheDir, "photos-preview");
        return System.IO.Path.Combine(dir, PhotoNormalizer.CacheKey(clip.Source, settings) + ".path");
    }

    /// <summary>Spot and portrait retouching in the marker key; empty (so old keys do not change) when the clip has none.</summary>
    private static string RetouchMarkerKey(Clip clip)
    {
        var spots = PhotoRetouchers.Default is { } retoucher ? RetouchPolicy.SpotKey(clip) + (RetouchPolicy.SpotKey(clip).Length > 0 ? retoucher.SpotFlavour : "") : "";
        var portrait = PhotoRetouchers.Default is { PortraitAvailable: true } ? RetouchPolicy.PortraitKey(clip) : "";
        return spots.Length == 0 && portrait.Length == 0 ? "" : $"|rt:{spots}:{portrait}";
    }

    /// <summary>The finished picture of a clip if the background job already made it (and its file is still there).</summary>
    public static string? ReadPreviewMarker(Clip clip, OutputSettings output, string cacheDir)
    {
        var marker = PreviewMarkerPath(clip, output, cacheDir);
        if (!File.Exists(marker))
        {
            return null;
        }

        var lines = File.ReadAllText(marker).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        if (lines.Length > 1 && lines[1] == FailedTag && DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) > FailedPreviewLife)
        {
            // the failure is old: the background job is run again
            return null;
        }

        return File.Exists(lines[0]) ? lines[0] : null;
    }

    /// <summary>
    /// Runs the whole chain on the reduced photo (the same call, so the same caches, as the export) and records where the result is.
    /// When a step fails the marker points at the plain photo, so the editor stops waiting; the exception is rethrown after that.
    /// </summary>
    public static async Task<string> BuildPreviewAsync(Clip clip, OutputSettings output, string cacheDir, Action<string> log, CancellationToken token)
    {
        var marker = PreviewMarkerPath(clip, output, cacheDir);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(marker)!);
        var plain = await WorkPhotoAsync(clip.Source, cacheDir, token).ConfigureAwait(false);
        try
        {
            var asset = await EnhanceAsync(clip, plain, output, PhotoEnhancers.Default, PhotoRestorers.Default, PhotoColorizers.Default, "preview", cacheDir, log, token).ConfigureAwait(false);
            WriteMarker(marker, asset.Path);
            return asset.Path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WriteMarker(marker, plain.Path, failed: true);
            throw;
        }
    }

    /// <summary>
    /// How long a preview that failed shows the untouched photo before it is tried again: the editor stops waiting at once, and one passing
    /// failure (a full graphics card) does not pin the photo without its removal or restoration until the look changes.
    /// </summary>
    internal static TimeSpan FailedPreviewLife { get; set; } = TimeSpan.FromMinutes(2);

    private const string FailedTag = "failed";

    private static void WriteMarker(string marker, string path, bool failed = false)
    {
        var partial = Muninn.Core.Processing.CacheFile.TempPath(marker);
        File.WriteAllText(partial, failed ? path + "\n" + FailedTag : path);
        Muninn.Core.Processing.CacheFile.Commit(partial, marker);
    }

    /// <summary>Stable text for the pending list of a preview (used by the server to recognise the same job).</summary>
    public static string JobKey(IEnumerable<Clip> clips, OutputSettings output, string cacheDir)
    {
        var text = string.Join('\n', clips.Select(c => PreviewMarkerPath(c, output, cacheDir)).OrderBy(m => m, StringComparer.Ordinal));
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
    }
}
