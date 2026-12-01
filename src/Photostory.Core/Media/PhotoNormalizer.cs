using System.Security.Cryptography;
using System.Text;
using MetadataExtractor;
using Directory = System.IO.Directory;
using MetadataExtractor.Formats.Exif;
using Photostory.Core.Processing;

namespace Photostory.Core.Media;

public sealed record NormalizedAsset(string Path, int Width, int Height);

/// <summary>Photos -> upright PNG (EXIF orientation applied, HEIC decoded, size capped), cached on disk.</summary>
public static class PhotoNormalizer
{
    private const string CacheVersion = "p3";

    public static async Task<NormalizedAsset> NormalizeAsync(string source, int maxSide, string cacheDir, CancellationToken cancellationToken = default)
    {
        var dir = System.IO.Path.Combine(cacheDir, "photos");
        Directory.CreateDirectory(dir);
        var key = CacheKey(source, $"{CacheVersion}|{maxSide}");
        var output = System.IO.Path.Combine(dir, key + ".png");
        if (File.Exists(output))
        {
            return ReadPngSize(output);
        }

        var ext = System.IO.Path.GetExtension(source).ToLowerInvariant();
        var input = source;
        var temp = System.IO.Path.Combine(dir, key + ".heif.png");
        var orientation = 1;
        if (ext is ".heic" or ".heif")
        {
            // libheif applies the HEIF rotation/mirror transforms itself.
            var ok = false;
            if (HasTool("heif-convert"))
            {
                var r = await ProcessRunner.RunAsync("heif-convert", new[] { source, temp }, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (r.ExitCode == 0)
                {
                    // Files with several images (e.g. spatial photos) are written as name-1.png, name-2.png: the first is the primary image.
                    var numbered = System.IO.Path.ChangeExtension(temp, null) + "-1.png";
                    var produced = File.Exists(temp) ? temp : File.Exists(numbered) ? numbered : null;
                    if (produced is not null)
                    {
                        input = produced;
                        ok = true;
                    }
                }
            }

            if (!ok)
            {
                throw new InvalidOperationException($"Cannot decode {source}: heif-convert is missing or failed (install libheif tools).");
            }
        }
        else
        {
            orientation = ReadOrientation(source);
        }

        // Drop frame side data (EXIF/displaymatrix): the pixels are rotated here, and a leftover orientation tag would be applied twice by readers.
        var filters = new List<string> { "sidedata=mode=delete" };
        var rotate = OrientationFilter(orientation);
        if (rotate is not null)
        {
            filters.Add(rotate);
        }

        filters.Add($"scale=w='if(gt(iw,ih),min({maxSide},iw),-2)':h='if(gt(iw,ih),-2,min({maxSide},ih))':flags=lanczos");
        filters.Add("format=rgb24");

        var partial = output + ".part.png";
        await ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[] { "-v", "error", "-y", "-noautorotate", "-i", input, "-frames:v", "1", "-vf", string.Join(',', filters), "-compression_level", "1", partial },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        File.Move(partial, output, overwrite: true);
        foreach (var leftover in Directory.GetFiles(dir, key + ".heif*.png"))
        {
            File.Delete(leftover);
        }

        return ReadPngSize(output);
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

    internal static bool HasTool(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(System.IO.Path.PathSeparator).Any(p => File.Exists(System.IO.Path.Combine(p, name)));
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
