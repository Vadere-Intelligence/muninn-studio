using Muninn.Core.Localization;
using System.Globalization;
using System.Text;
using Muninn.Analysis.Library;
using Muninn.Core.Library;

namespace Muninn.Server;

public sealed record LibraryPathParams(string Path);

/// <param name="Index">Whether what is pending is indexed after looking, wherever it is.</param>
/// <param name="IndexOnlyFolder">Index only what is in <paramref name="Folder"/>: no file of another folder is read.</param>
public sealed record LibraryScanParams(string? Folder = null, bool Index = true, bool IndexOnlyFolder = false);

public sealed record LibraryQueryParams(LibraryFilter? Filter = null);

public sealed record LibraryIdParams(long Id);

public sealed record LibraryRateParams(List<long> Ids, int Rating);

public sealed record LibraryTagParams(List<long> Ids, List<string>? Add = null, List<string>? Remove = null);

/// <param name="Join">Whether a name that somebody already has joins the two, which cannot be undone. Without it that name is not given.</param>
public sealed record LibraryNameParams(long Id, string? Name, bool Join = true);

public sealed record LibraryJoinParams(long Id, long Into);

/// <param name="Kind"><c>manual</c> (a list of photos) or <c>smart</c> (a saved filter).</param>
public sealed record LibraryAlbumCreateParams(string Name, string Kind = "manual", List<long>? Ids = null, LibraryFilter? Filter = null);

public sealed record LibraryAlbumUpdateParams(long Id, string? Name = null, LibraryFilter? Filter = null, List<long>? Add = null, List<long>? Remove = null);

/// <param name="Ids">The photos, or leave it out and give <paramref name="AlbumId"/> or a <paramref name="Filter"/>.</param>
/// <param name="AlignClocks">Whether the clocks of several phones that nobody has looked at yet are lined up, and stored in the library.</param>
public sealed record LibraryStageParams(List<long>? Ids = null, long? AlbumId = null, LibraryFilter? Filter = null, string? Name = null, bool AlignClocks = true);

public sealed record ImportDevicesParams(bool Files = true);

public sealed record ImportStartParams(string DeviceId, string? Destination = null, bool OnlyNew = true);

public sealed record ImportDestinationParams(string? Path = null);

public sealed record ScanStartParams(string? Device = null, string? Destination = null);

/// <summary>Persistent library (<c>library.*</c>) and import from cameras, phones and scanners (<c>import.*</c>, <c>scan.*</c>). Documented in docs/APP_API.md.</summary>
public sealed partial class AppMethods
{
    private readonly string? _libraryOption;
    private LibraryStore? _library;
    private readonly object _libraryGate = new();
    private LibrarySearch? _librarySearch;

    private readonly object _scanGate = new();
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private (string Stage, int Done, int Total) _scanState = ("idle", 0, 0);

    private string LibraryFile => LibraryPaths.DatabasePath(_libraryOption);

    /// <summary>The library, created on first use (a write or an explicit add).</summary>
    private LibraryStore Library
    {
        get
        {
            lock (_libraryGate)
            {
                return _library ??= new LibraryStore(LibraryFile);
            }
        }
    }

    /// <summary>The library when its file already exists: the app asks for it on every start, and a machine that never used the library should not get an empty database for it.</summary>
    private LibraryStore? LibraryIfAny
    {
        get
        {
            lock (_libraryGate)
            {
                if (_library is not null)
                {
                    return _library;
                }

                return File.Exists(LibraryFile) ? _library = new LibraryStore(LibraryFile) : null;
            }
        }
    }

    private LibrarySearch Searching => _librarySearch ??= new LibrarySearch();

    private void RegisterLibrary(RpcDispatcher rpc)
    {
        rpc.Register("library.status", LibraryStatus);
        rpc.Register("library.addFolder", LibraryAddFolder);
        rpc.Register("library.removeFolder", LibraryRemoveFolder);
        rpc.Register("library.scan", LibraryScan);
        rpc.Register("library.query", LibraryQuery);
        rpc.Register("library.facets", LibraryFacets);
        rpc.Register("library.item", LibraryItem);
        rpc.Register("library.rate", LibraryRate);
        rpc.Register("library.tag", LibraryTag);
        rpc.Register("library.namePerson", LibraryNamePerson);
        rpc.Register("library.joinPeople", LibraryJoinPeople);
        rpc.Register("library.hidePerson", LibraryHidePerson);
        rpc.Register("library.albumCreate", LibraryAlbumCreate);
        rpc.Register("library.albumUpdate", LibraryAlbumUpdate);
        rpc.Register("library.albumDelete", LibraryAlbumDelete);
        rpc.Register("library.stage", LibraryStage);
        RegisterMemories(rpc);
        rpc.Register("import.devices", ImportDevices);
        rpc.Register("import.start", ImportStart);
        rpc.Register("import.destination", ImportDestination);
        rpc.Register("scan.devices", ScanDevices);
        rpc.Register("scan.start", ScanStart);
    }

