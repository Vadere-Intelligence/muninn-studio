using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// Videos -> one intermediate per clip: trimmed to the clip, SDR (HDR tone-mapped), constant frame rate = output fps,
/// scaled to the size the renderer wants, exactly <c>frames</c> frames long (last frame held if the source is shorter).
/// </summary>
public static class VideoNormalizer
{
    private const string CacheVersion = "v3";

    public static string BuildFilter(Clip clip, OutputSettings output, VideoPrep? prep = null)
    {
        if (VideoFx.IsEdited(clip) || prep?.Interlaced == true || prep?.StageFile is not null)
        {
            return VideoFx.BuildFilter(clip, output, prep);
        }

        var filters = new List<string>();
        if (clip.Hdr)
        {
            filters.Add("zscale=t=linear:npl=100");
            filters.Add("format=gbrpf32le");
            filters.Add("zscale=p=bt709");
            filters.Add("tonemap=tonemap=hable:desat=0");
            filters.Add("zscale=t=bt709:m=bt709:r=tv");
        }

        filters.Add($"fps={output.Fps.Num}/{output.Fps.Den}");
        var color = VideoFx.ColorOptions(clip, prep);
        if (Faces.FaceMaskBaker.UncroppedAsset(clip))
        {
            var (uw, uh) = VideoFx.UncroppedSize(clip, output);
            filters.Add($"scale={uw}:{uh}:{color}:flags=lanczos");
        }
        else if (clip.Fit == FitMode.Cover)
        {
            filters.Add($"scale={output.Width}:{output.Height}:force_original_aspect_ratio=increase:{color}:flags=lanczos");
            filters.Add($"crop={output.Width}:{output.Height}");
        }
        else
        {
            filters.Add($"scale={output.Width}:{output.Height}:force_original_aspect_ratio=decrease:force_divisible_by=2:{color}:flags=lanczos");
        }

        filters.Add("setsar=1");
        filters.Add("format=yuv420p");
        filters.Add("tpad=stop=-1:stop_mode=clone");
        return string.Join(',', filters);
    }

    public static async Task<NormalizedAsset> NormalizeAsync(
        Clip clip,
        OutputSettings output,
        int frames,
        string cacheDir,
        CancellationToken cancellationToken = default)
    {
        var dir = System.IO.Path.Combine(cacheDir, "videos");
        Directory.CreateDirectory(dir);
        var prep = await VideoFx.PrepareAsync(clip, cacheDir, cancellationToken).ConfigureAwait(false);
        prep = await MotionInterpolation.PrepareAsync(clip, output, frames, cacheDir, prep, cancellationToken).ConfigureAwait(false);
        var filter = BuildFilter(clip, output, prep);
        var key = PhotoNormalizer.CacheKey(clip.Source, $"{CacheVersion}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{frames}|{filter}|{prep.StageFile}{(prep.Erased is { } erasedSource ? "|" + erasedSource.Key : string.Empty)}");
        var file = System.IO.Path.Combine(dir, key + ".mp4");
        if (File.Exists(file))
        {
            // used now: the cache bound keeps it longest
            CacheFile.Touch(file);
        }
        else
        {
            // One encode per cache key: two identical clips wait for the first instead of encoding twice.
            await CacheFile.SingleFlightAsync(file, async ct =>
            {
                if (File.Exists(file))
                {
                    return true;
                }

                var partial = CacheFile.TempPath(file);
                try
                {
                    var args = new List<string> { "-v", "error", "-y" };
                    args.AddRange(VideoFx.InputArgs(clip, frames, output.Fps, prep));
                    args.AddRange(new[]
                    {
                        "-an", "-sn", "-vf", filter, "-frames:v", frames.ToString(CultureInfo.InvariantCulture),
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "12", "-pix_fmt", "yuv420p",
                        "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                        "-movflags", "+faststart", "-f", "mp4", partial,
                    });
                    await ProcessRunner.RunCheckedAsync(
                        "ffmpeg",
                        args,
                        cancellationToken: ct).ConfigureAwait(false);
                    File.Move(partial, file, overwrite: true);
                }
                finally
                {
                    CacheFile.DeleteQuietly(partial);
                }

                return true;
            }, cancellationToken).ConfigureAwait(false);
        }

        var probe = await ProcessRunner.RunCheckedAsync(
            "ffprobe",
            new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", file },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var parts = probe.StdOut.Trim().Split(',');
        return new NormalizedAsset(file, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
