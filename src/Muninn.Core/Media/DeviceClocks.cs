using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Core.Media;

/// <summary>
/// How far one device's clock is from the reference clock of a film: add <see cref="OffsetSeconds"/> (and the drift since <see cref="AnchorUnix"/>) to the
/// time it wrote to get the time it really was. Nothing is ever written back to the files.
/// </summary>
/// <param name="Key">The device (see <see cref="DeviceIdentity"/>).</param>
/// <param name="Name">What the person reads.</param>
/// <param name="OffsetSeconds">Seconds to add to the device's capture time. Whole hours for a wrong time zone.</param>
/// <param name="DriftSecondsPerDay">Extra seconds to add per day since <see cref="AnchorUnix"/> (a clock that gains or loses time). Usually zero.</param>
/// <param name="AnchorUnix">The capture time (on the capture clock, as Unix seconds) at which only <see cref="OffsetSeconds"/> applies.</param>
/// <param name="Reference">The device the others were aligned to.</param>
/// <param name="Origin"><c>auto</c> (estimated), <c>manual</c> (the person typed it) or <c>none</c> (no reliable match: left as it is).</param>
/// <param name="FromUnix">First capture time (on the capture clock, Unix seconds) the clock is valid for; null: no lower bound. A phone can be wrong on one trip and right on the next.</param>
/// <param name="ToUnix">Last capture time the clock is valid for; null: no upper bound.</param>
public sealed record DeviceClock(string Key, string Name, long OffsetSeconds = 0, double DriftSecondsPerDay = 0, long AnchorUnix = 0, bool Reference = false, string Origin = "auto", long? FromUnix = null, long? ToUnix = null)
{
    /// <summary>
    /// Largest offset accepted (sixty years). A camera reset to its factory date (2000-01-01, or even the 1970 epoch) can be
    /// that far off and <see cref="Muninn.Core.Library.ClockAlignment"/> may estimate it; anything more is a damaged value.
    /// </summary>
    public const long MaxOffsetSeconds = 60L * 366 * 86400;

    /// <summary>
    /// Largest offset an automatic estimate may have: a day less than <see cref="MaxOffsetSeconds"/>, so the dialog's stepper
    /// (up to a day around the estimate) can never send a value the server refuses.
    /// </summary>
    public const long MaxEstimateSeconds = MaxOffsetSeconds - 86400;

    /// <summary>Largest drift accepted: an hour a day.</summary>
    public const double MaxDriftSecondsPerDay = 3600;

    /// <summary>The capture time after the correction.</summary>
    public DateTimeOffset Correct(DateTimeOffset taken)
    {
        var seconds = CorrectionSeconds(taken.ToUnixTimeSeconds());
        try
        {
            return taken.AddSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            // a correction that leaves the calendar is a damaged value: the file's own time stays
            return taken;
        }
    }

    /// <summary>Seconds the correction adds to a capture time given as Unix seconds. Out-of-range or non-finite values count as no correction.</summary>
    public long CorrectionSeconds(long takenUnix)
    {
        var offset = Math.Abs(OffsetSeconds) <= MaxOffsetSeconds ? OffsetSeconds : 0;
        var rate = double.IsFinite(DriftSecondsPerDay) && Math.Abs(DriftSecondsPerDay) <= MaxDriftSecondsPerDay ? DriftSecondsPerDay : 0;
        var drift = rate == 0 ? 0 : (takenUnix - (double)AnchorUnix) / 86400.0 * rate;
        drift = Math.Clamp(drift, -MaxOffsetSeconds, MaxOffsetSeconds);
        return offset + (long)Math.Round(drift);
    }

    /// <summary>True when the clock applies to a capture time (Unix seconds on the capture clock).</summary>
    public bool Covers(long takenUnix)
    {
        return (FromUnix is not { } from || takenUnix >= from) && (ToUnix is not { } to || takenUnix <= to);
    }

    /// <summary>The same clock with offset and drift brought into range (non-finite or absurd values become zero) and the bounds in order.</summary>
    public DeviceClock Sanitized()
    {
        var offset = Math.Abs(OffsetSeconds) <= MaxOffsetSeconds ? OffsetSeconds : 0;
        var drift = double.IsFinite(DriftSecondsPerDay) ? Math.Clamp(DriftSecondsPerDay, -MaxDriftSecondsPerDay, MaxDriftSecondsPerDay) : 0;
        var origin = Origin is "auto" or "manual" or "none" ? Origin : "auto";
        var (from, to) = FromUnix is { } f && ToUnix is { } t && f > t ? (ToUnix, FromUnix) : (FromUnix, ToUnix);
        return this with { Key = Key ?? "", Name = Name ?? Key ?? "", OffsetSeconds = offset, DriftSecondsPerDay = drift, Origin = origin, FromUnix = from, ToUnix = to };
    }

    /// <summary>True when applying the clock changes nothing.</summary>
    [JsonIgnore]
    public bool IsIdentity => OffsetSeconds == 0 && DriftSecondsPerDay == 0;
}

/// <summary>
/// Which device took one file of a film, as the library knows it. The library reads the device from the original file; the film only sees the staged copy
/// (a copy or a hard link has lost the folder the original came from), so the key travels with the film instead of being worked out again.
/// </summary>
public sealed record DeviceFile(string Path, string Key);

