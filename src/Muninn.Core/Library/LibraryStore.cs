using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Muninn.Core.Media;

namespace Muninn.Core.Library;

public sealed record ScanResult(int Added, int Changed, int Missing, int Total);

public sealed record PendingItem(long Id, string Path, string Kind, long Size, long Mtime);

public sealed record FaceInput(float X, float Y, float W, float H, float[] Embedding);

public sealed record FaceRow(long Id, long ItemId, float[] Embedding);

public sealed record CentroidRow(long Id, string? Name, float[] Centroid, int Count);

public sealed record LibraryCounts(int Items, int Photos, int Videos, int People, int Named, int Tags, int Albums, int Pending, int PendingAi, int TakeoutDates = 0, int TakeoutPlaces = 0, int MotionPhotos = 0);

/// <summary>
/// The persistent library: one SQLite file with the watched folders, the items found in them (incremental by path + size + mtime), their metadata,
/// CLIP embeddings, faces and people, user tags, stars, albums and the camera-import ledger. Every call opens its own pooled connection, so the
/// background indexer and the requests of the UI never share one.
/// </summary>
public sealed partial class LibraryStore : IDisposable
{
    private const int SchemaVersion = 5;
    private readonly string _connectionString;

    public LibraryStore(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path, Mode = SqliteOpenMode.ReadWriteCreate, DefaultTimeout = 30 }.ToString();
        EnsureSchema();
    }

    public string Path { get; }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Run(c, "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 30000;");
        return c;
    }

    private void EnsureSchema()
    {
        using var c = new SqliteConnection(_connectionString);
        c.Open();
        Run(c, "PRAGMA journal_mode = WAL;");
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version >= SchemaVersion)
        {
            return;
        }

        Run(c, """
            CREATE TABLE IF NOT EXISTS folders(
              id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, added_at INTEGER NOT NULL, scanned_at INTEGER);
            CREATE TABLE IF NOT EXISTS items(
              id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, folder_id INTEGER REFERENCES folders(id) ON DELETE CASCADE,
              kind TEXT NOT NULL, size INTEGER NOT NULL, mtime INTEGER NOT NULL, added_at INTEGER NOT NULL,
              taken_at INTEGER, taken_source TEXT, width INTEGER NOT NULL DEFAULT 0, height INTEGER NOT NULL DEFAULT 0, duration REAL NOT NULL DEFAULT 0,
              lat REAL, lon REAL, place TEXT, place_norm TEXT, country TEXT,
              rating INTEGER NOT NULL DEFAULT 0, hash TEXT, meta INTEGER NOT NULL DEFAULT 0, ai INTEGER NOT NULL DEFAULT 0,
              embedding BLOB, missing INTEGER NOT NULL DEFAULT 0, description TEXT, takeout INTEGER NOT NULL DEFAULT 0, motion INTEGER NOT NULL DEFAULT 0, aesthetic REAL, device TEXT, taken_adj INTEGER);
            CREATE INDEX IF NOT EXISTS items_taken ON items(taken_at);
            CREATE INDEX IF NOT EXISTS items_folder ON items(folder_id);
            CREATE TABLE IF NOT EXISTS tags(id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE);
            CREATE TABLE IF NOT EXISTS item_tags(
              item_id INTEGER NOT NULL REFERENCES items(id) ON DELETE CASCADE, tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
              PRIMARY KEY(item_id, tag_id));
            CREATE TABLE IF NOT EXISTS people(
              id INTEGER PRIMARY KEY, name TEXT COLLATE NOCASE, centroid BLOB, count INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS faces(
              id INTEGER PRIMARY KEY, item_id INTEGER NOT NULL REFERENCES items(id) ON DELETE CASCADE,
              person_id INTEGER REFERENCES people(id) ON DELETE SET NULL, embedding BLOB NOT NULL, x REAL, y REAL, w REAL, h REAL);
            CREATE INDEX IF NOT EXISTS faces_item ON faces(item_id);
            CREATE INDEX IF NOT EXISTS faces_person ON faces(person_id);
            CREATE TABLE IF NOT EXISTS albums(
              id INTEGER PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL, filter TEXT, created_at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS album_items(
              album_id INTEGER NOT NULL REFERENCES albums(id) ON DELETE CASCADE, item_id INTEGER NOT NULL REFERENCES items(id) ON DELETE CASCADE,
              position INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(album_id, item_id));
            CREATE TABLE IF NOT EXISTS imported(key TEXT PRIMARY KEY, hash TEXT, dest TEXT, imported_at INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS imported_hash ON imported(hash);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS devices(key TEXT PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS device_clock(
              device TEXT NOT NULL, from_ts INTEGER NOT NULL, to_ts INTEGER NOT NULL, name TEXT NOT NULL, offset_seconds INTEGER NOT NULL,
              drift REAL NOT NULL DEFAULT 0, anchor INTEGER NOT NULL DEFAULT 0, reference INTEGER NOT NULL DEFAULT 0, origin TEXT NOT NULL DEFAULT 'auto',
              PRIMARY KEY(device, from_ts));
            CREATE TABLE IF NOT EXISTS memory_dismissed(
              key TEXT PRIMARY KEY, kind TEXT NOT NULL, subject TEXT, from_day TEXT NOT NULL, to_day TEXT NOT NULL, dismissed_at INTEGER NOT NULL);
            """);
        // the steps of an upgrade and the new version go in together: a crash halfway leaves the old version and none of its columns, never a half-done
        // schema that fails with «duplicate column name» at the next start
        using var upgrade = c.BeginTransaction();
        if (version == 1)
        {
            // library of the first schema: the Google Takeout columns are new
            Run(c, "ALTER TABLE items ADD COLUMN description TEXT;");
            Run(c, "ALTER TABLE items ADD COLUMN takeout INTEGER NOT NULL DEFAULT 0;");
        }

        if (version is 1 or 2)
        {
            // motion photos (Samsung, Google, Live Photos) are told apart when the metadata is read: the photos read again once
            Run(c, "ALTER TABLE items ADD COLUMN motion INTEGER NOT NULL DEFAULT 0;");
            Run(c, "UPDATE items SET meta=0 WHERE kind='photo' AND missing=0;");
        }

        if (version is 1 or 2 or 3)
        {
            // the aesthetic score of each photo (what «Recuerdos» ranks and picks covers with); filled in later from the analysis cache
            Run(c, "ALTER TABLE items ADD COLUMN aesthetic REAL;");
        }

        if (version is 1 or 2 or 3 or 4)
        {
            // which device took each photo (read lazily, or when the metadata is read again) and the capture time once the device's clock is corrected
            Run(c, "ALTER TABLE items ADD COLUMN device TEXT;");
            Run(c, "ALTER TABLE items ADD COLUMN taken_adj INTEGER;");
        }

        Run(c, "CREATE INDEX IF NOT EXISTS items_device ON items(device);");
        Run(c, $"PRAGMA user_version = {SchemaVersion};");
        upgrade.Commit();
    }

    // ---------- plumbing ----------

    private static void Bind(SqliteCommand cmd, (string Name, object? Value)[] args)
    {
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
    }

    internal static int Run(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        Bind(cmd, args);
        return cmd.ExecuteNonQuery();
    }

    internal static object? Scalar(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        Bind(cmd, args);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private static long ToLong(object? v) => v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);

    public static byte[] ToBlob(float[] v)
    {
        var bytes = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static float[] FromBlob(byte[] b)
    {
        var v = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, v, 0, v.Length * 4);
        return v;
    }

    private static string NormalisePath(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        return full.Length > 1 ? full.TrimEnd('/') : full;
    }

    // ---------- settings ----------

    public string? GetSetting(string key)
    {
        using var c = Open();
        return Scalar(c, "SELECT value FROM settings WHERE key=@k", ("@k", key)) as string;
    }

    public void SetSetting(string key, string? value)
    {
        using var c = Open();
        if (value is null)
        {
            Run(c, "DELETE FROM settings WHERE key=@k", ("@k", key));
            return;
        }

        Run(c, "INSERT INTO settings(key,value) VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=@v", ("@k", key), ("@v", value));
    }

    // ---------- watched folders ----------

    public long AddFolder(string path)
    {
        var full = NormalisePath(path);
        using var c = Open();
        Run(c, "INSERT OR IGNORE INTO folders(path, added_at) VALUES(@p, @t)", ("@p", full), ("@t", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        return ToLong(Scalar(c, "SELECT id FROM folders WHERE path=@p", ("@p", full)));
    }

    /// <summary>Stops watching the folder and forgets what the library knew about its files (tags and stars of those files go too; the files stay on disk).</summary>
    public bool RemoveFolder(string path)
    {
        using var c = Open();
        return Run(c, "DELETE FROM folders WHERE path=@p", ("@p", NormalisePath(path))) > 0;
    }

    public IReadOnlyList<LibraryFolder> Folders()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT f.id, f.path, f.added_at, f.scanned_at, COUNT(i.id), COALESCE(SUM(i.meta=0), 0), COALESCE(SUM(i.kind='photo' AND i.ai=0), 0)
            FROM folders f LEFT JOIN items i ON i.folder_id=f.id AND i.missing=0 GROUP BY f.id ORDER BY f.path
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<LibraryFolder>();
        while (r.Read())
        {
            var path = r.GetString(1);
            list.Add(new LibraryFolder(r.GetInt64(0), path, r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt64(3), r.GetInt32(4), Directory.Exists(path), r.GetInt32(5), r.GetInt32(6)));
        }

        return list;
    }

    // ---------- scanning ----------

    /// <summary>Looks at the folder and brings the item list up to date. Only path + size + mtime are read: a file that did not change is not touched.</summary>
    public ScanResult ScanFolder(long folderId, CancellationToken ct = default)
    {
        using var c = Open();
        var folderPath = Scalar(c, "SELECT path FROM folders WHERE id=@i", ("@i", folderId)) as string;
        if (folderPath is null)
        {
            return new ScanResult(0, 0, 0, 0);
        }

        // Watched folders can be nested (~/Pictures and the camera import's ~/Pictures/Muninn). The items are loaded by path, not
        // by owner, so both scans see the same rows, and each item belongs to the innermost watched folder that holds it.
        var prefix = WithSeparator(folderPath);
        var watched = new List<(long Id, string Prefix)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path FROM folders";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                watched.Add((r.GetInt64(0), WithSeparator(r.GetString(1))));
            }
        }

        long OwnerOf(string file)
        {
            var owner = (Id: folderId, Length: prefix.Length);
            foreach (var w in watched)
            {
                if (w.Prefix.Length > owner.Length && file.StartsWith(w.Prefix, StringComparison.Ordinal))
                {
                    owner = (w.Id, w.Prefix.Length);
                }
            }

            return owner.Id;
        }

        var known = new Dictionary<string, (long Id, long Size, long Mtime, bool Missing, long Folder)>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path, size, mtime, missing, folder_id FROM items WHERE folder_id=@f OR substr(path, 1, length(@pre))=@pre";
            cmd.Parameters.AddWithValue("@f", folderId);
            cmd.Parameters.AddWithValue("@pre", prefix);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                known[r.GetString(1)] = (r.GetInt64(0), r.GetInt64(2), r.GetInt64(3), r.GetInt32(4) != 0, r.IsDBNull(5) ? -1 : r.GetInt64(5));
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        int added = 0, changed = 0;
        if (Directory.Exists(folderPath))
        {
            // A folder that exists but cannot be read is not an empty folder: leave its items as they are.
            if (SafeFindMedia(folderPath) is not { } found)
            {
                return new ScanResult(0, 0, 0, known.Count(k => !k.Value.Missing));
            }

            using var tx = c.BeginTransaction();
            foreach (var file in found)
            {
                ct.ThrowIfCancellationRequested();
                FileInfo info;
                try
                {
                    info = new FileInfo(file);
                    if (!info.Exists)
                    {
                        continue;
                    }
                }
                catch (IOException)
                {
                    continue;
                }

                seen.Add(file);
                var mtime = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero).ToUnixTimeSeconds();
                var owner = OwnerOf(file);
                if (known.TryGetValue(file, out var was))
                {
                    if (was.Folder != owner)
                    {
                        Run(c, "UPDATE items SET folder_id=@f WHERE id=@i", ("@f", owner), ("@i", was.Id));
                    }

                    if (was.Size != info.Length || was.Mtime != mtime)
                    {
                        Run(c, "UPDATE items SET size=@s, mtime=@m, meta=0, ai=0, hash=NULL, embedding=NULL, aesthetic=NULL, missing=0 WHERE id=@i", ("@s", info.Length), ("@m", mtime), ("@i", was.Id));
                        Run(c, "DELETE FROM faces WHERE item_id=@i", ("@i", was.Id));
                        changed++;
                    }
                    else if (was.Missing)
                    {
                        Run(c, "UPDATE items SET missing=0 WHERE id=@i", ("@i", was.Id));
                    }

                    continue;
                }

                Run(
                    c,
                    "INSERT INTO items(path, folder_id, kind, size, mtime, added_at) VALUES(@p, @f, @k, @s, @m, @t) ON CONFLICT(path) DO UPDATE SET folder_id=@f, missing=0",
                    ("@p", file), ("@f", owner), ("@k", MediaProbe.IsVideo(file) ? "video" : "photo"), ("@s", info.Length), ("@m", mtime), ("@t", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
                added++;
            }

            tx.Commit();
        }

        var gone = known.Where(k => !seen.Contains(k.Key) && !k.Value.Missing).Select(k => k.Value.Id).ToList();
        if (gone.Count > 0)
        {
            using var tx = c.BeginTransaction();
            foreach (var id in gone)
            {
                Run(c, "UPDATE items SET missing=1 WHERE id=@i", ("@i", id));
            }

            tx.Commit();
        }

        Run(c, "UPDATE folders SET scanned_at=@t WHERE id=@i", ("@t", DateTimeOffset.UtcNow.ToUnixTimeSeconds()), ("@i", folderId));
        return new ScanResult(added, changed, gone.Count, seen.Count);
    }

    private static string WithSeparator(string folder)
    {
        return folder.EndsWith(System.IO.Path.DirectorySeparatorChar) || folder.EndsWith(System.IO.Path.AltDirectorySeparatorChar)
            ? folder
            : folder + System.IO.Path.DirectorySeparatorChar;
    }

    /// <summary>The media under <paramref name="folder"/>, or null when the folder itself cannot be read (unreadable subfolders are skipped).</summary>
    private static List<string>? SafeFindMedia(string folder)
    {
        try
        {
            return MediaProbe.FindMedia(folder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---------- work queue of the indexer ----------

    /// <param name="folder">Only what is in this folder. Without it, everything.</param>
    public IReadOnlyList<PendingItem> PendingMetadata(int limit, string? folder = null)
    {
        return Pending("meta=0", limit, folder);
    }

    /// <summary>How many items still need their metadata, and how many photos their analysis.</summary>
    public (int Metadata, int Ai) CountPending(string? folder = null)
    {
        using var c = Open();
        int Count(string where)
        {
            return (int)ToLong(Scalar(c, $"SELECT COUNT(*) FROM items WHERE missing=0 AND {where} AND {InFolder}", ("@pre", Prefix(folder))));
        }

        return (Count("meta=0"), Count("kind='photo' AND ai=0"));
    }

    private const string InFolder = "substr(path, 1, length(@pre))=@pre";

    private static string Prefix(string? folder) => folder is null ? string.Empty : WithSeparator(NormalisePath(folder));

    /// <summary>Photos that still need their CLIP embedding and faces (<c>ai=0</c>).</summary>
    /// <param name="skip">Items to leave out (those that failed for a passing reason earlier in this run; they stay pending for the next one).</param>
    /// <param name="folder">Only what is in this folder. Without it, everything.</param>
    public IReadOnlyList<PendingItem> PendingAi(int limit, IReadOnlyCollection<long>? skip = null, string? folder = null)
    {
        var where = "meta=1 AND ai=0 AND kind='photo'";
        if (skip is { Count: > 0 })
        {
            where += " AND id NOT IN (" + string.Join(',', skip.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ")";
        }

        return Pending(where, limit, folder);
    }

    private IReadOnlyList<PendingItem> Pending(string where, int limit, string? folder)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT id, path, kind, size, mtime FROM items WHERE missing=0 AND {where} AND {InFolder} ORDER BY COALESCE(taken_adj, taken_at, mtime) DESC, id LIMIT @l";
        cmd.Parameters.AddWithValue("@pre", Prefix(folder));
        cmd.Parameters.AddWithValue("@l", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<PendingItem>();
        while (r.Read())
        {
            list.Add(new PendingItem(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4)));
        }

        return list;
    }

    public sealed record Metadata(long Id, long? TakenAt, string? TakenSource, int Width, int Height, double Duration, double? Lat, double? Lon, string? Place, string? Country, Takeout? FromTakeout = null, bool Motion = false, string? Device = null, string? DeviceName = null);

    /// <summary>What a Google Takeout sidecar contributed to an item: which values came from it (<see cref="Flags"/>: 1 date, 2 place), its description, starred, people.</summary>
    public sealed record Takeout(int Flags, string? Description, bool Favourite, IReadOnlyList<string> People);

    public void SetMetadata(IEnumerable<Metadata> batch)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var touched = new List<long>();
        foreach (var m in batch)
        {
            touched.Add(m.Id);
            Run(
                c,
                "UPDATE items SET taken_at=@t, taken_source=@ts, width=@w, height=@h, duration=@d, lat=@lat, lon=@lon, place=@pl, place_norm=@pn, country=@co, motion=@mo, meta=1 WHERE id=@i",
                ("@t", m.TakenAt), ("@ts", m.TakenSource), ("@w", m.Width), ("@h", m.Height), ("@d", m.Duration), ("@lat", m.Lat), ("@lon", m.Lon),
                ("@pl", m.Place), ("@pn", m.Place is null ? null : TextFold.Fold(m.Place + " " + m.Country)), ("@co", m.Country), ("@mo", m.Motion ? 1 : 0), ("@i", m.Id));
            if (m.Device is not null)
            {
                SetDeviceCore(c, m.Id, m.Device, m.DeviceName);
            }

            if (m.FromTakeout is { } t)
            {
                Run(c, "UPDATE items SET takeout=@f, description=@d, rating=CASE WHEN @fav=1 AND rating=0 THEN 5 ELSE rating END WHERE id=@i", ("@f", t.Flags), ("@d", t.Description), ("@fav", t.Favourite ? 1 : 0), ("@i", m.Id));
                foreach (var person in t.People)
                {
                    Run(c, "INSERT OR IGNORE INTO tags(name) VALUES(@n)", ("@n", person));
                    Run(c, "INSERT OR IGNORE INTO item_tags(item_id, tag_id) SELECT @i, id FROM tags WHERE name=@n", ("@i", m.Id), ("@n", person));
                }
            }
        }

        // a new capture time or device: the corrected time of these items again
        foreach (var m in touched)
        {
            RecomputeAdjusted(c, "id=@k", ("@k", m));
        }

        tx.Commit();
    }

    /// <summary>Stores the result of the analysis of one photo. <paramref name="embedding"/> may be null (no model): the photo is then marked as done without it.</summary>
    public void SetAnalysis(long id, string? hash, float[]? embedding, IReadOnlyList<FaceInput> faces, int state = 1)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        Run(c, "UPDATE items SET hash=@h, embedding=@e, ai=@a WHERE id=@i", ("@h", hash), ("@e", embedding is null ? null : ToBlob(embedding)), ("@a", state), ("@i", id));
        Run(c, "DELETE FROM faces WHERE item_id=@i", ("@i", id));
        foreach (var f in faces)
        {
            Run(c, "INSERT INTO faces(item_id, embedding, x, y, w, h) VALUES(@i, @e, @x, @y, @w, @h)", ("@i", id), ("@e", ToBlob(f.Embedding)), ("@x", f.X), ("@y", f.Y), ("@w", f.W), ("@h", f.H));
        }

        tx.Commit();
    }

    public LibraryCounts Counts()
    {
        using var c = Open();
        int Count(string sql) => (int)ToLong(Scalar(c, sql));
        return new LibraryCounts(
            Count("SELECT COUNT(*) FROM items WHERE missing=0"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND kind='photo'"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND kind='video'"),
            Count("SELECT COUNT(*) FROM people WHERE hidden=0 AND EXISTS(SELECT 1 FROM faces f WHERE f.person_id=people.id)"),
            Count("SELECT COUNT(*) FROM people WHERE hidden=0 AND name IS NOT NULL AND EXISTS(SELECT 1 FROM faces f WHERE f.person_id=people.id)"),
            Count("SELECT COUNT(DISTINCT tag_id) FROM item_tags"),
            Count("SELECT COUNT(*) FROM albums"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND meta=0"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND kind='photo' AND ai=0"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND (takeout & 1)=1"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND (takeout & 2)=2"),
            Count("SELECT COUNT(*) FROM items WHERE missing=0 AND kind='photo' AND motion=1"));
    }

    // ---------- querying ----------

    private static (string Where, List<(string, object?)> Args) WhereOf(LibraryFilter f)
    {
        var sb = new StringBuilder("i.missing=0");
        var args = new List<(string, object?)>();
        var n = 0;
        string P(object? value)
        {
            var name = "@p" + n++;
            args.Add((name, value));
            return name;
        }

        if (f.Kind is "photo" or "video")
        {
            sb.Append(" AND i.kind=").Append(P(f.Kind));
        }

        if (f.MinRating > 0)
        {
            sb.Append(" AND i.rating>=").Append(P(Math.Clamp(f.MinRating, 1, 5)));
        }

        if (DateTime.TryParseExact(f.From, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var from))
        {
            sb.Append(" AND COALESCE(i.taken_adj, i.taken_at, i.mtime)>=").Append(P(new DateTimeOffset(from, TimeSpan.Zero).ToUnixTimeSeconds()));
        }

        if (DateTime.TryParseExact(f.To, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var to))
        {
            sb.Append(" AND COALESCE(i.taken_adj, i.taken_at, i.mtime)<").Append(P(new DateTimeOffset(to.AddDays(1), TimeSpan.Zero).ToUnixTimeSeconds()));
        }

        if (f.Years.Count > 0)
        {
            sb.Append(" AND CAST(strftime('%Y', COALESCE(i.taken_adj, i.taken_at, i.mtime), 'unixepoch') AS INTEGER) IN (").Append(string.Join(",", f.Years.Select(y => P(y)))).Append(')');
        }

        if (f.Months.Count > 0)
        {
            sb.Append(" AND CAST(strftime('%m', COALESCE(i.taken_adj, i.taken_at, i.mtime), 'unixepoch') AS INTEGER) IN (").Append(string.Join(",", f.Months.Select(m => P(m)))).Append(')');
        }

        if (f.Days.Count > 0)
        {
            sb.Append(" AND CAST(strftime('%d', COALESCE(i.taken_adj, i.taken_at, i.mtime), 'unixepoch') AS INTEGER) IN (").Append(string.Join(",", f.Days.Select(d => P(d)))).Append(')');
        }

        if (!string.IsNullOrWhiteSpace(f.Place))
        {
            var like = TextFold.Fold(f.Place.Trim()).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            sb.Append(" AND i.place_norm LIKE ").Append(P("%" + like + "%")).Append(" ESCAPE '\\'");
        }

        foreach (var person in f.People)
        {
            sb.Append(" AND EXISTS(SELECT 1 FROM faces fa WHERE fa.item_id=i.id AND fa.person_id=").Append(P(person)).Append(')');
        }

        foreach (var tag in f.Tags.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            sb.Append(" AND EXISTS(SELECT 1 FROM item_tags it JOIN tags t ON t.id=it.tag_id WHERE it.item_id=i.id AND t.name=").Append(P(tag.Trim())).Append(" COLLATE NOCASE)");
        }

        if (f.AlbumId is { } album)
        {
            sb.Append(" AND i.id IN (SELECT item_id FROM album_items WHERE album_id=").Append(P(album)).Append(')');
        }

        if (f.FolderId is { } folder)
        {
            sb.Append(" AND i.folder_id=").Append(P(folder));
        }

        return (sb.ToString(), args);
    }

    /// <summary>The items that pass the filter, in the filter's order (the free <see cref="LibraryFilter.Text"/> is the business of the search layer).</summary>
    public IReadOnlyList<LibraryRow> Query(LibraryFilter filter, int limit = 100_000)
    {
        var (where, args) = WhereOf(filter);
        var order = filter.Sort switch
        {
            "date-asc" => "COALESCE(i.taken_adj, i.taken_at, i.mtime) ASC, i.id ASC",
            "rating" => "i.rating DESC, COALESCE(i.taken_adj, i.taken_at, i.mtime) DESC, i.id DESC",
            "name" => "i.path COLLATE NOCASE ASC",
            _ => "COALESCE(i.taken_adj, i.taken_at, i.mtime) DESC, i.id DESC",
        };
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT i.id, i.path, i.kind, COALESCE(i.taken_adj, i.taken_at, i.mtime), i.width, i.height, i.duration, i.rating, i.place IS NOT NULL, i.motion FROM items i WHERE {where} ORDER BY {order} LIMIT @limit";
        Bind(cmd, args.ToArray());
        cmd.Parameters.AddWithValue("@limit", limit);
        using var r = cmd.ExecuteReader();
        var rows = new List<LibraryRow>();
        while (r.Read())
        {
            rows.Add(new LibraryRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt64(3), r.GetInt32(4), r.GetInt32(5), r.GetDouble(6), r.GetInt32(7), r.GetInt32(8) != 0, null, r.GetInt32(9) != 0));
        }

        return rows;
    }

    public Dictionary<long, float[]> Embeddings(IEnumerable<long> ids)
    {
        var result = new Dictionary<long, float[]>();
        using var c = Open();
        foreach (var chunk in ids.Chunk(500))
        {
            using var cmd = c.CreateCommand();
            var names = chunk.Select((_, k) => "@e" + k).ToArray();
            cmd.CommandText = $"SELECT id, embedding FROM items WHERE embedding IS NOT NULL AND id IN ({string.Join(",", names)})";
            for (var k = 0; k < chunk.Length; k++)
            {
                cmd.Parameters.AddWithValue(names[k], chunk[k]);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result[r.GetInt64(0)] = FromBlob((byte[])r[1]);
            }
        }

        return result;
    }

    public IReadOnlyList<string> Paths(IEnumerable<long> ids)
    {
        var order = new Dictionary<long, string>();
        using var c = Open();
        foreach (var chunk in ids.Chunk(500))
        {
            using var cmd = c.CreateCommand();
            var names = chunk.Select((_, k) => "@e" + k).ToArray();
            cmd.CommandText = $"SELECT id, path FROM items WHERE id IN ({string.Join(",", names)})";
            for (var k = 0; k < chunk.Length; k++)
            {
                cmd.Parameters.AddWithValue(names[k], chunk[k]);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                order[r.GetInt64(0)] = r.GetString(1);
            }
        }

        return ids.Where(order.ContainsKey).Select(i => order[i]).ToList();
    }

    public LibraryItemDetail? Detail(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, kind, size, COALESCE(taken_adj, taken_at, mtime), taken_source, width, height, duration, lat, lon, place, country, rating, ai, description, motion FROM items WHERE id=@i";
        cmd.Parameters.AddWithValue("@i", id);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        var path = r.GetString(0);
        var kind = r.GetString(1);
        var size = r.GetInt64(2);
        long? taken = r.IsDBNull(3) ? null : r.GetInt64(3);
        var source = r.IsDBNull(4) ? null : r.GetString(4);
        int w = r.GetInt32(5), h = r.GetInt32(6);
        var duration = r.GetDouble(7);
        double? lat = r.IsDBNull(8) ? null : r.GetDouble(8), lon = r.IsDBNull(9) ? null : r.GetDouble(9);
        var place = r.IsDBNull(10) ? null : r.GetString(10);
        var country = r.IsDBNull(11) ? null : r.GetString(11);
        int rating = r.GetInt32(12), ai = r.GetInt32(13);
        var description = r.IsDBNull(14) ? null : r.GetString(14);
        var motion = r.GetInt32(15) != 0;
        r.Close();

        var tags = new List<string>();
        using (var t = c.CreateCommand())
        {
            t.CommandText = "SELECT t.name FROM item_tags it JOIN tags t ON t.id=it.tag_id WHERE it.item_id=@i ORDER BY t.name";
            t.Parameters.AddWithValue("@i", id);
            using var tr = t.ExecuteReader();
            while (tr.Read())
            {
                tags.Add(tr.GetString(0));
            }
        }

        var faces = new List<LibraryFaceRef>();
        using (var fc = c.CreateCommand())
        {
            fc.CommandText = "SELECT f.id, f.person_id, p.name, f.x, f.y, f.w, f.h FROM faces f LEFT JOIN people p ON p.id=f.person_id WHERE f.item_id=@i AND (p.hidden IS NULL OR p.hidden=0) ORDER BY f.x";
            fc.Parameters.AddWithValue("@i", id);
            using var fr = fc.ExecuteReader();
            while (fr.Read())
            {
                faces.Add(new LibraryFaceRef(fr.GetInt64(0), fr.IsDBNull(1) ? null : fr.GetInt64(1), fr.IsDBNull(2) ? null : fr.GetString(2), fr.GetDouble(3), fr.GetDouble(4), fr.GetDouble(5), fr.GetDouble(6)));
            }
        }

        return new LibraryItemDetail(id, path, kind, size, taken, source, w, h, duration, lat, lon, place, country, rating, tags, faces, ai == 1, description, motion);
    }

    // ---------- stars and tags ----------

    public int SetRating(IEnumerable<long> ids, int rating)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var n = 0;
        foreach (var id in ids)
        {
            n += Run(c, "UPDATE items SET rating=@r WHERE id=@i", ("@r", Math.Clamp(rating, 0, 5)), ("@i", id));
        }

        tx.Commit();
        return n;
    }

    public void ChangeTags(IEnumerable<long> ids, IEnumerable<string> add, IEnumerable<string> remove)
    {
        var addNames = add.Select(CleanTag).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var removeNames = remove.Select(CleanTag).Where(t => t.Length > 0).ToList();
        var idList = ids.ToList();
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var name in addNames)
        {
            Run(c, "INSERT OR IGNORE INTO tags(name) VALUES(@n)", ("@n", name));
            var tag = ToLong(Scalar(c, "SELECT id FROM tags WHERE name=@n", ("@n", name)));
            foreach (var id in idList)
            {
                Run(c, "INSERT OR IGNORE INTO item_tags(item_id, tag_id) VALUES(@i, @t)", ("@i", id), ("@t", tag));
            }
        }

        foreach (var name in removeNames)
        {
            foreach (var id in idList)
            {
                Run(c, "DELETE FROM item_tags WHERE item_id=@i AND tag_id IN (SELECT id FROM tags WHERE name=@n)", ("@i", id), ("@n", name));
            }
        }

        Run(c, "DELETE FROM tags WHERE id NOT IN (SELECT DISTINCT tag_id FROM item_tags)");
        tx.Commit();
    }

    /// <summary>A tag as it is kept.</summary>
    public static string CleanTag(string t) => string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart('#');

    public IReadOnlyList<LibraryCount> TagCounts()
    {
        return Counted("SELECT t.name, COUNT(*) FROM item_tags it JOIN tags t ON t.id=it.tag_id JOIN items i ON i.id=it.item_id AND i.missing=0 GROUP BY t.id ORDER BY COUNT(*) DESC, t.name");
    }

    public IReadOnlyList<LibraryCount> PlaceCounts(int limit = 60)
    {
        return Counted($"SELECT place, COUNT(*) FROM items WHERE missing=0 AND place IS NOT NULL GROUP BY place ORDER BY COUNT(*) DESC, place LIMIT {limit}");
    }

    public IReadOnlyList<LibraryCount> YearCounts()
    {
        return Counted("SELECT strftime('%Y', COALESCE(taken_adj, taken_at, mtime), 'unixepoch'), COUNT(*) FROM items WHERE missing=0 GROUP BY 1 ORDER BY 1 DESC");
    }

    private IReadOnlyList<LibraryCount> Counted(string sql)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<LibraryCount>();
        while (r.Read())
        {
            list.Add(new LibraryCount(r.GetString(0), r.GetInt32(1)));
        }

        return list;
    }

    // ---------- people ----------

    public IReadOnlyList<LibraryPerson> People(bool includeHidden = false)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT p.id, p.name, COUNT(DISTINCT f.item_id) AS n
            FROM people p JOIN faces f ON f.person_id=p.id JOIN items i ON i.id=f.item_id AND i.missing=0
            {(includeHidden ? string.Empty : "WHERE p.hidden=0")}
            GROUP BY p.id ORDER BY (p.name IS NULL), n DESC, p.id
            """;
        var raw = new List<(long Id, string? Name, int Items)>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                raw.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetInt32(2)));
            }
        }

        var people = new List<LibraryPerson>();
        foreach (var (id, name, items) in raw)
        {
            using var s = c.CreateCommand();
            s.CommandText = "SELECT i.id, i.path, f.x, f.y, f.w, f.h FROM faces f JOIN items i ON i.id=f.item_id AND i.missing=0 WHERE f.person_id=@p ORDER BY f.w*f.h DESC LIMIT 1";
            s.Parameters.AddWithValue("@p", id);
            using var sr = s.ExecuteReader();
            if (sr.Read())
            {
                people.Add(new LibraryPerson(id, name, items, sr.GetInt64(0), sr.GetString(1), sr.GetDouble(2), sr.GetDouble(3), sr.GetDouble(4), sr.GetDouble(5)));
            }
            else
            {
                people.Add(new LibraryPerson(id, name, items, null, null, 0, 0, 0, 0));
            }
        }

        return people;
    }

    public IReadOnlyList<FaceRow> UnassignedFaces(int limit = 20_000)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, item_id, embedding FROM faces WHERE person_id IS NULL ORDER BY id LIMIT @l";
        cmd.Parameters.AddWithValue("@l", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<FaceRow>();
        while (r.Read())
        {
            list.Add(new FaceRow(r.GetInt64(0), r.GetInt64(1), FromBlob((byte[])r[2])));
        }

        return list;
    }

    public IReadOnlyList<CentroidRow> Centroids()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, centroid, count FROM people WHERE centroid IS NOT NULL";
        using var r = cmd.ExecuteReader();
        var list = new List<CentroidRow>();
        while (r.Read())
        {
            list.Add(new CentroidRow(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), FromBlob((byte[])r[2]), r.GetInt32(3)));
        }

        return list;
    }

    /// <summary>Gives the faces to a person (a new one when <paramref name="personId"/> is null) and stores the person's new centroid.</summary>
    public long AssignFaces(long? personId, IReadOnlyList<long> faceIds, float[] centroid, int count)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var id = personId ?? 0;
        if (personId is null)
        {
            Run(c, "INSERT INTO people(centroid, count) VALUES(@c, @n)", ("@c", ToBlob(centroid)), ("@n", count));
            id = ToLong(Scalar(c, "SELECT last_insert_rowid()"));
        }
        else
        {
            Run(c, "UPDATE people SET centroid=@c, count=@n WHERE id=@i", ("@c", ToBlob(centroid)), ("@n", count), ("@i", id));
        }

        foreach (var face in faceIds)
        {
            Run(c, "UPDATE faces SET person_id=@p WHERE id=@f", ("@p", id), ("@f", face));
        }

        tx.Commit();
        return id;
    }

    /// <summary>
    /// Names a person. When somebody else already has that name the two are the same person: their faces and centroids are joined and the
    /// surviving id is returned. An empty name takes the name off.
    /// </summary>
    public long NamePerson(long personId, string? name)
    {
        return NamePerson(personId, name, join: true)!.Value;
    }

    /// <summary>The name as it is kept: without the spaces that are not needed.</summary>
    public static string? PersonName(string? name)
    {
        return string.IsNullOrWhiteSpace(name) ? null : string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <param name="join">Without it nothing changes, and the answer is null, when somebody else already has that name: also somebody hidden, or whose photos are missing.</param>
    /// <inheritdoc cref="NamePerson(long, string)"/>
    public long? NamePerson(long personId, string? name, bool join)
    {
        var clean = PersonName(name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        long survivor = personId;
        if (clean is not null)
        {
            var other = Scalar(c, "SELECT id FROM people WHERE name=@n COLLATE NOCASE AND id<>@i ORDER BY count DESC LIMIT 1", ("@n", clean), ("@i", personId));
            if (other is not null)
            {
                if (!join)
                {
                    return null;
                }

                survivor = ToLong(other);
                MergeInto(c, personId, survivor);
                Run(c, "UPDATE people SET hidden=0 WHERE id=@i", ("@i", survivor));
                tx.Commit();
                return survivor;
            }
        }

        Run(c, "UPDATE people SET name=@n, hidden=0 WHERE id=@i", ("@n", clean), ("@i", survivor));
        tx.Commit();
        return survivor;
    }

    /// <summary>Joins person <paramref name="from"/> into <paramref name="into"/>.</summary>
    public void MergePeople(long from, long into)
    {
        if (from == into)
        {
            return;
        }

        using var c = Open();
        using var tx = c.BeginTransaction();
        MergeInto(c, from, into);
        tx.Commit();
    }

    private static void MergeInto(SqliteConnection c, long from, long into)
    {
        float[]? a = null, b = null;
        int na = 0, nb = 0;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, centroid, count FROM people WHERE id IN (@a, @b)";
            cmd.Parameters.AddWithValue("@a", from);
            cmd.Parameters.AddWithValue("@b", into);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = r.IsDBNull(1) ? null : FromBlob((byte[])r[1]);
                if (r.GetInt64(0) == from)
                {
                    a = v;
                    na = r.GetInt32(2);
                }
                else
                {
                    b = v;
                    nb = r.GetInt32(2);
                }
            }
        }

        Run(c, "UPDATE faces SET person_id=@into WHERE person_id=@from", ("@into", into), ("@from", from));
        if (a is not null && b is not null && a.Length == b.Length)
        {
            var sum = new float[a.Length];
            for (var k = 0; k < sum.Length; k++)
            {
                sum[k] = (a[k] * na) + (b[k] * nb);
            }

            Run(c, "UPDATE people SET centroid=@c, count=@n WHERE id=@i", ("@c", ToBlob(Normalise(sum))), ("@n", na + nb), ("@i", into));
        }

        Run(c, "DELETE FROM people WHERE id=@from", ("@from", from));
    }

    public static float[] Normalise(float[] v)
    {
        double sum = 0;
        foreach (var x in v)
        {
            sum += (double)x * x;
        }

        var norm = (float)Math.Sqrt(sum);
        if (norm < 1e-9f)
        {
            return v;
        }

        return v.Select(x => x / norm).ToArray();
    }

    /// <summary>«Not a person» (a poster, a statue): the cluster disappears from the lists and keeps swallowing its look-alikes.</summary>
    public void HidePerson(long personId)
    {
        using var c = Open();
        Run(c, "UPDATE people SET hidden=1, name=NULL WHERE id=@i", ("@i", personId));
    }

    // ---------- albums ----------

    public long CreateAlbum(string name, string kind, LibraryFilter? filter, IEnumerable<long>? ids)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        Run(c, "INSERT INTO albums(name, kind, filter, created_at) VALUES(@n, @k, @f, @t)", ("@n", name.Trim()), ("@k", kind == "smart" ? "smart" : "manual"), ("@f", kind == "smart" ? filter?.ToJson() : null), ("@t", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var id = ToLong(Scalar(c, "SELECT last_insert_rowid()"));
        if (kind != "smart" && ids is not null)
        {
            AddToAlbum(c, id, ids);
        }

        tx.Commit();
        return id;
    }

    private static void AddToAlbum(SqliteConnection c, long album, IEnumerable<long> ids)
    {
        var pos = (int)ToLong(Scalar(c, "SELECT COALESCE(MAX(position), 0) + 1 FROM album_items WHERE album_id=@a", ("@a", album)));
        foreach (var id in ids)
        {
            pos += Run(c, "INSERT OR IGNORE INTO album_items(album_id, item_id, position) VALUES(@a, @i, @p)", ("@a", album), ("@i", id), ("@p", pos));
        }
    }

    public void UpdateAlbum(long id, string? name, LibraryFilter? filter, IEnumerable<long>? add, IEnumerable<long>? remove)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (!string.IsNullOrWhiteSpace(name))
        {
            Run(c, "UPDATE albums SET name=@n WHERE id=@i", ("@n", name.Trim()), ("@i", id));
        }

        if (filter is not null)
        {
            Run(c, "UPDATE albums SET filter=@f WHERE id=@i AND kind='smart'", ("@f", filter.ToJson()), ("@i", id));
        }

        if (add is not null)
        {
            AddToAlbum(c, id, add);
        }

        foreach (var item in remove ?? Array.Empty<long>())
        {
            Run(c, "DELETE FROM album_items WHERE album_id=@a AND item_id=@i", ("@a", id), ("@i", item));
        }

        tx.Commit();
    }

    public bool DeleteAlbum(long id)
    {
        using var c = Open();
        return Run(c, "DELETE FROM albums WHERE id=@i", ("@i", id)) > 0;
    }

    public LibraryAlbum? Album(long id)
    {
        return Albums().FirstOrDefault(a => a.Id == id);
    }

    public IReadOnlyList<LibraryAlbum> Albums()
    {
        var raw = new List<(long Id, string Name, string Kind, string? Filter, int Items, long? Cover, string? CoverPath)>();
        using (var c = Open())
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                SELECT a.id, a.name, a.kind, a.filter,
                  (SELECT COUNT(*) FROM album_items ai JOIN items i ON i.id=ai.item_id AND i.missing=0 WHERE ai.album_id=a.id),
                  (SELECT i.id FROM album_items ai JOIN items i ON i.id=ai.item_id AND i.missing=0 WHERE ai.album_id=a.id ORDER BY ai.position LIMIT 1),
                  (SELECT i.path FROM album_items ai JOIN items i ON i.id=ai.item_id AND i.missing=0 WHERE ai.album_id=a.id ORDER BY ai.position LIMIT 1)
                FROM albums a ORDER BY a.kind DESC, a.name COLLATE NOCASE
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                raw.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetInt32(4), r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(6) ? null : r.GetString(6)));
            }
        }

        // a smart album counts what its filter finds now (the free text part is counted by the search layer, so it is left out here)
        return raw.Select(a =>
        {
            var filter = LibraryFilter.FromJson(a.Filter);
            if (a.Kind != "smart" || filter is null)
            {
                return new LibraryAlbum(a.Id, a.Name, a.Kind, filter, a.Items, a.Cover, a.CoverPath);
            }

            var rows = Query(filter with { Text = null }, 5000);
            return new LibraryAlbum(a.Id, a.Name, a.Kind, filter, rows.Count, rows.FirstOrDefault()?.Id, rows.FirstOrDefault()?.Path);
        }).ToList();
    }

    // ---------- camera import ledger ----------

    // A ledger entry counts only while its copy is still there: a destination that was deleted or lost must not make the
    // next import skip the files ("0 new") of a card the person may then format.

    public bool WasImported(string key, string? hash = null)
    {
        using var c = Open();
        if (Scalar(c, "SELECT dest FROM imported WHERE key=@k", ("@k", key)) is string dest && File.Exists(dest))
        {
            return true;
        }

        if (hash is null)
        {
            return false;
        }

        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT dest FROM imported WHERE hash=@h AND dest IS NOT NULL";
        cmd.Parameters.AddWithValue("@h", hash);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (File.Exists(r.GetString(0)))
            {
                return true;
            }
        }

        return false;
    }

    public HashSet<string> ImportedKeys()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, dest FROM imported";
        using var r = cmd.ExecuteReader();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (r.Read())
        {
            if (!r.IsDBNull(1) && File.Exists(r.GetString(1)))
            {
                keys.Add(r.GetString(0));
            }
        }

        return keys;
    }

    public void MarkImported(string key, string? hash, string? dest)
    {
        using var c = Open();
        Run(c, "INSERT INTO imported(key, hash, dest, imported_at) VALUES(@k, @h, @d, @t) ON CONFLICT(key) DO UPDATE SET hash=@h, dest=@d", ("@k", key), ("@h", hash), ("@d", dest), ("@t", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    }
}
