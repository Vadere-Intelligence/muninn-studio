using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Library;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Processing;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The library of photos and videos: finding, stars, tags, people, albums, watched folders and the films it proposes.</summary>
internal static class LibraryArea
{
    private const int MostListed = 200;

    private const int MostOnASheet = 24;

    public sealed record FindArgs
    {
        [Description("What to look for. Without it, everything.")]
        public LibraryView.Filter? Filter { get; init; }

        [Description("Only what is in this album.")]
        public long? Album { get; init; }

        [Description("date-desc (the newest first), date-asc, rating or name.")]
        [AgentText]
        public string Sort { get; init; } = "date-desc";

        [Description("First one to list, from 1.")]
        [Range(1, 1000000)]
        public int FromPosition { get; init; } = 1;

        [Description("How many to list.")]
        [Range(1, MostListed)]
        public int Most { get; init; } = 50;
    }

    public sealed record ItemArgs
    {
        [Description("Its id, from library.find.")]
        public required long Item { get; init; }
    }

    public sealed record RateArgs
    {
        [Description("Ids of photos and videos.")]
        [MaxLength(5000)]
        public required IReadOnlyList<long> Items { get; init; }

        [Description("Stars from 1 to 5; 0 takes them off.")]
        [Range(0, 5)]
        public required int Stars { get; init; }
    }

    public sealed record TagArgs
    {
        [Description("Ids of photos and videos.")]
        [MaxLength(5000)]
        public required IReadOnlyList<long> Items { get; init; }

        [AgentText]
        public IReadOnlyList<string> Add { get; init; } = Array.Empty<string>();

        [AgentText]
        public IReadOnlyList<string> Remove { get; init; } = Array.Empty<string>();
    }

    public sealed record NamePersonArgs
    {
        [Description("Id of the person, from library.facets.")]
        public required long Person { get; init; }

        [Description("Their name. Empty takes it off.")]
        [AgentText]
        public required string Name { get; init; }
    }

    public sealed record JoinPeopleArgs
    {
        [Description("Id of the one that goes away.")]
        public required long Person { get; init; }

        [Description("Id of the one that stays. It needs a name.")]
        public required long Into { get; init; }
    }

    public sealed record PersonArgs
    {
        [Description("Id of the person, from library.facets.")]
        public required long Person { get; init; }
    }

    public sealed record CreateAlbumArgs
    {
        [AgentText]
        public required string Name { get; init; }

        [Description("Ids of its photos and videos.")]
        [MaxLength(5000)]
        public IReadOnlyList<long>? Items { get; init; }

        [Description("Instead of items: an album that always has everything that passes this filter.")]
        public LibraryView.Filter? Filter { get; init; }
    }

    public sealed record UpdateAlbumArgs
    {
        [Description("Id of the album, from library.facets.")]
        public required long Album { get; init; }

        [Description("Another name.")]
        [AgentText]
        public string? Name { get; init; }

        [Description("Ids to add to an album of chosen photos.")]
        public IReadOnlyList<long>? Add { get; init; }

        [Description("Ids to take out of an album of chosen photos. The photos stay.")]
        public IReadOnlyList<long>? Remove { get; init; }

        [Description("Another filter, for an album that has one.")]
        public LibraryView.Filter? Filter { get; init; }

        [Description("Instead of a filter: the 'put_back' of an earlier change of this album, to give it the filter it had.")]
        [AgentText]
        public string? PutBack { get; init; }
    }

    public sealed record AlbumArgs
    {
        [Description("Id of the album, from library.facets.")]
        public required long Album { get; init; }
    }

    public sealed record AddFolderArgs : LongJobArgs
    {
        [Description("Full path of the folder, inside the folders the person allowed.")]
        [AgentPath(PathRole.InputFolder)]
        public required CheckedPath Folder { get; init; }
    }

    public sealed record FolderArgs
    {
        [Description("Id of the watched folder, from library.status.")]
        public required long Folder { get; init; }
    }

    public sealed record ScanArgs : LongJobArgs
    {
        [Description("Id of one watched folder, from library.status. Without it, all of them.")]
        public long? Folder { get; init; }
    }

    public sealed record SheetArgs
    {
        [Description("Ids of photos and videos.")]
        [MinLength(1)]
        [MaxLength(MostOnASheet)]
        public required IReadOnlyList<long> Items { get; init; }
    }

    public sealed record MemoryArgs
    {
        [Description("Its key, from library.memories.")]
        [AgentText]
        public required string Memory { get; init; }
    }

