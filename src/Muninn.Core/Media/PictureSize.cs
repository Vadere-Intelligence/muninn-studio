using SkiaSharp;

namespace Muninn.Core.Media;

/// <summary>
/// The size of a picture as its first bytes say it, before anything is decoded. A PNG of a few hundred kilobytes can open into thirty thousand pixels a side, and
/// take gigabytes of memory.
/// </summary>
public static class PictureSize
{
    /// <summary>
    /// Most pixels of a picture that this process decodes; null for no limit. The app has none: the person picks their photos, and an enormous panorama is one of
    /// them. The agent server sets one, because others choose what it is given.
    /// </summary>
    public static long? Limit { get; set; }

    /// <summary>
    /// What <see cref="Limit"/> is for the agent server: more than twice the largest photo of a camera (100 megapixels), and less than what ffmpeg opens (some 268), which
    /// would say that the picture is damaged.
    /// </summary>
    public const long ForAgents = 250_000_000;

    /// <returns>Null when the header does not say it (ffmpeg, which reads those, has a limit of its own).</returns>
    public static long? PixelsOf(string path)
    {
        try
        {
            if (HeifDecoder.IsHeif(path))
            {
                return HeifDecoder.ParseDisplaySize(path) is { } size ? (long)size.Width * size.Height : null;
            }

            using var codec = SKCodec.Create(path);
            return codec is null ? null : (long)codec.Info.Width * codec.Info.Height;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public static bool IsTooBig(string path)
    {
        return Limit is { } limit && PixelsOf(path) > limit;
    }

    /// <summary>Stops a picture over <see cref="Limit"/>: to be called before it is decoded, and before another program is asked to.</summary>
    public static void Require(string path)
    {
        if (IsTooBig(path))
        {
            throw new UnusableMediaException(UnusableMediaException.TooBig, path, $"The picture has more than {Limit} pixels: {path}");
        }
    }
}
