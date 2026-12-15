using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Server;

/// <param name="Path">The photo file.</param>
/// <param name="Edit">The photo with what Muninn changes in it, as <c>preview.detail</c> named it; null = as it is in the file.</param>
/// <param name="Level">0 = every pixel, each level half the one before.</param>
/// <param name="Tiles">Column and row of each tile wanted; none = only the size of the photo.</param>
public sealed record PhotoTilesParams(string Path, int Level = 0, List<int[]>? Tiles = null, string? Edit = null);

/// <summary>The photo of the big editor and of the tools that need precision, by tiles: see <see cref="PhotoPyramid"/>.</summary>
public sealed partial class AppMethods
{
    private PhotoPyramid? _pyramid;

    /// <summary>The photos with changes the big editor has opened, by the name given to it. Guarded by itself; the oldest are forgotten.</summary>
    private readonly Dictionary<string, (Clip Clip, OutputSettings Output, long Turn)> _editedPhotos = new(StringComparer.Ordinal);
    private const int EditedPhotosKept = 24;
    private long _editedTurn;

    private PhotoPyramid Pyramid => LazyInitializer.EnsureInitialized(ref _pyramid, () => new PhotoPyramid(_cacheDir))!;

    private void RegisterPhotoTiles(RpcDispatcher rpc)
    {
        rpc.Register("photo.tiles", PhotoTiles);
    }

    /// <summary><c>{ width, height, tile, levels, files }</c>: the upright size of the photo, the side of a tile, the levels there are and the file of every tile asked for, in order.</summary>
    private async Task<object?> PhotoTiles(RpcContext ctx)
    {
        var p = ctx.Get<PhotoTilesParams>();
        if (!File.Exists(p.Path))
        {
            throw MissingFileError(p.Path);
        }

        if (p.Edit is { } edit)
        {
            return await EditedTiles(p, edit, ctx.Cancellation).ConfigureAwait(false);
        }

        if (p.Tiles is not { Count: > 0 } wanted)
        {
            var only = await Pyramid.InfoAsync(p.Path, ctx.Cancellation).ConfigureAwait(false);
            return new { width = only.Width, height = only.Height, tile = only.Tile, levels = only.Levels, files = Array.Empty<string>() };
        }

        if (wanted.Any(t => t is not { Length: 2 }))
        {
            throw new RpcException(-32602, "A tile is [column, row]");
        }

        try
        {
            var (info, files) = await Pyramid.TilesAsync(p.Path, p.Level, wanted.Select(t => (t[0], t[1])).ToList(), ctx.Cancellation).ConfigureAwait(false);
            return new { width = info.Width, height = info.Height, tile = info.Tile, levels = info.Levels, files };
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }
    }

    private async Task<object?> EditedTiles(PhotoTilesParams p, string edit, CancellationToken ct)
    {
        (Clip Clip, OutputSettings Output, long Turn) photo;
        lock (_editedPhotos)
        {
            if (!_editedPhotos.TryGetValue(edit, out photo))
            {
                throw new RpcException(-32602, "Unknown edit: " + edit);
            }
        }

        if (p.Tiles?.Any(t => t is not { Length: 2 }) == true)
        {
            throw new RpcException(-32602, "A tile is [column, row]");
        }

        try
        {
            var (info, files) = await Pyramid.EditedAsync(
                edit,
                (region, width, height, token) => PhotoPipeline.FullRegionAsync(photo.Clip, photo.Output, region, width, height, _cacheDir, null, token),
                p.Level,
                p.Tiles?.Select(t => (t[0], t[1])).ToList() ?? [],
                ct).ConfigureAwait(false);
            return new { width = info.Width, height = info.Height, tile = info.Tile, levels = info.Levels, files };
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }
    }

    /// <summary>
    /// The full-size photos behind the pictures of a scene alone (<c>preview.detail</c>), by the id of the plan's clip: <c>{ path, edit }</c>, with <c>edit</c> when the photo goes
    /// through the server's steps (objects removed, retouching...) and the plan already shows it so.
    /// </summary>
    private Dictionary<string, object> DetailPhotos(Clip clip, OutputSettings output)
    {
        var photos = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var each in clip.Pair is null ? [clip] : new[] { clip, PairLayout.CompanionAsClip(clip) })
        {
            if (each.Kind != ClipKind.Photo || !File.Exists(each.Source))
            {
                continue;
            }

            var needs = PhotoPipeline.NeedsPreviewProcessing(each, PhotoRestorers.Default, PhotoColorizers.Default);
            string? edit = null;
            if (needs && PhotoPipeline.ReadPreviewMarker(each, output, _cacheDir) is not null)
            {
                edit = Path.GetFileNameWithoutExtension(PhotoPipeline.PreviewMarkerPath(each, output, _cacheDir));
                lock (_editedPhotos)
                {
                    _editedPhotos[edit] = (each, output, ++_editedTurn);
                    if (_editedPhotos.Count > EditedPhotosKept)
                    {
                        _editedPhotos.Remove(_editedPhotos.MinBy(e => e.Value.Turn).Key);
                    }
                }
            }

            photos[each.Id] = new { path = each.Source, edit };
        }

        return photos;
    }
}
