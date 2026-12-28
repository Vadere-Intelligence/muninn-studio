using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Muninn.Core.Library;

/// <summary>What a Google Photos sidecar (<c>IMG_1234.jpg.supplemental-metadata.json</c>) says about its file.</summary>
public sealed record TakeoutSidecar(DateTimeOffset? TakenUtc, double? Lat, double? Lon, double? Alt, string? Description, IReadOnlyList<string> People, bool Favourite, string? Title)
{
    public bool HasPlace => Lat is not null && Lon is not null;
}

/// <summary>What a folder looks like from the outside: is it (part of) a Google Takeout?</summary>
public sealed record TakeoutFolderInfo(bool IsTakeout, int Sidecars, int Albums, int Zips);

/// <summary>
/// Google Takeout (and the «Descargar» zip of an album) strips or alters the metadata of the files and moves it into JSON sidecars next to them. This finds the
/// sidecar of a media file through every naming quirk known (truncated names, <c>.supplemental-metadata</c>, <c>(1)</c> duplicates, edited copies) and reads it.
/// The user's files are only ever read.
/// </summary>
public static class GoogleTakeout
{
    private const string SupplementalSuffix = "supplemental-metadata";

    /// <summary>Google cuts the sidecar name at 46 characters; a name that long can only be a truncation. Shorter prefixes are not trusted.</summary>
    private const int MinTruncatedKey = 38;

    /// <summary>Marker Google Photos adds to the edited copy of a photo, by interface language.</summary>
    private static readonly string[] EditedMarkers =
    {
        "edited", "editado", "editada", "bearbeitet", "modifié", "modifie", "modificato", "bewerkt", "redigerat", "redigeret", "editat", "edytowane", "muokattu", "upravené", "düzenlendi", "редактировано", "編集済み", "已修改", "수정됨",
    };

