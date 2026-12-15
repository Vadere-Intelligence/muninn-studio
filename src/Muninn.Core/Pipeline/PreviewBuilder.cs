using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>Everything the editor needs to play a film in real time: a render plan that points at small proxies, the mixed audio and one thumbnail per clip.</summary>
/// <param name="AudioPath">Where the mixed audio is (or will be). Always set.</param>
/// <param name="AudioReady">False when the mix was deferred (<c>deferAudio</c>) and has not been built yet: call <see cref="PreviewBuilder.EnsureAudioAsync"/>.</param>
/// <param name="PendingPhotos">Photos whose look asks for restoration or colour and whose processed picture is not ready yet: the plan shows them as they are and the caller runs <see cref="PhotoPipeline.BuildPreviewAsync"/> for each, then builds the preview again.</param>
public sealed record PreviewResult(RenderPlan Plan, string? AudioPath, IReadOnlyDictionary<string, string> Thumbnails, bool AudioReady = true, IReadOnlyList<Clip>? PendingPhotos = null)
{
    /// <summary>Files of the film that do not exist (shown as a «Falta el archivo» card).</summary>
    public IReadOnlyList<string> Missing { get; init; } = Array.Empty<string>();

    /// <summary>Files that exist but could not be decoded (shown as the same card).</summary>
    public IReadOnlyList<string> Unreadable { get; init; } = Array.Empty<string>();
}

public sealed record PreviewProgress(string Stage, int Done, int Total, string? Current);

/// <summary>
/// Builds the preview of a film. The plan is the same one the export uses (same frames, same transitions, same Ken Burns), only the
/// assets are small proxies and the size is the preview size, so what plays in the editor is what the export draws.
/// </summary>
public static class PreviewBuilder
{
    private const string ProxyVersion = "pv1";

    /// <summary>Preview size: the project's aspect ratio at the given width (even numbers).</summary>
    public static OutputSettings PreviewOutput(OutputSettings output, int width)
    {
        var w = Math.Max(16, width / 2 * 2);
        var h = Math.Max(16, (int)Math.Round((double)w * output.Height / output.Width / 2) * 2);
        return output with { Width = w, Height = h };
    }

