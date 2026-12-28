using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Core.Library;
using Muninn.Core.Localization;

namespace Muninn.Server;

public sealed record MemoriesKeyParams(string Key, string? Theme = null);

public sealed record MemoriesDismissParams(string Key);

/// <param name="Items">Also the ids of everything in each suggestion.</param>
public sealed record MemoriesListParams(bool Items = false);

/// <summary>
/// «Recuerdos» (<c>memories.*</c>): ready-made films proposed from the library index. Computed in Core (<see cref="MemoryEngine"/>), cached until the
/// library, the person's names or the language change (and thrown away when a scan ends). Nothing leaves the machine. Documented in docs/APP_API.md.
/// </summary>
public sealed partial class AppMethods
{
    private readonly object _memoriesGate = new();
    private (string Token, IReadOnlyList<Memory> Items)? _memoriesCache;
    private int _aestheticBackfill;
    private TagClassifier? _memoryTagger;

    private void RegisterMemories(RpcDispatcher rpc)
    {
        rpc.Register("memories.list", MemoriesList);
        rpc.Register("memories.dismiss", MemoriesDismiss);
        rpc.Register("memories.create", MemoriesCreate);
    }

    private void InvalidateMemories()
    {
        lock (_memoriesGate)
        {
            _memoriesCache = null;
        }
    }

    /// <summary>The suggestions of this library, from the cache when nothing changed since they were computed.</summary>
    private IReadOnlyList<Memory> CurrentMemories(LibraryStore store)
    {
        StartAestheticBackfill(store);
        var token = $"{store.Revision()}|{Loc.Current}|{DateTime.Now:yyyy-MM-dd}";
        lock (_memoriesGate)
        {
            if (_memoriesCache is { } cached && cached.Token == token)
            {
                return cached.Items;
            }

            var options = new MemoryOptions
            {
                Now = DateTime.Now,
                People = store.NamedPeople(),
                Dismissed = store.DismissedMemories(),
                Labeler = MemoryLabelerFor(store),
            };
            var items = MemoryEngine.Compute(store.MemoryItems(), options);
            _memoriesCache = (token, items);
            return items;
        }
    }

    /// <summary>Zero-shot CLIP labels computed from the embeddings the library already stores (null without <c>clip_tags.json</c>).</summary>
    private MemoryLabeler? MemoryLabelerFor(LibraryStore store)
    {
        if (!ModelLocator.HasModel("clip_tags.json"))
        {
            return null;
        }

        TagClassifier tagger;
        try
        {
            tagger = _memoryTagger ??= new TagClassifier();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            return null;
        }

        return ids =>
        {
            var found = new Dictionary<long, IReadOnlyList<string>>();
            foreach (var (id, embedding) in store.Embeddings(ids))
            {
                var labels = tagger.Classify(embedding, 2, 0.2).Select(t => t.Label).ToList();
                if (labels.Count > 0)
                {
                    found[id] = labels;
                }
            }

            return found;
        };
    }

    /// <summary>
    /// The aesthetic score of a photo lives in the analysis cache (by file hash). The suggestions rank by it, so the library keeps a copy in its own
    /// table: filled in here, in the background, for the photos analysed before the column existed and for the ones the indexer has just done.
    /// </summary>
    private void StartAestheticBackfill(LibraryStore store)
    {
        if (Interlocked.CompareExchange(ref _aestheticBackfill, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var cache = new AnalysisCache(_aiCache);
                var filled = 0;
                while (true)
                {
                    var batch = store.PendingAesthetics(500);
                    if (batch.Count == 0)
                    {
                        break;
                    }

                    store.SetAesthetics(batch.Select(b => (b.Id, cache.TryGetPhoto(b.Hash) is { Aesthetic: > 0 } raw ? raw.Aesthetic : double.NaN)).ToList());
                    filled += batch.Count;
                }

                if (filled > 0)
                {
                    InvalidateMemories();
                }
            }
            catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                Console.Error.WriteLine($"memories: aesthetic scores: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _aestheticBackfill, 0);
            }
        });
    }

    private static object MemoryDto(Memory m, bool items) => new
    {
        key = m.Key,
        kind = m.Kind,
        season = m.Season,
        title = m.Title,
        reason = m.Reason,
        from = m.From.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        to = m.To.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        photos = m.Photos,
        videos = m.Videos,
        theme = m.Theme,
        score = m.Score,
        cover = m.Cover,
        thumbs = m.Thumbs,
        itemIds = items ? m.ItemIds : null,
    };

    private Task<object?> MemoriesList(RpcContext ctx)
    {
        var store = LibraryIfAny;
        IReadOnlyList<Memory> items = store is null ? Array.Empty<Memory>() : CurrentMemories(store);
        var ids = ctx.Params.ValueKind is System.Text.Json.JsonValueKind.Object && ctx.Get<MemoriesListParams>().Items;
        return Task.FromResult<object?>(new { items = items.Select(m => MemoryDto(m, ids)).ToList() });
    }

    private Task<object?> MemoriesDismiss(RpcContext ctx)
    {
        var p = ctx.Get<MemoriesDismissParams>();
        if (!MemoryKeys.TryParse(p.Key, out var dismissal))
        {
            throw RpcException.Say(-32602, "server.memories.key");
        }

        var store = Library;
        store.DismissMemory(dismissal);
        InvalidateMemories();
        // the list again, so the next suggestion can take the place of the hidden one
        return Task.FromResult<object?>(new { dismissed = p.Key, items = CurrentMemories(store).Select(m => MemoryDto(m, false)).ToList() });
    }

    /// <summary>
    /// Puts the photos and videos of a suggestion in a new folder of links, in capture order, exactly like <c>library.stage</c>, so the app starts a film
    /// from it the usual way (<c>project.new</c> with the folder: auto montage, music, culling of blurry photos and duplicates). The theme to preselect comes back too.
    /// </summary>
    private Task<object?> MemoriesCreate(RpcContext ctx)
    {
        var p = ctx.Get<MemoriesKeyParams>();
        if (string.IsNullOrWhiteSpace(p.Key))
        {
            throw RpcException.Say(-32602, "server.memories.key");
        }

        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var memory = CurrentMemories(store).FirstOrDefault(m => m.Key == p.Key) ?? throw RpcException.Say(-32602, "server.memories.gone");
        var wanted = memory.ItemIds.ToHashSet();
        var rows = store.Query(new LibraryFilter { Sort = "date-asc" }).Where(r => wanted.Contains(r.Id) && File.Exists(r.Path)).ToList();
        if (rows.Count == 0)
        {
            throw RpcException.Say(-32602, "server.library.noUsable");
        }

        var root = Path.Combine(Path.GetDirectoryName(LibraryFile)!, "selections");
        var folder = Stage(Path.Combine(root, Slug(memory.Title)), rows);
        var (deviceCount, aligned) = WriteDeviceClocks(store, folder, rows, ctx.Cancellation);
        var theme = string.IsNullOrWhiteSpace(p.Theme) ? memory.Theme : p.Theme;
        return Task.FromResult<object?>(new { folder, count = rows.Count, photos = rows.Count(r => r.Kind == "photo"), videos = rows.Count(r => r.Kind == "video"), name = memory.Title, theme, devices = deviceCount, aligned });
    }
}
