using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>Single frames taken out of a video: for "freeze frame" and "save this frame as a photo".</summary>
public static class VideoStills
{
    /// <summary>Writes the frame of a video file at a moment given in seconds of the source file, as the film shows it (HDR to SDR, deinterlaced, turned and flipped; not stabilised or denoised). The format follows the extension of <paramref name="output"/> (png or jpg).</summary>
    public static async Task ExtractSourceAsync(Clip clip, double sourceSeconds, string output, CancellationToken ct)
    {
        var edit = VideoFx.EditOf(clip);
        var interlaced = edit.Deinterlace && await VideoFx.IsInterlacedAsync(clip.Source, ct).ConfigureAwait(false);
        var filters = VideoFx.PrefixFilters(clip, interlaced);
        switch (((edit.Rotate % 360) + 360) % 360)
        {
            case 90:
                filters.Add("transpose=1");
                break;
            case 180:
                filters.Add("hflip");
                filters.Add("vflip");
                break;
            case 270:
                filters.Add("transpose=2");
                break;
        }

        if (edit.FlipHorizontal)
        {
            filters.Add("hflip");
        }

        if (edit.FlipVertical)
        {
            filters.Add("vflip");
        }

        var jpeg = System.IO.Path.GetExtension(output).Equals(".jpg", StringComparison.OrdinalIgnoreCase);
        var matrix = clip.Hdr ? "bt709" : await VideoFx.SourceMatrixAsync(clip.Source, ct).ConfigureAwait(false);
        var input = matrix is null ? string.Empty : $"in_color_matrix={matrix}:";
        // JPEG (JFIF) is BT.601 full range for every decoder, whatever ffmpeg writes in its tags.
        filters.Add(jpeg ? $"scale={input}out_color_matrix=bt601:out_range=pc,format=yuvj420p" : $"scale={input}out_color_matrix=bt709:out_range=pc,format=rgb24");
        var args = new List<string> { "-v", "error", "-y", "-ss", Math.Max(0, sourceSeconds).ToString("F3", CultureInfo.InvariantCulture), "-i", clip.Source, "-an", "-sn", "-vf", string.Join(',', filters), "-frames:v", "1" };
        if (jpeg)
        {
            args.AddRange(new[] { "-q:v", "2" });
        }

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partial = output + ".part" + System.IO.Path.GetExtension(output);
        args.Add(partial);
        await ProcessRunner.RunCheckedAsync("ffmpeg", args, cancellationToken: ct).ConfigureAwait(false);
        File.Move(partial, output, overwrite: true);
    }
}