    // ---------- status and folders ----------

    private Task<object?> LibraryStatus(RpcContext ctx)
    {
        var store = LibraryIfAny;
        (string Stage, int Done, int Total) state;
        bool running;
        lock (_scanGate)
        {
            state = _scanState;
            running = _scanTask is { IsCompleted: false };
        }

        return Task.FromResult<object?>(new
        {
            path = LibraryFile,
            exists = store is not null,
            folders = store?.Folders() ?? Array.Empty<LibraryFolder>(),
            counts = store?.Counts() ?? new LibraryCounts(0, 0, 0, 0, 0, 0, 0, 0, 0),
            scan = new { running, stage = running ? state.Stage : "idle", done = state.Done, total = state.Total },
            aiAvailable = LibraryIndexer.AiAvailable,
            facesAvailable = LibraryIndexer.AiAvailable && Muninn.Analysis.Faces.FaceService.ModelsInstalled,
            textModel = Searching.TextModel,
            importDestination = ImportRoot(store),
        });
    }

    private Task<object?> LibraryAddFolder(RpcContext ctx)
    {
        var p = ctx.Get<LibraryPathParams>();
        if (!Directory.Exists(p.Path))
        {
            throw RpcException.Say(-32602, "server.folder.notFound", ("path", p.Path));
        }

        var id = Library.AddFolder(p.Path);
        // Google Takeout: the dates and places live in JSON files next to the photos and the scan picks them up. Zips have to be extracted first.
        var takeout = GoogleTakeout.Detect(p.Path);
        return Task.FromResult<object?>(new { id, folders = Library.Folders(), takeout = new { detected = takeout.IsTakeout, albums = takeout.Albums, zips = takeout.Zips } });
    }

    private Task<object?> LibraryRemoveFolder(RpcContext ctx)
    {
        var p = ctx.Get<LibraryPathParams>();
        var removed = LibraryIfAny?.RemoveFolder(p.Path) ?? false;
        return Task.FromResult<object?>(new { removed, folders = LibraryIfAny?.Folders() ?? Array.Empty<LibraryFolder>() });
    }

    // ---------- scan and index ----------

    /// <summary>
    /// <c>library.scan</c>: looks at the watched folders (all, or one) for new, changed and missing files, then indexes what is pending in the background:
    /// capture dates, places, the CLIP embedding and the faces. One scan at a time (a second call returns <c>running: true</c> at once). The request
    /// lasts until the work is done and can be cancelled; <c>library.status</c> shows the progress meanwhile.
    /// </summary>
    private async Task<object?> LibraryScan(RpcContext ctx)
    {
        var p = ctx.Params.ValueKind is System.Text.Json.JsonValueKind.Object ? ctx.Get<LibraryScanParams>() : new LibraryScanParams();
        var store = LibraryIfAny;
        if (store is null)
        {
            return new { running = false, added = 0, changed = 0, missing = 0, indexed = 0, folders = 0 };
        }

        var folders = store.Folders().Where(f => p.Folder is null || string.Equals(f.Path.TrimEnd('/'), p.Folder.TrimEnd('/'), StringComparison.Ordinal)).ToList();
        if (folders.Count == 0)
        {
            return new { running = false, added = 0, changed = 0, missing = 0, indexed = 0, folders = 0 };
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation);
        TaskCompletionSource done;
        lock (_scanGate)
        {
            if (_scanTask is { IsCompleted: false })
            {
                return new { running = true, added = 0, changed = 0, missing = 0, indexed = 0, folders = folders.Count };
            }

            done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _scanTask = done.Task;
            _scanCts = cts;
            _scanState = ("scanning", 0, folders.Count);
        }

        void Report(string stage, int doneCount, int total, string? current)
        {
            lock (_scanGate)
            {
                _scanState = (stage, doneCount, total);
            }

            ctx.Notify("progress", new { requestId = ctx.Id, task = "library", stage, done = doneCount, total, current });
        }

        try
        {
            int added = 0, changed = 0, missing = 0;
            for (var i = 0; i < folders.Count; i++)
            {
                cts.Token.ThrowIfCancellationRequested();
                Report("scanning", i, folders.Count, folders[i].Path);
                var r = await Task.Run(() => store.ScanFolder(folders[i].Id, cts.Token), cts.Token).ConfigureAwait(false);
                added += r.Added;
                changed += r.Changed;
                missing += r.Missing;
            }

            var indexed = 0;
            if (p.Index)
            {
                FreeIdleModels();
                using var indexer = new LibraryIndexer(store, _aiCache) { Folder = p.IndexOnlyFolder ? p.Folder : null };
                var result = await Task.Run(() => indexer.Run(pr => Report(pr.Stage, pr.Done, pr.Total, pr.Current), cts.Token), cts.Token).ConfigureAwait(false);
                indexed = result.Metadata + result.Analysed;
            }

            Report("done", 1, 1, null);
            InvalidateMemories();
            return new { running = false, added, changed, missing, indexed, folders = folders.Count };
        }
        finally
        {
            lock (_scanGate)
            {
                _scanState = ("idle", 0, 0);
                _scanCts = null;
            }

            done.TrySetResult();
        }
    }

