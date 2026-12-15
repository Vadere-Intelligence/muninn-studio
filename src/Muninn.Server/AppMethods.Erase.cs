using Muninn.Core.Localization;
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
/// <param name="People">Whole people to add ("Personas" tool): the prompts <c>erase.people</c> returned for them.</param>
/// <param name="Removals">Removals already made in the editor («Seguir quitando»): the selection is made on the photo without them.</param>
public sealed record EraseSelectParams(string Source, List<ErasePoint>? Points = null, Rect? Box = null, List<EraseStroke>? Strokes = null, List<PersonPrompt>? People = null, List<EraseOp>? Removals = null);

/// <param name="Removals">The removals to apply (the clip's active ones plus the one being tried).</param>
public sealed record ErasePreviewParams(string Source, List<EraseOp> Removals, bool Full = false);

/// <param name="Removals">All the removals of the clip plus the one being tried.</param>
/// <param name="OpId">The removal to make variants of (the one being tried).</param>
/// <param name="Count">How many variants (default 3).</param>
public sealed record EraseVariantsParams(string Source, List<EraseOp> Removals, string OpId, int? Count = null, bool Full = false);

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
        rpc.Register("erase.people", ErasePeople);
    }

    /// <summary><c>{ fill, select, device }</c>: whether the model that fills (LaMa) and the one that selects (SAM 2) are installed.</summary>
    private static Task<object?> EraseInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new
        {
            fill = LamaInpainter.ModelInstalled,
            high = LamaInpainter.ModelInstalled && SdInpainter.ModelsInstalled,
            select = Sam2Segmenter.ModelsInstalled,
            people = Sam2Segmenter.ModelsInstalled && PeopleAvailable,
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
            throw MissingFileError(p.Source);
        }

        var usesModel = p.Points is { Count: > 0 } || p.Box is not null || p.People is { Count: > 0 };
        if (usesModel && !Sam2Segmenter.ModelsInstalled)
        {
            throw RpcException.Say(-32000, "server.erase.selectModelMissing");
        }

        var watch = Stopwatch.StartNew();
        var picture = await SelectionPictureAsync(p.Source, p.Removals, ctx.Cancellation).ConfigureAwait(false);
        var photo = usesModel ? null : await Pyramid.InfoAsync(p.Source, ctx.Cancellation).ConfigureAwait(false);
        var (mask, width, height) = await Task.Run(
            () =>
            {
                if (usesModel)
                {
                    return Segmenter.Select(picture, p.Points, p.Box, p.Strokes, p.People);
                }

                // Only the brush: the grid is the picture's own, at most 1024 px on the long side; finer for a very big photo, where one of those would be a block of 16 pixels.
                var size = ImageLoader.Load(picture, 1024);
                var finer = photo is null ? 1 : Math.Clamp(Math.Max(photo.Width, photo.Height) / 4096, 1, ErasePolicy.MaxMaskSide / Math.Max(size.Width, size.Height));
                var (w, h) = (size.Width * finer, size.Height * finer);
                var plain = new byte[w * h];
                Sam2Segmenter.ApplyStrokes(plain, w, h, p.Strokes);
                return (plain, w, h);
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

    /// <summary>
    /// The picture a selection is made on: the photo itself, or the result of the removals already made in the editor, so the next object
    /// is chosen on what the person sees (the result is the one the before / after showed, from the same cache). Same size and orientation.
    /// </summary>
    private async Task<string> SelectionPictureAsync(string source, List<EraseOp>? removals, CancellationToken ct)
    {
        var usable = removals?.Where(ErasePolicy.IsUsable).ToList() ?? [];
        if (usable.Count == 0 || PhotoErasers.Default is not { Available: true })
        {
            return source;
        }

        var rendered = await RenderEraseAsync(source, usable, ct, null).ConfigureAwait(false);
        return rendered.After;
    }

    private static string OverlayDataUrl(byte[] mask, int width, int height)
    {
        // a fine grid is drawn smaller: it is only looked at
        var step = (Math.Max(width, height) + 2047) / 2048;
        var full = width;
        (width, height) = (width / step, height / step);
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            if (mask[(i / width * step * full) + (i % width * step)] == 0)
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
        using var snapshot = SKImage.FromBitmap(bitmap);
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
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
        if (!p.Full)
        {
            return new { before = rendered.Before, after = rendered.After, seconds = rendered.Seconds };
        }

        var patches = await FullPatchesAsync(ctx, p.Source, new Look { Erase = removals }, "erase").ConfigureAwait(false);
        return new { before = rendered.Before, after = rendered.After, seconds = rendered.Seconds, patches };
    }

    /// <summary>
    /// The places a look changed in the photo itself, finished at its own resolution: <c>[{ path, region: { x, y, w, h }, width, height }]</c>, lossless pictures. Nothing is
    /// looked at again: they are made from the reduced result the person saw. Apart from the reduced preview because on a photo of 200 MP it takes seconds; cancelling the call
    /// stops it, and with <paramref name="task"/> it says how far it is.
    /// </summary>
    private async Task<object> FullPatchesAsync(RpcContext ctx, string source, Look look, string? task)
    {
        var clip = new Clip { Id = "edit", Kind = ClipKind.Photo, Source = source, SourceWidth = 0, SourceHeight = 0, Duration = 1, Look = look };
        void Tell(double f) => ctx.Notify("progress", new { requestId = ctx.Id, task, stage = "full", done = (int)Math.Round(f * 1000), total = 1000 });
        if (task is not null)
        {
            Tell(0);
        }

        var patches = await FullPhoto.PatchesAsync(clip, new OutputSettings(), _cacheDir, task is null ? null : Tell, ctx.Cancellation).ConfigureAwait(false);
        if (task is not null)
        {
            Tell(1);
        }

        return patches.Select(x => new { path = x.Path, region = x.Region, width = x.Width, height = x.Height }).ToList();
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
            throw RpcException.Say(-32000, "server.erase.highModelMissing");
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
            variants.Add(p.Full
                ? new { seed, after = rendered.After, seconds = rendered.Seconds, patches = await FullPatchesAsync(ctx, p.Source, new Look { Erase = each }, null).ConfigureAwait(false) }
                : new { seed, after = rendered.After, seconds = rendered.Seconds });
        }

        ctx.Notify("progress", new { requestId = ctx.Id, task = "erase", stage = "done", done = 1000, total = 1000 });
        return new { before, variants };
    }

    private static List<EraseOp> ValidateRemovals(string source, List<EraseOp> all)
    {
        if (!File.Exists(source))
        {
            throw MissingFileError(source);
        }

        if (PhotoErasers.Default is not { Available: true })
        {
            throw RpcException.Say(-32000, "server.erase.modelMissing");
        }

        var removals = all.Where(ErasePolicy.IsUsable).ToList();
        if (removals.Count == 0)
        {
            throw RpcException.Say(-32602, "server.erase.nothing");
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
        var asset = await PhotoPipeline.WorkPhotoAsync(source, _cacheDir, ct).ConfigureAwait(false);
        var original = await PhotoNormalizer.NormalizeAsync(source, 1600, _cacheDir, ct, jpeg: true).ConfigureAwait(false);
        // both pictures are written under a temporary name and renamed: a crash or a second request never leaves a cut-short file that the
        // File.Exists check above would then serve for good
        var beforePart = Muninn.Core.Processing.CacheFile.TempPath(before);
        File.Copy(original.Path, beforePart, overwrite: true);
        File.Move(beforePart, before, overwrite: true);
        var erased = await PhotoErasers.Default!.EraseAsync(asset, removals, _cacheDir, ct, progress).ConfigureAwait(false);
        var afterPart = Muninn.Core.Processing.CacheFile.TempPath(after);
        FaceRestorer.SaveJpeg(ImageLoader.Load(erased.Path, 1600), afterPart, 92);
        File.Move(afterPart, after, overwrite: true);
        return (before, after, Math.Round(watch.Elapsed.TotalSeconds, 1));
    }

    /// <summary>The optional model of the smooth slow motion for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalMotionChecks()
    {
        var ready = Muninn.Analysis.Runtime.ModelLocator.HasModel(Muninn.Analysis.Video.RifeInterpolator.ModelFile);
        yield return new CheckItem("motion-rife", Loc.T("check.rife.label"), false, ready, ready ? Loc.T("check.ready") : Loc.T("check.rife.none"), ready ? null : Loc.T("check.rife.hint"));
    }

    /// <summary>The optional models of "Borrar objetos" for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalEraseChecks()
    {
        var fill = LamaInpainter.ModelInstalled;
        yield return new CheckItem("erase-fill", Loc.T("check.eraseFill.label"), false, fill, fill ? Loc.T("check.ready") : Loc.T("check.eraseFill.none"), fill ? null : Loc.T("check.eraseFill.hint"));
        var select = Sam2Segmenter.ModelsInstalled;
        var high = SdInpainter.ModelsInstalled;
        yield return new CheckItem("erase-high", Loc.T("check.eraseHigh.label"), false, high, high ? Loc.T("check.ready") : Loc.T("check.eraseHigh.none"), high ? null : Loc.T("check.eraseHigh.hint"));
        yield return new CheckItem("erase-select", Loc.T("check.eraseSelect.label"), false, select, select ? Loc.T("check.ready") : Loc.T("check.eraseSelect.none"), select ? null : Loc.T("check.eraseSelect.hint"));
    }

}
