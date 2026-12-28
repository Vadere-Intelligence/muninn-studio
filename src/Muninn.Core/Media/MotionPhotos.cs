using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>
/// Samsung and Google motion photos: a JPEG (or HEIC) with an MP4 appended after the picture. Finding it never throws and never trusts the file:
/// the offset comes from the XMP container, the MicroVideo offset or the Samsung SEFT trailer, and it only counts when an MP4 <c>ftyp</c> box really sits there.
/// A file that fails any step is a plain photo.
/// </summary>
public static partial class MotionPhotos
{
    /// <summary>Bytes read from the start of the file to find the XMP packet.</summary>
    internal const int HeadBytes = 256 * 1024;

    /// <summary>Shortest and longest MP4 taken as the moving part (a few kilobytes cannot be a clip; a photo is never a film).</summary>
    internal const long MinVideoBytes = 2048;

    /// <summary>The XMP packet is never read past this size (a real one is a few kilobytes).</summary>
    internal const int MaxXmpBytes = 1024 * 1024;

    private const string SamsungMarker = "MotionPhoto_Data";

    /// <summary>The XMP of a Samsung HEIC is searched through the whole file up to this size.</summary>
    private const long MaxWholeFileBytes = 64L * 1024 * 1024;

    /// <summary>What the embedded video of a file looks like before it is probed: where it starts, how long it is and the second of the still frame.</summary>
    public sealed record Found(string Kind, long Offset, long Length, double KeyTime);