    public sealed record CreateFilmArgs : FilmArea.NewFilmArgs
    {
        [Description("Which photos and videos of the library go in the film.")]
        public required LibraryView.Selection From { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("library.status", "The library of Muninn: its watched folders inside the allowed ones, how much it has and how much is still to be looked at.", AgentEffect.Reads, (c, _, ct) => StatusAsync(c, ct));
        yield return AgentAction.Create<FindArgs>("library.find", "Finds photos and videos of the library by what they show, date, person, tag, stars or album, and gives their ids. Only those in allowed folders.", AgentEffect.Reads, FindAsync);
        yield return AgentAction.Create<ItemArgs>("library.item", "All that the library knows of a photo or video: date, size, stars, tags and people. Never its coordinates.", AgentEffect.Reads, ItemAsync);
        yield return AgentAction.Create<NoArgs>("library.facets", "The tags, people, years, albums and, if the person allowed it, places there are to filter by, with how many photos each has.", AgentEffect.Reads, (c, _, ct) => FacetsAsync(c, ct));
        yield return AgentAction.Create<SheetArgs>("library.sheet", "Puts up to 24 photos of the library on one sheet, in the order given. You get the picture only if the person allowed it; otherwise give the person the path.", AgentEffect.Reads, SheetAsync);
        yield return AgentAction.Create<RateArgs>("library.rate", "Gives stars to photos and videos of the library. The files are not touched.", AgentEffect.Reversible, RateAsync);
        yield return AgentAction.Create<TagArgs>("library.tag", "Adds tags to photos and videos of the library, or takes them off, and says which ones changed. The files are not touched.", AgentEffect.Reversible, TagAsync);
        yield return AgentAction.Create<NamePersonArgs>("library.name_person", "Gives a name to a person found in the photos. A name somebody already has is refused: use library.join_people for the same person. If it answers cannot-name, use another or leave it to the person at the computer.", AgentEffect.Reversible, NamePersonAsync);
        yield return AgentAction.Planned<JoinPeopleArgs>("library.join_people", "Says that two people of the library are the same one. It cannot be undone, so the person has to allow it.", AgentEffect.Deletes, longJob: false, PlanJoinAsync);
        yield return AgentAction.Planned<PersonArgs>("library.hide_person", "Takes a person off the list of people. Muninn has no way to bring them back, so the person at the computer has to allow it.", AgentEffect.Deletes, longJob: false, PlanHideAsync);
        yield return AgentAction.Create<CreateAlbumArgs>("library.create_album", "Makes an album of chosen photos, or one that follows a filter.", AgentEffect.Reversible, CreateAlbumAsync);
        yield return AgentAction.Create<UpdateAlbumArgs>("library.update_album", "Changes the name of an album, what is in it, or its filter, and says how to put it back.", AgentEffect.Reversible, UpdateAlbumAsync);
        yield return AgentAction.Planned<AlbumArgs>("library.delete_album", "Deletes an album. Its photos stay. The person has to allow it each time.", AgentEffect.Deletes, longJob: false, PlanDeleteAlbumAsync);
        yield return AgentAction.Planned<AddFolderArgs>("library.add_folder", "Has the library watch a folder, and looks at what is in it. The files are only read. The person has to allow it each time.", AgentEffect.ChangesOutside, longJob: true, PlanAddFolderAsync);
        yield return AgentAction.Planned<FolderArgs>("library.remove_folder", "Has the library stop watching a folder: the stars, tags and album places of its photos are lost. The files stay. The person has to allow it each time.", AgentEffect.Deletes, longJob: false, PlanRemoveFolderAsync);
        yield return AgentAction.Planned<ScanArgs>("library.scan", "Looks again at the watched folders for new, changed and missing files. The person has to allow it each time.", AgentEffect.ChangesOutside, longJob: true, PlanScanAsync);
        yield return AgentAction.Create<NoArgs>("library.memories", "Films the library proposes: a trip, a day, a season, a year with somebody. library.create_film makes them.", AgentEffect.Reads, (c, _, ct) => MemoriesAsync(c, ct));
        yield return AgentAction.Planned<MemoryArgs>("library.dismiss_memory", "Has the library not propose a film again. Muninn has no way to bring it back, so the person has to allow it.", AgentEffect.Deletes, longJob: false, PlanDismissAsync);
        yield return AgentAction.Planned<CreateFilmArgs>("library.create_film", "Makes a film from photos and videos of the library (some ids, an album, a filter or a memory), as film_create does from folders.", AgentEffect.MakesFiles, longJob: true, PlanFilmAsync);
    }