    /// <summary>The render plan of the film at the project's own size, pointing at the original files (cheap: no media is touched).</summary>
    public static RenderPlan SourcePlan(Film film, OutputSettings output)
    {
        return LutLibrary.Attach(TimelineResolver.Resolve(film, output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight)), film);
    }

    /// <param name="deferAudio">Do not wait for a new mix: when it is not cached the result says so (<see cref="PreviewResult.AudioReady"/>) and the caller builds it in the background.</param>
    public static async Task<PreviewResult> BuildAsync(Film film, OutputSettings output, int previewWidth, string cacheDir, Action<PreviewProgress>? progress, CancellationToken ct, bool deferAudio = false)
    {
        // Missing files (moved, deleted, a disk unplugged) never stop the preview: they play as a «Falta el archivo» card and are listed in the result.
        await MediaGuard.EnsureSilentTracksAsync(film, ct).ConfigureAwait(false);
        var missing = MediaGuard.Missing(film);
        film = await MediaGuard.PlayableAsync(film, missing, cacheDir, ct).ConfigureAwait(false);
        film = await MotionAnalysis.PrepareAsync(film, cacheDir, ct).ConfigureAwait(false);
        var unreadable = new List<string>();
        var preview = PreviewOutput(output, previewWidth);
        var draft = SourcePlan(film, preview);
        var introClip = TimelineResolver.IntroClip(film);
        var pairs = film.Tracks.Visual.Zip(draft.Clips.Skip(introClip is null ? 0 : 1)).Where(pair => pair.First.Kind is not (ClipKind.Map or ClipKind.Collage)).ToList();
        // The companion photo of a diptych is prepared like a scene of its own (looks, restored photos, thumbnail), under the key "<clip>#pair".
        pairs.AddRange(pairs.Where(pair => pair.First.Pair is not null).Select(pair => (PairLayout.CompanionAsClip(pair.First), pair.Second)).ToList());
        var assets = new Dictionary<string, NormalizedAsset>();
        var thumbs = new Dictionary<string, string>();
        var sync = new object();
        var done = 0;
        var pending = new List<Clip>();
        progress?.Invoke(new PreviewProgress("proxies", 0, pairs.Count, null));
        await Parallel.ForEachAsync(pairs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 3, 3, 8), CancellationToken = ct }, async (pair, token) =>
        {
            var (clip, planned) = pair;
            NormalizedAsset asset;
            string thumb;
            try
            {
                (asset, thumb) = await ClipAssetsAsync(clip, planned.Frames, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One file that cannot be decoded (damaged after the analysis, replaced by something else) shows the card instead of breaking the film.
                Console.Error.WriteLine($"preview: {clip.Source}: {ex.Message}");
                lock (sync)
                {
                    unreadable.Add(clip.Source);
                }

                var card = await MediaGuard.PlaceholderPhotoAsync(cacheDir, token).ConfigureAwait(false);
                var stand = clip.Kind == ClipKind.Video
                    ? clip with { Source = await MediaGuard.PlaceholderVideoAsync(card, cacheDir, token).ConfigureAwait(false), In = 0, Speed = 1, Freeze = true, HasAudio = false, Stabilize = false, Hdr = false, Look = null }
                    : clip with { Source = card, Look = null };
                (asset, thumb) = await ClipAssetsAsync(stand, planned.Frames, token).ConfigureAwait(false);
            }

            int n;
            lock (sync)
            {
                assets[clip.Id] = asset;
                thumbs[clip.Id] = thumb;
                n = ++done;
            }

            progress?.Invoke(new PreviewProgress("proxies", n, pairs.Count, clip.Source));
        }).ConfigureAwait(false);

        async Task<(NormalizedAsset Asset, string Thumb)> ClipAssetsAsync(Clip clip, int frames, CancellationToken token)
        {
            NormalizedAsset asset;
            string thumb;
            if (clip.Kind == ClipKind.Photo)
            {
                var processed = PhotoPipeline.NeedsPreviewProcessing(clip, PhotoRestorers.Default, PhotoColorizers.Default) ? PhotoPipeline.ReadPreviewMarker(clip, output, cacheDir) : null;
                if (processed is null && PhotoPipeline.NeedsPreviewProcessing(clip, PhotoRestorers.Default, PhotoColorizers.Default))
                {
                    lock (sync)
                    {
                        pending.Add(clip);
                    }
                }

                if (processed is null)
                {
                    // the proxy and the thumbnail of an ordinary photo come from one decode
                    var (proxy, small) = await PhotoNormalizer.NormalizeProxyAndThumbnailAsync(clip.Source, Math.Max(1280, preview.Width), 240, cacheDir, token).ConfigureAwait(false);
                    asset = proxy;
                    thumb = small.Path;
                }
                else
                {
                    // The picture of a restored or colourised photo is the processed one once it exists (the same file the export draws).
                    asset = await PhotoNormalizer.NormalizeAsync(processed, Math.Max(1280, preview.Width), cacheDir, token, jpeg: true).ConfigureAwait(false);
                    thumb = (await PhotoNormalizer.NormalizeAsync(clip.Source, 240, cacheDir, token, jpeg: true).ConfigureAwait(false)).Path;
                }
            }
            else
            {
                asset = await VideoProxyAsync(clip, preview, frames, cacheDir, token).ConfigureAwait(false);
                thumb = await Thumbnails.GetAsync(clip.Source, 240, cacheDir, clip.In + Math.Min(1.0, clip.Duration / 2), token).ConfigureAwait(false);
            }

            return (asset, thumb);
        }

        if (introClip is { Source.Length: > 0 })
        {
            assets[introClip.Id] = assets[film.Tracks.Visual.First(c => c.Kind == ClipKind.Photo && c.Source == introClip.Source).Id];
        }

        // A collage card in the storyboard shows its first photo; the editor draws the template with all of them (keys "<clip>#<n>").
        foreach (var collage in film.Tracks.Visual.Where(c => c.Kind == ClipKind.Collage && c.Collage is not null))
        {
            for (var i = 0; i < collage.Collage!.Cells.Count; i++)
            {
                var cell = collage.Collage.Cells[i].Source;
                if (!File.Exists(cell))
                {
                    continue;
                }

                var path = (await PhotoNormalizer.NormalizeAsync(cell, 240, cacheDir, ct, jpeg: true).ConfigureAwait(false)).Path;
                thumbs[TimelineResolver.CellKey(collage.Id, i)] = path;
                if (i == 0)
                {
                    thumbs[collage.Id] = path;
                }
            }
        }

        var overlayAssets = OverlayAssets.Lookup(await OverlayAssets.NormalizeAsync(film, draft, preview, cacheDir, true, ct).ConfigureAwait(false));
        var depth3d = await Depth3dPolicy.BakeAsync(film, cacheDir, Console.Error.WriteLine, ct).ConfigureAwait(false);
        ResolvedAsset? extra(string key) => depth3d.TryGetValue(key, out var layer) ? new ResolvedAsset(layer.Path, layer.Width, layer.Height) : key.EndsWith("#pair", StringComparison.Ordinal) && assets.TryGetValue(key, out var companion) ? new ResolvedAsset(companion.Path, companion.Width, companion.Height) : overlayAssets(key);
        var plan = LutLibrary.Attach(TimelineResolver.Resolve(film, preview, c => new ResolvedAsset(assets[c.Id].Path, assets[c.Id].Width, assets[c.Id].Height), extra), film);

        var audioPath = AudioPathFor(film, plan, cacheDir);
        if (!File.Exists(audioPath) && deferAudio)
        {
            return new PreviewResult(plan, audioPath, thumbs, false, pending) { Missing = missing, Unreadable = unreadable };
        }

        progress?.Invoke(new PreviewProgress("audio", 0, 1, null));
        await EnsureAudioAsync(film, plan, audioPath, ct).ConfigureAwait(false);
        progress?.Invoke(new PreviewProgress("audio", 1, 1, null));
        return new PreviewResult(plan, audioPath, thumbs, true, pending) { Missing = missing, Unreadable = unreadable };
    }

    /// <summary>Cache path of the mix of a film (named after what the mix depends on, see <see cref="AudioKeyText"/>).</summary>
    public static string AudioPathFor(Film film, RenderPlan plan, string cacheDir)
    {
        var audioDir = System.IO.Path.Combine(cacheDir, "preview-audio");
        Directory.CreateDirectory(audioDir);
        var audioKey = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(AudioKeyText(film, plan)))).ToLowerInvariant()[..20];
        return System.IO.Path.Combine(audioDir, audioKey + ".wav");
    }

    /// <summary>Mixes the film audio into <paramref name="audioPath"/> unless it is already cached.</summary>
    public static async Task EnsureAudioAsync(Film film, RenderPlan plan, string audioPath, CancellationToken ct)
    {
        if (File.Exists(audioPath))
        {
            return;
        }

        var partial = CacheFile.TempPath(audioPath);
        try
        {
            await AudioMixer.MixPreviewAsync(film, plan, partial, ct).ConfigureAwait(false);
            CacheFile.Commit(partial, audioPath);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    /// <summary>
    /// What the mixed audio depends on: the exact ffmpeg arguments of the mix (songs, crossfades, ducking, fades, original sound of the video clips
    /// with their timeline positions) plus the size and date of every input file. Reordering photos or changing transitions, framing or texts leaves it unchanged.
    /// </summary>
    public static string AudioKeyText(Film film, RenderPlan plan)
    {
        var args = AudioMixer.BuildArgs(film, plan, "mix.wav");
        var sb = new StringBuilder("two-pass\n").Append(string.Join('\n', args));
        foreach (var arg in args)
        {
            if (File.Exists(arg))
            {
                var info = new FileInfo(arg);
                sb.Append('\n').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
            }
        }

        return sb.ToString();
    }

    /// <summary>Low-resolution H.264 of exactly the frames a video clip shows (short GOP so seeking is quick), cached.</summary>
    public static async Task<NormalizedAsset> VideoProxyAsync(Clip clip, OutputSettings preview, int frames, string cacheDir, CancellationToken ct)
    {
        var dir = System.IO.Path.Combine(cacheDir, "video-proxies");
        Directory.CreateDirectory(dir);
        var prep = await VideoFx.PrepareAsync(clip, cacheDir, ct, markMissingErase: true).ConfigureAwait(false);
        prep = await MotionInterpolation.PrepareAsync(clip, preview, frames, cacheDir, prep, ct).ConfigureAwait(false);
        var filter = VideoNormalizer.BuildFilter(clip, preview, prep);
        // The key does not hold the length: a clip that gets shorter or longer after an edit reuses a proxy that already has enough frames.
        // A reversed clip is the exception: its picture starts at the end of its window, so the length is part of what it shows.
        var reversed = VideoFx.IsEdited(clip) && VideoFx.EditOf(clip) is { Reverse: true, Freeze: false };
        var key = PhotoNormalizer.CacheKey(clip.Source, $"{ProxyVersion}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{filter}|{prep.StageFile}{(prep.Erased is { } erasedSource ? "|" + erasedSource.Key : string.Empty)}{(reversed ? "|r" + frames : string.Empty)}");
        var file = ExistingProxy(dir, key, frames);
        if (file is null)
        {
            // A little extra, so small length changes (the retimer moves cuts by fractions of a second) keep hitting the cache.
            var wanted = reversed ? frames : frames + (int)Math.Ceiling(preview.Fps.Value * 1.5);
            file = System.IO.Path.Combine(dir, $"{key}.f{wanted}.mp4");
            var target = file;
            await CacheFile.SingleFlightAsync(target, async token =>
            {
                if (File.Exists(target))
                {
                    return true;
                }

                var partial = CacheFile.TempPath(target);
                try
                {
                    var args = new List<string> { "-v", "error", "-y" };
                    args.AddRange(VideoFx.InputArgs(clip, wanted, preview.Fps, prep));
                    args.AddRange(new[]
                    {
                        "-an", "-sn", "-vf", filter, "-frames:v", wanted.ToString(CultureInfo.InvariantCulture),
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "24", "-g", "12", "-pix_fmt", "yuv420p",
                        "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                        "-movflags", "+faststart", "-f", "mp4", partial,
                    });
                    await ProcessRunner.RunCheckedAsync(
                        "ffmpeg",
                        args,
                        cancellationToken: token).ConfigureAwait(false);
                    CacheFile.Commit(partial, target);
                }
                finally
                {
                    CacheFile.DeleteQuietly(partial);
                }

                return true;
            }, ct).ConfigureAwait(false);
        }

        var (width, height) = await ProxySizeAsync(file, ct).ConfigureAwait(false);
        return new NormalizedAsset(file, width, height);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Width, int Height)> ProxySizes = new(StringComparer.Ordinal);

    /// <summary>The size of a finished proxy, asked of ffprobe once: the file never changes, and every edit of a film with videos builds the plan again.</summary>
    private static async Task<(int Width, int Height)> ProxySizeAsync(string file, CancellationToken ct)
    {
        var info = new FileInfo(file);
        var key = $"{file}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (ProxySizes.TryGetValue(key, out var known))
        {
            return known;
        }

        var probe = await ProcessRunner.RunCheckedAsync(
            "ffprobe",
            new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", file },
            cancellationToken: ct).ConfigureAwait(false);
        var parts = probe.StdOut.Trim().Split(',');
        var size = (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
        ProxySizes[key] = size;
        return size;
    }

    /// <summary>A finished proxy of this clip with at least <paramref name="frames"/> frames, if one exists (the frame count is in the file name).</summary>
    internal static string? ExistingProxy(string dir, string key, int frames)
    {
        string? best = null;
        var bestFrames = int.MaxValue;
        foreach (var candidate in Directory.EnumerateFiles(dir, key + ".f*.mp4"))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(candidate);
            if (name.EndsWith(".part", StringComparison.Ordinal))
            {
                continue;
            }

            var tag = name[(name.LastIndexOf(".f", StringComparison.Ordinal) + 2)..];
            if (int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var have) && have >= frames && have < bestFrames)
            {
                best = candidate;
                bestFrames = have;
            }
        }

        return best;
    }
}
