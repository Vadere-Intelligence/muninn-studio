using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>Everything the editor needs to play a film in real time: a render plan that points at small proxies, the mixed audio and one thumbnail per clip.</summary>
public sealed record PreviewResult(RenderPlan Plan, string? AudioPath, IReadOnlyDictionary<string, string> Thumbnails);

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
        return TimelineResolver.Resolve(film, output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
    }

    public static async Task<PreviewResult> BuildAsync(Film film, OutputSettings output, int previewWidth, string cacheDir, Action<PreviewProgress>? progress, CancellationToken ct)
    {
        var preview = PreviewOutput(output, previewWidth);
        var draft = SourcePlan(film, preview);
        var introClip = TimelineResolver.IntroClip(film);
        var pairs = film.Tracks.Visual.Zip(draft.Clips.Skip(introClip is null ? 0 : 1)).ToList();
        var assets = new Dictionary<string, NormalizedAsset>();
        var thumbs = new Dictionary<string, string>();
        var sync = new object();
        var done = 0;
        progress?.Invoke(new PreviewProgress("proxies", 0, pairs.Count, null));
        await Parallel.ForEachAsync(pairs, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (pair, token) =>
        {
            var (clip, planned) = pair;
            NormalizedAsset asset;
            string thumb;
            if (clip.Kind == ClipKind.Photo)
            {
                asset = await PhotoNormalizer.NormalizeAsync(clip.Source, Math.Max(1280, preview.Width), cacheDir, token, jpeg: true).ConfigureAwait(false);
                thumb = (await PhotoNormalizer.NormalizeAsync(clip.Source, 240, cacheDir, token, jpeg: true).ConfigureAwait(false)).Path;
            }
            else
            {
                asset = await VideoProxyAsync(clip, preview, planned.Frames, cacheDir, token).ConfigureAwait(false);
                thumb = await Thumbnails.GetAsync(clip.Source, 240, cacheDir, clip.In + Math.Min(1.0, clip.Duration / 2), token).ConfigureAwait(false);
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

        if (introClip is { Source.Length: > 0 })
        {
            assets[introClip.Id] = assets[film.Tracks.Visual.First(c => c.Kind == ClipKind.Photo && c.Source == introClip.Source).Id];
        }

        var plan = TimelineResolver.Resolve(film, preview, c => new ResolvedAsset(assets[c.Id].Path, assets[c.Id].Width, assets[c.Id].Height));

        progress?.Invoke(new PreviewProgress("audio", 0, 1, null));
        var audioDir = System.IO.Path.Combine(cacheDir, "preview-audio");
        Directory.CreateDirectory(audioDir);
        var audioKey = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(AudioKeyText(film, plan)))).ToLowerInvariant()[..20];
        var audioPath = System.IO.Path.Combine(audioDir, audioKey + ".wav");
        if (!File.Exists(audioPath))
        {
            var partial = audioPath + ".part.wav";
            await AudioMixer.MixAsync(film, plan, partial, ct).ConfigureAwait(false);
            File.Move(partial, audioPath, overwrite: true);
        }

        progress?.Invoke(new PreviewProgress("audio", 1, 1, null));
        return new PreviewResult(plan, audioPath, thumbs);
    }

    /// <summary>
    /// What the mixed audio depends on: the exact ffmpeg arguments of the mix (songs, crossfades, ducking, fades, original sound of the video clips
    /// with their timeline positions) plus the size and date of every input file. Reordering photos or changing transitions, framing or texts leaves it unchanged.
    /// </summary>
    public static string AudioKeyText(Film film, RenderPlan plan)
    {
        var args = AudioMixer.BuildArgs(film, plan, "mix.wav");
        var sb = new StringBuilder(string.Join('\n', args));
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
        var filter = VideoNormalizer.BuildFilter(clip, preview);
        var key = PhotoNormalizer.CacheKey(clip.Source, $"{ProxyVersion}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{frames}|{filter}");
        var file = System.IO.Path.Combine(dir, key + ".mp4");
        if (!File.Exists(file))
        {
            var partial = System.IO.Path.Combine(dir, key + ".part.mp4");
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[]
                {
                    "-v", "error", "-y", "-ss", clip.In.ToString("F3", CultureInfo.InvariantCulture), "-i", clip.Source,
                    "-an", "-sn", "-vf", filter, "-frames:v", frames.ToString(CultureInfo.InvariantCulture),
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "24", "-g", "12", "-pix_fmt", "yuv420p",
                    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                    "-movflags", "+faststart", "-f", "mp4", partial,
                },
                cancellationToken: ct).ConfigureAwait(false);
            File.Move(partial, file, overwrite: true);
        }

        var probe = await ProcessRunner.RunCheckedAsync(
            "ffprobe",
            new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", file },
            cancellationToken: ct).ConfigureAwait(false);
        var parts = probe.StdOut.Trim().Split(',');
        return new NormalizedAsset(file, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
