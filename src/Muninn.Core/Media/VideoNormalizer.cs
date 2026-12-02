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

    public static string BuildFilter(Clip clip, OutputSettings output)
    {
        var filters = new List<string>();
        if (clip.Hdr)
        {
            filters.Add("zscale=t=linear:npl=100");
            filters.Add("format=gbrpf32le");
            filters.Add("zscale=p=bt709");
            filters.Add("tonemap=tonemap=hable:desat=0");
            filters.Add("zscale=t=bt709:m=bt709:r=tv");
        }

        if (clip.Freeze)
        {
            // One frame, then the last frame is held by tpad below.
            filters.Add("trim=end_frame=1");
            filters.Add("setpts=PTS-STARTPTS");
        }
        else if (Math.Abs(clip.Speed - 1) > 0.001 && clip.Speed > 0)
        {
            filters.Add($"setpts=PTS/{Math.Clamp(clip.Speed, 0.25, 4).ToString("0.####", CultureInfo.InvariantCulture)}");
        }

        filters.Add($"fps={output.Fps.Num}/{output.Fps.Den}");
        var color = "out_color_matrix=bt709:out_range=tv";
        if (clip.Fit == FitMode.Cover)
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
        var filter = BuildFilter(clip, output);
        var key = PhotoNormalizer.CacheKey(clip.Source, $"{CacheVersion}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{frames}|{filter}");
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
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "12", "-pix_fmt", "yuv420p",
                    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                    "-movflags", "+faststart", "-f", "mp4", partial,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            File.Move(partial, file, overwrite: true);
        }

        var probe = await ProcessRunner.RunCheckedAsync(
            "ffprobe",
            new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", file },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var parts = probe.StdOut.Trim().Split(',');
        return new NormalizedAsset(file, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
