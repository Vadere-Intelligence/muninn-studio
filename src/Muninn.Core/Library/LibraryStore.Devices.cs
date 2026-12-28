using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Muninn.Core.Library;

/// <summary>What the clock estimate and the same-moment check need of one library item.</summary>
public sealed record DeviceItem(long Id, string Path, string Kind, string? Device, long? Taken, double? Lat, double? Lon, float[]? Embedding, double? Aesthetic, int Width, int Height);

/// <summary>The clock of one device, valid for the photos it took between <see cref="From"/> and <see cref="To"/> (Unix seconds, on the capture clock): a phone is wrong on one trip and right again on the next.</summary>
public sealed record DeviceClockRow(string Device, string Name, long From, long To, long OffsetSeconds, double DriftSecondsPerDay, long Anchor, bool Reference, string Origin);

/// <summary>What a clock does to the dates of a device: how many photos and videos get another one, and the first and the last of those before and after (Unix seconds).</summary>
public sealed record ClockChange(int Items, long FirstBefore, long LastBefore, long FirstAfter, long LastAfter);

public sealed partial class LibraryStore
{
    /// <summary>The items with what the clock estimate needs. Missing files are left out.</summary>
    public IReadOnlyList<DeviceItem> DeviceItems(IEnumerable<long> ids, bool embeddings = true)
    {
        var list = new List<DeviceItem>();
        using var c = Open();
        foreach (var chunk in ids.Distinct().Chunk(500))
        {
            using var cmd = c.CreateCommand();
            var names = chunk.Select((_, k) => "@e" + k).ToArray();
            cmd.CommandText = $"SELECT id, path, kind, device, taken_at, lat, lon, {(embeddings ? "embedding" : "NULL")}, aesthetic, width, height FROM items WHERE missing=0 AND id IN ({string.Join(",", names)})";
            for (var k = 0; k < chunk.Length; k++)
            {
                cmd.Parameters.AddWithValue(names[k], chunk[k]);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new DeviceItem(
                    r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetInt64(4),
                    r.IsDBNull(5) ? null : r.GetDouble(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.IsDBNull(7) ? null : FromBlob((byte[])r[7]),
                    r.IsDBNull(8) ? null : r.GetDouble(8), r.GetInt32(9), r.GetInt32(10)));
            }
        }

        return list;
    }

    /// <summary>Remembers which device took each item (and what to call it).</summary>
    public void SetDevices(IEnumerable<(long Id, string Key, string? Name)> devices)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var touched = new List<long>();
        foreach (var (id, key, name) in devices)
        {
            SetDeviceCore(c, id, key, name);
            touched.Add(id);
        }

        foreach (var id in touched)
        {
            RecomputeAdjusted(c, "id=@k", ("@k", id));
        }

