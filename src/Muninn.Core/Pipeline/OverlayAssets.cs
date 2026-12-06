using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>
/// Media of the overlays and the collage cells: pictures with transparency (PNG, WebP, GIF) are read as they are, other photos are made upright
/// like the scenes' own, overlay videos are cut and re-timed to exactly the frames they are shown for. Stickers need no file.
/// </summary>
public static class OverlayAssets
{
    private static readonly HashSet<string> KeepAsIs = new(StringComparer.OrdinalIgnoreCase) { ".png", ".webp", ".gif", ".svg" };

    /// <summary>True for a path whose pixels (and transparency) the renderer should read untouched.</summary>
    public static bool IsAlphaFormat(string path)
    {
        return KeepAsIs.Contains(System.IO.Path.GetExtension(path));
    }

    /// <summary>Prefix of a bundled sticker source.</summary>
    public const string StickerPrefix = "sticker:";

    /// <summary>Every media file the overlays and collages of a film need, by the key the resolver looks it up with.</summary>
    public static async Task<Dictionary<string, NormalizedAsset>> NormalizeAsync(
        Film film,
        RenderPlan draft,
        OutputSettings output,
        string cacheDir,
        bool preview,
        CancellationToken ct)
    {
        var result = new Dictionary<string, NormalizedAsset>();
        var sync = new object();
        var jobs = new List<(string Key, Func<CancellationToken, Task<NormalizedAsset?>> Run)>();
        var maxSide = preview ? Math.Max(1280, output.Width) : 2160;

        Func<CancellationToken, Task<NormalizedAsset>> PhotoJob(string source, int width, int height)
        {
            return async token => IsAlphaFormat(source)
                ? new NormalizedAsset(source, width, height)
                : await PhotoNormalizer.NormalizeAsync(source, maxSide, cacheDir, token, jpeg: preview).ConfigureAwait(false);
        }

        foreach (var overlay in draft.Overlays)
        {
            var item = overlay.Item;
            if (item.Kind is OverlayKind.Sticker or OverlayKind.Blur or OverlayKind.Particles || string.IsNullOrEmpty(item.Source) || !File.Exists(item.Source))
            {
                continue;
            }

            if (item.Kind == OverlayKind.Photo)
            {
                jobs.Add((TimelineResolver.OverlayKey(item.Id), PhotoJob(item.Source, item.SourceWidth, item.SourceHeight)));
                continue;
            }

            var frames = overlay.Frames;
            var synthetic = new Clip
            {
                Id = "ov-" + item.Id,
                Kind = ClipKind.Video,
                Source = item.Source,
                SourceWidth = item.SourceWidth,
                SourceHeight = item.SourceHeight,
                In = item.In,
                Duration = item.Duration,
                Fit = FitMode.ContainBlur,
                Hdr = item.Hdr,
            };
            jobs.Add((
                TimelineResolver.OverlayKey(item.Id),
                token => preview
                    ? PreviewBuilder.VideoProxyAsync(synthetic, output, frames, cacheDir, token)
                    : VideoNormalizer.NormalizeAsync(synthetic, output, frames, cacheDir, token)));
        }

        foreach (var clip in film.Tracks.Visual.Where(c => c.Kind == ClipKind.Collage && c.Collage is not null))
        {
            for (var i = 0; i < clip.Collage!.Cells.Count; i++)
            {
                var cell = clip.Collage.Cells[i];
                if (!File.Exists(cell.Source))
                {
                    continue;
                }

                jobs.Add((TimelineResolver.CellKey(clip.Id, i), PhotoJob(cell.Source, cell.SourceWidth, cell.SourceHeight)));
            }
        }

        // The clip of every motion photo that plays it: a video of exactly the frames it is on screen. One that cannot be made leaves the scene a still.
        var planned = draft.Clips.Where(c => c.Intro is null).ToList();
        for (var i = 0; i < film.Tracks.Visual.Count && i < planned.Count; i++)
        {
            var clip = film.Tracks.Visual[i];
            if (MotionScenes.TimingFor(film, clip, planned[i].Frames, draft.Fps.Value) is not { } timing || MotionScenes.VideoClip(film, clip, timing.Frames / draft.Fps.Value, cacheDir) is not { } video)
            {
                continue;
            }

            jobs.Add((
                MotionScenes.Key(clip.Id),
                async token =>
                {
                    try
                    {
                        return preview
                            ? await PreviewBuilder.VideoProxyAsync(video, output, timing.Frames, cacheDir, token).ConfigureAwait(false)
                            : await VideoNormalizer.NormalizeAsync(video, output, timing.Frames, cacheDir, token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Console.Error.WriteLine($"motion photo clip of {clip.Source}: {ex.Message}");
                        return null;
                    }
                }));
        }

        await Parallel.ForEachAsync(jobs, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (job, token) =>
        {
            var asset = await job.Run(token).ConfigureAwait(false);
            if (asset is null)
            {
                return;
            }

            lock (sync)
            {
                result[job.Key] = asset;
            }
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Lookup for <see cref="TimelineResolver.Resolve"/>: the normalised file of a key, or null to use the source as it is.</summary>
    public static Func<string, ResolvedAsset?> Lookup(Dictionary<string, NormalizedAsset> assets)
    {
        return key => assets.TryGetValue(key, out var a) ? new ResolvedAsset(a.Path, a.Width, a.Height) : null;
    }
}
