using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record AutoLookParams(string Source);

public sealed record AutoLookAllParams(Project Project, List<string>? ClipIds = null);

public sealed record ImportLutParams(string Path);

public sealed record FacesParams(string Source);

/// <param name="Mode">"faces" or "old" (see <see cref="RestorePolicy"/>).</param>
public sealed record RestorePreviewParams(string Source, string Mode = "faces", double Amount = 1);

/// <summary>Methods of the "Aspecto" feature: one-click auto enhance, .cube import and the list of photos that are too small for the frame.</summary>
public sealed partial class AppMethods
{
    private void RegisterLooks(RpcDispatcher rpc)
    {
        rpc.Register("look.auto", AutoLook);
        rpc.Register("look.autoAll", AutoLookAll);
        rpc.Register("look.importLut", ImportLut);
        rpc.Register("look.upscaleInfo", UpscaleInfo);
        rpc.Register("look.faces", Faces);
        rpc.Register("look.restoreInfo", RestoreInfo);
        rpc.Register("look.restorePreview", RestorePreview);
    }

    private static readonly ConcurrentDictionary<string, object> FaceCache = new();

    private static FaceRestorer Restorer()
    {
        return PhotoRestorers.Default as FaceRestorer ?? throw new RpcException(-32000, "La restauración no está disponible en este equipo.");
    }

    private static string FileKey(string path)
    {
        var info = new FileInfo(path);
        return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
    }

    /// <summary>
    /// Faces of a photo and its eyes: <c>eyes</c> lists every eye (centre and spot radius, <c>red</c> when the pupil looks red) in the upright picture,
    /// <c>spots</c> only the red ones (what "Quitar ojos rojos" applies).
    /// </summary>
    private Task<object?> Faces(RpcContext ctx)
    {
        var p = ctx.Get<FacesParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var key = FileKey(p.Source);
        if (FaceCache.TryGetValue(key, out var cached))
        {
            return Task.FromResult<object?>(cached);
        }

        var restorer = PhotoRestorers.Default as FaceRestorer;
        if (restorer is null || !restorer.Available)
        {
            return Task.FromResult<object?>(new { available = false, faces = 0, eyes = Array.Empty<object>(), spots = Array.Empty<object>() });
        }

        var image = ImageLoader.Load(p.Source, 2048);
        var faces = restorer.DetectFaces(image);
        var eyes = RedEyeDetector.Analyze(image, faces);
        var reply = new
        {
            available = true,
            faces = faces.Count,
            eyes = eyes.Select(e => new { x = e.X, y = e.Y, r = e.R, red = e.Red }).ToList(),
            spots = eyes.Where(e => e.Red).Select(e => new { x = e.X, y = e.Y, r = e.R }).ToList(),
        };
        FaceCache[key] = reply;
        return Task.FromResult<object?>(reply);
    }

    private Task<object?> RestoreInfo(RpcContext ctx)
    {
        var restorer = PhotoRestorers.Default as FaceRestorer;
        return Task.FromResult<object?>(new { faces = restorer?.Available ?? false, upscale = new RealEsrganUpscaler().Available });
    }

    /// <summary>
    /// A before / after pair for the inspector: the restoration of one photo as the export would do it (cleaning for "old", AI enlargement of small photos,
    /// faces), written as JPEGs in the cache. Cached by file, mode and amount.
    /// </summary>
    private async Task<object?> RestorePreview(RpcContext ctx)
    {
        var p = ctx.Get<RestorePreviewParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var restorer = Restorer();
        var mode = p.Mode == RestorePolicy.Old ? RestorePolicy.Old : RestorePolicy.Faces;
        var amount = Math.Round(Math.Clamp(p.Amount, 0, 1) * 20) / 20;
        if (!restorer.Available)
        {
            throw new RpcException(-32000, "Falta el modelo de restauración de caras en este equipo.");
        }

        var dir = Path.Combine(_cacheDir, "restore-preview");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(p.Source)}|{mode}|{amount}|rp1"))).ToLowerInvariant()[..20];
        var before = Path.Combine(dir, key + ".before.jpg");
        var after = Path.Combine(dir, key + ".after.jpg");
        var meta = Path.Combine(dir, key + ".faces");
        if (File.Exists(before) && File.Exists(after) && File.Exists(meta))
        {
            return new { before, after, faces = int.Parse(File.ReadAllText(meta), System.Globalization.CultureInfo.InvariantCulture), seconds = 0.0 };
        }