    // ---- looking ----

    private static async Task<AgentReply> StatusAsync(AgentContext context, CancellationToken ct)
    {
        var status = await context.Engine.CallAsync("library.status", new { }, null, ct).ConfigureAwait(false);
        var folders = status.GetProperty("folders").As<List<LibraryFolder>>();
        var seen = folders.Where(f => context.Paths.IsAllowed(f.Path)).ToList();
        var found = await new LibraryView(context).QueryAsync(new LibraryFilter(), ct).ConfigureAwait(false);
        var scan = status.GetProperty("scan");
        return new AgentReply(new
        {
            exists = status.GetProperty("exists").GetBoolean(),
            folders = seen.Select(f => new { folder = f.Id, path = Out.Path(f.Path), items = f.Items, connected = f.Exists, last_looked_at = LibraryView.Taken(f.ScannedAt) }),
            photos = found.Rows.Count(r => r.Kind == "photo"),
            videos = found.Rows.Count(r => r.Kind == "video"),
            folders_outside_the_allowed = folders.Count > seen.Count ? folders.Count - seen.Count : (int?)null,
            items_outside_the_allowed = found.Hidden > 0 ? found.Hidden : (int?)null,
            still_to_look_at = seen.Sum(f => f.Pending),
            still_to_analyse = seen.Sum(f => f.PendingAi),
            looking_now = scan.GetProperty("running").GetBoolean() ? scan.Str("stage") : null,
            search_by_words = status.GetProperty("textModel").GetBoolean(),
            finds_people = status.GetProperty("facesAvailable").GetBoolean(),
        });
    }

    private static async Task<AgentReply> FindAsync(AgentContext context, FindArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("sort", args.Sort, new[] { "date-desc", "date-asc", "rating", "name" });
        var view = new LibraryView(context);
        if (args.Album is { } album)
        {
            await view.AlbumAsync(album, ct).ConfigureAwait(false);
        }

        var filter = (args.Filter?.ToLibrary(context.Settings) ?? new LibraryFilter()) with { AlbumId = args.Album, Sort = args.Sort };
        var found = await view.QueryAsync(filter, ct).ConfigureAwait(false);
        var looked = found.Reply.GetProperty("contentSearch").GetBoolean();
        return new AgentReply(new
        {
            total = found.Rows.Count,
            items = found.Rows.Skip(args.FromPosition - 1).Take(args.Most).Select(Row),
            // the words were taken for what the photos show, and nothing here can look at that
            text_not_searched = !string.IsNullOrWhiteSpace(filter.Text) && !looked && !found.Reply.GetProperty("textModel").GetBoolean() ? Out.Say(Loc.T("mcp.library.noTextSearch")) : null,
        });
    }

    private static object Row(LibraryRow row)
    {
        return new
        {
            item = row.Id,
            row.Kind,
            file = Path.GetFileName(row.Path),
            folder = Out.Path(Path.GetDirectoryName(row.Path)),
            taken = LibraryView.Taken(row.TakenAt),
            size = row.Width > 0 ? $"{row.Width}x{row.Height}" : null,
            seconds = row.Kind == "video" ? Math.Round(row.Duration, 1) : (double?)null,
            stars = row.Rating > 0 ? row.Rating : (int?)null,
        };
    }

    private static async Task<AgentReply> ItemAsync(AgentContext context, ItemArgs args, CancellationToken ct)
    {
        var view = new LibraryView(context);
        await view.RequireAsync(new[] { args.Item }, ct).ConfigureAwait(false);
        var item = (await context.Engine.CallAsync("library.item", new { id = args.Item }, null, ct).ConfigureAwait(false)).GetProperty("item").As<LibraryItemDetail>();
        return new AgentReply(new
        {
            item = item.Id,
            item.Kind,
            path = Out.Path(item.Path),
            bytes = item.Size,
            taken = LibraryView.Taken(item.TakenAt),
            date_from = item.TakenSource,
            size = $"{item.Width}x{item.Height}",
            seconds = item.Kind == "video" ? Math.Round(item.Duration, 1) : (double?)null,
            stars = item.Rating,
            tags = item.Tags,
            people = item.Faces.Where(f => f.PersonId is not null).DistinctBy(f => f.PersonId).Select(f => new { person = f.PersonId, name = f.PersonName }),
            faces = item.Faces.Count,
            place = Out.Place(item.Place),
            description = string.IsNullOrWhiteSpace(item.Description) ? null : item.Description,
            has_a_short_clip = item.Motion ? true : (bool?)null,
            analysed = item.Analysed,
        });
    }

