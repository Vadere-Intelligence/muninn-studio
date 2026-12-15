using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>A part of the finished photo, with the pixels it covers in the whole one.</summary>
/// <param name="Area">The whole pixels of the photo the part covers (the region asked for, rounded outwards).</param>
/// <param name="PhotoWidth">Size of the whole upright photo.</param>
public sealed record FullRegion(PhotoPixels Pixels, PixelRect Area, int PhotoWidth, int PhotoHeight)
{
    /// <summary>Where the part sits, 0..1 of the whole photo.</summary>
    public Rect Region => new((double)Area.X / PhotoWidth, (double)Area.Y / PhotoHeight, (double)Area.W / PhotoWidth, (double)Area.H / PhotoHeight);
}

/// <summary>The pictures the chain leaves on its way over the reduced photo, and what its last steps were: filled in by <see cref="PhotoPipeline.EnhanceAsync"/>.</summary>
public sealed class PhotoStages
{
    public NormalizedAsset? Erased { get; set; }

    public NormalizedAsset? Spotted { get; set; }

    public NormalizedAsset? Cleaned { get; set; }

    public NormalizedAsset? Final { get; set; }

    public bool Colourised { get; set; }

    /// <summary>Strength of the artistic style; 0 without one.</summary>
    public double Painted { get; set; }
}

/// <summary>What a detailer needs to paint the removals and the healed spots at the photo's own size: the photo, and the reduced pictures the person saw.</summary>
/// <param name="Path">The photo as a file that can be read by rows.</param>
public sealed record PhotoDetailRequest(
    string Path,
    int Width,
    int Height,
    NormalizedAsset Plain,
    NormalizedAsset Erased,
    NormalizedAsset Spotted,
    IReadOnlyList<EraseOp> Removals,
    IReadOnlyList<SpotOp> Spots,
    string CacheDir,
    Action<double>? Progress);

/// <summary>Carries removals and healed spots from the reduced photo to the photo at its own size (implemented in Muninn.Analysis; Core only knows the contract).</summary>
public interface IPhotoDetailer
{
    /// <summary>The changed places, finished, at the photo's own size. Nothing outside the masks changes. Cached by the implementation.</summary>
    Task<IReadOnlyList<PhotoPatch>> PatchesAsync(PhotoDetailRequest request, CancellationToken ct);
}

/// <summary>Process-wide default detailer, registered like <see cref="PhotoErasers"/>.</summary>
public static class PhotoDetailers
{
    public static IPhotoDetailer? Default { get; set; }
}

/// <summary>
/// The photo of a clip at its own resolution, with everything its look does to the photo itself (removals, spots, restoration, portrait, colour, style), a part at a
/// time. The whole photo is never in memory nor written to disk: 200 MP would take 800 MB and 300 MB.
/// <para>
/// The models work on the reduced photo (<see cref="PhotoPipeline.WorkSide"/>), once, and what the person accepted there is what comes out here: the reduced result enlarged, plus the
/// fine detail that only the photo has (<see cref="PhotoEdit"/>); the filled places take theirs from around them (<see cref="IPhotoDetailer"/>).
/// </para>
/// </summary>
public static class FullPhoto
{
    private sealed record Finished(string Path, int Width, int Height, PhotoEdit? Edit, IReadOnlyList<PhotoPatch> Patches, string Key = "");

    /// <summary>The last photos prepared: the parts of one are asked for one after the other. Held weakly, so their memory is given back when it is needed.</summary>
    private static readonly Dictionary<string, WeakReference<Finished>> Prepared = [];

