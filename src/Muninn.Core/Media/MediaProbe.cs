using System.Globalization;
using System.Text.Json;
using MetadataExtractor;
using Directory = System.IO.Directory;
using MetadataExtractor.Formats.Exif;
using Muninn.Core.Directing;
using Muninn.Core.Library;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

public sealed record ProbedMedia(
    string Path,
    ClipKind Kind,
    int Width,
    int Height,
    double Duration,
    bool HasAudio,
    DateTimeOffset? CapturedAt,
    DateTimeOffset Modified,
    bool Hdr,
    double Fps,
    int Orientation,
    TimeSpan? CaptureOffset = null,
    DateTimeOffset? CapturedUtc = null,
    MotionSpec? Motion = null,
    string? Panorama = null);

public sealed record AudioTags(string? Title, string? Artist, double Duration);

/// <summary>A file of the library that cannot go into a film, and why (<see cref="Reason"/>: one of the constants below, stable ids the UI translates).</summary>
public sealed class UnusableMediaException : IOException
{
    /// <summary>Damaged, or not what its extension says.</summary>
    public const string Unreadable = "unreadable";

    /// <summary>Zero bytes.</summary>
    public const string Empty = "empty-file";

    /// <summary>A video file with only sound (it can be used as a song).</summary>
    public const string AudioOnly = "audio-only";

    /// <summary>A video shorter than <see cref="MediaProbe.MinVideoSeconds"/> (or a single frame).</summary>
    public const string TooShort = "too-short";

    /// <summary>A picture of more pixels than <see cref="PictureSize.Limit"/>.</summary>
    public const string TooBig = "too-big";

    public UnusableMediaException(string reason, string path, string message, Exception? inner = null)
        : base(message, inner)
    {
        Reason = reason;
        FilePath = path;
    }

    public string Reason { get; }

    public string FilePath { get; }
}

public sealed record MediaInfo(string Kind, int Width, int Height, double Duration);