    // ---------- query ----------

    private Task<object?> LibraryQuery(RpcContext ctx)
    {
        var p = ctx.Get<LibraryQueryParams>();
        var filter = p.Filter ?? new LibraryFilter();
        var store = LibraryIfAny;
        if (store is null)
        {
            return Task.FromResult<object?>(new { items = Array.Empty<LibraryRow>(), total = 0, english = (string?)null, contentSearch = false, textModel = Searching.TextModel, unindexed = 0, understood = Array.Empty<string>() });
        }

        LibrarySearchResult result;
        if (filter.AlbumId is { } albumId && store.Album(albumId) is { } album)
        {
            result = Searching.RunAlbum(store, album, filter with { AlbumId = null }, ctx.Cancellation);
        }
        else
        {
            result = Searching.Run(store, filter, ctx.Cancellation);
        }

        return Task.FromResult<object?>(new { items = result.Rows, total = result.Rows.Count, english = result.English, contentSearch = result.ContentSearch, textModel = result.TextModel, unindexed = result.Unindexed, understood = result.Understood });
    }

    private Task<object?> LibraryFacets(RpcContext ctx)
    {
        var store = LibraryIfAny;
        if (store is null)
        {
            return Task.FromResult<object?>(new { places = Array.Empty<LibraryCount>(), tags = Array.Empty<LibraryCount>(), years = Array.Empty<LibraryCount>(), people = Array.Empty<LibraryPerson>(), albums = Array.Empty<LibraryAlbum>() });
        }

        return Task.FromResult<object?>(new { places = store.PlaceCounts(), tags = store.TagCounts(), years = store.YearCounts(), people = store.People(), albums = store.Albums() });
    }

    private Task<object?> LibraryItem(RpcContext ctx)
    {
        var p = ctx.Get<LibraryIdParams>();
        var detail = LibraryIfAny?.Detail(p.Id) ?? throw RpcException.Say(-32602, "server.library.photoGone");
        return Task.FromResult<object?>(new { item = detail });
    }

    // ---------- stars, tags, people ----------

    private Task<object?> LibraryRate(RpcContext ctx)
    {
        var p = ctx.Get<LibraryRateParams>();
        if (p.Rating is < 0 or > 5)
        {
            throw RpcException.Say(-32602, "server.library.stars");
        }

        return Task.FromResult<object?>(new { updated = Library.SetRating(p.Ids, p.Rating) });
    }

    private Task<object?> LibraryTag(RpcContext ctx)
    {
        var p = ctx.Get<LibraryTagParams>();
        Library.ChangeTags(p.Ids, p.Add ?? new List<string>(), p.Remove ?? new List<string>());
        return Task.FromResult<object?>(new { tags = Library.TagCounts() });
    }

    /// <summary>
    /// <c>library.namePerson</c>: gives a face cluster a name. From then on every photo of that face, already in the library or added later, is that
    /// person. A name that already belongs to somebody joins the two (the surviving id is returned); with <c>join: false</c> nothing changes and
    /// the error is <c>name-taken</c>.
    /// </summary>
    private Task<object?> LibraryNamePerson(RpcContext ctx)
    {
        var p = ctx.Get<LibraryNameParams>();
        var id = Library.NamePerson(p.Id, p.Name, p.Join) ?? throw ErrorCatalog.Error(ErrorCatalog.NameTaken);
        if (!string.IsNullOrWhiteSpace(p.Name))
        {
            // faces that were waiting for somebody to look like (the unassigned ones) may now be recognised
            Muninn.Analysis.Library.PeopleMatcher.MatchKnown(Library);
        }

        return Task.FromResult<object?>(new { id, people = Library.People() });
    }