    private static readonly Regex EditedName = new(
        @"^(?<stem>.+?)-(?<mark>" + string.Join("|", EditedMarkers.Select(Regex.Escape)) + @")(?<num>\(\d+\))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NumberedName = new(@"^(?<stem>.*?)\((?<n>\d+)\)(?<ext>\.[^.\\/]*)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TrailingNumber = new(@"^(?<core>.*)\((?<n>\d+)\)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>JSON files of a Takeout that are not the sidecar of any photo (album data, memories, comments).</summary>
    private static readonly HashSet<string> NonSidecars = new(StringComparer.OrdinalIgnoreCase)
    {
        "metadata", "metadatos", "métadonnées", "metadaten", "print-subscriptions", "shared_album_comments", "user-generated-memory-titles", "archive_browser",
    };

    // ---------- names ----------

    private static string Nfc(string s) => s.Normalize(NormalizationForm.FormC);

    /// <summary>True when the file name is the edited copy Google Photos made of another file (<c>IMG_1234-editado.jpg</c>).</summary>
    public static bool IsEditedName(string path)
    {
        return EditedName.IsMatch(Nfc(Path.GetFileNameWithoutExtension(path)));
    }

    /// <summary>The name of the original of an edited copy (<c>IMG_1234-editado(1).jpg</c> gives <c>IMG_1234(1).jpg</c>), or null when it is not an edited copy.</summary>
    public static string? OriginalName(string fileName)
    {
        var name = Nfc(fileName);
        var ext = Path.GetExtension(name);
        var m = EditedName.Match(name[..^ext.Length]);
        return m.Success ? m.Groups["stem"].Value + m.Groups["num"].Value + ext : null;
    }

    /// <summary>
    /// Whether the JSON name (without <c>.json</c>) belongs to the media name. Handles the exact name, the <c>.supplemental-metadata</c> suffix and its
    /// truncations, names cut at 46 characters, and the duplicate counter that moves behind the extension (<c>IMG(1).jpg</c> and <c>IMG.jpg(1).json</c>).
    /// Returns a score (0 = no match, higher is a closer match).
    /// </summary>
    public static int MatchScore(string mediaName, string jsonKey)
    {
        mediaName = Nfc(mediaName);
        jsonKey = Nfc(jsonKey);
        var best = 0;
        foreach (var (full, number) in Interpretations(mediaName))
        {
            var key = jsonKey;
            string? keyNumber = null;
            var tm = TrailingNumber.Match(key);
            if (tm.Success)
            {
                key = tm.Groups["core"].Value;
                keyNumber = tm.Groups["n"].Value;
            }

            if (keyNumber != number)
            {
                continue;
            }

            best = Math.Max(best, CoreScore(full, key));
        }

        return best;
    }

    private static IEnumerable<(string Full, string? Number)> Interpretations(string mediaName)
    {
        yield return (mediaName, null);
        var m = NumberedName.Match(mediaName);
        if (m.Success)
        {
            yield return (m.Groups["stem"].Value + m.Groups["ext"].Value, m.Groups["n"].Value);
        }
    }

    private static int CoreScore(string full, string key)
    {
        if (key.Equals(full, StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        var withDot = full + ".";
        if (key.StartsWith(withDot, StringComparison.OrdinalIgnoreCase))
        {
            var rest = key[withDot.Length..];
            if (SupplementalSuffix.StartsWith(rest, StringComparison.OrdinalIgnoreCase))
            {
                return rest.Length == SupplementalSuffix.Length ? 3 : 2;
            }

            return 0;
        }

        // name cut by Google: a long prefix of «name.ext» or of «name.ext.supplemental-metadata»
        if (key.Length >= MinTruncatedKey && key.Length < full.Length + 1 + SupplementalSuffix.Length && (full + "." + SupplementalSuffix).StartsWith(key, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    // ---------- finding the sidecar ----------

    private sealed class FolderIndex
    {
        public required List<(string Key, string Path)> Jsons { get; init; }

        private Dictionary<string, string>? _titles;

        /// <summary>Last resort: the sidecar whose <c>title</c> is the file name (loaded only when the names did not match).</summary>
        public string? ByTitle(string fileName)
        {
            if (_titles is null)
            {
                var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (_, path) in Jsons)
                {
                    var sc = Read(path);
                    if (sc?.TakenUtc is not null && !string.IsNullOrWhiteSpace(sc.Title))
                    {
                        titles.TryAdd(Nfc(sc.Title), path);
                    }
                }

                _titles = titles;
            }

            return _titles.GetValueOrDefault(Nfc(fileName));
        }
    }

    private static readonly ConcurrentDictionary<string, (long Stamp, FolderIndex Index)> Indexes = new(StringComparer.Ordinal);

    private static FolderIndex IndexOf(string dir)
    {
        long stamp;
        try
        {
            stamp = Directory.GetLastWriteTimeUtc(dir).Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stamp = 0;
        }

        if (Indexes.TryGetValue(dir, out var known) && known.Stamp == stamp)
        {
            return known.Index;
        }

        var list = new List<(string, string)>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
            {
                var name = Nfc(Path.GetFileNameWithoutExtension(f));
                var core = TrailingNumber.Match(name) is { Success: true } t ? t.Groups["core"].Value : name;
                if (!NonSidecars.Contains(core))
                {
                    list.Add((name, f));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var index = new FolderIndex { Jsons = list };
        if (Indexes.Count > 2000)
        {
            Indexes.Clear();
        }

        Indexes[dir] = (stamp, index);
        return index;
    }

    /// <summary>The sidecar JSON of a media file, or null when the file does not come with one. A symbolic link (a staged selection) is followed to the real file.</summary>
    public static string? FindSidecar(string mediaPath)
    {
        var real = Resolve(mediaPath);
        var dir = Path.GetDirectoryName(real);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        var index = IndexOf(dir);
        if (index.Jsons.Count == 0)
        {
            return null;
        }

        var fileName = Nfc(Path.GetFileName(real));
        var names = new List<string> { fileName };
        if (OriginalName(fileName) is { } original)
        {
            // an edited copy normally has no JSON of its own: it shares the one of the original
            names.Add(original);
        }

        foreach (var name in names)
        {
            string? bestPath = null;
            var best = 0;
            foreach (var (key, path) in index.Jsons)
            {
                var score = MatchScore(name, key);
                if (score > best)
                {
                    best = score;
                    bestPath = path;
                }
            }

            if (bestPath is not null)
            {
                return bestPath;
            }
        }

        foreach (var name in names)
        {
            if (index.ByTitle(name) is { } byTitle)
            {
                return byTitle;
            }
        }

        return null;
    }

    private static string Resolve(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(true) is { Exists: true } target)
            {
                return target.FullName;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return path;
    }

    /// <summary>The sidecar of a media file, read (null when there is none or it cannot be read).</summary>
    public static TakeoutSidecar? For(string mediaPath)
    {
        var json = FindSidecar(mediaPath);
        return json is null ? null : Read(json);
    }

    // ---------- reading ----------

    public static TakeoutSidecar? Read(string jsonPath)
    {
        try
        {
            if (new FileInfo(Resolve(jsonPath)).Length == 0)
            {
                // nothing to read; and a pipe called like one, which has no size either, would never end. A link has the size of its own text, or none on Windows
                return null;
            }

            using var stream = File.OpenRead(jsonPath);
            using var doc = JsonDocument.Parse(stream);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static TakeoutSidecar? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TakeoutSidecar? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        DateTimeOffset? taken = null;
        if (root.TryGetProperty("photoTakenTime", out var t) && t.ValueKind == JsonValueKind.Object && t.TryGetProperty("timestamp", out var ts) && ReadSeconds(ts) is { } seconds)
        {
            // 0 is Google's «unknown»; a date before the first digital cameras or in the future is an error as well
            taken = Media.CaptureDates.Plausible(DateTimeOffset.FromUnixTimeSeconds(seconds));
        }

        double? lat = null, lon = null, alt = null;
        // geoData is what the person sees (and may have corrected) in Google Photos; geoDataExif is what the camera wrote
        foreach (var name in new[] { "geoData", "geoDataExif" })
        {
            if (root.TryGetProperty(name, out var g) && g.ValueKind == JsonValueKind.Object && ReadDouble(g, "latitude") is { } la && ReadDouble(g, "longitude") is { } lo
                && IsKnownLocation(la, lo))
            {
                lat = Math.Round(la, 6);
                lon = Math.Round(lo, 6);
                var a = ReadDouble(g, "altitude");
                alt = a is { } av && double.IsFinite(av) && Math.Abs(av) < 100_000 && av != 0 ? Math.Round(av, 1) : null;
                break;
            }
        }

        var people = new List<string>();
        if (root.TryGetProperty("people", out var pp) && pp.ValueKind == JsonValueKind.Array)
        {
            foreach (var person in pp.EnumerateArray())
            {
                if (person.ValueKind == JsonValueKind.Object && person.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    && n.GetString()?.Trim() is { Length: > 0 } nm && !people.Contains(nm, StringComparer.OrdinalIgnoreCase))
                {
                    people.Add(nm);
                }
            }
        }

        var description = root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()?.Trim() is { Length: > 0 } ds ? ds : null;
        var favourite = root.TryGetProperty("favorited", out var f) && f.ValueKind == JsonValueKind.True;
        var title = root.TryGetProperty("title", out var ti) && ti.ValueKind == JsonValueKind.String ? ti.GetString() : null;
        return new TakeoutSidecar(taken, lat, lon, alt, description, people, favourite, title);
    }

    /// <summary>Google writes «no location» as 0,0 (and sometimes 0,0 with a made-up altitude).</summary>
    public static bool IsKnownLocation(double lat, double lon)
    {
        return double.IsFinite(lat) && double.IsFinite(lon) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && !(Math.Abs(lat) < 1e-7 && Math.Abs(lon) < 1e-7);
    }

    private static long? ReadSeconds(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String && long.TryParse(e.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
        {
            return InRange(s);
        }

        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n))
        {
            return InRange(n);
        }

        return null;
    }

    /// <summary>Last second <see cref="DateTimeOffset.FromUnixTimeSeconds"/> accepts (31/12/9999).</summary>
    private const long MaxUnixSeconds = 253402300799;

    /// <summary>
    /// Seconds within what a date can hold. Some exports write milliseconds: such a value is read as milliseconds; anything else out of range
    /// is no date at all (it used to throw and stop the whole library index).
    /// </summary>
    private static long? InRange(long value)
    {
        if (value <= 0)
        {
            return null;
        }

        if (value <= MaxUnixSeconds)
        {
            return value;
        }

        var seconds = value / 1000;
        return seconds <= MaxUnixSeconds ? seconds : null;
    }

    private static double? ReadDouble(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var e))
        {
            return null;
        }

        if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var d))
        {
            return d;
        }

        return e.ValueKind == JsonValueKind.String && double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    /// <summary>
    /// The sidecar time is UTC; the rest of Muninn keeps capture times as the wall clock where the photo was taken (what EXIF holds). Without a time zone
    /// lookup for the place, the clock of this machine is the best guess.
    /// </summary>
    public static DateTimeOffset ToWallClock(DateTimeOffset utc, TimeZoneInfo? zone = null)
    {
        var tz = zone ?? TimeZoneInfo.Local;
        var local = utc.UtcDateTime + tz.GetUtcOffset(utc);
        return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeSpan.Zero);
    }

    /// <summary>
    /// A coarse offline time zone for the place of the photo (no lookup database ships with Muninn): the common regions only, null elsewhere
    /// (then the clock of this machine is used). Coordinates are used locally and never leave the machine.
    /// </summary>
    public static TimeZoneInfo? ZoneForPlace(TakeoutSidecar sidecar)
    {
        if (sidecar.Lat is not { } lat || sidecar.Lon is not { } lon || (lat == 0 && lon == 0))
        {
            return null;
        }

        var id = (lat, lon) switch
        {
            ( > 27 and < 30, > -19 and < -13) => "Atlantic/Canary",
            ( > 35.5 and < 44, > -9.7 and < 4.5) => "Europe/Madrid",
            ( > 49.5 and < 61, > -8.5 and < 2) => "Europe/London",
            ( > 41 and < 55, > 2 and < 15) => "Europe/Paris",
            ( > 24 and < 50, > -125 and < -115) => "America/Los_Angeles",
            ( > 24 and < 50, > -85 and < -66) => "America/New_York",
            _ => null,
        };
        try
        {
            return id is null ? null : TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>
    /// The capture time to use for a file: the sidecar's when the file has no date of its own, or when its date is just the day it was downloaded
    /// (within a day of the file time while the sidecar says it is more than a day away from that). Otherwise null (keep the file's).
    /// </summary>
    public static DateTimeOffset? PreferredDate(TakeoutSidecar sidecar, DateTimeOffset? fileDate, bool fileDateIsFromFileTime, DateTimeOffset fileModified, TimeZoneInfo? zone = null)
    {
        if (sidecar.TakenUtc is not { } utc)
        {
            return null;
        }

        var wall = ToWallClock(utc, zone ?? ZoneForPlace(sidecar));
        if (fileDate is not { } own || fileDateIsFromFileTime)
        {
            return wall;
        }

        var nearDownload = Math.Abs((own - fileModified).TotalHours) <= 24;
        return nearDownload && Math.Abs((own - wall).TotalHours) > 24 ? wall : null;
    }

    // ---------- detecting a Takeout ----------

    /// <summary>
    /// Looks at a folder the user picked. It is a Takeout when it holds (at any depth) JSON files that carry <c>photoTakenTime</c>; also counts the album
    /// folders (<c>metadata.json</c>/<c>metadatos.json</c>) and the unextracted <c>.zip</c> parts that should be extracted first.
    /// </summary>
    public static TakeoutFolderInfo Detect(string folder)
    {
        int sidecars = 0, albums = 0, zips = 0, looked = 0;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 };
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                var ext = Path.GetExtension(file);
                if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    zips++;
                }
                else if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (name.Equals("metadata", StringComparison.OrdinalIgnoreCase) || name.Equals("metadatos", StringComparison.OrdinalIgnoreCase))
                    {
                        albums++;
                    }
                    else if (sidecars < 3 && looked++ < 200 && LooksLikeSidecar(file))
                    {
                        sidecars++;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return new TakeoutFolderInfo(sidecars > 0, sidecars, albums, zips);
    }

    private static bool LooksLikeSidecar(string path)
    {
        try
        {
            using var s = File.OpenRead(path);
            var buffer = new byte[8192];
            var n = s.Read(buffer, 0, buffer.Length);
            return Encoding.UTF8.GetString(buffer, 0, n).Contains("\"photoTakenTime\"", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
