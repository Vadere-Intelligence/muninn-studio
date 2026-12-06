using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Muninn.Core.Library;

/// <summary>What «Recuerdos» keeps in the library file: the aesthetic score of each photo and the suggestions the person hid.</summary>
public sealed partial class LibraryStore
{
    /// <summary>
    /// Every photo and video that is still there, with just what the suggestions need (one lean query, then the faces, people and tags).
    /// Capture times are the local wall-clock seconds the library stores (see <c>CaptureClock</c>).
    /// </summary>
    public IReadOnlyList<MemoryItem> MemoryItems()
    {
        using var c = Open();
        var faces = new Dictionary<long, int>();
        var people = new Dictionary<long, List<long>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT f.item_id, f.person_id, p.name IS NOT NULL AND p.hidden=0 FROM faces f LEFT JOIN people p ON p.id=f.person_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var item = r.GetInt64(0);
                faces[item] = faces.GetValueOrDefault(item) + 1;
                if (!r.IsDBNull(1) && r.GetInt32(2) != 0)
                {
                    if (!people.TryGetValue(item, out var list))
                    {
                        people[item] = list = new List<long>();
                    }

                    var person = r.GetInt64(1);
                    if (!list.Contains(person))
                    {
                        list.Add(person);
                    }
                }
            }
        }

        var tags = new Dictionary<long, List<string>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT it.item_id, t.name FROM item_tags it JOIN tags t ON t.id=it.tag_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var item = r.GetInt64(0);
                if (!tags.TryGetValue(item, out var list))
                {
                    tags[item] = list = new List<string>();
                }

                list.Add(r.GetString(1));
            }
        }

        var items = new List<MemoryItem>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path, kind, COALESCE(taken_adj, taken_at, mtime), lat, lon, place, country, rating, aesthetic, motion FROM items WHERE missing=0";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                items.Add(new MemoryItem(
                    id,
                    r.GetString(1),
                    r.GetString(2),
                    r.GetInt64(3),
                    r.IsDBNull(4) ? null : r.GetDouble(4),
                    r.IsDBNull(5) ? null : r.GetDouble(5),
                    r.IsDBNull(6) ? null : r.GetString(6),
                    r.IsDBNull(7) ? null : r.GetString(7),
                    r.GetInt32(8),
                    r.IsDBNull(9) ? null : r.GetDouble(9),
                    faces.GetValueOrDefault(id),
                    people.TryGetValue(id, out var ps) ? ps : Array.Empty<long>(),
                    tags.TryGetValue(id, out var ts) ? ts : Array.Empty<string>(),
                    r.GetInt32(10) != 0));
            }
        }

        return items;
    }

    /// <summary>The named people (hidden clusters and unnamed faces stay out): id to name.</summary>
    public IReadOnlyDictionary<long, string> NamedPeople()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name FROM people WHERE hidden=0 AND name IS NOT NULL AND name<>''";
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<long, string>();
        while (r.Read())
        {
            map[r.GetInt64(0)] = r.GetString(1);
        }

        return map;
    }

    /// <summary>A short fingerprint of what the suggestions are computed from: the cache of the suggestions is good while it does not change.</summary>
    public string Revision()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT (SELECT COUNT(*) FROM items WHERE missing=0), (SELECT COALESCE(MAX(id), 0) FROM items), (SELECT COALESCE(SUM(ai + meta), 0) FROM items WHERE missing=0),
                   (SELECT COUNT(*) FROM items WHERE missing=0 AND aesthetic IS NOT NULL), (SELECT COALESCE(SUM(rating), 0) FROM items WHERE missing=0),
                   (SELECT COUNT(*) FROM faces), (SELECT COUNT(*) FROM people WHERE hidden=0 AND name IS NOT NULL), (SELECT COALESCE(SUM(LENGTH(name)), 0) FROM people),
                   (SELECT COUNT(*) FROM item_tags), (SELECT COUNT(*) FROM memory_dismissed),
                   (SELECT COUNT(*) + COALESCE(SUM(offset_seconds + from_ts), 0) FROM device_clock)
            """;
        using var r = cmd.ExecuteReader();
        r.Read();
        var parts = new string[r.FieldCount];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = r.GetInt64(i).ToString(CultureInfo.InvariantCulture);
        }

        return string.Join('/', parts);
    }

    /// <summary>Photos analysed (they have a hash) whose aesthetic score is not stored yet, to be filled in from the analysis cache.</summary>
    public IReadOnlyList<(long Id, string Hash)> PendingAesthetics(int limit)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, hash FROM items WHERE missing=0 AND kind='photo' AND ai=1 AND hash IS NOT NULL AND aesthetic IS NULL LIMIT @n";
        cmd.Parameters.AddWithValue("@n", limit);
        using var r = cmd.ExecuteReader();
        var rows = new List<(long, string)>();
        while (r.Read())
        {
            rows.Add((r.GetInt64(0), r.GetString(1)));
        }

        return rows;
    }

    /// <summary>Stores the aesthetic score of photos (NaN marks «no score»: stored as 0 so the photo is not asked for again).</summary>
    public void SetAesthetics(IEnumerable<(long Id, double Score)> scores)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (id, score) in scores)
        {
            Run(c, "UPDATE items SET aesthetic=@a WHERE id=@i", ("@a", double.IsNaN(score) ? 0.0 : score), ("@i", id));
        }

        tx.Commit();
    }

    // ---------- «No me interesa» ----------

    /// <summary>Hides a suggestion for good. The kind, subject and day range travel with the key so the same memory is still hidden when a rescan moves its edges a little.</summary>
    public void DismissMemory(MemoryDismissal d)
    {
        using var c = Open();
        Run(
            c,
            "INSERT INTO memory_dismissed(key, kind, subject, from_day, to_day, dismissed_at) VALUES(@k, @kind, @s, @f, @t, @at) ON CONFLICT(key) DO NOTHING",
            ("@k", d.Key), ("@kind", d.Kind), ("@s", d.Subject), ("@f", d.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("@t", d.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("@at", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    }

    public IReadOnlyList<MemoryDismissal> DismissedMemories()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, kind, subject, from_day, to_day FROM memory_dismissed ORDER BY dismissed_at";
        using var r = cmd.ExecuteReader();
        var rows = new List<MemoryDismissal>();
        while (r.Read())
        {
            rows.Add(new MemoryDismissal(
                r.GetString(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                DateOnly.ParseExact(r.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateOnly.ParseExact(r.GetString(4), "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        return rows;
    }

    /// <summary>Brings back every hidden suggestion (used by tests and by a future «Restablecer»).</summary>
    public int ClearDismissedMemories()
    {
        using var c = Open();
        return Run(c, "DELETE FROM memory_dismissed");
    }
}
