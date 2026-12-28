using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Muninn.Core.Library;

namespace Muninn.Server.Mcp.Areas;

/// <summary>
/// The library as the agent sees it. It holds everything the person ever added, and the agent may only know about what is in the folders the person allowed: the
/// rest is never listed, named or counted by tag, person or album; only how many there are is told. An id of the rest is answered as one that does not exist.
/// </summary>
internal sealed class LibraryView
{
    private readonly AgentContext _context;
    private readonly Dictionary<string, bool> _folders = new(StringComparer.Ordinal);

    public LibraryView(AgentContext context)
    {
        _context = context;
    }

    /// <summary>Which photos and videos of the library: exactly one of the four.</summary>
    public sealed record Selection
    {
        [Description("Ids of photos and videos, from library.find.")]
        [MaxLength(5000)]
        public IReadOnlyList<long>? Items { get; init; }

        [Description("The id of an album, from library.facets.")]
        public long? Album { get; init; }

        [Description("Everything that passes a filter.")]
        public Filter? Filter { get; init; }

        [Description("The key of a memory, from library.memories.")]
        [AgentText]
        public string? Memory { get; init; }
    }

    /// <summary>Every field narrows the result.</summary>
    public sealed record Filter
    {
        [Description("What the photos show, in plain words, and dates. People, tags and places go in their own fields. What they show needs the extra 'search'.")]
        [AgentText]
        public string? Text { get; init; }

        [Description("First day, as 2024-08-01.")]
        [AgentText]
        public string? From { get; init; }

        [Description("Last day, included.")]
        [AgentText]
        public string? To { get; init; }

        public IReadOnlyList<int>? Years { get; init; }

        [Description("Months, from 1 to 12.")]
        public IReadOnlyList<int>? Months { get; init; }

        [Description("The name of a place, or part of it. Only if the person allowed the names of places.")]
        [AgentText]
        public string? Place { get; init; }

        [Description("Ids of people who are all in it, from library.facets.")]
        public IReadOnlyList<long>? People { get; init; }

        [Description("Tags it has, all of them.")]
        [AgentText]
        public IReadOnlyList<string>? Tags { get; init; }

        [Description("At least this many stars.")]
        [Range(0, 5)]
        public int MinStars { get; init; }

        [Description("photo or video. Without it, both.")]
        [AgentText]
        public string? Kind { get; init; }

        public LibraryFilter ToLibrary(McpSettings settings)
        {
            if (Place is not null && !settings.Allows(AgentSetting.PlaceNames))
            {
                // how many photos pass would tell the place letter by letter
                throw AgentException.Say("off-by-configuration", ("argument", McpSettings.PlaceNamesArg));
            }

            foreach (var day in new[] { From, To }.Where(d => d is not null))
            {
                if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    throw AgentException.Say("bad-day", ("day", Untrusted.Text(day)));
                }
            }

            if (Months?.Any(m => m is < 1 or > 12) == true)
            {
                throw AgentException.Say("out-of-range", ("name", "months"), ("min", 1), ("max", 12));
            }

