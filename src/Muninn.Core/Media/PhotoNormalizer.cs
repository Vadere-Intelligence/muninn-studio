using System.Security.Cryptography;
using System.Text;
using MetadataExtractor;
using Directory = System.IO.Directory;
using MetadataExtractor.Formats.Exif;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

public sealed record NormalizedAsset(string Path, int Width, int Height);

/// <summary>Photos -> upright PNG (EXIF orientation applied, HEIC/AVIF decoded once, size capped), cached on disk.</summary>
public static class PhotoNormalizer
{
    // p4: converted to sRGB while decoded (wide-gamut photos kept their numbers and lost their saturation before)
    private const string CacheVersion = "p4";

    // p5: the PNG of the export and of the AI steps is reduced with a filter as wide as the reduction (fine patterns came out with jagged edges and moiré)
    private const string PngVersion = "p5";

    public static async Task<NormalizedAsset> NormalizeAsync(string source, int maxSide, string cacheDir, CancellationToken cancellationToken = default, bool jpeg = false)
    {
        // jpeg = small lossy proxy for the editor (previews and thumbnails); the export always uses the PNG.
        source = await DevelopIfRawAsync(source, cancellationToken).ConfigureAwait(false);
        var dir = System.IO.Path.Combine(cacheDir, jpeg ? "photos-jpg" : "photos");
        Directory.CreateDirectory(dir);
        var key = CacheKey(source, jpeg ? $"{CacheVersion}|{maxSide}|jpg" : $"{PngVersion}|{maxSide}");
        var output = System.IO.Path.Combine(dir, key + (jpeg ? ".jpg" : ".png"));
        if (File.Exists(output))
        {
            // used now: the cache bound keeps it longest
            CacheFile.Touch(output);
            return jpeg ? ReadJpegSize(output) : ReadPngSize(output);
        }

        // One writer per cache entry: the same photo in two scenes (or as a scene and a diptych companion) is normalised in parallel by the export.
        return await CacheFile.SingleFlightAsync(output, async ct =>
        {
            if (File.Exists(output))
            {
                return jpeg ? ReadJpegSize(output) : ReadPngSize(output);
            }

            return await WriteAsync(source, maxSide, output, jpeg, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<NormalizedAsset> WriteAsync(string source, int maxSide, string output, bool jpeg, CancellationToken cancellationToken)
    {
        // HEIC / HEIF / AVIF: libheif decodes the file once into a full-size upright JPEG shared by every request; from there it is an ordinary photo
        var decodeFrom = source;
        if (HeifDecoder.IsHeif(source))
        {
            decodeFrom = await HeifDecoder.GetProxyAsync(source, cancellationToken).ConfigureAwait(false);
        }

        if (!jpeg && SkiaPhotoResizer.CanHandle(decodeFrom) && TryReduce(decodeFrom, maxSide, output, cancellationToken))
        {
            return ReadPngSize(output);
        }

        // ordinary photos: decode (shrinking while decoding), orient and resize in-process, no ffmpeg process
        if (SkiaPhotoResizer.CanHandle(decodeFrom) && SkiaPhotoResizer.TryWrite(decodeFrom, new[] { (maxSide, output) }, jpeg))
        {
            return jpeg ? ReadJpegSize(output) : ReadPngSize(output);
        }

        var input = decodeFrom;
        var orientation = HeifDecoder.IsHeif(source) ? 1 : ReadOrientation(source);

        // Drop frame side data (EXIF/displaymatrix): the pixels are rotated here, and a leftover orientation tag would be applied twice by readers.
        var filters = new List<string> { "sidedata=mode=delete" };
        var rotate = OrientationFilter(orientation);
        if (rotate is not null)
        {
            filters.Add(rotate);
        }

        filters.Add($"scale=w='if(gt(iw,ih),min({maxSide},iw),-2)':h='if(gt(iw,ih),-2,min({maxSide},ih))':flags=lanczos");
        filters.Add(jpeg ? "format=yuvj420p" : "format=rgb24");

        var partial = CacheFile.TempPath(output);
        try
        {
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                jpeg
                    ? new[] { "-v", "error", "-y", "-noautorotate", "-i", input, "-frames:v", "1", "-vf", string.Join(',', filters), "-q:v", "4", partial }
                    : new[] { "-v", "error", "-y", "-noautorotate", "-i", input, "-frames:v", "1", "-vf", string.Join(',', filters), "-compression_level", "1", partial },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            CacheFile.Commit(partial, output);
        }
        finally
        {
            CacheFile.DeleteQuietly(partial);
        }

        return jpeg ? ReadJpegSize(output) : ReadPngSize(output);
    }

    /// <summary>The whole photo reduced to <paramref name="maxSide"/>, read a few rows at a time. False when Skia cannot read it (the caller goes on to ffmpeg).</summary>
    private static bool TryReduce(string source, int maxSide, string output, CancellationToken ct)
    {
        try
        {
            var (w, h) = Full.PhotoStream.UprightSize(source);
            var k = Math.Min(1.0, (double)maxSide / Math.Max(w, h));
            var pixels = Full.PhotoStream.Read(source, new Full.PixelRect(0, 0, w, h), (int)Math.Round(w * k), (int)Math.Round(h * k), null, ct);
            Full.PhotoStream.SavePng(pixels, output);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// The editor's proxy and thumbnail of a photo in one go: the photo is decoded once for both sizes (the thumbnail would otherwise decode the
    /// whole file a second time). Both are cached like <see cref="NormalizeAsync"/> does.
    /// </summary>
    public static async Task<(NormalizedAsset Proxy, NormalizedAsset Thumbnail)> NormalizeProxyAndThumbnailAsync(string source, int proxySide, int thumbSide, string cacheDir, CancellationToken cancellationToken = default)
    {
        source = await DevelopIfRawAsync(source, cancellationToken).ConfigureAwait(false);
        var dir = System.IO.Path.Combine(cacheDir, "photos-jpg");
        Directory.CreateDirectory(dir);
        var proxyOut = System.IO.Path.Combine(dir, CacheKey(source, $"{CacheVersion}|{proxySide}|jpg") + ".jpg");
        var thumbOut = System.IO.Path.Combine(dir, CacheKey(source, $"{CacheVersion}|{thumbSide}|jpg") + ".jpg");
        var decodeFrom = HeifDecoder.IsHeif(source) && !(File.Exists(proxyOut) && File.Exists(thumbOut))
            ? await HeifDecoder.GetProxyAsync(source, cancellationToken).ConfigureAwait(false)
            : source;
        if (!(File.Exists(proxyOut) && File.Exists(thumbOut)) && SkiaPhotoResizer.CanHandle(decodeFrom))
        {
            var missing = new List<(int, string)>();
            if (!File.Exists(proxyOut))
            {
                missing.Add((proxySide, proxyOut));
            }

            if (!File.Exists(thumbOut))
            {
                missing.Add((thumbSide, thumbOut));
            }

            if (SkiaPhotoResizer.TryWrite(decodeFrom, missing, jpeg: true))
            {
                return (ReadJpegSize(proxyOut), ReadJpegSize(thumbOut));
            }
        }

        var proxy = await NormalizeAsync(source, proxySide, cacheDir, cancellationToken, jpeg: true).ConfigureAwait(false);
        var thumb = await NormalizeAsync(source, thumbSide, cacheDir, cancellationToken, jpeg: true).ConfigureAwait(false);
        return (proxy, thumb);
    }

    /// <summary>A camera RAW file is developed to a JPEG first (cached); every other file is returned as it is.</summary>
    private static Task<string> DevelopIfRawAsync(string source, CancellationToken cancellationToken)
    {
        return RawDeveloper.IsRaw(source) ? Task.Run(() => RawDeveloper.Develop(source), cancellationToken) : Task.FromResult(source);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Stamp, NormalizedAsset Asset)> JpegSizes = new(StringComparer.Ordinal);

    /// <summary>
    /// Width and height from the first start-of-frame marker of a JPEG. Remembered by size and date: the preview of a film asks for two pictures of
    /// every photo after each edit, and opening hundreds of files is most of what it takes.
    /// </summary>
    public static NormalizedAsset ReadJpegSize(string path)
    {
        var info = new FileInfo(path);
        var stamp = info.Exists ? $"{info.Length}|{info.LastWriteTimeUtc.Ticks}" : string.Empty;
        if (stamp.Length > 0 && JpegSizes.TryGetValue(path, out var known) && known.Stamp == stamp)
        {
            return known.Asset;
        }

        var asset = ReadJpegHeader(path);
        JpegSizes[path] = (stamp, asset);
        return asset;
    }

    private static NormalizedAsset ReadJpegHeader(string path)
    {
        using var stream = File.OpenRead(path);
        var b = new byte[4];
        stream.ReadExactly(b, 0, 2);
        while (stream.Read(b, 0, 1) == 1)
        {
            if (b[0] != 0xFF)
            {
                continue;
            }

            int marker;
            do
            {
                marker = stream.ReadByte();
            }
            while (marker == 0xFF);
            if (marker < 0)
            {
                break;
            }

            if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            stream.ReadExactly(b, 0, 2);
            var length = (b[0] << 8) | b[1];
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                var data = new byte[5];
                stream.ReadExactly(data, 0, 5);
                return new NormalizedAsset(path, (data[3] << 8) | data[4], (data[1] << 8) | data[2]);
            }

            stream.Seek(length - 2, SeekOrigin.Current);
        }

        throw new InvalidDataException($"Not a JPEG with a frame header: {path}");
    }

    public static int ReadOrientation(string path)
    {
        try
        {
            var ifd0 = ImageMetadataReader.ReadMetadata(path).OfType<ExifIfd0Directory>().FirstOrDefault();
            if (ifd0 is not null && ifd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o))
            {
                return o;
            }
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException)
        {
        }

        return 1;
    }

    /// <summary>ffmpeg filter that makes an image with the given EXIF orientation upright (null when already upright).</summary>
    public static string? OrientationFilter(int orientation)
    {
        return orientation switch
        {
            2 => "hflip",
            3 => "hflip,vflip",
            4 => "vflip",
            5 => "transpose=0",
            6 => "transpose=1",
            7 => "transpose=3",
            8 => "transpose=2",
            _ => null,
        };
    }

    internal static string CacheKey(string path, string extra)
    {
        var info = new FileInfo(path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{extra}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
    }

    /// <summary>Whether a tool is there, found like ffmpeg (<c>MUNINN_&lt;NAME&gt;</c>, <c>MUNINN_BIN</c>, the tools folder, <c>PATH</c>; <c>.exe</c> on Windows).</summary>
    internal static bool HasTool(string name)
    {
        return Muninn.Core.Platforms.ToolLocator.Find(name) is not null;
    }

    public static NormalizedAsset ReadPngSize(string path)
    {
        using var stream = File.OpenRead(path);
        var header = new byte[24];
        stream.ReadExactly(header, 0, 24);
        var width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
        var height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
        return new NormalizedAsset(path, width, height);
    }
}