    /// <summary><c>library.joinPeople</c>: two people are the same one. <c>id</c> goes away and its photos are those of <c>into</c>; there is no way back.</summary>
    private Task<object?> LibraryJoinPeople(RpcContext ctx)
    {
        var p = ctx.Get<LibraryJoinParams>();
        Library.MergePeople(p.Id, p.Into);
        Muninn.Analysis.Library.PeopleMatcher.MatchKnown(Library);
        return Task.FromResult<object?>(new { id = p.Into, people = Library.People() });
    }

    private Task<object?> LibraryHidePerson(RpcContext ctx)
    {
        var p = ctx.Get<LibraryIdParams>();
        Library.HidePerson(p.Id);
        return Task.FromResult<object?>(new { people = Library.People() });
    }

    // ---------- albums ----------

    private Task<object?> LibraryAlbumCreate(RpcContext ctx)
    {
        var p = ctx.Get<LibraryAlbumCreateParams>();
        if (string.IsNullOrWhiteSpace(p.Name))
        {
            throw RpcException.Say(-32602, "server.library.albumName");
        }

        if (p.Kind is not ("manual" or "smart"))
        {
            throw RpcException.Say(-32602, "server.library.albumKind");
        }

        var id = Library.CreateAlbum(p.Name, p.Kind, p.Filter, p.Ids);
        return Task.FromResult<object?>(new { id, albums = Library.Albums() });
    }

    private Task<object?> LibraryAlbumUpdate(RpcContext ctx)
    {
        var p = ctx.Get<LibraryAlbumUpdateParams>();
        Library.UpdateAlbum(p.Id, p.Name, p.Filter, p.Add, p.Remove);
        return Task.FromResult<object?>(new { albums = Library.Albums() });
    }

    private Task<object?> LibraryAlbumDelete(RpcContext ctx)
    {
        var p = ctx.Get<LibraryIdParams>();
        Library.DeleteAlbum(p.Id);
        return Task.FromResult<object?>(new { albums = Library.Albums() });
    }

    // ---------- «Nueva película desde…» ----------

