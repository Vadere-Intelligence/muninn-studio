using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using Muninn.Core.Localization;

namespace Muninn.Core.Media;

/// <summary>
/// Camera RAW files (CR2, NEF, ARW, DNG, ORF, RW2 ...) turned into an ordinary upright JPEG, cached on disk, so the rest of Muninn only ever sees
/// a normal photo. The project keeps pointing at the RAW file: the capture date, GPS and camera data are read from the RAW itself
/// (MetadataExtractor), the pixels come from the developed copy. Default development: camera white balance, automatic brightness, highlights
/// blended back, sRGB, full resolution. Uses LibRaw's <c>dcraw_emu</c>; <c>rawtherapee-cli</c> and <c>darktable-cli</c> are tried when LibRaw is missing.
/// </summary>
public static class RawDeveloper
{
    private const string CacheVersion = "r1";

    public static readonly string[] Extensions =
    {
        ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".sr2", ".srf", ".dng", ".orf", ".rw2", ".raf", ".pef", ".srw", ".3fr", ".erf", ".kdc", ".mrw", ".raw", ".x3f",
    };

    private static readonly ConcurrentDictionary<string, object> Locks = new(StringComparer.Ordinal);

    /// <summary>Where the developed JPEGs live (the server points it at its cache folder).</summary>
    public static string CacheDirectory { get; set; } = System.IO.Path.Combine(Muninn.Core.Platforms.PlatformPaths.CacheRoot(), "raw");

    public static bool IsRaw(string path)
    {
        return Extensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
    }

    /// <summary>Name of the program that would develop RAW files here, or null when none is installed.</summary>
    public static string? Tool()
    {
        foreach (var tool in new[] { "dcraw_emu", "rawtherapee-cli", "darktable-cli" })
        {
            if (PhotoNormalizer.HasTool(tool))
            {
                return tool;
            }
        }

        return null;
    }

    /// <summary>The path to read pixels from: the developed JPEG for a RAW file, the file itself for anything else.</summary>
    public static string Resolve(string path)
    {
        return IsRaw(path) ? Develop(path) : path;
    }

    /// <summary>Develops the RAW (once: the result is cached by file, size and date) and returns the JPEG.</summary>
    public static string Develop(string source)
    {
        var info = new FileInfo(source);
        if (!info.Exists)
        {
            throw new FileNotFoundException("RAW file not found.", source);
        }

        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{CacheVersion}|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"))).ToLowerInvariant()[..20];
        Directory.CreateDirectory(CacheDirectory);
        var output = System.IO.Path.Combine(CacheDirectory, key + ".jpg");
        if (File.Exists(output))
        {
            return output;
        }

        lock (Locks.GetOrAdd(key, _ => new object()))
        {
            if (File.Exists(output))
            {
                return output;
            }

            var tool = Tool() ?? throw new InvalidOperationException(Loc.T("core.raw.noTool", ("name", info.Name)));
            var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
            var ok = tool switch
            {
                "dcraw_emu" => DevelopWithLibRaw(source, partial),
                "rawtherapee-cli" => Run("rawtherapee-cli", new[] { "-o", partial, "-q", "-j95", "-c", source }) && File.Exists(partial),
                _ => Run("darktable-cli", new[] { source, partial, "--core", "--conf", "plugins/imageio/format/jpeg/quality=95" }) && File.Exists(partial),
            };
            if (!ok)
            {
                TryDelete(partial);
                throw new InvalidDataException(Loc.T("core.raw.failed", ("name", info.Name)));
            }

            Muninn.Core.Processing.CacheFile.Commit(partial, output);
            return output;
        }
    }

