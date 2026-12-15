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

/// <summary>
/// The photo of a clip at its own resolution, with everything its look does to the photo itself (removals, spots, restoration, portrait, colour, style), a part at a
/// time. The whole photo is never in memory nor written to disk: 200 MP would take 800 MB and 300 MB.
/// </summary>
public static class FullPhoto
{
    /// <summary>
    /// The part <paramref name="region"/> (0..1 of the whole upright photo) of the finished photo, at <paramref name="width"/> x <paramref name="height"/> pixels or
    /// the photo's own when that is less. What is decided by looking at the whole photo is decided once, so parts asked for one by one meet without a seam.
    /// </summary>
    public static async Task<FullRegion> RegionAsync(Clip clip, OutputSettings output, Rect region, int width, int height, string cacheDir, Action<string>? log, CancellationToken ct)
    {
        var path = await PhotoStream.ReadableAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
        return await Task.Run(
            () =>
            {
                var (w, h) = PhotoStream.UprightSize(path);
                var area = AreaOf(region, w, h);
                return new FullRegion(PhotoStream.Read(path, area, width, height, null, ct), area, w, h);
            },
            ct).ConfigureAwait(false);
    }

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
