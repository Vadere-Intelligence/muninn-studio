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

/// <summary>Methods of "Borrar objetos": which models are installed, the selection of an object (SAM 2) and a before / after of the removal (LaMa).</summary>
public sealed partial class AppMethods
{
    private static readonly Sam2Segmenter Segmenter = new();

    private void RegisterErase(RpcDispatcher rpc)
    {
        rpc.Register("erase.info", EraseInfo);
        rpc.Register("erase.select", EraseSelect);
        rpc.Register("erase.preview", ErasePreview);
    }

    /// <summary><c>{ fill, select, device }</c>: whether the model that fills (LaMa) and the one that selects (SAM 2) are installed.</summary>
    private static Task<object?> EraseInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new
        {
            fill = LamaInpainter.ModelInstalled,
            select = Sam2Segmenter.ModelsInstalled,
            files = new[] { LamaInpainter.ModelFile, Sam2Segmenter.EncoderFile, Sam2Segmenter.DecoderFile },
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
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var eraser = PhotoErasers.Default;
        if (eraser is not { Available: true })
        {
            throw new RpcException(-32000, "Falta el modelo para borrar objetos en este equipo.");
        }

        var removals = p.Removals.Where(o => o.Enabled != false && o.MaskWidth > 0 && o.Mask.Length > 0).ToList();
        if (removals.Count == 0)
        {
            throw new RpcException(-32602, "Nothing to remove.");
        }

        var dir = Path.Combine(_cacheDir, "erase-preview");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(p.Source)}|{ErasePolicy.Key(removals)}|ep1"))).ToLowerInvariant()[..20];
        var before = Path.Combine(dir, key + ".before.jpg");
        var after = Path.Combine(dir, key + ".after.jpg");
        if (File.Exists(before) && File.Exists(after))
        {
            return new { before, after, seconds = 0.0 };
        }

        var watch = Stopwatch.StartNew();
        var asset = await PhotoNormalizer.NormalizeAsync(p.Source, 3840, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var original = await PhotoNormalizer.NormalizeAsync(p.Source, 1600, _cacheDir, ctx.Cancellation, jpeg: true).ConfigureAwait(false);
        File.Copy(original.Path, before, overwrite: true);
        var erased = await eraser.EraseAsync(asset, removals, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        FaceRestorer.SaveJpeg(ImageLoader.Load(erased.Path, 1600), after, 92);
        return new { before, after, seconds = Math.Round(watch.Elapsed.TotalSeconds, 1) };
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
        yield return new CheckItem("erase-select", "Elegir objetos con un clic (SAM 2)", false, select, select ? "Listo" : "Falta el modelo: solo se puede marcar con el pincel.", select ? null : "Opcional. Ejecuta tools/export-models/setup_models.sh (descarga sam2_small_encoder.onnx y sam2_small_decoder.onnx).");
    }

}
