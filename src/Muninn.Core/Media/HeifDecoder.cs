using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Processing;

using Muninn.Core.Localization;

namespace Muninn.Core.Media;

/// <summary>
/// HEIC / HEIF / AVIF photos: the display size comes from the container header (no decoding), and the picture itself is decoded once by
/// libheif into a full-size upright JPEG that every later request (editor proxy, thumbnail, export, analysis) reuses.
/// </summary>
public static class HeifDecoder
{
    private const string CacheVersion = "h1";

    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Pending = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (int Width, int Height)> Sizes = new(StringComparer.Ordinal);

    /// <summary>Folder of the decoded proxies; shared by the editor and the analysis so a photo is decoded once. MUNINN_HEIF_CACHE overrides it.</summary>
    public static string CacheDirectory { get; set; } = DefaultCacheDirectory();

    public static bool IsHeif(string path)
    {
        return System.IO.Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif" or ".hif" or ".avif";
    }

    private static string DefaultCacheDirectory()
    {
        var env = Environment.GetEnvironmentVariable("MUNINN_HEIF_CACHE");
        if (!string.IsNullOrEmpty(env))
        {
            return env;
        }

        return Muninn.Core.Platforms.PlatformPaths.LegacyCache("heif");
    }

    /// <summary>
    /// Upright display size of a HEIF/AVIF file (rotation applied) without decoding the picture: the container's own size boxes first,
    /// then <c>heif-info</c> as a fallback.
    /// </summary>
    public static async Task<(int Width, int Height)> ReadDisplaySizeAsync(string path, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (Sizes.TryGetValue(key, out var known))
        {
            return known;
        }

        var size = await Task.Run(() => ParseDisplaySize(path), cancellationToken).ConfigureAwait(false);
        size ??= await ReadSizeWithHeifInfoAsync(path, cancellationToken).ConfigureAwait(false);
        if (size is null)
        {
            throw new InvalidDataException($"Cannot read the size of {path}.");
        }

        Sizes[key] = size.Value;
        return size.Value;
    }

    private static async Task<(int, int)?> ReadSizeWithHeifInfoAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ProcessRunner.RunAsync("heif-info", new[] { path }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                return null;
            }