    private static async Task<AgentReply> FacetsAsync(AgentContext context, CancellationToken ct)
    {
        var view = new LibraryView(context);
        var facets = await context.Engine.CallAsync("library.facets", new { }, null, ct).ConfigureAwait(false);
        var all = await view.QueryAsync(new LibraryFilter(), ct).ConfigureAwait(false);
        // with nothing outside, the counts of the library are those of the agent
        async Task<int> CountAsync(int whole, LibraryFilter filter)
        {
            return all.Hidden == 0 ? whole : (await view.QueryAsync(filter, ct).ConfigureAwait(false)).Rows.Count;
        }

        async Task<List<LibraryCount>> NamedAsync(string name, Func<string, LibraryFilter> filter)
        {
            var list = new List<LibraryCount>();
            foreach (var value in facets.GetProperty(name).As<List<LibraryCount>>())
            {
                if (await CountAsync(value.Count, filter(value.Name)).ConfigureAwait(false) is > 0 and var count)
                {
                    list.Add(new LibraryCount(value.Name, count));
                }
            }

            return list;
        }

        var people = new List<object>();
        foreach (var person in facets.GetProperty("people").As<List<LibraryPerson>>())
        {
            if (await CountAsync(person.Items, new LibraryFilter { People = new List<long> { person.Id } }).ConfigureAwait(false) is > 0 and var count)
            {
                people.Add(new { person = person.Id, name = person.Name, count });
            }
        }

        return new AgentReply(new
        {
            tags = (await NamedAsync("tags", n => new LibraryFilter { Tags = new List<string> { n } }).ConfigureAwait(false)).Select(t => new { name = t.Name, count = t.Count }),
            years = (await NamedAsync("years", n => new LibraryFilter { Years = new List<int> { int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) } }).ConfigureAwait(false)).Select(y => new { name = y.Name, count = y.Count }),
            people,
            albums = (await view.AlbumsAsync(ct).ConfigureAwait(false)).Select(a => new { album = a.Album.Id, name = a.Album.Name, follows_a_filter = a.Album.Kind == "smart", count = a.Items }),
            places = context.Settings.Allows(AgentSetting.PlaceNames) ? (await NamedAsync("places", n => new LibraryFilter { Place = n }).ConfigureAwait(false)).Select(p => new { name = Out.Place(p.Name), count = p.Count }) : null,
        });
    }

    private static async Task<AgentReply> SheetAsync(AgentContext context, SheetArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var rows = await new LibraryView(context).RequireAsync(args.Items, ct).ConfigureAwait(false);
        var pictures = new List<string>();
        foreach (var row in rows)
        {
            var thumb = await context.Engine.CallAsync("media.thumbnail", new { path = row.Path, size = 480 }, null, ct).ConfigureAwait(false);
            pictures.Add(thumb.Str("path")!);
        }

        var sheet = await AreaTools.SheetAsync(context, pictures, "library", ct).ConfigureAwait(false);
        return AreaTools.Pictured(context, sheet, "image/jpeg", noPlaces: true, new { items = rows.Select(r => r.Id) });
    }

    // ---- stars, tags, people ----

    private static async Task<AgentReply> RateAsync(AgentContext context, RateArgs args, CancellationToken ct)
    {
        var rows = await new LibraryView(context).RequireAsync(args.Items, ct).ConfigureAwait(false);
        await context.Engine.CallAsync("library.rate", new { ids = rows.Select(r => r.Id), rating = args.Stars }, null, ct).ConfigureAwait(false);
        return new AgentReply(new { changed = rows.Count(r => r.Rating != args.Stars), had = rows.Where(r => r.Rating != args.Stars).GroupBy(r => r.Rating).Select(g => new { stars = g.Key, items = g.Select(r => r.Id) }) });
    }