/// <summary>Reads size, duration, capture date, rotation and HDR flags with ffprobe and EXIF.</summary>
public static class MediaProbe
{
    public static readonly string[] PhotoExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".avif", ".gif", ".tif", ".tiff", ".bmp" }.Concat(RawDeveloper.Extensions).ToArray();
    public static readonly string[] VideoExtensions = { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".webm", ".mts", ".m2ts", ".3gp" };

    /// <summary>Shorter videos (a single frame, a fraction of a second) cannot make a scene: they are left out as <see cref="UnusableMediaException.TooShort"/>.</summary>
    public const double MinVideoSeconds = 0.5;

    public static bool IsPhoto(string path)
    {
        return PhotoExtensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
    }

    public static bool IsVideo(string path)
    {
        return VideoExtensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
    }

    public static IEnumerable<string> FindMedia(string directory)
    {
        return EnumerateFolder(directory)
            .Where(f => IsPhoto(f) || IsVideo(f))
            .OrderBy(f => f, StringComparer.Ordinal);
    }

    /// <summary>
    /// Every file under <paramref name="directory"/>, walked the same way by the library, the analysis and "new film":
    /// <list type="bullet">
    /// <item>subfolders that cannot be read (<c>System Volume Information</c>, <c>lost+found</c>, a protected library) are skipped, not fatal;</item>
    /// <item>hidden entries (names starting with a dot) and <c>node_modules</c> folders are left out, and pruned before they are walked;</item>
    /// <item>folder links (symlinks, junctions) are not followed, so a link to <c>/</c> or a loop cannot make the walk endless.</item>
    /// </list>
    /// Only the root itself may throw (it does not exist or cannot be read).
    /// </summary>
    public static IEnumerable<string> EnumerateFolder(string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            // No attribute filter: the default skips Hidden and System, which hides ordinary files on Windows. The rules are explicit below.
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        // Fail on an unreadable root instead of returning nothing: the caller must not take "cannot read" for "empty".
        using (var probe = Directory.EnumerateFileSystemEntries(directory).GetEnumerator())
        {
            probe.MoveNext();
        }

        return new System.IO.Enumeration.FileSystemEnumerable<string>(
            directory,
            (ref System.IO.Enumeration.FileSystemEntry entry) => entry.ToFullPath(),
            options)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.IsDirectory && !IsSkippedName(entry.FileName),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) =>
                !IsSkippedName(entry.FileName) && entry.FileName is not "node_modules" && (entry.Attributes & FileAttributes.ReparsePoint) == 0,
        };
    }

    private static bool IsSkippedName(ReadOnlySpan<char> name)
    {
        return name.Length > 0 && name[0] == '.';
    }

    public static MediaItem ToMediaItem(ProbedMedia p)
    {
        return new MediaItem(p.Path, p.Kind, p.Width, p.Height, p.Duration, p.HasAudio, p.CapturedAt, p.Modified, p.Hdr, p.Motion, Panorama: p.Kind == ClipKind.Photo ? p.Panorama : null);
    }

    /// <summary>Probe results of this run by file, size and date: opening the excluded list or adding photos asks for the same files again and again.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProbedMedia> Probed = new(StringComparer.Ordinal);

    public static async Task<ProbedMedia> ProbeAsync(string path, string cacheDir, CancellationToken cancellationToken = default)
    {
        path = System.IO.Path.GetFullPath(path);
        // the film keeps the path it was given, and its size and time are those of the file behind it
        var info = RealFile.Info(path);
        var modified = RealFile.Modified(path);
        var key = info.Exists ? $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : null;
        if (key is not null && Probed.TryGetValue(key, out var known))
        {
            return known;
        }

        if (!info.Exists)
        {
            throw new FileNotFoundException($"File not found: {path}", path);
        }

        if (info.Length == 0)
        {
            throw new UnusableMediaException(UnusableMediaException.Empty, path, $"The file is empty: {path}");
        }

        ProbedMedia probed;
        try
        {
            probed = IsVideo(path)
                ? await ProbeVideoAsync(path, modified, cancellationToken).ConfigureAwait(false)
                : await ProbePhotoAsync(path, modified, cacheDir, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or UnusableMediaException or FileNotFoundException))
        {
            // ffprobe or the decoder could not make sense of it: a damaged file, or one that is not what its extension says
            throw new UnusableMediaException(UnusableMediaException.Unreadable, path, ex.Message, ex);
        }

        if (probed.Width <= 0 || probed.Height <= 0)
        {
            throw new UnusableMediaException(UnusableMediaException.Unreadable, path, $"No picture in {path}.");
        }

        if (probed.Kind == ClipKind.Video && probed.Duration < MinVideoSeconds)
        {
            throw new UnusableMediaException(UnusableMediaException.TooShort, path, $"The video lasts {probed.Duration:0.##} s: {path}");
        }

        // Google Takeout: the capture date lives in the JSON next to the file when the file itself has none (or only the day it was downloaded)
        if (GoogleTakeout.For(path) is { } sidecar && GoogleTakeout.PreferredDate(sidecar, probed.CapturedAt, probed.CapturedAt is null, modified) is { } fromSidecar)
        {
            probed = probed with { CapturedAt = fromSidecar };
        }

        if (key is not null)
        {
            Probed[key] = probed;
        }

        return probed;
    }

    public static async Task<double> ProbeAudioDurationAsync(string path, CancellationToken cancellationToken = default)
    {
        using var json = await FfprobeAsync(path, cancellationToken).ConfigureAwait(false);
        var duration = ReadDuration(json.RootElement) ?? throw new InvalidDataException($"Cannot read the duration of {path}.");
        return await ConfirmAudioDurationAsync(path, json.RootElement, duration, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The container (<c>mp3</c>, <c>mov,mp4,m4a,3gp,3g2,mj2</c>…) and the codec of the first sound stream (<c>mp3</c>, <c>aac</c>, <c>alac</c>…) as ffprobe names them; the codec is null when the file has no sound.</summary>
    public static async Task<(string Container, string? Codec)> ProbeAudioKindAsync(string path, CancellationToken cancellationToken = default)
    {
        using var json = await FfprobeAsync(path, cancellationToken).ConfigureAwait(false);
        var container = json.RootElement.TryGetProperty("format", out var format) && format.TryGetProperty("format_name", out var kind) ? kind.GetString() ?? string.Empty : string.Empty;
        if (json.RootElement.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (stream.TryGetProperty("codec_type", out var type) && type.GetString() == "audio")
                {
                    return (container, stream.TryGetProperty("codec_name", out var name) ? name.GetString() : null);
                }
            }
        }

        return (container, null);
    }

    /// <summary>Title and artist of an audio file from its tags (ID3, Vorbis comments, MP4 atoms: keys are matched ignoring case) and its length.</summary>
    public static async Task<AudioTags> ProbeAudioTagsAsync(string path, CancellationToken cancellationToken = default)
    {
        using var json = await FfprobeAsync(path, cancellationToken).ConfigureAwait(false);
        var root = json.RootElement;
        string? Find(JsonElement owner, params string[] keys)
        {
            if (!owner.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var key in keys)
            {
                foreach (var tag in tags.EnumerateObject())
                {
                    if (string.Equals(tag.Name, key, StringComparison.OrdinalIgnoreCase) && tag.Value.GetString() is { } v && !string.IsNullOrWhiteSpace(v))
                    {
                        return v.Trim();
                    }
                }
            }

            return null;
        }

        string? title = null;
        string? artist = null;
        if (root.TryGetProperty("format", out var format))
        {
            title = Find(format, "title");
            artist = Find(format, "artist", "album_artist", "performer");
        }

        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                title ??= Find(stream, "title");
                artist ??= Find(stream, "artist", "album_artist", "performer");
            }
        }

        var duration = ReadDuration(root) ?? throw new InvalidDataException($"Cannot read the duration of {path}.");
        duration = await ConfirmAudioDurationAsync(path, root, duration, cancellationToken).ConfigureAwait(false);
        return new AudioTags(title, artist, duration);
    }

    /// <summary>Audio durations measured by decoding, by file, size and date (a truncated song is decoded once).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> MeasuredAudio = new(StringComparer.Ordinal);

    /// <summary>
    /// An MP3 with a Xing/VBRI header that was cut short still claims its original length. When the file is much smaller than the length and
    /// bitrate of its own header say (the average bitrate from file size / claimed length is far below the one of the audio frames), the song
    /// is decoded to find the real length. Normal songs never pay for this.
    /// </summary>
    internal static async Task<double> ConfirmAudioDurationAsync(string path, JsonElement root, double claimed, CancellationToken cancellationToken)
    {
        if (!LooksTruncated(root, claimed))
        {
            return claimed;
        }

        var info = new FileInfo(path);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (MeasuredAudio.TryGetValue(key, out var known))
        {
            return known;
        }

        double measured = 0;
        try
        {
            await ProcessRunner.RunAsync(
                "ffmpeg",
                new[] { "-v", "error", "-nostdin", "-i", path, "-map", "0:a:0", "-f", "null", "-progress", "pipe:1", "-" },
                onStdOutLine: line =>
                {
                    if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                        && long.TryParse(line["out_time_us=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us > 0)
                    {
                        measured = us / 1_000_000d;
                    }
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return claimed;
        }

        // only ever shorter than the header: a decode that stops early on a bad frame must not shrink a healthy song a little
        var real = measured > 0 && measured < claimed * 0.9 ? measured : claimed;
        MeasuredAudio[key] = real;
        return real;
    }

    private static bool LooksTruncated(JsonElement root, double claimed)
    {
        if (!root.TryGetProperty("format", out var format) || !root.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
        {
            return false;
        }

        var name = format.TryGetProperty("format_name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
        if (!name.Contains("mp3", StringComparison.OrdinalIgnoreCase) || claimed <= 0)
        {
            return false;
        }

        var size = format.TryGetProperty("size", out var sz) && long.TryParse(sz.GetString(), out var bytes) ? bytes : 0;
        foreach (var stream in streams.EnumerateArray())
        {
            if (stream.TryGetProperty("codec_type", out var type) && type.GetString() == "audio"
                && stream.TryGetProperty("bit_rate", out var br) && double.TryParse(br.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var streamBitrate)
                && streamBitrate > 0 && size > 0)
            {
                return size * 8d / claimed < streamBitrate * 0.8;
            }
        }

        return false;
    }

    /// <summary>Kind, display size and length of any media file (duration 0 for photos).</summary>
    public static async Task<MediaInfo> ProbeInfoAsync(string path, string cacheDir, CancellationToken cancellationToken = default)
    {
        path = System.IO.Path.GetFullPath(path);
        if (IsPhoto(path) || IsVideo(path))
        {
            var p = await ProbeAsync(path, cacheDir, cancellationToken).ConfigureAwait(false);
            return new MediaInfo(p.Kind == ClipKind.Video ? "video" : "photo", p.Width, p.Height, p.Kind == ClipKind.Video ? p.Duration : 0);
        }

        var tags = await ProbeAudioTagsAsync(path, cancellationToken).ConfigureAwait(false);
        return new MediaInfo("audio", 0, 0, tags.Duration);
    }

    private static async Task<ProbedMedia> ProbeVideoAsync(string path, DateTimeOffset modified, CancellationToken cancellationToken)
    {
        using var json = await FfprobeAsync(path, cancellationToken).ConfigureAwait(false);
        var root = json.RootElement;
        var streams = root.GetProperty("streams").EnumerateArray().ToList();
        var videoIndex = streams.FindIndex(s => s.GetProperty("codec_type").GetString() == "video");
        if (videoIndex < 0)
        {
            // a ".mp4" with only sound is not a video: it can still be a song
            var onlySound = streams.Any(s => s.GetProperty("codec_type").GetString() == "audio");
            throw new UnusableMediaException(onlySound ? UnusableMediaException.AudioOnly : UnusableMediaException.Unreadable, path, $"No video stream in {path}.");
        }

        var video = streams[videoIndex];
        var hasAudio = streams.Any(s => s.GetProperty("codec_type").GetString() == "audio");

        var width = video.GetProperty("width").GetInt32();
        var height = video.GetProperty("height").GetInt32();
        var rotation = ReadRotation(video);
        if (Math.Abs(rotation) % 180 == 90)
        {
            (width, height) = (height, width);
        }

        var transfer = video.TryGetProperty("color_transfer", out var ct) ? ct.GetString() : null;
        var hdr = transfer is "arib-std-b67" or "smpte2084";
        var fps = ParseRate(video.TryGetProperty("avg_frame_rate", out var afr) ? afr.GetString() : null)
            ?? ParseRate(video.TryGetProperty("r_frame_rate", out var rfr) ? rfr.GetString() : null)
            ?? 25;
        var duration = ReadDuration(root)
            ?? (video.TryGetProperty("duration", out var sd) && double.TryParse(sd.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var streamSeconds) ? streamSeconds : 0);
        if (!double.IsFinite(duration) || duration < 0)
        {
            duration = 0;
        }

        if (ReadCreationTime(root, video) is { } date && CaptureDates.Plausible(date.Instant) is not null)
        {
            // With its own offset (iPhone) the local time is the wall clock; plain creation_time is UTC and gets this machine's zone for now,
            // which CaptureClock.Harmonise refines with the offsets of the other shots of the import.
            var wall = date.Offset is not null ? CaptureClock.Wall(date.Instant.DateTime) : CaptureClock.FromUtc(date.Instant);
            return new ProbedMedia(path, ClipKind.Video, width, height, duration, hasAudio, wall, modified, hdr, fps, 1, date.Offset, date.Offset is null ? date.Instant : null);
        }

        return new ProbedMedia(path, ClipKind.Video, width, height, duration, hasAudio, null, modified, hdr, fps, 1);
    }

    private static async Task<ProbedMedia> ProbePhotoAsync(string path, DateTimeOffset modified, string cacheDir, CancellationToken cancellationToken)
    {
        DateTimeOffset? captured = null;
        TimeSpan? offset = null;
        var orientation = 1;
        int? exifWidth = null;
        int? exifHeight = null;
        string? contentId = null;
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(path);
            // The Live Photo content identifier lives in the Apple maker note (content identifier).
            contentId = directories.OfType<MetadataExtractor.Formats.Exif.Makernotes.AppleMakernoteDirectory>().FirstOrDefault()?.GetString(MetadataExtractor.Formats.Exif.Makernotes.AppleMakernoteDirectory.TagContentIdentifier);
            // a camera RAW file has several sub-IFDs (the raw picture, previews): take the one that carries the capture date
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal)) ?? directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (subIfd is not null && subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dto))
            {
                // EXIF is the wall clock where the photo was taken: that is Muninn's capture clock (see CaptureClock)
                captured = CaptureClock.Wall(dto);
                offset = CaptureClock.ParseExifOffset(subIfd.GetString(ExifDirectoryBase.TagTimeZoneOriginal));
            }

            var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            if (ifd0 is not null && ifd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o))
            {
                orientation = o;
            }

            if (subIfd is not null && subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out var w) && subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out var h))
            {
                exifWidth = w;
                exifHeight = h;
            }
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException)
        {
            // No metadata: fall back to the file time.
        }

        PictureSize.Require(path);
        var isHeif = HeifDecoder.IsHeif(path);
        int width;
        int height;
        if (RawDeveloper.IsRaw(path))
        {
            // the developed copy is already upright; the date, GPS and camera data above come from the RAW itself
            (width, height) = await Task.Run(() => RawDeveloper.Size(path), cancellationToken).ConfigureAwait(false);
            orientation = 1;
        }
        else if (isHeif)
        {
            // the real upright size from the container header: no decoding (a full conversion took 4-6 s per photo)
            (width, height) = await HeifDecoder.ReadDisplaySizeAsync(path, cancellationToken).ConfigureAwait(false);
            orientation = 1;
        }
        else
        {
            // the size sits in the first bytes of the file: read it in-process (a process per photo was 70 ms each, thousands of times)
            (int Width, int Height)? header = null;
            try
            {
                using var codec = SkiaSharp.SKCodec.Create(path);
                if (codec is not null)
                {
                    header = (codec.Info.Width, codec.Info.Height);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // unusual format: ffprobe below
            }

            if (header is { } known)
            {
                width = known.Width;
                height = known.Height;
            }
            else
            {
                using var json = await FfprobeAsync(path, cancellationToken).ConfigureAwait(false);
                var video = json.RootElement.GetProperty("streams").EnumerateArray().First();
                width = video.GetProperty("width").GetInt32();
                height = video.GetProperty("height").GetInt32();

                // A header is not a picture (plain text named .jpg passes ffprobe): make sure one frame really decodes, or the preview fails later.
                await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-nostdin", "-i", path, "-frames:v", "1", "-f", "null", "-" }, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            _ = exifWidth;
            _ = exifHeight;
            if (orientation >= 5)
            {
                (width, height) = (height, width);
            }
        }

        captured = CaptureDates.Plausible(captured);
        var motion = await ProbeMotionAsync(path, contentId, captured, cacheDir, cancellationToken).ConfigureAwait(false);
        // a panorama is told once, here: the 360° tag is in the file, and the director never reads files (same input, same film)
        return new ProbedMedia(path, ClipKind.Photo, width, height, 0, false, captured, modified, false, 0, orientation, captured is null ? null : offset, null, motion, Panoramas.Detect(path, width, height));
    }

    /// <summary>JPEG and HEIC can carry a clip (Samsung, Google) or have a Live Photo video beside them; everything else is a plain photo.</summary>
    private static bool CanBeMotionPhoto(string path)
    {
        return System.IO.Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".heic" or ".heif";
    }

    /// <summary>The moving part of a photo, or null. Never throws: a file that fails any step is a plain photo.</summary>
    private static async Task<MotionSpec?> ProbeMotionAsync(string path, string? contentId, DateTimeOffset? captured, string cacheDir, CancellationToken cancellationToken)
    {
        if (!CanBeMotionPhoto(path))
        {
            return null;
        }

        try
        {
            return await MotionPhotos.ProbeAsync(path, cacheDir, cancellationToken).ConfigureAwait(false)
                ?? await LivePhotos.PairAsync(path, contentId, captured, cacheDir, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task<JsonDocument> FfprobeAsync(string path, CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunCheckedAsync(
            "ffprobe",
            new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(result.StdOut);
    }

    private static double? ReadDuration(JsonElement root)
    {
        if (root.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var d)
            && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return seconds;
        }

        return null;
    }

    private static int ReadRotation(JsonElement video)
    {
        if (video.TryGetProperty("side_data_list", out var list))
        {
            foreach (var sd in list.EnumerateArray())
            {
                if (sd.TryGetProperty("rotation", out var r))
                {
                    return (int)Math.Round(r.GetDouble());
                }
            }
        }

        if (video.TryGetProperty("tags", out var tags) && tags.TryGetProperty("rotate", out var rot)
            && int.TryParse(rot.GetString(), out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static double? ParseRate(string? rate)
    {
        if (string.IsNullOrEmpty(rate) || !rate.Contains('/'))
        {
            return null;
        }

        var parts = rate.Split('/');
        if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 && n > 0)
        {
            return n / d;
        }

        return null;
    }

    /// <summary>The capture date of a video: <c>com.apple.quicktime.creationdate</c> first (it carries the local offset), then <c>creation_time</c> (UTC).</summary>
    internal static (DateTimeOffset Instant, TimeSpan? Offset)? ReadCreationTime(JsonElement root, JsonElement video)
    {
        var holders = new[] { root.TryGetProperty("format", out var f) ? f : default, video };
        foreach (var key in new[] { "com.apple.quicktime.creationdate", "creation_time" })
        {
            foreach (var holder in holders)
            {
                if (holder.ValueKind == JsonValueKind.Object && holder.TryGetProperty("tags", out var tags)
                    && tags.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                    && CaptureClock.ParseContainerDate(v.GetString()) is { } parsed)
                {
                    return parsed;
                }
            }
        }

        return null;
    }
}