            // "image: 3024x4032 (id=1), primary": the size already has the rotation applied
            foreach (var line in result.StdOut.Split('\n'))
            {
                var text = line.Trim();
                if (text.StartsWith("image:", StringComparison.Ordinal) && text.Contains("primary", StringComparison.Ordinal))
                {
                    var size = text["image:".Length..].Trim().Split(' ')[0].Split('x');
                    if (size.Length == 2 && int.TryParse(size[0], out var w) && int.TryParse(size[1], out var h) && w > 0 && h > 0)
                    {
                        return (w, h);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // heif-info is not installed
        }

        return null;
    }

    /// <summary>Reads the head of the file (the boxes that describe the picture come before the pixel data in practice).</summary>
    public static (int Width, int Height)? ParseDisplaySize(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var head = new byte[(int)Math.Min(stream.Length, 4 * 1024 * 1024)];
            var read = 0;
            while (read < head.Length)
            {
                var n = stream.Read(head, read, head.Length - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }

            return ParseDisplaySize(head.AsSpan(0, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Walks meta/pitm (primary item), meta/iprp/ipco (properties) and ipma (which properties belong to the primary item): ispe + irot.</summary>
    internal static (int Width, int Height)? ParseDisplaySize(ReadOnlySpan<byte> data)
    {
        if (!TryFindBox(data, "meta", out var meta) || meta.Length < 4)
        {
            return null;
        }

        // meta is a "full box": 4 bytes of version/flags before its children
        var children = meta[4..];
        uint primary = 0;
        if (TryFindBox(children, "pitm", out var pitm) && pitm.Length >= 6)
        {
            primary = pitm[0] == 0 ? BinaryPrimitives.ReadUInt16BigEndian(pitm[4..]) : pitm.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(pitm[4..]) : 0;
        }

        if (!TryFindBox(children, "iprp", out var iprp) || !TryFindBox(iprp, "ipco", out var ipco) || !TryFindBox(iprp, "ipma", out var ipma))
        {
            return null;
        }

        var properties = ReadBoxes(ipco);
        var associated = ReadAssociations(ipma, primary);
        if (associated is null)
        {
            return null;
        }

        int width = 0;
        int height = 0;
        var rotation = 0;
        foreach (var index in associated)
        {
            if (index < 1 || index > properties.Count)
            {
                continue;
            }

            var (type, body) = properties[index - 1];
            if (type == "ispe" && body.Length >= 12)
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(4));
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(8));
            }
            else if (type == "irot" && body.Length >= 1)
            {
                rotation = body[0] & 3;
            }

            // imir (mirror) never changes the size
        }

        if (width <= 0 || height <= 0)
        {
            return null;
        }

        return rotation % 2 == 1 ? (height, width) : (width, height);
    }

    /// <summary>Property indices (1-based) the item with the given id (0 = the first item) is associated with.</summary>
    private static List<int>? ReadAssociations(ReadOnlySpan<byte> ipma, uint itemId)
    {
        if (ipma.Length < 8)
        {
            return null;
        }

        var version = ipma[0];
        var large = (ipma[3] & 1) != 0;
        var entries = BinaryPrimitives.ReadUInt32BigEndian(ipma[4..]);
        var pos = 8;
        for (uint i = 0; i < entries; i++)
        {
            uint id;
            if (version < 1)
            {
                if (pos + 3 > ipma.Length)
                {
                    return null;
                }

                id = BinaryPrimitives.ReadUInt16BigEndian(ipma[pos..]);
                pos += 2;
            }
            else
            {
                if (pos + 5 > ipma.Length)
                {
                    return null;
                }

                id = BinaryPrimitives.ReadUInt32BigEndian(ipma[pos..]);
                pos += 4;
            }

            var count = ipma[pos++];
            var list = new List<int>();
            for (var k = 0; k < count; k++)
            {
                if (large)
                {
                    if (pos + 2 > ipma.Length)
                    {
                        return null;
                    }

                    list.Add(BinaryPrimitives.ReadUInt16BigEndian(ipma[pos..]) & 0x7FFF);
                    pos += 2;
                }
                else
                {
                    if (pos + 1 > ipma.Length)
                    {
                        return null;
                    }

                    list.Add(ipma[pos++] & 0x7F);
                }
            }

            if (itemId == 0 || id == itemId)
            {
                return list;
            }
        }

        return null;
    }

    private static bool TryFindBox(ReadOnlySpan<byte> data, string type, out ReadOnlySpan<byte> body)
    {
        var pos = 0;
        while (TryReadBox(data, ref pos, out var boxType, out var start, out var length))
        {
            if (boxType == type)
            {
                body = data.Slice(start, length);
                return true;
            }
        }

        body = default;
        return false;
    }

    private static List<(string Type, byte[] Body)> ReadBoxes(ReadOnlySpan<byte> data)
    {
        var list = new List<(string, byte[])>();
        var pos = 0;
        while (TryReadBox(data, ref pos, out var type, out var start, out var length))
        {
            list.Add((type, data.Slice(start, length).ToArray()));
        }

        return list;
    }

    private static bool TryReadBox(ReadOnlySpan<byte> data, ref int pos, out string type, out int bodyStart, out int bodyLength)
    {
        type = string.Empty;
        bodyStart = 0;
        bodyLength = 0;
        if (pos + 8 > data.Length)
        {
            return false;
        }

        long size = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
        type = Encoding.Latin1.GetString(data.Slice(pos + 4, 4));
        var header = 8;
        if (size == 1)
        {
            if (pos + 16 > data.Length)
            {
                return false;
            }

            size = (long)BinaryPrimitives.ReadUInt64BigEndian(data[(pos + 8)..]);
            header = 16;
        }
        else if (size == 0)
        {
            size = data.Length - pos;
        }

        if (size < header)
        {
            return false;
        }

        // a box cut by the end of the buffer (mdat of a big file) is clipped: its children are not needed
        var end = (int)Math.Min(data.Length, pos + size);
        bodyStart = pos + header;
        bodyLength = end - pos - header;
        pos = end;
        return true;
    }

    /// <summary>
    /// Full-size upright JPEG of a HEIF/AVIF photo, decoded once (libheif applies the rotation and mirror itself and the EXIF orientation of the
    /// output is reset). Concurrent requests for the same file share one conversion; the result is cached on disk by file, size and date.
    /// </summary>
    public static Task<string> GetProxyAsync(string source, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(source);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{CacheVersion}"))).ToLowerInvariant()[..20];
        var output = System.IO.Path.Combine(CacheDirectory, key + ".jpg");
        if (File.Exists(output))
        {
            return Task.FromResult(output);
        }

        // the shared task is not tied to one caller's token: another caller may still need the result
        var lazy = Pending.GetOrAdd(key, _ => new Lazy<Task<string>>(() => ConvertAsync(source, output, key)));
        return lazy.Value.WaitAsync(cancellationToken);
    }

    /// <summary>Synchronous variant for callers that are not async (the analysis image loader); null when the file cannot be decoded.</summary>
    public static string? TryGetProxy(string source)
    {
        try
        {
            return GetProxyAsync(source).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static async Task<string> ConvertAsync(string source, string output, string key)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            // unique per writer: two decodes of the same photo at once must not share their temporary file
            var temp = System.IO.Path.Combine(CacheDirectory, $"{key}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp.jpg");
            string? produced = null;
            try
            {
                var r = await ProcessRunner.RunAsync("heif-convert", new[] { "-q", "92", source, temp }).ConfigureAwait(false);
                // Files with several images (e.g. spatial photos) are written as name-1.jpg, name-2.jpg: the first is the primary image.
                var numbered = System.IO.Path.ChangeExtension(temp, null) + "-1.jpg";
                produced = r.ExitCode != 0 ? null : File.Exists(temp) ? temp : File.Exists(numbered) ? numbered : null;
            }
            catch (FileNotFoundException)
            {
                // libheif's tools are not installed (they are not bundled on Windows and macOS)
            }

            if (produced is null)
            {
                // ffmpeg (bundled) decodes HEIF and AVIF too, tile grids and rotation included
                var f = await ProcessRunner.RunAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", source, "-frames:v", "1", "-q:v", "2", temp }).ConfigureAwait(false);
                produced = f.ExitCode == 0 && File.Exists(temp) ? temp : null;
            }

            if (produced is null)
            {
                throw new InvalidOperationException(Loc.T("core.heif.failed", ("name", System.IO.Path.GetFileName(source))));
            }

            CacheFile.Commit(produced, output);
            foreach (var leftover in Directory.GetFiles(CacheDirectory, key + ".tmp*.jpg"))
            {
                File.Delete(leftover);
            }

            return output;
        }
        finally
        {
            Pending.TryRemove(key, out _);
        }
    }
}