        var watch = Stopwatch.StartNew();
        var asset = await PhotoNormalizer.NormalizeAsync(p.Source, 3840, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var original = await PhotoNormalizer.NormalizeAsync(p.Source, 1600, _cacheDir, ctx.Cancellation, jpeg: true).ConfigureAwait(false);
        File.Copy(original.Path, before, overwrite: true);
        if (mode == RestorePolicy.Old)
        {
            asset = await restorer.CleanAsync(asset, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        // A small photo is enlarged for the preview too (the export does the same when the frame needs it), so the faces are restored at a useful size.
        var enhancer = PhotoEnhancers.Default;
        var longSide = Math.Max(asset.Width, asset.Height);
        if (enhancer is { Available: true } && longSide < 1600)
        {
            asset = await enhancer.UpscaleAsync(asset, 2048, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        // Count the faces on the picture the model actually sees (after cleaning and enlarging): a small, degraded scan only shows its faces then.
        var faces = restorer.DetectFaces(ImageLoader.Load(asset.Path, 2048)).Count;
        asset = await restorer.RestoreFacesAsync(asset, amount, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var restored = ImageLoader.Load(asset.Path, 2400);
        FaceRestorer.SaveJpeg(restored, after, 92);
        File.WriteAllText(meta, faces.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return new { before, after, faces, seconds = Math.Round(watch.Elapsed.TotalSeconds, 1) };
    }

    private static Look SuggestFor(string source)
    {
        if (!File.Exists(source))
        {
            throw new RpcException(-32602, $"The file does not exist: {source}");
        }

        var image = ImageLoader.Load(source, 320);
        return AutoEnhance.Suggest(image.Data, image.Width, image.Height);
    }

    private Task<object?> AutoLook(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookParams>();
        return Task.FromResult<object?>(new { look = SuggestFor(p.Source) });
    }

    /// <summary>Auto for every photo (or the listed clips): fills in the adjustments Auto owns and keeps the rest of each look.</summary>
    private Task<object?> AutoLookAll(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookAllParams>();
        var film = FirstFilm(p.Project);
        var wanted = p.ClipIds is null ? null : new HashSet<string>(p.ClipIds, StringComparer.Ordinal);
        var clips = film.Tracks.Visual.Select(c =>
        {
            if (c.Kind != ClipKind.Photo || (wanted is not null && !wanted.Contains(c.Id)) || !File.Exists(c.Source))
            {
                return c;
            }

            ctx.Cancellation.ThrowIfCancellationRequested();
            return c with { Look = AutoEnhance.Apply(c.Look, SuggestFor(c.Source)) };
        }).ToList();
        var project = p.Project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = clips } } }.Concat(p.Project.Films.Skip(1)).ToList() };
        return Task.FromResult<object?>(Reply(project));
    }

    private Task<object?> ImportLut(RpcContext ctx)
    {
        var p = ctx.Get<ImportLutParams>();
        if (!File.Exists(p.Path))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Path}");
        }

        try
        {
            var lut = CubeLut.Parse(File.ReadAllText(p.Path));
            var name = string.IsNullOrWhiteSpace(lut.Title) ? Path.GetFileNameWithoutExtension(p.Path) : lut.Title;
            return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path), name, size = lut.Size });
        }
        catch (FormatException ex)
        {
            throw new RpcException(-32602, "Este fichero no es un LUT .cube válido: " + ex.Message);
        }
    }

    /// <summary>Photos whose pixels are fewer than the output frame needs (candidates for "Ampliar con IA").</summary>
    private Task<object?> UpscaleInfo(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var film = FirstFilm(p.Project);
        var items = film.Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo && c.SourceWidth > 0)
            .Select(c => new { clipId = c.Id, width = c.SourceWidth, height = c.SourceHeight, scale = Math.Round(UpscalePolicy.NeededScale(c, p.Project.Output, c.SourceWidth, c.SourceHeight), 2) })
            .Where(i => i.scale >= 1.2)
            .ToList();
        return Task.FromResult<object?>(new { available = new RealEsrganUpscaler().Available, items });
    }
}