    private static async Task<AgentReply> TagAsync(AgentContext context, TagArgs args, CancellationToken ct)
    {
        List<string> Clean(IReadOnlyList<string> tags)
        {
            return tags.Select(t => LibraryStore.CleanTag(Untrusted.Text(t))).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var (add, remove) = (Clean(args.Add), Clean(args.Remove));
        if (add.Count + remove.Count == 0)
        {
            throw AgentException.Say("no-tags");
        }

        var view = new LibraryView(context);
        var rows = await view.RequireAsync(args.Items, ct).ConfigureAwait(false);
        var had = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in add.Concat(remove).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            had[tag] = (await view.QueryAsync(new LibraryFilter { Tags = new List<string> { tag } }, ct).ConfigureAwait(false)).Rows.Select(r => r.Id).ToHashSet();
        }

        await context.Engine.CallAsync("library.tag", new { ids = rows.Select(r => r.Id), add, remove }, null, ct).ConfigureAwait(false);
        // only what really changed: the opposite call puts it back
        return new AgentReply(new
        {
            items = rows.Count,
            added = add.Except(remove, StringComparer.OrdinalIgnoreCase).Select(t => new { tag = t, items = rows.Select(r => r.Id).Where(id => !had[t].Contains(id)) }),
            removed = remove.Select(t => new { tag = t, items = rows.Select(r => r.Id).Where(had[t].Contains) }),
        });
    }

