using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Server;

/// <param name="Points">Clicks on (or off) the object, 0..1 of the upright picture.</param>
/// <param name="Box">Optional box around the object (0..1).</param>
/// <param name="Strokes">Brush strokes applied after the selection, in order.</param>
public sealed record EraseSelectParams(string Source, List<ErasePoint>? Points = null, Rect? Box = null, List<EraseStroke>? Strokes = null);

/// <param name="Removals">The removals to apply (the clip's active ones plus the one being tried).</param>
public sealed record ErasePreviewParams(string Source, List<EraseOp> Removals);

/// <param name="Removals">All the removals of the clip plus the one being tried.</param>
/// <param name="OpId">The removal to make variants of (the one being tried).</param>
/// <param name="Count">How many variants (default 3).</param>
public sealed record EraseVariantsParams(string Source, List<EraseOp> Removals, string OpId, int? Count = null);

/// <summary>Methods of "Borrar objetos": which models are installed, the selection of an object (SAM 2) and a before / after of the removal (LaMa).</summary>
public sealed partial class AppMethods
{
    private static readonly Sam2Segmenter Segmenter = new();

    private void RegisterErase(RpcDispatcher rpc)
    {
        rpc.Register("erase.info", EraseInfo);
        rpc.Register("erase.select", EraseSelect);
        rpc.Register("erase.preview", ErasePreview);
        rpc.Register("erase.variants", EraseVariants);
    }