        tx.Commit();
    }

    private static void SetDeviceCore(SqliteConnection c, long id, string key, string? name)
    {
        Run(c, "UPDATE items SET device=@d WHERE id=@i", ("@d", key), ("@i", id));
        if (name is not null)
        {
            Run(c, "INSERT INTO devices(key, name) VALUES(@k, @n) ON CONFLICT(key) DO UPDATE SET name=@n", ("@k", key), ("@n", name));
        }
    }

    /// <summary>The names the library gave its devices.</summary>
    public IReadOnlyDictionary<string, string> DeviceNames()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, name FROM devices";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[r.GetString(0)] = r.GetString(1);
        }

        return map;
    }

    public IReadOnlyList<DeviceClockRow> DeviceClocks()
    {
        var list = new List<DeviceClockRow>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT device, name, from_ts, to_ts, offset_seconds, drift, anchor, reference, origin FROM device_clock ORDER BY device, from_ts";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new DeviceClockRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetDouble(5), r.GetInt64(6), r.GetInt32(7) != 0, r.GetString(8)));
        }

        return list;
    }

    /// <summary>
    /// Stores the clocks of the devices for their stretch of time, replacing the ones that overlap it, and brings the corrected capture times up to date.
    /// A clock of zero is stored too (the hours were looked at). The files are not touched. With <paramref name="keepManual"/> (the automatic path) a clock
    /// the person typed is never replaced: a row that overlaps one is left out.
    /// </summary>
    public void SetDeviceClocks(IEnumerable<DeviceClockRow> rows, bool keepManual = false)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var devices = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (keepManual && Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM device_clock WHERE device=@d AND origin='manual' AND from_ts<=@to AND to_ts>=@from", ("@d", row.Device), ("@from", row.From), ("@to", row.To)), CultureInfo.InvariantCulture) > 0)
            {
                continue;
            }

            devices.Add(row.Device);
            Run(c, "DELETE FROM device_clock WHERE device=@d AND from_ts<=@to AND to_ts>=@from", ("@d", row.Device), ("@from", row.From), ("@to", row.To));
            // a clock of zero is kept too: it says «these photos were looked at and their hour is right (or could not be judged)»
            Run(
                c,
                "INSERT INTO device_clock(device, from_ts, to_ts, name, offset_seconds, drift, anchor, reference, origin) VALUES(@d, @from, @to, @n, @o, @dr, @a, @r, @org)",
                ("@d", row.Device), ("@from", row.From), ("@to", row.To), ("@n", row.Name), ("@o", row.OffsetSeconds), ("@dr", row.DriftSecondsPerDay), ("@a", row.Anchor),
                ("@r", row.Reference ? 1 : 0), ("@org", row.Origin));
        }

        foreach (var d in devices)
        {
            RecomputeAdjusted(c, "device=@k", ("@k", d));
        }

        tx.Commit();
    }

    /// <summary>
    /// What <see cref="SetDeviceClocks"/> would do to the dates of one device with this clock, or <see cref="ClearDeviceClocks"/> without one, in the whole library.
    /// Nothing is written.
    /// </summary>
    /// <returns>Null when no date changes.</returns>
    public ClockChange? PreviewDeviceClock(string device, DeviceClockRow? row)
    {
        var kept = row is null ? new List<DeviceClockRow>() : DeviceClocks().Where(k => k.Device == device && (k.From > row.To || k.To < row.From)).Append(row).OrderByDescending(k => k.From).ToList();
        var changed = new List<(long Before, long After)>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT taken_at, COALESCE(taken_adj, taken_at) FROM items WHERE device=@d AND taken_at IS NOT NULL";
        cmd.Parameters.AddWithValue("@d", device);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var (taken, before) = (r.GetInt64(0), r.GetInt64(1));
            var clock = kept.FirstOrDefault(k => taken >= k.From && taken <= k.To);
            // as RecomputeAdjusted
            var after = clock is null ? taken : taken + clock.OffsetSeconds + (long)Math.Round(clock.DriftSecondsPerDay * (taken - clock.Anchor) / 86400.0, MidpointRounding.AwayFromZero);
            if (after != before)
            {
                changed.Add((before, after));
            }
        }

        return changed.Count == 0 ? null : new ClockChange(changed.Count, changed.Min(x => x.Before), changed.Max(x => x.Before), changed.Min(x => x.After), changed.Max(x => x.After));
    }

    /// <summary>Takes the clocks of these devices away (their photos go back to the times the files have).</summary>
    public void ClearDeviceClocks(IEnumerable<string> devices)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var d in devices.Distinct())
        {
            Run(c, "DELETE FROM device_clock WHERE device=@d", ("@d", d));
            RecomputeAdjusted(c, "device=@k", ("@k", d));
        }

        tx.Commit();
    }

    /// <summary>The corrected capture time of the matching items: the raw time plus the clock of their device that covers it (none: no correction).</summary>
    private static void RecomputeAdjusted(SqliteConnection c, string where, (string Name, object? Value) arg)
    {
        Run(
            c,
            $"""
            UPDATE items SET taken_adj = (
              SELECT items.taken_at + k.offset_seconds + CAST(ROUND(k.drift * (items.taken_at - k.anchor) / 86400.0) AS INTEGER)
              FROM device_clock k WHERE k.device = items.device AND items.taken_at BETWEEN k.from_ts AND k.to_ts ORDER BY k.from_ts DESC LIMIT 1)
            WHERE {where}
            """,
            arg);
    }

    /// <summary>
    /// The clocks that apply to these items, as the film carries them: every stretch of a device that covers at least one of its items (a selection across
    /// two trips can need two clocks for the same camera), the one that covers most items first.
    /// </summary>
    public IReadOnlyList<DeviceClockRow> ClocksFor(IEnumerable<long> ids)
    {
        var wanted = DeviceItems(ids, embeddings: false).Where(i => i.Device is not null && i.Taken is not null).ToList();
        var clocks = DeviceClocks();
        var used = new List<DeviceClockRow>();
        foreach (var group in wanted.GroupBy(i => i.Device!))
        {
            used.AddRange(clocks.Where(k => k.Device == group.Key)
                .Select(k => (Clock: k, Hits: group.Count(i => i.Taken >= k.From && i.Taken <= k.To)))
                .Where(x => x.Hits > 0).OrderByDescending(x => x.Hits).ThenBy(x => x.Clock.From).Select(x => x.Clock));
        }

        return used;
    }
}
