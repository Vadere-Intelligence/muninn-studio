using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Muninn.Analysis.Contract;

namespace Muninn.Analysis.Pipeline;

public sealed record MediaMeta(DateTimeOffset? TakenAt, string TakenAtSource, Gps? Gps, int? Width, int? Height, Muninn.Core.Library.TakeoutSidecar? Takeout = null, Muninn.Core.Media.DeviceId? Device = null);

/// <summary>Where a capture date came from. <see cref="Mtime"/> is only good for ordering, never for labels.</summary>
public static class TakenAtSources
{
    public const string Exif = "exif";
    public const string Container = "container";
    public const string Mtime = "mtime";

    /// <summary>The date comes from a Google Takeout sidecar (the file itself has none, or only the day it was downloaded).</summary>
    public const string Takeout = "takeout";
}

public static class MediaMetadata
{
    /// <summary>EXIF date + GPS for a photo; falls back to the file modification time for the date.</summary>
    public static MediaMeta ReadPhoto(string path)
    {
        DateTimeOffset? taken = null;
        var source = TakenAtSources.Exif;
        Gps? gps = null;
        Muninn.Core.Media.DeviceId? device = null;
        try
        {
            var dirs = ImageMetadataReader.ReadMetadata(path);
            device = PhotoDevice(dirs);
            // a camera RAW file has several sub-IFDs: take the one that carries the capture date
            var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal)) ?? dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (sub != null)
            {
                if (sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dt) ||
                    sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out dt))
                {
                    // the EXIF wall clock is Muninn's capture clock (see CaptureClock); OffsetTimeOriginal does not move it
                    taken = Muninn.Core.Media.CaptureClock.Wall(dt);
                }
            }

            if (taken == null)
            {
                var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
                if (ifd0 != null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var dt2))
                {
                    taken = Muninn.Core.Media.CaptureClock.Wall(dt2);
                }
            }

            var g = dirs.OfType<GpsDirectory>().FirstOrDefault();
            var loc = g?.GetGeoLocation();
            if (loc.HasValue && !loc.Value.IsZero && IsValidCoordinate(loc.Value.Latitude, loc.Value.Longitude))
            {
                gps = new Gps { Lat = Math.Round(loc.Value.Latitude, 6), Lon = Math.Round(loc.Value.Longitude, 6) };
                if (g!.TryGetDouble(GpsDirectory.TagAltitude, out var alt) && double.IsFinite(alt) && Math.Abs(alt) < 100_000)
                {
                    gps.Alt = Math.Round(alt, 1);
                }
            }
        }
        catch (Exception)
        {
            // unreadable metadata is not fatal
        }

        taken = Muninn.Core.Media.CaptureDates.Plausible(taken);
        if (taken == null)
        {
            taken = Muninn.Core.Media.CaptureClock.FromUtc(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero));
            source = TakenAtSources.Mtime;
        }

        var sidecar = Muninn.Core.Library.GoogleTakeout.For(path);
        if (sidecar is not null)
        {
            if (Muninn.Core.Library.GoogleTakeout.PreferredDate(sidecar, taken, source == TakenAtSources.Mtime, new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)) is { } fromSidecar)
            {
                taken = fromSidecar;
                source = TakenAtSources.Takeout;
            }

            gps ??= SidecarGps(sidecar);
        }

        return new MediaMeta(taken, source, gps, null, null, sidecar, device ?? Muninn.Core.Media.DeviceIdentity.FromFolder(path));
    }

    /// <summary>The camera that wrote the EXIF (make, model and, when the body has one, its serial number), or null when it names none.</summary>
    internal static Muninn.Core.Media.DeviceId? PhotoDevice(IEnumerable<MetadataExtractor.Directory> dirs)
    {
        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        return Muninn.Core.Media.DeviceIdentity.FromTags(ifd0?.GetString(ExifDirectoryBase.TagMake), ifd0?.GetString(ExifDirectoryBase.TagModel), sub?.GetString(ExifDirectoryBase.TagBodySerialNumber));
    }

    /// <summary>The device of a file: its camera tags, otherwise the folder it sits in. Reads only what is needed (the EXIF of a photo, the container tags of a video).</summary>
    public static Muninn.Core.Media.DeviceId ReadDevice(string path)
    {
        try
        {
            if (Muninn.Core.Media.MediaProbe.IsVideo(path))
            {
                return ReadVideo(path).Device ?? Muninn.Core.Media.DeviceIdentity.FromFolder(path);
            }

            return PhotoDevice(ImageMetadataReader.ReadMetadata(path)) ?? Muninn.Core.Media.DeviceIdentity.FromFolder(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ImageProcessingException or InvalidOperationException or System.ComponentModel.Win32Exception or KeyNotFoundException or JsonException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // an unreadable file (no permission, damaged) is never a reason to fail: its folder stands for its device
            return Muninn.Core.Media.DeviceIdentity.FromFolder(path);
        }
    }

    /// <summary>The place of a Takeout sidecar. Like every other GPS value it stays on this machine: only the offline place lookup uses it.</summary>
    public static Gps? SidecarGps(Muninn.Core.Library.TakeoutSidecar sidecar)
    {
        return sidecar is { Lat: { } la, Lon: { } lo } ? new Gps { Lat = la, Lon = lo, Alt = sidecar.Alt } : null;
    }

    public sealed record VideoInfo(double Duration, double Fps, int Width, int Height, DateTimeOffset? CreatedAt, string CreatedAtSource, Gps? Gps, bool HasAudio, Muninn.Core.Library.TakeoutSidecar? Takeout = null, Muninn.Core.Media.DeviceId? Device = null);

    public static VideoInfo ReadVideo(string path)
    {
        var psi = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Muninn.Core.Processing.ChildProcesses.Start(psi) ?? throw new InvalidOperationException("ffprobe not available");
        var errors = p.StandardError.ReadToEndAsync();
        var json = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException($"ffprobe could not read '{path}': {errors.GetAwaiter().GetResult().Trim()}");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"'{path}' has no streams.");
        }
        double duration = 0;
        if (root.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var d))
        {
            double.TryParse(d.GetString(), CultureInfo.InvariantCulture, out duration);
        }

        double fps = 0;
        int w = 0, h = 0;
        var hasAudio = false;
        var rotation = 0;
        foreach (var s in streams.EnumerateArray())
        {
            var type = s.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
            if (type == "audio")
            {
                hasAudio = true;
            }
            else if (type == "video" && w == 0 && s.TryGetProperty("width", out var wp) && s.TryGetProperty("height", out var hp)
                     && wp.TryGetInt32(out var sw) && hp.TryGetInt32(out var sh) && sw > 0 && sh > 0)
            {
                w = sw;
                h = sh;
                if (s.TryGetProperty("avg_frame_rate", out var fr))
                {
                    var parts = (fr.GetString() ?? "0/1").Split('/');
                    if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var n) &&
                        double.TryParse(parts[1], CultureInfo.InvariantCulture, out var den) && den > 0)
                    {
                        fps = n / den;
                    }
                }

                if (s.TryGetProperty("side_data_list", out var sd))
                {
                    foreach (var item in sd.EnumerateArray())
                    {
                        if (item.TryGetProperty("rotation", out var rot))
                        {
                            rotation = (int)Math.Abs(rot.GetDouble()) % 360;
                        }
                    }
                }
            }
        }

        if (w == 0 || h == 0)
        {
            // an audio-only file or a damaged one: it is not a video the library can use
            throw new InvalidDataException($"'{path}' has no video stream.");
        }

        if (rotation is 90 or 270)
        {
            (w, h) = (h, w);
        }

        DateTimeOffset? created = null;
        Gps? gps = null;
        string? make = null, model = null;
        if (root.TryGetProperty("format", out var f2) && f2.TryGetProperty("tags", out var tags))
        {
            (DateTimeOffset Instant, TimeSpan? Offset)? utcDate = null, localDate = null;
            foreach (var t in tags.EnumerateObject())
            {
                if (t.Value.ValueKind == JsonValueKind.String)
                {
                    // iPhone (com.apple.quicktime.make/model), Android (com.android.manufacturer/model) and plain tags
                    var tail = t.Name.ToLowerInvariant();
                    if (tail is "com.apple.quicktime.make" or "com.android.manufacturer" or "make" or "manufacturer")
                    {
                        make ??= t.Value.GetString();
                    }
                    else if (tail is "com.apple.quicktime.model" or "com.android.model" or "model")
                    {
                        model ??= t.Value.GetString();
                    }
                }

                if (t.NameEquals("creation_time") && t.Value.ValueKind == JsonValueKind.String)
                {
                    utcDate = Muninn.Core.Media.CaptureClock.ParseContainerDate(t.Value.GetString());
                }
                else if (t.NameEquals("com.apple.quicktime.creationdate") && t.Value.ValueKind == JsonValueKind.String)
                {
                    localDate = Muninn.Core.Media.CaptureClock.ParseContainerDate(t.Value.GetString());
                }
                else if (IsLocationTag(t.Name))
                {
                    gps ??= ParseIso6709(t.Value.GetString());
                }
            }

            // Same rule as MediaProbe: the QuickTime date carries the local offset; creation_time is UTC and gets this machine's zone.
            if ((localDate ?? utcDate) is { } date)
            {
                created = date.Offset is not null ? Muninn.Core.Media.CaptureClock.Wall(date.Instant.DateTime) : Muninn.Core.Media.CaptureClock.FromUtc(date.Instant);
            }
        }

        var createdSource = TakenAtSources.Container;
        created = Muninn.Core.Media.CaptureDates.Plausible(created);
        if (created == null)
        {
            created = Muninn.Core.Media.CaptureClock.FromUtc(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero));
            createdSource = TakenAtSources.Mtime;
        }

        var sidecar = Muninn.Core.Library.GoogleTakeout.For(path);
        if (sidecar is not null)
        {
            if (Muninn.Core.Library.GoogleTakeout.PreferredDate(sidecar, created, createdSource == TakenAtSources.Mtime, new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)) is { } fromSidecar)
            {
                created = fromSidecar;
                createdSource = TakenAtSources.Takeout;
            }

            gps ??= SidecarGps(sidecar);
        }

        return new VideoInfo(duration, fps, w, h, created, createdSource, gps, hasAudio, sidecar, Muninn.Core.Media.DeviceIdentity.FromTags(make, model) ?? Muninn.Core.Media.DeviceIdentity.FromFolder(path));
    }

    /// <summary>Parses "+43.5530-005.8482+012.000/" style locations.</summary>
    /// <summary>
    /// The tags that hold the place as ISO 6709 (<c>location</c>, <c>location-eng</c>, <c>com.apple.quicktime.location.ISO6709</c>), not the
    /// other «location» tags of an iPhone (<c>…location.accuracy.horizontal</c> is a number of metres and would wipe the place out).
    /// </summary>
    internal static bool IsLocationTag(string name)
    {
        return name.Equals("location", StringComparison.OrdinalIgnoreCase) || name.StartsWith("location-", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".iso6709", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The place of a video from its container tags, in the order ffprobe lists them: the first location tag that parses.</summary>
    internal static Gps? LocationFromTags(IEnumerable<(string Name, string? Value)> tags)
    {
        Gps? gps = null;
        foreach (var (name, value) in tags)
        {
            if (IsLocationTag(name))
            {
                gps ??= ParseIso6709(value);
            }
        }

        return gps;
    }

    public static Gps? ParseIso6709(string? s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return null;
        }

        var m = System.Text.RegularExpressions.Regex.Match(s, @"([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)");
        if (!m.Success)
        {
            return null;
        }

        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || !IsValidCoordinate(lat, lon) || (lat == 0 && lon == 0))
        {
            return null;
        }

        return new Gps { Lat = lat, Lon = lon };
    }

    /// <summary>A real place on Earth: finite, latitude within ±90 and longitude within ±180 (an EXIF fraction over zero gives infinity or NaN).</summary>
    public static bool IsValidCoordinate(double lat, double lon)
    {
        return double.IsFinite(lat) && double.IsFinite(lon) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    }
}