    /// <summary>
    /// The part <paramref name="region"/> (0..1 of the whole upright photo) of the finished photo, at <paramref name="width"/> x <paramref name="height"/> pixels or
    /// the photo's own when that is less. What is decided by looking at the whole photo is decided once, so parts asked for one by one meet without a seam.
    /// </summary>
    public static async Task<FullRegion> RegionAsync(Clip clip, OutputSettings output, Rect region, int width, int height, string cacheDir, Action<string>? log, CancellationToken ct, Action<double>? progress = null)
    {
        var photo = await PrepareAsync(clip, output, cacheDir, log ?? (_ => { }), progress, ct).ConfigureAwait(false);
        return await Task.Run(
            () =>
            {
                var area = AreaOf(region, photo.Width, photo.Height);
                return new FullRegion(PhotoStream.Read(photo.Path, area, width, height, photo.Edit?.Pass(), ct), area, photo.Width, photo.Height);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Several parts of the finished photo, each at a size of its own, in as few passes over the file as their pixels allow (<paramref name="most"/> in memory at once).
    /// <paramref name="done"/> gets each part, by its place in the list.
    /// </summary>
    public static async Task RegionsAsync(Clip clip, OutputSettings output, IReadOnlyList<(PixelRect Area, int Width, int Height)> parts, long most, string cacheDir, Action<string> log, Action<int, PhotoPixels> done, CancellationToken ct)
    {
        var photo = await PrepareAsync(clip, output, cacheDir, log, null, ct).ConfigureAwait(false);
        await Task.Run(
            () =>
            {
                for (var from = 0; from < parts.Count;)
                {
                    var to = from;
                    long pixels = 0;
                    while (to < parts.Count && (to == from || pixels + ((long)parts[to].Width * parts[to].Height) <= most))
                    {
                        pixels += (long)parts[to].Width * parts[to].Height;
                        to++;
                    }

                    var sinks = parts.Skip(from).Take(to - from).Select(p => new PartSink(p.Area, photo.Width, photo.Height, p.Width, p.Height)).ToList();
                    PhotoStream.Run(photo.Path, sinks, photo.Edit?.Pass(), 0, ct);
                    for (var i = 0; i < sinks.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        done(from + i, sinks[i].Result());
                    }

                    from = to;
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The places the look of a clip changed in the photo itself, finished and at the photo's own size, for an editor that already has the photo: removals, spots and what the
    /// portrait and the faces changed. A step that changes the whole photo (colour, style) gives all of it: ask for parts with <see cref="RegionAsync"/> instead.
    /// </summary>
    public static async Task<IReadOnlyList<FullPatch>> PatchesAsync(Clip clip, OutputSettings output, string cacheDir, Action<double>? progress, CancellationToken ct)
    {
        var photo = await PrepareAsync(clip, output, cacheDir, _ => { }, progress, ct).ConfigureAwait(false);
        var patches = photo.Patches;
        if (photo.Edit?.Tinted().ToList() is { Count: > 0 } tinted)
        {
            var folder = Path.Combine(cacheDir, "photos-patch", Hash("all|" + photo.Key));
            patches = await PatchFolder.GetAsync(
                folder,
                token =>
                {
                    var tiles = new PhotoTiles(photo.Width, photo.Height);
                    foreach (var square in tinted.Concat(photo.Patches.SelectMany(p => PhotoTiles.Squares(p.Area, photo.Width, photo.Height))).Distinct())
                    {
                        tiles.Need(square);
                        tiles.Mark(square);
                    }

                    tiles.Load(photo.Path, photo.Edit.Pass(), token);
                    return tiles;
                },
                ct).ConfigureAwait(false);
        }

        return patches.Select(p => new FullPatch(p.Path, new Rect((double)p.Area.X / photo.Width, (double)p.Area.Y / photo.Height, (double)p.Area.W / photo.Width, (double)p.Area.H / photo.Height), p.Area.W, p.Area.H)).ToList();
    }

    private static async Task<Finished> PrepareAsync(Clip clip, OutputSettings output, string cacheDir, Action<string> log, Action<double>? progress, CancellationToken ct)
    {
        var path = await PhotoStream.ReadableAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
        var (w, h) = PhotoStream.UprightSize(path);
        if (!PhotoPipeline.Changes(clip))
        {
            return new Finished(path, w, h, null, []);
        }

        var plain = await PhotoPipeline.WorkPhotoAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
        var stages = new PhotoStages();
        var final = await PhotoPipeline.EnhanceAsync(clip, plain, output, PhotoEnhancers.Default, PhotoRestorers.Default, PhotoColorizers.Default, "photo", cacheDir, log, ct, stages).ConfigureAwait(false);
        if (final == plain)
        {
            return new Finished(path, w, h, null, []);
        }

        // the steps worked on the photo at its own size (or enlarged it): their result is the finished photo
        if (Math.Max(w, h) <= PhotoPipeline.WorkSide)
        {
            return new Finished(final.Path, final.Width, final.Height, null, stages.Spotted == plain ? [] : await SmallPatchesAsync(plain, stages.Spotted!, cacheDir, ct).ConfigureAwait(false));
        }

        var key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{stages.Erased!.Path}|{stages.Spotted!.Path}|{stages.Cleaned!.Path}|{final.Path}";
        lock (Prepared)
        {
            if (Prepared.TryGetValue(key, out var kept) && kept.TryGetTarget(out var known) && known.Patches.All(p => File.Exists(p.Path)))
            {
                return known;
            }
        }

        IReadOnlyList<PhotoPatch> patches = [];
        var start = plain;
        if (stages.Spotted != plain && PhotoDetailers.Default is { } detailer)
        {
            var request = new PhotoDetailRequest(path, w, h, plain, stages.Erased, stages.Spotted, ErasePolicy.Active(clip), RetouchPolicy.ActiveSpots(clip), cacheDir, progress);
            patches = await detailer.PatchesAsync(request, ct).ConfigureAwait(false);
            start = stages.Spotted;
        }

        var tone = final == start ? null : await Task.Run(() => Tone(start, stages, final, ct), ct).ConfigureAwait(false);
        var made = new Finished(path, w, h, new PhotoEdit(w, h, patches, tone), patches, key);
        lock (Prepared)
        {
            foreach (var old in Prepared.Where(p => !p.Value.TryGetTarget(out _)).Select(p => p.Key).ToList())
            {
                Prepared.Remove(old);
            }

            Prepared[key] = new WeakReference<Finished>(made);
        }

        return made;
    }

    private static PhotoPixels Load(NormalizedAsset asset, CancellationToken ct) => PhotoStream.Read(asset.Path, new PixelRect(0, 0, asset.Width, asset.Height), asset.Width, asset.Height, null, ct);

    private static PhotoTone Tone(NormalizedAsset start, PhotoStages stages, NormalizedAsset final, CancellationToken ct)
    {
        var before = Load(start, ct);
        // the painting keeps half of the photo's own detail (StyleBlend), as much as it is mixed in
        var keep = 1 - (0.5f * (float)stages.Painted);
        return new PhotoTone(before, Load(final, ct), keep, stages.Colourised, stages.Cleaned is { } cleaned && cleaned != stages.Spotted ? Changed(before, Load(cleaned, ct)) : null);
    }

    /// <summary>1 where the two pictures differ, and one pixel around.</summary>
    private static byte[] Changed(PhotoPixels a, PhotoPixels b)
    {
        var pa = MemoryMarshal.Cast<byte, uint>(a.Rgba.AsSpan());
        var pb = MemoryMarshal.Cast<byte, uint>(b.Rgba.AsSpan());
        var mask = new byte[pa.Length];
        for (var i = 0; i < mask.Length; i++)
        {
            if (pa[i] == pb[i])
            {
                continue;
            }

            for (var y = Math.Max(0, (i / a.Width) - 1); y <= Math.Min(a.Height - 1, (i / a.Width) + 1); y++)
            {
                for (var x = Math.Max(0, (i % a.Width) - 1); x <= Math.Min(a.Width - 1, (i % a.Width) + 1); x++)
                {
                    mask[(y * a.Width) + x] = 1;
                }
            }
        }

        return mask;
    }

    /// <summary>The changed places of a photo the steps worked on at its own size: cut out of their result.</summary>
    private static Task<IReadOnlyList<PhotoPatch>> SmallPatchesAsync(NormalizedAsset plain, NormalizedAsset changed, string cacheDir, CancellationToken ct)
    {
        var folder = Path.Combine(cacheDir, "photos-patch", Hash($"{plain.Path}|{changed.Path}|{File.GetLastWriteTimeUtc(changed.Path).Ticks}"));
        return PatchFolder.GetAsync(
            folder,
            _ =>
            {
                var tiles = new PhotoTiles(plain.Width, plain.Height);
                var all = new PixelRect(0, 0, plain.Width, plain.Height);
                tiles.Need(all);
                tiles.Load(plain.Path, null, ct);
                var after = MemoryMarshal.Cast<byte, uint>(Load(changed, ct).Rgba.AsSpan()).ToArray();
                var differs = new bool[after.Length];
                for (var i = 0; i < after.Length; i++)
                {
                    differs[i] = tiles.Get(i % plain.Width, i / plain.Width) != after[i];
                }

                tiles.Put(all, after, differs);
                return tiles;
            },
            ct);
    }

    internal static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];

    /// <summary>The whole pixels a region covers: rounded outwards, at least one.</summary>
    public static PixelRect AreaOf(Rect region, int width, int height)
    {
        var x0 = Math.Clamp((int)Math.Floor((region.X * width) + 1e-6), 0, width - 1);
        var y0 = Math.Clamp((int)Math.Floor((region.Y * height) + 1e-6), 0, height - 1);
        var x1 = Math.Clamp((int)Math.Ceiling(((region.X + region.W) * width) - 1e-6), x0 + 1, width);
        var y1 = Math.Clamp((int)Math.Ceiling(((region.Y + region.H) * height) - 1e-6), y0 + 1, height);
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }
}

/// <summary>A changed place of a photo for the editor: a lossless picture at the photo's own size and where it goes (0..1 of the whole photo).</summary>
public sealed record FullPatch(string Path, Rect Region, int Width, int Height);

/// <summary>A folder of the cache with the changed places of one photo: a PNG for each and a list, written last.</summary>
public static class PatchFolder
{
    private const string ListName = "patches.txt";

    /// <summary>The patches of <paramref name="folder"/>, made by <paramref name="make"/> when they are not there. One maker at a time for each folder.</summary>
    public static Task<IReadOnlyList<PhotoPatch>> GetAsync(string folder, Func<CancellationToken, PhotoTiles> make, CancellationToken ct)
    {
        return Processing.CacheFile.SingleFlightAsync(
            folder,
            async token =>
            {
                if (Read(folder) is { } known)
                {
                    return known;
                }

                return await Task.Run(
                    () =>
                    {
                        var patches = new List<PhotoPatch>();
                        foreach (var (area, pixels) in make(token).Written())
                        {
                            token.ThrowIfCancellationRequested();
                            var file = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{area.X}-{area.Y}-{area.W}-{area.H}.png"));
                            PhotoStream.SavePng(pixels, file);
                            patches.Add(new PhotoPatch(file, area));
                        }

                        Directory.CreateDirectory(folder);
                        var list = Path.Combine(folder, ListName);
                        var partial = Processing.CacheFile.TempPath(list);
                        File.WriteAllLines(partial, patches.Select(p => Path.GetFileName(p.Path)));
                        Processing.CacheFile.Commit(partial, list);
                        return (IReadOnlyList<PhotoPatch>)patches;
                    },
                    token).ConfigureAwait(false);
            },
            ct);
    }

    private static IReadOnlyList<PhotoPatch>? Read(string folder)
    {
        var list = Path.Combine(folder, ListName);
        if (!File.Exists(list))
        {
            return null;
        }

        var patches = new List<PhotoPatch>();
        foreach (var name in File.ReadAllLines(list))
        {
            var n = Path.GetFileNameWithoutExtension(name).Split('-').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            var file = Path.Combine(folder, name);
            if (n.Length != 4 || !File.Exists(file))
            {
                return null;
            }

            Processing.CacheFile.Touch(file);
            patches.Add(new PhotoPatch(file, new PixelRect(n[0], n[1], n[2], n[3])));
        }

        return patches;
    }
}
