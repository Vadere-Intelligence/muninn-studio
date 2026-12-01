using System.Globalization;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>Small JPEG thumbnails (upright, HEIC supported) cached on disk: photos through the photo normaliser, videos from one frame.</summary>
public static class Thumbnails
{
    private const string CacheVersion = "t1";

    /// <param name="atSeconds">Videos only: the moment the frame is taken from.</param>
    public static async Task<string> GetAsync(string source, int size, string cacheDir, double atSeconds = 0, CancellationToken cancellationToken = default)
    {
        if (size is < 16 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Thumbnail size must be between 16 and 4096 pixels.");
        }

        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"File not found: {source}", source);
        }

        if (MediaProbe.IsPhoto(source))
        {
            return (await PhotoNormalizer.NormalizeAsync(source, size, cacheDir, cancellationToken, jpeg: true).ConfigureAwait(false)).Path;
        }

        var dir = System.IO.Path.Combine(cacheDir, "thumbs");
        Directory.CreateDirectory(dir);
        var key = PhotoNormalizer.CacheKey(source, $"{CacheVersion}|{size}|{atSeconds.ToString("F2", CultureInfo.InvariantCulture)}");
        var output = System.IO.Path.Combine(dir, key + ".jpg");
        if (File.Exists(output))
        {
            return output;
        }

        var partial = output + ".part.jpg";
        var scale = $"scale=w='if(gt(iw,ih),min({size},iw),-2)':h='if(gt(iw,ih),-2,min({size},ih))'";
        await ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[] { "-v", "error", "-y", "-ss", atSeconds.ToString("F3", CultureInfo.InvariantCulture), "-i", source, "-frames:v", "1", "-vf", scale + ",format=yuvj420p", "-q:v", "4", partial },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        File.Move(partial, output, overwrite: true);
        return output;
    }
}