            return new LibraryFilter
            {
                Text = Text,
                // a word that is a name there and one that is not would be told apart, also of what is outside the allowed folders
                NamesInText = false,
                From = From,
                To = To,
                Years = Years?.ToList() ?? new List<int>(),
                Months = Months?.ToList() ?? new List<int>(),
                Place = Place,
                People = People?.ToList() ?? new List<long>(),
                Tags = Tags?.ToList() ?? new List<string>(),
                MinRating = MinStars,
                Kind = Kind is null ? null : AreaTools.OneOf("kind", Kind, new[] { "photo", "video" }),
            };
        }
    }

    /// <param name="Hidden">How many are outside the allowed folders.</param>
    public sealed record Found(IReadOnlyList<LibraryRow> Rows, int Hidden, JsonElement Reply);

    public bool Sees(string path)
    {
        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        if (!_folders.TryGetValue(folder, out var allowed))
        {
            _folders[folder] = allowed = _context.Paths.IsAllowed(folder);
        }

        // most files are not links: only those are followed one by one
        return PathGate.IsLink(path) ? _context.Paths.IsAllowed(path) : allowed;
    }

    public async Task<Found> QueryAsync(LibraryFilter filter, CancellationToken ct)
    {
        var reply = await _context.Engine.CallAsync("library.query", new { filter }, null, ct).ConfigureAwait(false);
        var rows = reply.GetProperty("items").As<List<LibraryRow>>();
        var seen = rows.Where(r => Sees(r.Path)).ToList();
        return new Found(seen, rows.Count - seen.Count, reply);
    }

    public async Task<IReadOnlyDictionary<long, LibraryRow>> AllAsync(CancellationToken ct)
    {
        return (await QueryAsync(new LibraryFilter(), ct).ConfigureAwait(false)).Rows.ToDictionary(r => r.Id);
    }

    /// <summary>The ids, when the agent may know about all of them.</summary>
    public async Task<IReadOnlyList<LibraryRow>> RequireAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var all = await AllAsync(ct).ConfigureAwait(false);
        var unknown = ids.Where(id => !all.ContainsKey(id)).ToList();
        return unknown.Count == 0 ? ids.Distinct().Select(id => all[id]).ToList() : throw AgentException.Say("unknown-item", ("item", unknown[0]), ("count", unknown.Count));
    }

    /// <summary>What a selection has, in the order it was taken.</summary>
    public async Task<Found> SelectAsync(Selection of, CancellationToken ct)
    {
        if (new object?[] { of.Items, of.Album, of.Filter, of.Memory }.Count(s => s is not null) != 1)
        {
            throw AgentException.Say("one-selection");
        }

        Found found;
        if (of.Items is { } ids)
        {
            var rows = await RequireAsync(ids, ct).ConfigureAwait(false);
            found = new Found(rows.OrderBy(r => r.TakenAt).ToList(), 0, default);
        }
        else if (of.Album is { } album)
        {
            await AlbumAsync(album, ct).ConfigureAwait(false);
            found = await QueryAsync(new LibraryFilter { AlbumId = album, Sort = "date-asc" }, ct).ConfigureAwait(false);
        }
        else if (of.Memory is { } key)
        {
            var memory = (await MemoriesAsync(ct).ConfigureAwait(false)).Seen.FirstOrDefault(m => m.Str("key") == key);
            if (memory.ValueKind != JsonValueKind.Object)
            {
                throw AgentException.Say("unknown-memory", ("memory", Untrusted.Text(key)));
            }

            var rows = await RequireAsync(memory.GetProperty("itemIds").As<List<long>>(), ct).ConfigureAwait(false);
            found = new Found(rows.OrderBy(r => r.TakenAt).ToList(), 0, memory);
        }
        else
        {
            found = await QueryAsync(of.Filter!.ToLibrary(_context.Settings) with { Sort = "date-asc" }, ct).ConfigureAwait(false);
        }

        return found.Rows.Count > 0 ? found : throw AgentException.Say("nothing-selected");
    }

    /// <summary>The albums the agent may know about: those with something it sees in them, and the empty ones.</summary>
    public async Task<IReadOnlyList<(LibraryAlbum Album, int Items)>> AlbumsAsync(CancellationToken ct)
    {
        var facets = await _context.Engine.CallAsync("library.facets", new { }, null, ct).ConfigureAwait(false);
        var albums = new List<(LibraryAlbum, int)>();
        foreach (var album in facets.GetProperty("albums").As<List<LibraryAlbum>>())
        {
            var found = await QueryAsync(new LibraryFilter { AlbumId = album.Id }, ct).ConfigureAwait(false);
            if (found.Rows.Count > 0 || found.Hidden == 0)
            {
                albums.Add((album, found.Rows.Count));
            }
        }

        return albums;
    }

    public async Task<(LibraryAlbum Album, int Items)> AlbumAsync(long id, CancellationToken ct)
    {
        var found = (await AlbumsAsync(ct).ConfigureAwait(false)).FirstOrDefault(a => a.Album.Id == id);
        return found.Album is not null ? found : throw AgentException.Say("unknown-album", ("album", id));
    }

    /// <summary>The proposed films made only of what the agent may know about.</summary>
    public async Task<(IReadOnlyList<JsonElement> Seen, int Hidden)> MemoriesAsync(CancellationToken ct)
    {
        var reply = await _context.Engine.CallAsync("memories.list", new { items = true }, null, ct).ConfigureAwait(false);
        var all = await AllAsync(ct).ConfigureAwait(false);
        var items = reply.GetProperty("items").EnumerateArray().ToList();
        var seen = items.Where(m => m.GetProperty("itemIds").EnumerateArray().All(i => all.ContainsKey(i.GetInt64()))).ToList();
        return (seen, items.Count - seen.Count);
    }

    /// <summary>The library keeps the clock of the wall as seconds of a clock without zone.</summary>
    public static string? Taken(long? seconds)
    {
        return seconds is { } s ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
    }
}