    /// <summary>
    /// <c>library.stage</c>: puts the chosen photos (a selection, an album or a filter) in one folder of links, in capture order, so the app can start a
    /// new film exactly as if the user had dropped that folder (<c>project.new</c> takes a folder). Nothing is copied.
    /// </summary>
    private Task<object?> LibraryStage(RpcContext ctx)
    {
        var p = ctx.Get<LibraryStageParams>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        List<LibraryRow> rows;
        string name = p.Name ?? Loc.T("server.library.selection");
        if (p.Ids is { Count: > 0 })
        {
            var wanted = p.Ids.ToHashSet();
            rows = store.Query(new LibraryFilter { Sort = "date-asc" }).Where(r => wanted.Contains(r.Id)).ToList();
        }
        else if (p.AlbumId is { } albumId && store.Album(albumId) is { } album)
        {
            rows = Searching.RunAlbum(store, album, new LibraryFilter { Sort = "date-asc" }, ctx.Cancellation).Rows.ToList();
            name = p.Name ?? album.Name;
        }
        else if (p.Filter is { } filter)
        {
            rows = Searching.Run(store, filter with { Sort = "date-asc" }, ctx.Cancellation).Rows.OrderBy(r => r.TakenAt).ToList();
        }
        else
        {
            throw RpcException.Say(-32602, "server.library.chooseSource");
        }

        rows = rows.Where(r => File.Exists(r.Path)).ToList();
        if (rows.Count == 0)
        {
            throw RpcException.Say(-32602, "server.library.noUsable");
        }

        var root = Path.Combine(Path.GetDirectoryName(LibraryFile)!, "selections");
        var folder = Stage(Path.Combine(root, Slug(name)), rows);
        var (deviceCount, aligned) = WriteDeviceClocks(store, folder, rows, ctx.Cancellation, p.AlignClocks);
        // where the links cannot be made these are copies, and only this tells whose
        var paths = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Path);
        var files = StagedNames(rows).Select(s => new { name = s.Name, source = paths[s.Id] }).ToList();
        return Task.FromResult<object?>(new { folder, files, count = rows.Count, photos = rows.Count(r => r.Kind == "photo"), videos = rows.Count(r => r.Kind == "video"), name, devices = deviceCount, aligned });
    }

    private static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Trim())
        {
            sb.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-');
        }

        var slug = sb.ToString().Trim(' ', '-', '.');
        return slug.Length == 0 ? Loc.T("server.library.selection") : slug.Length > 60 ? slug[..60].TrimEnd() : slug;
    }

    /// <summary>
    /// Makes a new folder for this film and links the chosen files into it. A staging folder is never emptied or reused: the project of an
    /// earlier film keeps pointing at its own links. Symbolic links need administrator rights or Developer Mode on Windows, so a hard link
    /// (same disk) and then a copy are the fall-backs.
    /// </summary>
    internal static string Stage(string wanted, IReadOnlyList<LibraryRow> rows)
    {
        var folder = wanted;
        for (var i = 2; Directory.Exists(folder) || File.Exists(folder); i++)
        {
            folder = $"{wanted} ({i})";
        }

        Directory.CreateDirectory(folder);
        var byId = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var (id, linkName) in StagedNames(rows))
        {
            LinkOrCopy(byId[id].Path, Path.Combine(folder, linkName));
        }

        return folder;
    }

    /// <summary>The name each row gets inside a staging folder (a second file of the same name gets a number in front), by row id.</summary>
    internal static List<(long Id, string Name)> StagedNames(IReadOnlyList<LibraryRow> rows)
    {
        var names = new List<(long Id, string Name)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<long>();
        var n = 0;
        foreach (var row in rows)
        {
            if (!seen.Add(row.Id))
            {
                continue;
            }

            var file = Path.GetFileName(row.Path);
            var linkName = used.Add(file) ? file : $"{++n:D3}-{file}";
            used.Add(linkName);
            names.Add((row.Id, linkName));
        }

        return names;
    }

    internal static void LinkOrCopy(string source, string link)
    {
        try
        {
            // MUNINN_NO_SYMLINKS=1 stands for a computer where they cannot be made, to try the other two
            if (Environment.GetEnvironmentVariable("MUNINN_NO_SYMLINKS") != "1")
            {
                File.CreateSymbolicLink(link, source);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no right to make symbolic links (Windows without Developer Mode), or a file system without them
        }

        if (OperatingSystem.IsWindows() && CreateHardLinkW(link, source, IntPtr.Zero))
        {
            return;
        }

        File.Copy(source, link);
        File.SetLastWriteTimeUtc(link, File.GetLastWriteTimeUtc(source));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    // ---------- import from camera, phone, card and scanner ----------

    private string ImportRoot(LibraryStore? store)
    {
        var env = Environment.GetEnvironmentVariable(LibraryPaths.ImportEnv);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return Path.GetFullPath(env);
        }

        var saved = store?.GetSetting("importDestination");
        return string.IsNullOrWhiteSpace(saved) ? LibraryPaths.DefaultImportDestination() : saved;
    }

    private Task<object?> ImportDestination(RpcContext ctx)
    {
        if (ctx.Params.ValueKind is System.Text.Json.JsonValueKind.Object)
        {
            var p = ctx.Get<ImportDestinationParams>();
            if (!string.IsNullOrWhiteSpace(p.Path))
            {
                if (!Path.IsPathRooted(p.Path))
                {
                    throw RpcException.Say(-32602, "server.library.fullPath");
                }

                Library.SetSetting("importDestination", Path.GetFullPath(p.Path));
            }
        }

        return Task.FromResult<object?>(new { destination = ImportRoot(LibraryIfAny) });
    }

    /// <summary>
    /// <c>import.devices</c>: cameras, phones and cards that are mounted, with how many photos and videos are new since the last import.
    /// </summary>
    private async Task<object?> ImportDevices(RpcContext ctx)
    {
        var imported = LibraryIfAny?.ImportedKeys() ?? new HashSet<string>(StringComparer.Ordinal);
        var devices = new List<object>();
        foreach (var device in await Task.Run(() => CameraImport.Detect(), ctx.Cancellation).ConfigureAwait(false))
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            var files = await Task.Run(() => CameraImport.ListFiles(device, imported, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
            var fresh = files.Where(f => f.IsNew).ToList();
            devices.Add(new
            {
                id = device.Id,
                name = device.Name,
                kind = device.Kind,
                path = device.Path,
                total = files.Count,
                @new = fresh.Count,
                newBytes = fresh.Sum(f => f.Size),
                sample = (fresh.Count > 0 ? fresh : files).Where(f => MediaSample(f.Name)).Take(8).Select(f => f.Path).ToList(),
            });
        }

        return new { devices, destination = ImportRoot(LibraryIfAny), gphoto2 = false };
    }

    /// <summary><c>scan.devices</c>: the scanners SANE finds (asking SANE can take several seconds, so it is not part of <c>import.devices</c>). <c>supported</c> is false when <c>scanimage</c> is not installed.</summary>
    private async Task<object?> ScanDevices(RpcContext ctx)
    {
        var supported = ScannerSupport.Available || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ScannerSupport.FakeScannerEnv));
        var scanners = await ScannerSupport.ListAsync(ctx.Cancellation).ConfigureAwait(false);
        return new { supported, devices = scanners };
    }

    private static bool MediaSample(string name) => Muninn.Core.Media.MediaProbe.IsPhoto(name);

    /// <summary>
    /// <c>import.start</c>: copies what is new on the device into <c>&lt;destination&gt;/AAAA-MM-DD</c>, skips what was imported before and what is already
    /// there (same content), reports <c>progress</c> (<c>task: "import"</c>) and watches the destination from the library.
    /// </summary>
    private async Task<object?> ImportStart(RpcContext ctx)
    {
        var p = ctx.Get<ImportStartParams>();
        var device = CameraImport.Detect().FirstOrDefault(d => d.Id == p.DeviceId) ?? throw RpcException.Say(-32602, "server.import.deviceGone");
        var store = Library;
        var root = string.IsNullOrWhiteSpace(p.Destination) ? ImportRoot(store) : Path.GetFullPath(p.Destination);
        var folder = CameraImport.DatedFolder(root, DateTime.Now);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "import", stage = "listing", done = 0, total = 0, current = device.Name });
        var imported = store.ImportedKeys();
        var files = await Task.Run(() => CameraImport.ListFiles(device, imported, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
        var todo = p.OnlyNew ? files.Where(f => f.IsNew).ToList() : files.ToList();
        var result = await Task.Run(
            () => CameraImport.Copy(
                todo,
                folder,
                (key, hash) => store.WasImported(key, hash),
                (file, hash, dest) => store.MarkImported(file.Key, hash, dest),
                pr => ctx.Notify("progress", new { requestId = ctx.Id, task = "import", stage = "copying", done = pr.Done, total = pr.Total, current = pr.Current, bytes = pr.Bytes }),
                ctx.Cancellation),
            ctx.Cancellation).ConfigureAwait(false);

        var folderId = store.AddFolder(root);
        store.ScanFolder(folderId, ctx.Cancellation);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "import", stage = "done", done = todo.Count, total = todo.Count });
        return new { destination = result.Destination, root, copied = result.Copied, skipped = result.Skipped, duplicates = result.Duplicates, failed = result.Failed, bytes = result.Bytes, files = result.Files };
    }

    /// <summary><c>scan.start</c>: scans one page with SANE into the import folder and adds it to the library.</summary>
    private async Task<object?> ScanStart(RpcContext ctx)
    {
        var p = ctx.Params.ValueKind is System.Text.Json.JsonValueKind.Object ? ctx.Get<ScanStartParams>() : new ScanStartParams();
        var devices = await ScannerSupport.ListAsync(ctx.Cancellation).ConfigureAwait(false);
        if (devices.Count == 0)
        {
            throw RpcException.Say(-32000, ScannerSupport.Available ? "server.scan.noScanner" : "server.scan.noSane");
        }

        var device = devices.FirstOrDefault(d => d.Id == p.Device) ?? devices[0];
        var store = Library;
        var root = string.IsNullOrWhiteSpace(p.Destination) ? ImportRoot(store) : Path.GetFullPath(p.Destination);
        var folder = Path.Combine(root, Loc.T("core.scanner.folder"));
        ctx.Notify("progress", new { requestId = ctx.Id, task = "import", stage = "scanning", done = 0, total = 1, current = device.Name });
        string file;
        try
        {
            file = await ScannerSupport.ScanAsync(device.Id, folder, ctx.Cancellation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ScannerException or TimeoutException)
        {
            // written for people already: the app shows it as it is
            throw new RpcException(-32000, ex.Message) { Localized = true };
        }
        catch (IOException ex)
        {
            throw new RpcException(-32000, ex.Message);
        }

        var folderId = store.AddFolder(root);
        store.ScanFolder(folderId, ctx.Cancellation);
        return new { path = file, device = device.Name };
    }
}
