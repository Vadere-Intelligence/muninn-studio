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
public sealed record DeviceClock(string Key, string Name, long OffsetSeconds = 0, double DriftSecondsPerDay = 0, long AnchorUnix = 0, bool Reference = false, string Origin = "auto")
{
    /// <summary>The capture time after the correction.</summary>
    public DateTimeOffset Correct(DateTimeOffset taken)
    {
        return taken.AddSeconds(CorrectionSeconds(taken.ToUnixTimeSeconds()));
    }

    /// <summary>Seconds the correction adds to a capture time given as Unix seconds.</summary>
    public long CorrectionSeconds(long takenUnix)
    {
        var drift = DriftSecondsPerDay == 0 ? 0 : (takenUnix - AnchorUnix) / 86400.0 * DriftSecondsPerDay;
        return OffsetSeconds + (long)Math.Round(drift);
    }

    /// <summary>True when applying the clock changes nothing.</summary>
    [JsonIgnore]
    public bool IsIdentity => OffsetSeconds == 0 && DriftSecondsPerDay == 0;
}

/// <summary>The clocks of the devices of a film, looked up by device key.</summary>
public sealed class DeviceClockSet
{
    /// <summary>The file a staged folder carries its clocks in (the engine writes it, <c>project.new</c> reads it).</summary>
    public const string SidecarName = ".muninn-devices.json";

    public static readonly DeviceClockSet Empty = new(Array.Empty<DeviceClock>());

    private readonly Dictionary<string, DeviceClock> _byKey;

    public DeviceClockSet(IEnumerable<DeviceClock> clocks)
    {
        _byKey = new Dictionary<string, DeviceClock>(StringComparer.Ordinal);
        foreach (var c in clocks)
        {
            _byKey[c.Key] = c;
        }
    }

    public IReadOnlyCollection<DeviceClock> All => _byKey.Values;

    /// <summary>True when some device would change.</summary>
    public bool Any => _byKey.Values.Any(c => !c.IsIdentity);

    public DeviceClock? Find(string? key)
    {
        return key is not null && _byKey.TryGetValue(key, out var clock) ? clock : null;
    }

    /// <summary>The capture time of a file of that device on the film's clock; unchanged when the device has no clock.</summary>
    public DateTimeOffset? Correct(string? key, DateTimeOffset? taken)
    {
        if (taken is not { } t || Find(key) is not { } clock)
        {
            return taken;
        }

        return clock.Correct(t);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The clocks a staged folder carries, or an empty set when it has none or the file is not readable.</summary>
    public static DeviceClockSet Load(string folder)
    {
        var file = System.IO.Path.Combine(folder, SidecarName);
        try
        {
            if (File.Exists(file))
            {
                return new DeviceClockSet(JsonSerializer.Deserialize<List<DeviceClock>>(File.ReadAllText(file), Json) ?? new List<DeviceClock>());
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // a damaged sidecar is the same as none: the film is made with the times the files have
        }

        return Empty;
    }

    public static void Save(string folder, IEnumerable<DeviceClock> clocks)
    {
        File.WriteAllText(System.IO.Path.Combine(folder, SidecarName), JsonSerializer.Serialize(clocks.ToList(), Json));
    }
}