/// <summary>The clocks of the devices of a film, looked up by device key and capture time, and the device of each staged file.</summary>
public sealed class DeviceClockSet
{
    /// <summary>The file a staged folder carries its clocks in (the engine writes it, <c>project.new</c> reads it).</summary>
    public const string SidecarName = ".muninn-devices.json";

    public static readonly DeviceClockSet Empty = new(Array.Empty<DeviceClock>());

    private readonly Dictionary<string, List<DeviceClock>> _byKey;
    private readonly List<DeviceClock> _all;
    private readonly Dictionary<string, string> _files;

    public DeviceClockSet(IEnumerable<DeviceClock> clocks, IEnumerable<DeviceFile>? files = null)
    {
        _byKey = new Dictionary<string, List<DeviceClock>>(StringComparer.Ordinal);
        _all = new List<DeviceClock>();
        foreach (var c in clocks.Where(c => c?.Key is not null).Select(c => c.Sanitized()))
        {
            _all.Add(c);
            if (!_byKey.TryGetValue(c.Key, out var list))
            {
                _byKey[c.Key] = list = new List<DeviceClock>();
            }

            list.Add(c);
        }

        _files = new Dictionary<string, string>(PathComparer);
        foreach (var f in files ?? Array.Empty<DeviceFile>())
        {
            if (!string.IsNullOrEmpty(f?.Path) && !string.IsNullOrEmpty(f.Key))
            {
                _files[Normalise(f.Path)] = f.Key;
            }
        }
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string Normalise(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    public IReadOnlyCollection<DeviceClock> All => _all;

    /// <summary>The device of every staged file the library knew (full paths).</summary>
    public IReadOnlyList<DeviceFile> Files => _files.Select(kv => new DeviceFile(kv.Key, kv.Value)).ToList();

    /// <summary>True when some device would change.</summary>
    public bool Any => _all.Any(c => !c.IsIdentity);

    /// <summary>The first clock of a device (the only one for most films).</summary>
    public DeviceClock? Find(string? key)
    {
        return key is not null && _byKey.TryGetValue(key, out var list) ? list[0] : null;
    }

    /// <summary>The clock of a device that applies at a capture time (the latest stretch that covers it, as the library picks it), or null.</summary>
    public DeviceClock? Find(string? key, long takenUnix)
    {
        if (key is null || !_byKey.TryGetValue(key, out var list))
        {
            return null;
        }

        return list.Where(c => c.Covers(takenUnix)).OrderByDescending(c => c.FromUnix ?? long.MinValue).FirstOrDefault();
    }

    /// <summary>The device key the library recorded for a staged file, or null when the film does not know it (then it is read from the file).</summary>
    public string? KeyOf(string? path)
    {
        return path is not null && _files.Count > 0 && _files.TryGetValue(Normalise(path), out var key) ? key : null;
    }

    /// <summary>The device of a file: the key the library recorded for it, otherwise <paramref name="read"/> (which reads the file's tags).</summary>
    public string KeyOf(string path, Func<string, string> read)
    {
        return KeyOf(path) ?? read(path);
    }

    /// <summary>The capture time of a file of that device on the film's clock; unchanged when the device has no clock for that time.</summary>
    public DateTimeOffset? Correct(string? key, DateTimeOffset? taken)
    {
        if (taken is not { } t || Find(key, t.ToUnixTimeSeconds()) is not { } clock)
        {
            return taken;
        }

        return clock.Correct(t);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record Sidecar(List<DeviceClock>? Clocks, Dictionary<string, string>? Files);

    /// <summary>
    /// The clocks a staged folder carries, or an empty set when it has none or the file is not readable. The file names in it are made full paths
    /// inside <paramref name="folder"/>. An older sidecar (a bare list of clocks) is read too.
    /// </summary>
    public static DeviceClockSet Load(string folder)
    {
        var file = System.IO.Path.Combine(folder, SidecarName);
        try
        {
            if (File.Exists(file))
            {
                var text = File.ReadAllText(file);
                if (text.TrimStart().StartsWith('['))
                {
                    return new DeviceClockSet(JsonSerializer.Deserialize<List<DeviceClock>>(text, Json) ?? new List<DeviceClock>());
                }

                var sidecar = JsonSerializer.Deserialize<Sidecar>(text, Json);
                var files = (sidecar?.Files ?? new Dictionary<string, string>())
                    .Where(kv => kv.Key.Length > 0 && kv.Key.IndexOfAny(new[] { '/', '\\' }) < 0 && kv.Key != ".." && !string.IsNullOrEmpty(kv.Value))
                    .Select(kv => new DeviceFile(System.IO.Path.Combine(folder, kv.Key), kv.Value));
                return new DeviceClockSet(sidecar?.Clocks ?? new List<DeviceClock>(), files);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            // a damaged sidecar is the same as none: the film is made with the times the files have
        }

        return Empty;
    }

    /// <summary>Writes the sidecar of a staged folder: the clocks and, by file name inside the folder, the device of each staged file.</summary>
    public static void Save(string folder, IEnumerable<DeviceClock> clocks, IReadOnlyDictionary<string, string>? files = null)
    {
        var path = System.IO.Path.Combine(folder, SidecarName);
        var temp = path + ".part";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Sidecar(clocks.ToList(), files?.ToDictionary(kv => kv.Key, kv => kv.Value)), Json));
        File.Move(temp, path, true);
    }
}