    /// <summary>Width and height of the picture (upright): the developed copy for a RAW file, the file itself for anything else.</summary>
    public static (int Width, int Height) Size(string source)
    {
        using var codec = SKCodec.Create(Resolve(source));
        return codec is null ? (0, 0) : (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>The longest a RAW developer may take for one photo; past that it is stopped and the photo reported as not developed.</summary>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(3);

    internal static bool DevelopWithLibRaw(string source, string outputJpeg, string? developer = null)
    {
        // -w camera white balance, -H 2 blend the clipped highlights, -q 3 AHD demosaic, -o 1 sRGB, -Z - the picture (PPM) on stdout:
        // P6 for colour, P5 for a monochrome sensor. Without -W the picture is brightened automatically; without -t the camera orientation is applied.
        var psi = new ProcessStartInfo(developer ?? Muninn.Core.Platforms.ToolLocator.Resolve("dcraw_emu")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-w", "-H", "2", "-q", "3", "-o", "1", "-Z", "-", source })
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(psi);
        if (process is null)
        {
            return false;
        }

        var errors = process.StandardError.ReadToEndAsync();
        using var stdout = process.StandardOutput.BaseStream;
        // A developer that stalls never holds the probe (and the lock of this photo) for good: the timer kills it, which ends the read below.
        using var watchdog = new Timer(_ => Kill(process), null, Timeout, System.Threading.Timeout.InfiniteTimeSpan);
        bool ok;
        try
        {
            ok = WritePpmAsJpeg(stdout, outputJpeg);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            // cut short (EndOfStreamException) or unreadable: reported below as "could not develop"
            ok = false;
        }

        if (!ok)
        {
            // An output we do not read is never drained: stop the developer before waiting, or it blocks on a full pipe.
            Kill(process);
        }

        if (!process.WaitForExit((int)Timeout.TotalMilliseconds))
        {
            Kill(process);
            process.WaitForExit(5000);
            return false;
        }

        _ = errors.Wait(5000) ? errors.Result : null;
        return ok && process.ExitCode == 0;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // already gone
        }
    }

    /// <summary>Writes a binary PPM (P6, colour) or PGM (P5, grey: monochrome sensors) from <paramref name="ppm"/> as a JPEG; false for anything else.</summary>
    internal static bool WritePpmAsJpeg(Stream ppm, string outputJpeg)
    {
        var magic = ReadToken(ppm);
        if (magic is not ("P6" or "P5"))
        {
            return false;
        }

        var channels = magic == "P6" ? 3 : 1;
        if (!int.TryParse(ReadToken(ppm), out var width) || !int.TryParse(ReadToken(ppm), out var height) || !int.TryParse(ReadToken(ppm), out var max) || width <= 0 || height <= 0 || max is not (255 or 65535))
        {
            return false;
        }

        var bytesPerSample = max > 255 ? 2 : 1;
        var row = new byte[width * channels * bytesPerSample];
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            ppm.ReadExactly(row);
            var o = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                if (channels == 1)
                {
                    // grey: the high byte of a 16 bit sample (big endian in a PGM)
                    var v = row[x * bytesPerSample];
                    pixels[o] = v;
                    pixels[o + 1] = v;
                    pixels[o + 2] = v;
                }
                else if (bytesPerSample == 1)
                {
                    pixels[o] = row[x * 3];
                    pixels[o + 1] = row[(x * 3) + 1];
                    pixels[o + 2] = row[(x * 3) + 2];
                }
                else
                {
                    // 16 bit samples are big endian in a PPM
                    pixels[o] = row[x * 6];
                    pixels[o + 1] = row[(x * 6) + 2];
                    pixels[o + 2] = row[(x * 6) + 4];
                }

                pixels[o + 3] = 255;
                o += 4;
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 94);
        using var file = File.Create(outputJpeg);
        data.SaveTo(file);
        return true;
    }

    private static string ReadToken(Stream s)
    {
        var sb = new StringBuilder();
        int b;
        while ((b = s.ReadByte()) >= 0)
        {
            var c = (char)b;
            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                {
                    break;
                }

                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static bool Run(string tool, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(Muninn.Core.Platforms.ToolLocator.Resolve(tool)) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(psi);
        if (process is null)
        {
            return false;
        }

        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int)Timeout.TotalMilliseconds))
        {
            Kill(process);
            process.WaitForExit(5000);
            return false;
        }

        return process.ExitCode == 0;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