    /// <summary>The embedded MP4 of a Samsung or Google motion photo, or null for a plain photo or a damaged file.</summary>
    public static Found? Detect(string path)
    {
        try
        {
            var info = RealFile.Info(path);
            if (!info.Exists || info.Length < MinVideoBytes + 64)
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Detect(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary><see cref="Detect(string)"/> over any seekable stream (the tests build their samples in memory).</summary>
    public static Found? Detect(Stream stream)
    {
        try
        {
            var length = stream.Length;
            if (length < MinVideoBytes + 64)
            {
                return null;
            }

            var head = new byte[Math.Min(length, HeadBytes)];
            stream.Seek(0, SeekOrigin.Begin);
            stream.ReadExactly(head, 0, head.Length);
            if (!LooksLikeImage(head))
            {
                return null;
            }

            // Samsung ends its files with the SEF trailer; that, and not the wording of the XMP, tells a Samsung file from a Google one
            var samsung = HasSefTrailer(stream, length);
            var xmp = ReadXmp(head);
            var isJpeg = head[0] == 0xFF && head[1] == 0xD8;
            if (xmp is null && samsung && !isJpeg && length > head.Length && length <= MaxWholeFileBytes)
            {
                // a HEIC keeps its XMP after the picture data: Samsung's HEIC files are looked through whole (a JPEG keeps it in the first segments, so a plain
                // Samsung JPEG is never read through twice)
                var whole = new byte[length];
                stream.Seek(0, SeekOrigin.Begin);
                stream.ReadExactly(whole, 0, whole.Length);
                xmp = ReadXmp(whole);
            }

            if (xmp is not null)
            {
                var fromXmp = FromXmp(stream, length, xmp, samsung);
                if (fromXmp is not null)
                {
                    return fromXmp;
                }
            }

            return FromSamsungTrailer(stream, length, xmp is null ? -1 : KeyTimeOf(xmp));
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ArgumentException or OverflowException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// The cheap test of the library: a JPEG or HEIC with a clip appended, or a <c>.MOV</c> of the same name next to it (a Live Photo). Reads a few hundred
    /// kilobytes at most and never throws.
    /// </summary>
    public static bool LooksLikeMotionPhoto(string path)
    {
        if (System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".heic" or ".heif"))
        {
            return false;
        }

        return Detect(path) is not null || LivePhotos.FindSibling(path) is not null;
    }

    /// <summary>JPEG (<c>FF D8</c>) or an ISO base media image (HEIC / HEIF / AVIF: <c>ftyp</c> at 4).</summary>
    private static bool LooksLikeImage(byte[] head)
    {
        if (head.Length < 12)
        {
            return false;
        }

        if (head[0] == 0xFF && head[1] == 0xD8)
        {
            return true;
        }

        return head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p';
    }

    // ---- XMP ----

    /// <summary>The XMP packet text, or null. Searched as bytes: it is plain UTF-8 inside an APP1 segment (JPEG) or an item (HEIC).</summary>
    internal static string? ReadXmp(byte[] head)
    {
        var start = IndexOf(head, "<x:xmpmeta", 0);
        if (start < 0)
        {
            return null;
        }

        var end = IndexOf(head, "</x:xmpmeta>", start);
        var stop = end < 0 ? Math.Min(head.Length, start + 65536) : end + "</x:xmpmeta>".Length;
        stop = Math.Min(stop, start + MaxXmpBytes);
        return Encoding.UTF8.GetString(head, start, stop - start);
    }

    private static bool HasSefTrailer(Stream stream, long length)
    {
        var tail = new byte[4];
        stream.Seek(length - 4, SeekOrigin.Begin);
        stream.ReadExactly(tail, 0, 4);
        return tail[0] == (byte)'S' && tail[1] == (byte)'E' && tail[2] == (byte)'F' && tail[3] == (byte)'T';
    }

    private static Found? FromXmp(Stream stream, long length, string xmp, bool samsung)
    {
        var keyTime = KeyTimeOf(xmp);

        // Google MicroVideo (MVIMG_*.jpg): the video starts MicroVideoOffset bytes before the end of the file.
        var micro = AttributeOf(xmp, "GCamera:MicroVideo");
        var microOffset = AttributeOf(xmp, "GCamera:MicroVideoOffset");
        if (micro == "1" && long.TryParse(microOffset, NumberStyles.Integer, CultureInfo.InvariantCulture, out var back) && back > 0 && back < length)
        {
            var found = Validate(stream, length, samsung ? MotionKinds.Samsung : MotionKinds.Google, length - back, keyTime);
            if (found is not null)
            {
                return found;
            }
        }

        // Motion Photo format 1.0 (Pixel, newer Samsung): Container:Directory lists the items in file order; the video is the last one.
        var flagged = AttributeOf(xmp, "GCamera:MotionPhoto") == "1" || AttributeOf(xmp, "Camera:MotionPhoto") == "1" || xmp.Contains("Item:Semantic=\"MotionPhoto\"", StringComparison.Ordinal);
        if (flagged)
        {
            var lengths = new List<(string Semantic, string Mime, long Length)>();
            foreach (var tag in ContainerItems(xmp))
            {
                var semantic = AttributeOf(tag, "Item:Semantic") ?? string.Empty;
                var mime = AttributeOf(tag, "Item:Mime") ?? string.Empty;
                _ = long.TryParse(AttributeOf(tag, "Item:Length"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemLength);
                lengths.Add((semantic, mime, itemLength));
            }

            var video = lengths.LastOrDefault(i => i.Semantic == "MotionPhoto" || i.Mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase));
            if (video.Length > 0 && video.Length < length)
            {
                var found = Validate(stream, length, samsung ? MotionKinds.Samsung : MotionKinds.Google, length - video.Length, keyTime);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    /// <summary>The second of the clip that is the still frame: <c>MotionPhotoPresentationTimestampUs</c> (or the MicroVideo one), -1 when absent or not a time.</summary>
    internal static double KeyTimeOf(string xmp)
    {
        foreach (var name in new[] { "GCamera:MotionPhotoPresentationTimestampUs", "Camera:MotionPhotoPresentationTimestampUs", "GCamera:MicroVideoPresentationTimestampUs" })
        {
            if (long.TryParse(AttributeOf(xmp, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
            {
                return us / 1_000_000d;
            }
        }

        return -1;
    }

    /// <summary>
    /// Value of <c>name="value"</c> (or the element <c>&lt;name&gt;value&lt;/name&gt;</c>) in a piece of XMP, null when it is not there.
    /// A plain scan, linear in the size of the text: the XMP comes from a file nobody vouches for, so no backtracking pattern runs over it.
    /// </summary>
    internal static string? AttributeOf(string xml, string name)
    {
        var from = 0;
        while (from < xml.Length)
        {
            var at = xml.IndexOf(name, from, StringComparison.Ordinal);
            if (at < 0)
            {
                break;
            }

            from = at + name.Length;
            var i = SkipBlanks(xml, from);
            if (i >= xml.Length || xml[i] != '=')
            {
                continue;
            }

            i = SkipBlanks(xml, i + 1);
            if (i >= xml.Length || (xml[i] != '"' && xml[i] != '\''))
            {
                continue;
            }

            var close = xml.AsSpan(i + 1).IndexOfAny('"', '\'');
            if (close >= 0)
            {
                return xml.Substring(i + 1, close).Trim();
            }
        }

        var open = "<" + name + ">";
        var closing = "</" + name + ">";
        from = 0;
        while (from < xml.Length)
        {
            var at = xml.IndexOf(open, from, StringComparison.Ordinal);
            if (at < 0)
            {
                break;
            }

            var start = at + open.Length;
            from = start;
            var lt = xml.IndexOf('<', start);
            if (lt >= 0 && string.CompareOrdinal(xml, lt, closing, 0, closing.Length) == 0)
            {
                return xml.Substring(start, lt - start).Trim();
            }
        }

        return null;
    }

    private static int SkipBlanks(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from]))
        {
            from++;
        }

        return from;
    }

    /// <summary>The <c>&lt;Container:Item ...&gt;</c> tags of the XMP, found with a scan that never goes back.</summary>
    private static List<string> ContainerItems(string xmp)
    {
        const string Tag = "<Container:Item";
        var items = new List<string>();
        var from = 0;
        while (from < xmp.Length)
        {
            var at = xmp.IndexOf(Tag, from, StringComparison.Ordinal);
            if (at < 0)
            {
                break;
            }

            var after = at + Tag.Length;
            from = after;
            if (after < xmp.Length && (char.IsLetterOrDigit(xmp[after]) || xmp[after] == '_'))
            {
                // <Container:Items>, not an item
                continue;
            }

            var end = xmp.IndexOf('>', after);
            if (end < 0)
            {
                break;
            }

            items.Add(xmp.Substring(at, end - at + 1));
            from = end + 1;
        }

        return items;
    }

    // ---- Samsung trailer ----

    /// <summary>
    /// The Samsung trailer: the file ends with the SEF directory (<c>SEFH</c> header, entries) followed by its length and <c>SEFT</c>. The entry named
    /// <c>MotionPhoto_Data</c> holds the MP4. Without a usable directory, the marker text itself is looked for in the tail of the file.
    /// </summary>
    private static Found? FromSamsungTrailer(Stream stream, long length, double keyTime)
    {
        var tail = new byte[8];
        stream.Seek(length - 8, SeekOrigin.Begin);
        stream.ReadExactly(tail, 0, 8);
        var hasSeft = tail[4] == (byte)'S' && tail[5] == (byte)'E' && tail[6] == (byte)'F' && tail[7] == (byte)'T';
        if (!hasSeft)
        {
            return null;
        }

        var directoryLength = BitConverter.ToUInt32(tail, 0);
        var sefhStart = length - 8 - directoryLength;
        if (directoryLength >= 12 && sefhStart > 0)
        {
            var found = FromSefDirectory(stream, length, sefhStart, keyTime, out var parsed);
            if (found is not null)
            {
                return found;
            }

            if (parsed)
            {
                // the directory is there and has no motion entry: the marker text is not searched for through megabytes of picture
                return null;
            }
        }

        return FromMarker(stream, length, keyTime);
    }

    private static Found? FromSefDirectory(Stream stream, long length, long sefhStart, double keyTime, out bool parsed)
    {
        parsed = false;
        var header = new byte[12];
        stream.Seek(sefhStart, SeekOrigin.Begin);
        stream.ReadExactly(header, 0, 12);
        if (header[0] != (byte)'S' || header[1] != (byte)'E' || header[2] != (byte)'F' || header[3] != (byte)'H')
        {
            return null;
        }

        var count = BitConverter.ToUInt32(header, 8);
        if (count == 0 || count > 64)
        {
            return null;
        }

        parsed = true;
        for (var i = 0; i < count; i++)
        {
            var entry = new byte[12];
            stream.Seek(sefhStart + 12 + (i * 12L), SeekOrigin.Begin);
            stream.ReadExactly(entry, 0, 12);
            var backOffset = BitConverter.ToUInt32(entry, 4);
            var size = BitConverter.ToUInt32(entry, 8);
            var dataStart = sefhStart - backOffset;
            if (size < 8 || dataStart < 0 || dataStart + size > length)
            {
                continue;
            }

            // entry data: two 16-bit numbers, the length of the name, the name, then the payload
            var data = new byte[Math.Min(size, 64)];
            stream.Seek(dataStart, SeekOrigin.Begin);
            stream.ReadExactly(data, 0, data.Length);
            var nameLength = BitConverter.ToUInt32(data, 4);
            if (nameLength is 0 or > 40 || 8 + nameLength > data.Length)
            {
                continue;
            }

            var name = Encoding.ASCII.GetString(data, 8, (int)nameLength);
            if (name != SamsungMarker)
            {
                continue;
            }

            var found = Validate(stream, length, MotionKinds.Samsung, dataStart + 8 + nameLength, keyTime, dataStart + size);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The marker text <c>MotionPhoto_Data</c> followed by the MP4, searched in the last megabytes of the file.</summary>
    private static Found? FromMarker(Stream stream, long length, double keyTime)
    {
        var window = (int)Math.Min(length, 24 * 1024 * 1024);
        var buffer = new byte[window];
        stream.Seek(length - window, SeekOrigin.Begin);
        stream.ReadExactly(buffer, 0, window);
        var at = LastIndexOf(buffer, SamsungMarker);
        if (at < 0)
        {
            return null;
        }

        return Validate(stream, length, MotionKinds.Samsung, length - window + at + SamsungMarker.Length, keyTime);
    }

    // ---- the MP4 ----

    /// <summary>Checks that an MP4 starts at <paramref name="offset"/> and measures it by walking its top-level boxes (so a trailer after it is not part of the clip).</summary>
    private static Found? Validate(Stream stream, long length, string kind, long offset, double keyTime, long? limit = null)
    {
        var end = Math.Min(length, limit ?? length);
        if (offset < 0 || end - offset < MinVideoBytes)
        {
            return null;
        }

        var size = Mp4Length(stream, offset, end);
        return size >= MinVideoBytes ? new Found(kind, offset, size, keyTime) : null;
    }

    /// <summary>
    /// Bytes of the MP4 that starts at <paramref name="offset"/>: the sum of its top-level boxes, which must begin with <c>ftyp</c> and hold a <c>moov</c> and an <c>mdat</c>.
    /// 0 when it is not an MP4. An <c>mdat</c> that claims to run to the end of the file ends where the data ends.
    /// </summary>
    internal static long Mp4Length(Stream stream, long offset, long end)
    {
        var position = offset;
        var first = true;
        var hasMoov = false;
        var hasMdat = false;
        var header = new byte[16];
        while (position + 8 <= end)
        {
            stream.Seek(position, SeekOrigin.Begin);
            var read = stream.Read(header, 0, 16);
            if (read < 8)
            {
                break;
            }

            long size = ((long)header[0] << 24) | ((long)header[1] << 16) | ((long)header[2] << 8) | header[3];
            var type = Encoding.ASCII.GetString(header, 4, 4);
            if (first && type != "ftyp")
            {
                return 0;
            }

            if (size == 1 && read >= 16)
            {
                size = ((long)header[8] << 56) | ((long)header[9] << 48) | ((long)header[10] << 40) | ((long)header[11] << 32) | ((long)header[12] << 24) | ((long)header[13] << 16) | ((long)header[14] << 8) | header[15];
            }
            else if (size == 0)
            {
                size = end - position;
            }

            if (size < 8 || !IsBoxName(type))
            {
                break;
            }

            if (position + size > end)
            {
                if (type == "mdat")
                {
                    size = end - position;
                }
                else
                {
                    break;
                }
            }

            first = false;
            hasMoov |= type == "moov";
            hasMdat |= type == "mdat";
            position += size;
        }

        return !first && hasMoov && hasMdat ? position - offset : 0;
    }

    private static bool IsBoxName(string type)
    {
        foreach (var c in type)
        {
            if (c < 0x20 || c > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    // ---- extraction ----

    private static readonly ConcurrentDictionary<(string Path, long Size, long Ticks), string> HashMemo = new();

    /// <summary>Length of the hash that names a clip in the cache, in hexadecimal digits.</summary>
    internal const int HashLength = 24;

    /// <summary>
    /// Hash of the whole photo file (the extracted clip is named after it, so a changed photo never reuses an old clip). Kept in memory by path, size and
    /// modification time: a film that plays many motion photos reads each one whole once, not at every preview and export.
    /// </summary>
    public static string HashOf(string path)
    {
        var info = new FileInfo(path);
        var key = (info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        if (HashMemo.TryGetValue(key, out var known))
        {
            return known;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()[..HashLength];
        if (HashMemo.Count > 4096)
        {
            HashMemo.Clear();
        }

        HashMemo[key] = hash;
        return hash;
    }

    /// <summary>A hash as <see cref="HashOf"/> makes it: lower-case hexadecimal of the exact length, nothing that could be read as a path.</summary>
    public static bool IsValidHash(string? hash)
    {
        if (hash is null || hash.Length != HashLength)
        {
            return false;
        }

        foreach (var c in hash)
        {
            if (!(c is >= '0' and <= '9' || c is >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The cache of the app (<c>MUNINN_APP_CACHE</c>, else <c>~/.cache/muninn/app</c>): where a clip is cut out when the caller knows no cache of its own (the CLI's audio commands).</summary>
    public static string DefaultCacheDir()
    {
        var env = Environment.GetEnvironmentVariable("MUNINN_APP_CACHE");
        return string.IsNullOrWhiteSpace(env) ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "muninn", "app") : env;
    }

    /// <summary>Where the clip of a photo lives in the cache.</summary>
    public static string CachePath(string cacheDir, string hash)
    {
        return System.IO.Path.Combine(cacheDir, "motion", hash + ".mp4");
    }

    /// <summary>
    /// The file the clip plays from. For an embedded video it is cut out of the photo once and kept in the cache (named after the hash of the photo);
    /// for a Live Photo it is the companion MOV. Null when the clip cannot be had (the photo changed, the companion is gone): the scene stays a plain photo.
    /// </summary>
    public static string? EnsureVideo(string photoPath, MotionSpec spec, string? cacheDir)
    {
        try
        {
            if (spec.Kind == MotionKinds.Apple)
            {
                return spec.Companion is { Length: > 0 } companion && File.Exists(companion) ? companion : null;
            }

            if (cacheDir is null || !File.Exists(photoPath) || spec.Length < MinVideoBytes)
            {
                return null;
            }

            // Nothing from the project decides where the clip is written: the hash is the one of the photo file (a stored one is only a hint and is never used),
            // the folder is the cache the caller gave, and the final path is checked to be inside it.
            var hash = HashOf(photoPath);
            var folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(cacheDir, "motion")) + System.IO.Path.DirectorySeparatorChar;
            var file = System.IO.Path.GetFullPath(CachePath(cacheDir, hash));
            if (!file.StartsWith(folder, StringComparison.Ordinal))
            {
                return null;
            }

            if (File.Exists(file) && new FileInfo(file).Length == spec.Length)
            {
                return file;
            }

            Directory.CreateDirectory(folder);
            var partial = CacheFile.TempPath(file);
            try
            {
                using (var input = new FileStream(photoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (spec.Offset < 0 || spec.Offset + spec.Length > input.Length || Mp4Length(input, spec.Offset, input.Length) < spec.Length)
                    {
                        return null;
                    }

                    input.Seek(spec.Offset, SeekOrigin.Begin);
                    using var output = new FileStream(partial, FileMode.Create, FileAccess.Write);
                    var buffer = new byte[1 << 16];
                    var left = spec.Length;
                    while (left > 0)
                    {
                        var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                        if (read <= 0)
                        {
                            return null;
                        }

                        output.Write(buffer, 0, read);
                        left -= read;
                    }
                }

                CacheFile.Commit(partial, file);
            }
            finally
            {
                CacheFile.DeleteQuietly(partial);
            }

            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the probe records about a motion photo: where its clip is, and the clip measured with ffprobe straight from the photo file (nothing is extracted yet:
    /// a library of thousands of motion photos must not fill the cache; the clip is cut out when a film needs it, see <see cref="EnsureVideo"/>).
    /// Null for a plain photo, and for any file whose clip cannot be read.
    /// </summary>
    public static async Task<MotionSpec?> ProbeAsync(string photoPath, string cacheDir, CancellationToken cancellationToken = default)
    {
        _ = cacheDir;
        var found = Detect(photoPath);
        if (found is null)
        {
            return null;
        }

        var spec = new MotionSpec { Kind = found.Kind, Offset = found.Offset, Length = found.Length, KeyTime = found.KeyTime };
        return await MeasureAsync(SubfileUrl(photoPath, found.Offset, found.Length), spec, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>ffmpeg's <c>subfile</c> protocol: a part of a file read as a file of its own.</summary>
    public static string SubfileUrl(string path, long offset, long length)
    {
        return $"subfile,,start,{offset.ToString(CultureInfo.InvariantCulture)},end,{(offset + length).ToString(CultureInfo.InvariantCulture)},,:{System.IO.Path.GetFullPath(path)}";
    }

    /// <summary>Size, length, frame rate and sound of the clip. Null when it has no picture or is too short to be a clip.</summary>
    public static async Task<MotionSpec?> MeasureAsync(string video, MotionSpec spec, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await ProcessRunner.RunCheckedAsync(
                "ffprobe",
                new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", video },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            using var json = System.Text.Json.JsonDocument.Parse(result.StdOut);
            var root = json.RootElement;
            var streams = root.GetProperty("streams").EnumerateArray().ToList();
            var picture = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "video");
            if (picture.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return null;
            }

            var width = picture.GetProperty("width").GetInt32();
            var height = picture.GetProperty("height").GetInt32();
            var rotation = 0;
            if (picture.TryGetProperty("side_data_list", out var list))
            {
                foreach (var side in list.EnumerateArray())
                {
                    if (side.TryGetProperty("rotation", out var r))
                    {
                        rotation = (int)Math.Round(r.GetDouble());
                    }
                }
            }

            if (Math.Abs(rotation) % 180 == 90)
            {
                (width, height) = (height, width);
            }

            var seconds = 0.0;
            if (root.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var d))
            {
                _ = double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
            }

            var fps = 0.0;
            if (picture.TryGetProperty("avg_frame_rate", out var rate) && rate.GetString() is { } text && text.Contains('/'))
            {
                var parts = text.Split('/');
                if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den) && den > 0)
                {
                    fps = n / den;
                }
            }

            if (width <= 0 || height <= 0 || !double.IsFinite(seconds) || seconds < 0.3)
            {
                return null;
            }

            return spec with
            {
                Width = width,
                Height = height,
                Seconds = Math.Round(seconds, 3),
                Fps = Math.Round(fps, 3),
                HasAudio = streams.Any(s => s.GetProperty("codec_type").GetString() == "audio"),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    // ---- byte search ----

    private static int IndexOf(byte[] data, string text, int from)
    {
        return data.AsSpan(from).IndexOf(Encoding.ASCII.GetBytes(text)) is var i and >= 0 ? from + i : -1;
    }

    private static int LastIndexOf(byte[] data, string text)
    {
        return data.AsSpan().LastIndexOf(Encoding.ASCII.GetBytes(text));
    }
}
