using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server;

/// <param name="Source">The photo.</param>
/// <param name="Spots">The healing and clone strokes of the clip (the ones being tried included).</param>
/// <param name="Portrait">The portrait settings, when the preview should show them too.</param>
/// <param name="Erase">The removals of the clip: the chain applies them first, so the preview is drawn on the same picture the export retouches.</param>
public sealed record RetouchPreviewParams(string Source, List<SpotOp>? Spots = null, PortraitRetouch? Portrait = null, List<EraseOp>? Erase = null, OutputSettings? Output = null, bool Full = false);

public sealed record RetouchFacesParams(string Source);

/// <summary>Methods of «Retoque»: which parts are available, the faces to choose from and a before / after of the retouching as the export does it.</summary>
public sealed partial class AppMethods
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> RetouchFaceCache = new();

    private void RegisterRetouch(RpcDispatcher rpc)
    {
        rpc.Register("retouch.info", RetouchInfo);
        rpc.Register("retouch.faces", RetouchFaces);
        rpc.Register("retouch.preview", RetouchPreview);
    }

    /// <summary><c>{ spots, portrait, lama }</c>: healing and clone always work; portrait retouching needs the face models; <c>lama</c> says whether big areas are filled by the removal model.</summary>
    private static Task<object?> RetouchInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new
        {
            spots = PhotoRetouchers.Default is not null,
            portrait = PhotoRetouchers.Default is { PortraitAvailable: true },
            lama = Muninn.Analysis.Erase.LamaInpainter.ModelInstalled,
        });
    }

    /// <summary>
    /// The faces portrait retouching would work on, ordered from left to right (the order the <c>faces</c> choice of <c>look.portrait</c> counts):
    /// <c>{ available, faces: [{ index, x, y, w, h }] }</c> in fractions of the upright picture.
    /// </summary>
    private Task<object?> RetouchFaces(RpcContext ctx)
    {
        var p = ctx.Get<RetouchFacesParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        if (PhotoRetouchers.Default is not PhotoRetoucher { PortraitAvailable: true } retoucher)
        {
            return Task.FromResult<object?>(new { available = false, faces = Array.Empty<object>() });
        }

        var key = FileKey(p.Source);
        if (RetouchFaceCache.TryGetValue(key, out var cached))
        {
            return Task.FromResult<object?>(cached);
        }

        var image = ImageLoader.Load(p.Source, 2048);
        var faces = PortraitEngine.OrderFaces(retoucher.DetectFaces(image), image.Width, image.Height);
        var reply = new
        {
            available = true,
            faces = faces.Select((f, i) => new { index = i, x = Math.Round(f.X, 4), y = Math.Round(f.Y, 4), w = Math.Round(f.W, 4), h = Math.Round(f.H, 4) }).ToList(),
        };
        RetouchFaceCache[key] = reply;
        return Task.FromResult<object?>(reply);
    }

    /// <summary>
    /// A before / after pair (2400 px long side JPEGs in the cache) of the removals, spots and portrait settings as the export does them: the same 4K
    /// normalised photo and the same cached steps. <c>{ before, after, seconds }</c>.
    /// </summary>
    private async Task<object?> RetouchPreview(RpcContext ctx)
    {
        var p = ctx.Get<RetouchPreviewParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var spots = (p.Spots ?? []).Where(RetouchPolicy.IsUsable).Take(RetouchPolicy.MaxSpots).ToList();
        var erase = (p.Erase ?? []).Where(ErasePolicy.IsUsable).ToList();
        var portrait = p.Portrait is { Enabled: true } pr && RetouchPolicy.PortraitKey(pr).Length > 0 && PhotoRetouchers.Default is { PortraitAvailable: true } ? pr : null;
        var dir = Path.Combine(_cacheDir, "retouch-preview");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(p.Source)}|{ErasePolicy.Key(erase)}|{RetouchPolicy.SpotKey(spots)}{(spots.Count > 0 ? PhotoRetouchers.Default?.SpotFlavour : "")}|{RetouchPolicy.PortraitKey(portrait)}|rv3"))).ToLowerInvariant()[..20];
        var before = Path.Combine(dir, key + ".before.jpg");
        var after = Path.Combine(dir, key + ".after.jpg");
        if (File.Exists(before) && File.Exists(after))
        {
            return await ReplyAsync(0).ConfigureAwait(false);
        }

        var watch = Stopwatch.StartNew();
        var asset = await PhotoPipeline.WorkPhotoAsync(p.Source, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        if (erase.Count > 0 && PhotoErasers.Default is { Available: true } eraser)
        {
            asset = await eraser.EraseAsync(asset, erase, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        var beforePicture = ImageLoader.Load(asset.Path, 2400);
        WriteCacheFile(before, partial => FaceRestorer.SaveJpeg(beforePicture, partial, 92));
        var retoucher = PhotoRetouchers.Default;
        if (retoucher is not null && spots.Count > 0)
        {
            asset = await retoucher.SpotsAsync(asset, spots, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        if (retoucher is not null && portrait is not null)
        {
            asset = await retoucher.PortraitAsync(asset, portrait, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        var afterPicture = ImageLoader.Load(asset.Path, 2400);
        WriteCacheFile(after, partial => FaceRestorer.SaveJpeg(afterPicture, partial, 92));
        return await ReplyAsync(Math.Round(watch.Elapsed.TotalSeconds, 1)).ConfigureAwait(false);

        async Task<object> ReplyAsync(double seconds)
        {
            if (!p.Full)
            {
                return new { before, after, seconds };
            }

            var patches = await FullPatchesAsync(ctx, p.Source, new Look { Erase = erase, Spots = spots, Portrait = portrait }, "retouch").ConfigureAwait(false);
            return new { before, after, seconds, patches };
        }
    }
}