    private static async Task<IReadOnlyList<LibraryPerson>> PeopleAsync(AgentContext context, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("library.facets", new { }, null, ct).ConfigureAwait(false)).GetProperty("people").As<List<LibraryPerson>>();
    }

    /// <summary>A person with at least one photo the agent may know about.</summary>
    private static async Task<(LibraryPerson Person, int Items)> PersonAsync(AgentContext context, long id, CancellationToken ct)
    {
        var person = (await PeopleAsync(context, ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == id);
        var items = person is null ? 0 : (await new LibraryView(context).QueryAsync(new LibraryFilter { People = new List<long> { id } }, ct).ConfigureAwait(false)).Rows.Count;
        return items > 0 ? (person!, items) : throw AgentException.Say("unknown-person", ("person", id));
    }

    private static async Task<AgentReply> NamePersonAsync(AgentContext context, NamePersonArgs args, CancellationToken ct)
    {
        var (person, items) = await PersonAsync(context, args.Person, ct).ConfigureAwait(false);
        var name = LibraryStore.PersonName(Untrusted.Text(args.Name));
        // the library looks at everybody it knows of, and does nothing instead of joining two for good
        try
        {
            await context.Engine.CallAsync("library.namePerson", new { id = person.Id, name, join = false }, null, ct).ConfigureAwait(false);
        }
        catch (AgentException ex) when (ex.Code == ErrorCatalog.NameTaken)
        {
            foreach (var other in (await PeopleAsync(context, ct).ConfigureAwait(false)).Where(p => p.Id != person.Id && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                if ((await new LibraryView(context).QueryAsync(new LibraryFilter { People = new List<long> { other.Id } }, ct).ConfigureAwait(false)).Rows.Count > 0)
                {
                    throw AgentException.Say("name-taken", ("name", name!));
                }
            }

            // somebody the agent may not know about, so it is not told why
            throw AgentException.Say("cannot-name");
        }

        return new AgentReply(new { person = person.Id, name, was = person.Name, photos = items });
    }

    private static async Task<AgentPlan> PlanJoinAsync(AgentContext context, JoinPeopleArgs args, CancellationToken ct)
    {
        var (from, _) = await PersonAsync(context, args.Person, ct).ConfigureAwait(false);
        var (into, _) = await PersonAsync(context, args.Into, ct).ConfigureAwait(false);
        if (from.Id == into.Id || string.IsNullOrWhiteSpace(into.Name))
        {
            throw AgentException.Say("cannot-join", ("into", args.Into));
        }

        return new AgentPlan(
            async token =>
            {
                var reply = await context.Engine.CallAsync("library.joinPeople", new { id = from.Id, into = into.Id }, null, token).ConfigureAwait(false);
                return new AgentReply(new { person = reply.GetProperty("id").GetInt64(), name = into.Name });
            },
            new[] { Question.Say("mcp.ask.joinPeople", ("from", Called(from)), ("fromPhotos", from.Items), ("into", Called(into)), ("intoPhotos", into.Items)), Question.Say("mcp.ask.noUndo") },
            $"{from.Id} {from.Items} {into.Id} {into.Items}");
    }

    private static object Called(LibraryPerson person)
    {
        return string.IsNullOrWhiteSpace(person.Name) ? Question.Say("mcp.library.unnamed", ("person", person.Id)) : Question.Name(person.Name);
    }

    private static async Task<AgentPlan> PlanHideAsync(AgentContext context, PersonArgs args, CancellationToken ct)
    {
        var (person, _) = await PersonAsync(context, args.Person, ct).ConfigureAwait(false);
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("library.hidePerson", new { id = person.Id }, null, token).ConfigureAwait(false);
                return new AgentReply(new { hidden = person.Id });
            },
            new[] { Question.Say("mcp.ask.hidePerson", ("name", Called(person)), ("photos", person.Items)), Question.Say("mcp.ask.noUndo") });
    }

    // ---- albums ----

    private static async Task<AgentReply> CreateAlbumAsync(AgentContext context, CreateAlbumArgs args, CancellationToken ct)
    {
        var name = AlbumName(args.Name);
        if (args.Items is null == args.Filter is null)
        {
            throw AgentException.Say("album-of-one-kind");
        }

        var view = new LibraryView(context);
        var ids = args.Items is null ? null : (await view.RequireAsync(args.Items, ct).ConfigureAwait(false)).Select(r => r.Id);
        var reply = await context.Engine.CallAsync("library.albumCreate", new { name, kind = args.Filter is null ? "manual" : "smart", ids, filter = args.Filter?.ToLibrary(context.Settings) }, null, ct).ConfigureAwait(false);
        var made = await view.AlbumAsync(reply.GetProperty("id").GetInt64(), ct).ConfigureAwait(false);
        return new AgentReply(new { album = made.Album.Id, name, count = made.Items });
    }

    private static string AlbumName(string name)
    {
        return Untrusted.Text(name) is { Length: > 0 } text ? text : throw AgentException.Say("no-name");
    }

    private static async Task<AgentReply> UpdateAlbumAsync(AgentContext context, UpdateAlbumArgs args, CancellationToken ct)
    {
        var view = new LibraryView(context);
        var (album, _) = await view.AlbumAsync(args.Album, ct).ConfigureAwait(false);
        var smart = album.Kind == "smart";
        if (smart ? args.Add is not null || args.Remove is not null : args.Filter is not null || args.PutBack is not null)
        {
            throw AgentException.Say("album-of-one-kind");
        }

        if (args.Filter is not null && args.PutBack is not null)
        {
            throw AgentException.Say("one-filter");
        }

        var filter = args.PutBack is { } earlier ? Drafts.GetFilter(context, earlier, album.Id) : args.Filter?.ToLibrary(context.Settings);

        var add = args.Add is null ? null : (await view.RequireAsync(args.Add, ct).ConfigureAwait(false)).Select(r => r.Id).ToList();
        var remove = args.Remove is null ? null : (await view.RequireAsync(args.Remove, ct).ConfigureAwait(false)).Select(r => r.Id).ToList();
        var had = (await view.QueryAsync(new LibraryFilter { AlbumId = album.Id }, ct).ConfigureAwait(false)).Rows.Select(r => r.Id).ToHashSet();
        var before = filter is null || album.Filter is null ? null : new { Told = await FilterAsync(view, context, album.Filter, ct).ConfigureAwait(false), Id = Drafts.Keep(context, "filter", new Drafts.AlbumFilter(album.Id, album.Filter)) };
        await context.Engine.CallAsync("library.albumUpdate", new { id = album.Id, name = args.Name is null ? null : AlbumName(args.Name), filter, add, remove }, null, ct).ConfigureAwait(false);
        var now = await view.AlbumAsync(album.Id, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            album = album.Id,
            name = now.Album.Name,
            was = album.Name,
            count = now.Items,
            added = add?.Where(id => !had.Contains(id) && remove?.Contains(id) != true),
            removed = remove?.Where(had.Contains),
            filter_was = before?.Told,
            put_back = before?.Id,
        });
    }

    /// <summary>A filter of an album as <see cref="LibraryView.Filter"/> says it, without what the agent may not know.</summary>
    private static async Task<object> FilterAsync(LibraryView view, AgentContext context, LibraryFilter filter, CancellationToken ct)
    {
        async Task<List<T>> SeenAsync<T>(IEnumerable<T> all, Func<T, LibraryFilter> with)
        {
            var seen = new List<T>();
            foreach (var one in all)
            {
                if ((await view.QueryAsync(with(one), ct).ConfigureAwait(false)).Rows.Count > 0)
                {
                    seen.Add(one);
                }
            }

            return seen;
        }

        var people = await SeenAsync(filter.People, p => new LibraryFilter { People = new List<long> { p } }).ConfigureAwait(false);
        var tags = await SeenAsync(filter.Tags, t => new LibraryFilter { Tags = new List<string> { t } }).ConfigureAwait(false);
        // a sentence of the person may name places, and people outside the allowed folders
        var words = string.IsNullOrWhiteSpace(filter.Text) || !filter.NamesInText;
        var place = string.IsNullOrWhiteSpace(filter.Place) || context.Settings.Allows(AgentSetting.PlaceNames);
        return new
        {
            text = words && filter.Text is not null ? filter.Text : null,
            from = filter.From,
            to = filter.To,
            years = filter.Years.Count > 0 ? filter.Years : null,
            months = filter.Months.Count > 0 ? filter.Months : null,
            days = filter.Days.Count > 0 ? filter.Days : null,
            place = Out.Place(filter.Place),
            people = people.Count > 0 ? people : null,
            tags = tags.Count > 0 ? tags : null,
            min_stars = filter.MinRating > 0 ? filter.MinRating : (int?)null,
            kind = filter.Kind,
            has_more_than_is_told = words && place && people.Count == filter.People.Count && tags.Count == filter.Tags.Count ? (bool?)null : true,
        };
    }

    private static async Task<AgentPlan> PlanDeleteAlbumAsync(AgentContext context, AlbumArgs args, CancellationToken ct)
    {
        // the person is told how many there really are, not only those the agent sees
        var (album, _) = await new LibraryView(context).AlbumAsync(args.Album, ct).ConfigureAwait(false);
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("library.albumDelete", new { id = album.Id }, null, token).ConfigureAwait(false);
                return new AgentReply(new { deleted = album.Id });
            },
            new[] { Question.Say("mcp.ask.deleteAlbum", ("name", Question.Name(album.Name)), ("count", album.Items)), Question.Say("mcp.ask.photosStay") });
    }

    // ---- watched folders ----

    private static Task<AgentPlan> PlanAddFolderAsync(AgentContext context, AddFolderArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var files = context.Paths.Contents(new[] { args.Folder.Value }).Files.Count(f => MediaProbe.IsPhoto(f.Path) || MediaProbe.IsVideo(f.Path));
        return Task.FromResult(new AgentPlan(
            async token =>
            {
                var added = await context.Engine.CallAsync("library.addFolder", new { path = args.Folder }, null, token).ConfigureAwait(false);
                var takeout = added.GetProperty("takeout");
                var result = await ScanAsync(context, new[] { args.Folder.Value }, token).ConfigureAwait(false);
                return new AgentReply(new
                {
                    folder = added.GetProperty("id").GetInt64(),
                    path = Out.Path(args.Folder),
                    looked = result,
                    zips_to_unpack_first = takeout.GetProperty("zips").GetInt32() is > 0 and var zips ? zips : (int?)null,
                });
            },
            new[] { Question.Say("mcp.ask.addFolder", ("path", Question.Path(args.Folder)), ("count", files)), Question.Say("mcp.ask.onlyRead") }));
    }

    private static async Task<LibraryFolder> FolderAsync(AgentContext context, long id, CancellationToken ct)
    {
        return (await FoldersAsync(context, ct).ConfigureAwait(false)).FirstOrDefault(f => f.Id == id) ?? throw AgentException.Say("unknown-folder", ("folder", id));
    }

    private static async Task<IReadOnlyList<LibraryFolder>> FoldersAsync(AgentContext context, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("library.status", new { }, null, ct).ConfigureAwait(false)).GetProperty("folders").As<List<LibraryFolder>>().Where(f => context.Paths.IsAllowed(f.Path)).ToList();
    }

    private static async Task<AgentPlan> PlanRemoveFolderAsync(AgentContext context, FolderArgs args, CancellationToken ct)
    {
        var folder = await FolderAsync(context, args.Folder, ct).ConfigureAwait(false);
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("library.removeFolder", new { path = folder.Path }, null, token).ConfigureAwait(false);
                return new AgentReply(new { removed = folder.Id, path = Out.Path(folder.Path) });
            },
            new[] { Question.Say("mcp.ask.removeFolder", ("path", Question.Path(folder.Path)), ("count", folder.Items)), Question.Say("mcp.ask.folderLoses"), Question.Say("mcp.ask.photosStay") });
    }

    private static async Task<AgentPlan> PlanScanAsync(AgentContext context, ScanArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var folders = args.Folder is { } id ? new[] { await FolderAsync(context, id, ct).ConfigureAwait(false) } : await FoldersAsync(context, ct).ConfigureAwait(false);
        if (folders.Count == 0)
        {
            throw AgentException.Say("no-watched-folders");
        }

        var paths = folders.Select(f => f.Path).ToList();
        return new AgentPlan(async token => new AgentReply(await ScanAsync(context, paths, token).ConfigureAwait(false)), paths.Select(p => Question.Say("mcp.ask.scan", ("path", Question.Path(p)))).Append(Question.Say("mcp.ask.onlyRead")).ToList());
    }

    /// <summary>Looks at these folders and reads no file of others: the library may watch some outside the allowed ones, and the person was asked about these.</summary>
    internal static async Task<object> ScanAsync(AgentContext context, IReadOnlyList<string> folders, CancellationToken ct)
    {
        int added = 0, changed = 0, missing = 0, indexed = 0;
        for (var i = 0; i < folders.Count; i++)
        {
            var r = await context.Engine.CallAsync("library.scan", new { folder = folders[i], index = true, indexOnlyFolder = true }, AreaTools.Follow(context, i, folders.Count), ct).ConfigureAwait(false);
            if (r.GetProperty("running").GetBoolean())
            {
                throw AgentException.Say("library-busy");
            }

            added += r.GetProperty("added").GetInt32();
            changed += r.GetProperty("changed").GetInt32();
            missing += r.GetProperty("missing").GetInt32();
            indexed += r.GetProperty("indexed").GetInt32();
        }

        return new { added, changed, missing, indexed };
    }

    // ---- films from the library ----

    private static async Task<AgentReply> MemoriesAsync(AgentContext context, CancellationToken ct)
    {
        var (seen, hidden) = await new LibraryView(context).MemoriesAsync(ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            memories = seen.Select(m => new
            {
                memory = m.Str("key"),
                about = m.Str("kind"),
                season = m.Str("season"),
                // the title of a trip and the reason name places
                title = m.Str("kind") is "season" or "person" ? m.Str("title") : null,
                place = m.Str("kind") is "season" or "person" ? null : Out.Place(m.Str("title")),
                why = Out.Place(m.Str("reason")),
                from = m.Str("from"),
                to = m.Str("to"),
                photos = m.GetProperty("photos").GetInt32(),
                videos = m.GetProperty("videos").GetInt32(),
                theme = m.Str("theme"),
            }),
            with_photos_outside_the_allowed = hidden > 0 ? hidden : (int?)null,
        });
    }

    private static async Task<AgentPlan> PlanDismissAsync(AgentContext context, MemoryArgs args, CancellationToken ct)
    {
        var memory = (await new LibraryView(context).MemoriesAsync(ct).ConfigureAwait(false)).Seen.FirstOrDefault(m => m.Str("key") == args.Memory);
        if (memory.ValueKind != JsonValueKind.Object)
        {
            throw AgentException.Say("unknown-memory", ("memory", Untrusted.Text(args.Memory)));
        }

        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("memories.dismiss", new { key = args.Memory }, null, token).ConfigureAwait(false);
                return new AgentReply(new { dismissed = args.Memory });
            },
            // the summary may come back to the agent: it says no more than the list
            new[] { Question.Say("mcp.ask.dismissMemory", ("title", Question.Name(context.Settings.Allows(AgentSetting.PlaceNames) ? memory.Str("title") : args.Memory)), ("from", Question.Term(memory.Str("from"))), ("to", Question.Term(memory.Str("to")))), Question.Say("mcp.ask.noUndo") });
    }

    private static async Task<AgentPlan> PlanFilmAsync(AgentContext context, CreateFilmArgs args, CancellationToken ct)
    {
        FilmArea.CheckNewFilm(args);
        var found = await new LibraryView(context).SelectAsync(args.From, ct).ConfigureAwait(false);
        return new AgentPlan(async token =>
        {
            // the folder the library makes knows the clocks of the phones; the film is made with the files themselves
            var staged = await context.Engine.CallAsync("library.stage", new { ids = found.Rows.Select(r => r.Id), name = Untrusted.Text(args.Title, 40), alignClocks = false }, null, token).ConfigureAwait(false);
            var folder = staged.Str("folder")!;
            try
            {
                var contents = context.Paths.Contents(folder, staged.GetProperty("files").EnumerateArray().Select(f => (f.Str("name")!, f.Str("source")!)));
                return await FilmArea.CreateAsync(context, args, contents, DeviceClockSet.Load(folder), token).ConfigureAwait(false);
            }
            finally
            {
                AppMethods.DeleteQuietly(folder);
            }
        }, Binding: string.Join(' ', found.Rows.Select(r => r.Id)));
    }
}