    /// <summary><c>{ fill, select, device }</c>: whether the model that fills (LaMa) and the one that selects (SAM 2) are installed.</summary>
    private static Task<object?> EraseInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new
        {
            fill = LamaInpainter.ModelInstalled,
            high = LamaInpainter.ModelInstalled && SdInpainter.ModelsInstalled,
            select = Sam2Segmenter.ModelsInstalled,
            files = new[] { LamaInpainter.ModelFile, Sam2Segmenter.EncoderFile, Sam2Segmenter.DecoderFile }.Concat(SdInpainter.Files.Where(f => f.StartsWith(SdInpainter.Folder, StringComparison.Ordinal))).ToArray(),
        });
    }

    /// <summary>
    /// The selection for some clicks, a box and brush strokes: <c>{ width, height, mask, coverage, overlay, seconds }</c> where <c>mask</c> is the run-length text
    /// the project stores, <c>coverage</c> the share of the photo (0..1) and <c>overlay</c> a small tinted PNG (data URL) to draw over the picture.
    /// </summary>
    private async Task<object?> EraseSelect(RpcContext ctx)
    {
        var p = ctx.Get<EraseSelectParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var usesModel = p.Points is { Count: > 0 } || p.Box is not null;
        if (usesModel && !Sam2Segmenter.ModelsInstalled)
        {
            throw new RpcException(-32000, "Falta el modelo para elegir objetos con un clic en este equipo. Con el pincel se puede marcar a mano.");
        }

        var watch = Stopwatch.StartNew();
        var (mask, width, height) = await Task.Run(
            () =>
            {
                if (usesModel)
                {
                    return Segmenter.Select(p.Source, p.Points, p.Box, p.Strokes);
                }

                // Only the brush: the grid is the picture's own, at most 1024 px on the long side.
                var size = ImageLoader.Load(p.Source, 1024);
                var plain = new byte[size.Width * size.Height];
                Sam2Segmenter.ApplyStrokes(plain, size.Width, size.Height, p.Strokes);
                return (plain, size.Width, size.Height);
            },
            ctx.Cancellation).ConfigureAwait(false);
        var inside = MaskOps.Count(mask);
        return new
        {
            width,
            height,
            mask = MaskOps.Encode(mask),
            coverage = Math.Round(inside / (double)mask.Length, 4),
            overlay = OverlayDataUrl(mask, width, height),
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
        };
    }

    private static string OverlayDataUrl(byte[] mask, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 0)
            {
                continue;
            }

            rgba[i * 4] = 255;
            rgba[(i * 4) + 1] = 45;
            rgba[(i * 4) + 2] = 85;
            rgba[(i * 4) + 3] = 140;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var encoded = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        return "data:image/png;base64," + Convert.ToBase64String(encoded.ToArray());
    }

    /// <summary>
    /// A before / after pair of the removals as the export does them (same normalised photo, same cache): <c>{ before, after, seconds }</c>.
    /// The first call for a photo can take several seconds (the model starts up); the same removals again are instant.
    /// </summary>
    private async Task<object?> ErasePreview(RpcContext ctx)
    {
        var p = ctx.Get<ErasePreviewParams>();
        var removals = ValidateRemovals(p.Source, p.Removals);
        var rendered = await RenderEraseAsync(p.Source, removals, ctx.Cancellation, null).ConfigureAwait(false);
        return new { before = rendered.Before, after = rendered.After, seconds = rendered.Seconds };
    }

    /// <summary>
    /// "Calidad alta": several variants of the same removal (different seeds of the diffusion engine) for the user to pick from:
    /// <c>{ before, variants: [{ seed, after, seconds }] }</c>. Progress goes out as <c>progress</c> notifications (task <c>erase</c>, 0..1000); cancelling the call stops it.
    /// </summary>
    private async Task<object?> EraseVariants(RpcContext ctx)
    {
        var p = ctx.Get<EraseVariantsParams>();
        var removals = ValidateRemovals(p.Source, p.Removals);
        if (PhotoErasers.Default is not { HighQualityAvailable: true })
        {
            throw new RpcException(-32000, "Falta el modelo de calidad alta en este equipo. Está en Ajustes, en la comprobación del sistema.");
        }

        var count = Math.Clamp(p.Count ?? 3, 1, 6);
        string? before = null;
        var variants = new List<object>();
        for (var i = 0; i < count; i++)
        {
            var seed = i;
            var each = removals.Select(o => o.Id == p.OpId ? o with { Quality = "high", Seed = seed } : o).ToList();
            var index = i;
            var rendered = await RenderEraseAsync(
                p.Source,
                each,
                ctx.Cancellation,
                f => ctx.Notify("progress", new { requestId = ctx.Id, task = "erase", stage = $"variant {index + 1}/{count}", done = (int)Math.Round((index + f) / count * 1000), total = 1000 })).ConfigureAwait(false);
            before ??= rendered.Before;
            variants.Add(new { seed, after = rendered.After, seconds = rendered.Seconds });
        }

        ctx.Notify("progress", new { requestId = ctx.Id, task = "erase", stage = "done", done = 1000, total = 1000 });
        return new { before, variants };
    }

    private static List<EraseOp> ValidateRemovals(string source, List<EraseOp> all)
    {
        if (!File.Exists(source))
        {
            throw new RpcException(-32602, $"The file does not exist: {source}");
        }

        if (PhotoErasers.Default is not { Available: true })
        {
            throw new RpcException(-32000, "Falta el modelo para borrar objetos en este equipo.");
        }

        var removals = all.Where(o => o.Enabled != false && o.MaskWidth > 0 && o.Mask.Length > 0).ToList();
        if (removals.Count == 0)
        {
            throw new RpcException(-32602, "Nothing to remove.");
        }

        return removals;
    }

    /// <summary>The removals as the export does them (same normalised photo, same cache): before and after pictures for the editor. Cached by photo and removals.</summary>
    private async Task<(string Before, string After, double Seconds)> RenderEraseAsync(string source, List<EraseOp> removals, CancellationToken ct, Action<double>? progress)
    {
        var dir = Path.Combine(_cacheDir, "erase-preview");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(source)}|{ErasePolicy.Key(removals)}|ep1"))).ToLowerInvariant()[..20];
        var before = Path.Combine(dir, key + ".before.jpg");
        var after = Path.Combine(dir, key + ".after.jpg");
        if (File.Exists(before) && File.Exists(after))
        {
            progress?.Invoke(1.0);
            return (before, after, 0.0);
        }

        var watch = Stopwatch.StartNew();
        var asset = await PhotoNormalizer.NormalizeAsync(source, 3840, _cacheDir, ct).ConfigureAwait(false);
        var original = await PhotoNormalizer.NormalizeAsync(source, 1600, _cacheDir, ct, jpeg: true).ConfigureAwait(false);
        File.Copy(original.Path, before, overwrite: true);
        var erased = await PhotoErasers.Default!.EraseAsync(asset, removals, _cacheDir, ct, progress).ConfigureAwait(false);
        FaceRestorer.SaveJpeg(ImageLoader.Load(erased.Path, 1600), after, 92);
        return (before, after, Math.Round(watch.Elapsed.TotalSeconds, 1));
    }

    /// <summary>The optional model of the smooth slow motion for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalMotionChecks()
    {
        var ready = Muninn.Analysis.Runtime.ModelLocator.HasModel(Muninn.Analysis.Video.RifeInterpolator.ModelFile);
        yield return new CheckItem("motion-rife", "Cámara lenta y fotogramas con IA (RIFE)", false, ready, ready ? "Listo" : "Falta el modelo: la cámara lenta usa la fusión de fotogramas.", ready ? null : "Opcional. Ejecuta tools/export-models/setup_models.sh (descarga rife_v425lite.onnx) o copia el fichero a la carpeta de modelos.");
    }

    /// <summary>The optional models of "Borrar objetos" for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalEraseChecks()
    {
        var fill = LamaInpainter.ModelInstalled;
        yield return new CheckItem("erase-fill", "Borrar objetos de una foto (LaMa)", false, fill, fill ? "Listo" : "Falta el modelo.", fill ? null : "Opcional. Ejecuta tools/export-models/setup_models.sh (descarga lama_fp32.onnx) o copia el fichero a la carpeta de modelos.");
        var select = Sam2Segmenter.ModelsInstalled;
        var high = SdInpainter.ModelsInstalled;
        yield return new CheckItem("erase-high", "Borrar objetos en calidad alta (Stable Diffusion)", false, high, high ? "Listo" : "Falta el modelo: se usa la calidad estándar.", high ? null : "Opcional (2 GB). Ejecuta MUNINN_ERASE_HQ=1 tools/export-models/setup_models.sh (descarga sd15-inpaint).");
        yield return new CheckItem("erase-select", "Elegir objetos con un clic (SAM 2)", false, select, select ? "Listo" : "Falta el modelo: solo se puede marcar con el pincel.", select ? null : "Opcional. Ejecuta tools/export-models/setup_models.sh (descarga sam2_small_encoder.onnx y sam2_small_decoder.onnx).");
    }

}
