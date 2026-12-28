using System.Text.Json.Nodes;
using Muninn.Core.Library;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The library, imports, scans and clocks, through the server.</summary>
[Collection(AgentCollection.Name)]
public sealed class LibraryAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly AgentWorld _world;

    public LibraryAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _world = new AgentWorld(bundle);
        _world.Media(photos: 4, songs: 1);
    }

    private string LibraryFile => Path.Combine(_world.Root, "library.db");

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public async Task AFolderIsWatchedOnlyIfThePersonAllowsIt()
    {
        await using var agent = await Start();

        Assert.False((await agent.Run("library.status", new { }))["exists"]!.GetValue<bool>());
        await agent.NotAllowed("library.add_folder", new { folder = _world.In });
        Assert.Equal("path-not-allowed", await agent.Refused("library.add_folder", new { folder = _world.Private }));
        Assert.False(File.Exists(LibraryFile));

        var added = await agent.Run("library.add_folder", new { folder = _world.In });

        Assert.Equal(4, added["looked"]!["added"]!.GetValue<int>());
        Assert.Contains(_world.In, Assert.Single(agent.Asked));
        var status = await agent.Run("library.status", new { });
        Assert.Equal(4, status["photos"]!.GetValue<int>());
        var folder = Assert.Single(status["folders"]!.AsArray())!["folder"]!.GetValue<long>();

        await agent.NotAllowed("library.scan", new { });
        Assert.Equal("unknown-folder", await agent.Refused("library.scan", new { folder = 99 }));
        File.Copy(Path.Combine(_world.In, "photo1.jpg"), Path.Combine(_world.In, "more.jpg"));
        Assert.Equal(1, (await agent.Run("library.scan", new { folder }))["added"]!.GetValue<int>());

        await agent.NotAllowed("library.remove_folder", new { folder });
        await agent.Run("library.remove_folder", new { folder });
        Assert.Empty((await agent.Run("library.status", new { }))["folders"]!.AsArray());
        Assert.True(File.Exists(Path.Combine(_world.In, "photo1.jpg")));
        Assert.Equal("no-watched-folders", await agent.Refused("library.scan", new { }));
    }

    [Fact]
    public async Task StarsTagsAndAlbumsChangeWithoutAskingAndDeletingAsks()
    {
        await using var agent = await Filled();
        var ids = await Ids(agent, new { });
        Assert.Equal(4, ids.Count);

        await agent.Run("library.rate", new { items = ids.Take(2), stars = 5 });
        Assert.Equal(2, (await Ids(agent, new { filter = new { min_stars = 5 } })).Count);
        var again = await agent.Run("library.rate", new { items = ids, stars = 3 });
        Assert.Equal(new[] { 0, 5 }, again["had"]!.AsArray().Select(h => h!["stars"]!.GetValue<int>()).Order());
        Assert.Equal(ids.Skip(2).Order(), again["had"]!.AsArray().Single(h => h!["stars"]!.GetValue<int>() == 0)!["items"]!.AsArray().Select(i => i!.GetValue<long>()).Order());
        Assert.Equal("out-of-range", await agent.Refused("library.rate", new { items = ids, stars = 6 }));
        Assert.Equal("unknown-item", await agent.Refused("library.rate", new { items = new[] { 12345 }, stars = 1 }));

        await agent.Run("library.tag", new { items = ids.Take(1), add = new[] { "beach\u202E" } });
        var item = await agent.Run("library.item", new { item = ids[0] });
        Assert.Equal("beach", Assert.Single(item["tags"]!.AsArray())!.GetValue<string>());
        Assert.Equal("no-tags", await agent.Refused("library.tag", new { items = ids }));

        var album = (await agent.Run("library.create_album", new { name = "Best", items = ids.Take(2) }))["album"]!.GetValue<long>();
        var smart = await agent.Run("library.create_album", new { name = "Beach", filter = new { tags = new[] { "beach" } } });
        Assert.Equal(1, smart["count"]!.GetValue<int>());
        Assert.Equal("album-of-one-kind", await agent.Refused("library.create_album", new { name = "x" }));
        var updated = await agent.Run("library.update_album", new { album, name = "The best", add = ids.Skip(2).Take(1) });
        Assert.Equal(3, updated["count"]!.GetValue<int>());
        Assert.Equal("Best", updated["was"]!.GetValue<string>());
        Assert.Equal("album-of-one-kind", await agent.Refused("library.update_album", new { album, filter = new { } }));
        var facets = await agent.Run("library.facets", new { });
        Assert.Equal(new[] { "The best", "Beach" }.Order(), facets["albums"]!.AsArray().Select(a => a!["name"]!.GetValue<string>()).Order());
        Assert.Empty(agent.Asked);

        await agent.NotAllowed("library.delete_album", new { album });
        await agent.Run("library.delete_album", new { album });
        Assert.Contains("The best", Assert.Single(agent.Asked));
        Assert.Equal("unknown-album", await agent.Refused("library.delete_album", new { album }));
    }

    [Fact]
    public async Task WhatIsOutsideTheAllowedFoldersIsNotTold()
    {
        await using (var agent = await Filled())
        {
            Assert.Equal(4, (await Ids(agent, new { })).Count);
        }

        // the app watches another folder too, and somebody made an album with a photo of it
        var hidden = _world.File(_world.Private, "secret.jpg");
        File.Copy(Path.Combine(_world.In, "photo1.jpg"), hidden, overwrite: true);
        long secret;
        long album;
        using (var store = new LibraryStore(LibraryFile))
        {
            store.AddFolder(_world.Private);
            await using var app = await AgentClient.StartAsync(_world, _bundle, new[] { "--allow", _world.Private });
            await app.Run("library.scan", new { });
            secret = (await app.Run("library.find", new { }))["items"]!.AsArray().Single(i => i!["file"]!.GetValue<string>() == "secret.jpg")!["item"]!.GetValue<long>();
            await app.Run("library.tag", new { items = new[] { secret }, add = new[] { "hidden-tag" } });
            album = (await app.Run("library.create_album", new { name = "Secret album", items = new[] { secret } }))["album"]!.GetValue<long>();
        }

        await using var outside = await Start();
        var status = await outside.Run("library.status", new { });
        Assert.Equal(1, status["items_outside_the_allowed"]!.GetValue<int>());
        Assert.Equal(1, status["folders_outside_the_allowed"]!.GetValue<int>());
        Assert.DoesNotContain(System.Text.Json.JsonSerializer.Serialize(_world.Private).Trim('"'), status.ToJsonString());
        Assert.DoesNotContain(secret, await Ids(outside, new { }));
        var facets = (await outside.Run("library.facets", new { })).ToJsonString();
        Assert.DoesNotContain("hidden-tag", facets);
        Assert.DoesNotContain("Secret album", facets);
        Assert.Equal("unknown-item", await outside.Refused("library.item", new { item = secret }));
        Assert.Equal("unknown-item", await outside.Refused("library.sheet", new { items = new[] { secret } }));
        Assert.Equal("unknown-item", await outside.Refused("library.rate", new { items = new[] { secret }, stars = 1 }));
        Assert.Equal("unknown-album", await outside.Refused("library.find", new { album }));
        Assert.Equal("unknown-album", await outside.Refused("library.delete_album", new { album }));
        Assert.Equal("unknown-folder", await outside.Refused("library.remove_folder", new { folder = 2 }));
    }

    [Fact]
    public async Task ANameThatWouldJoinTwoPeopleIsRefusedAndJoiningAsks()
    {
        File.Copy(Path.Combine(_world.In, "photo4.jpg"), Path.Combine(_world.Private, "secret.jpg"));
        await using var agent = await Filled();
        long ana, carla, bea, nobody;
        using (var store = new LibraryStore(LibraryFile))
        {
            store.ScanFolder(store.AddFolder(_world.Private), CancellationToken.None);
            ana = Person(store, "photo1.jpg", "Ana", 0);
            bea = Person(store, "photo2.jpg", "Bea", 1);
            nobody = Person(store, "photo3.jpg", null, 2);
            carla = Person(store, "secret.jpg", "Carla", 3);
        }

        // the photos of Ana are not there any more, and those of Carla are outside the allowed folders
        File.Delete(Path.Combine(_world.In, "photo1.jpg"));
        await agent.Run("library.scan", new { });
        agent.Asked.Clear();
        var (missing, _) = await agent.Call("library.name_person", new { person = nobody, name = "ana" });
        var (outside, _) = await agent.Call("library.name_person", new { person = nobody, name = "Carla" });

        Assert.Equal("cannot-name", missing["error"]!["code"]!.GetValue<string>());
        Assert.Equal(missing.ToJsonString(), outside.ToJsonString());
        Assert.Equal("name-taken", await agent.Refused("library.name_person", new { person = nobody, name = " bea " }));
        Assert.Equal("unknown-person", await agent.Refused("library.join_people", new { person = nobody, into = carla }));
        Assert.Equal("unknown-person", await agent.Refused("library.join_people", new { person = nobody, into = ana }));
        Assert.Empty(agent.Asked);
        using (var store = new LibraryStore(LibraryFile))
        {
            Assert.Equal(4, store.Centroids().Count);
        }

        await agent.Run("library.name_person", new { person = nobody, name = "Dora" });
        Assert.Equal("Dora", (await agent.Run("library.name_person", new { person = nobody, name = "" }))["was"]!.GetValue<string>());
        Assert.Empty(agent.Asked);

        await agent.NotAllowed("library.join_people", new { person = nobody, into = bea });
        Assert.Equal(bea, (await agent.Run("library.join_people", new { person = nobody, into = bea }))["person"]!.GetValue<long>());
        Assert.Contains("Bea", Assert.Single(agent.Asked));
        Assert.Equal(2, Assert.Single((await agent.Run("library.facets", new { }))["people"]!.AsArray())!["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhatWasThereIsToldSoThatItCanBePutBack()
    {
        await using var agent = await Filled();
        var ids = await Ids(agent, new { });
        await agent.Run("library.tag", new { items = ids.Take(1), add = new[] { "beach" } });

        var tagged = await agent.Run("library.tag", new { items = ids.Take(2), add = new[] { "Beach", "sun" } });
        Assert.Equal(new[] { ids[1] }, Items(tagged["added"]!, "Beach"));
        Assert.Equal(ids.Take(2).Order(), Items(tagged["added"]!, "sun"));
        var untagged = await agent.Run("library.tag", new { items = ids, remove = new[] { "sun", "none" } });
        Assert.Equal(ids.Take(2).Order(), Items(untagged["removed"]!, "sun"));
        Assert.Empty(Items(untagged["removed"]!, "none"));

        var chosen = (await agent.Run("library.create_album", new { name = "Best", items = ids.Take(2) }))["album"]!.GetValue<long>();
        var updated = await agent.Run("library.update_album", new { album = chosen, add = ids.Skip(1).Take(2), remove = new[] { ids[0], ids[3] } });
        Assert.Equal(new[] { ids[2] }, updated["added"]!.AsArray().Select(i => i!.GetValue<long>()));
        Assert.Equal(new[] { ids[0] }, updated["removed"]!.AsArray().Select(i => i!.GetValue<long>()));

        // a filter of the person may have a place and people the agent is not told of, and it goes back all the same
        long smart;
        var filter = new LibraryFilter { Text = "oviedo", Place = "Oviedo", MinRating = 4 };
        using (var store = new LibraryStore(LibraryFile))
        {
            smart = store.CreateAlbum("North", "smart", filter, null);
        }

        var changed = await agent.Run("library.update_album", new { album = smart, filter = new { min_stars = 2 } });
        Assert.Equal(4, changed["filter_was"]!["min_stars"]!.GetValue<int>());
        Assert.DoesNotContain("Oviedo", changed.ToJsonString());
        Assert.Equal("one-filter", await agent.Refused("library.update_album", new { album = smart, filter = new { }, put_back = changed["put_back"]!.GetValue<string>() }));
        Assert.Equal("unknown-draft", await agent.Refused("library.update_album", new { album = smart, put_back = "filter-000000000000" }));
        await agent.Run("library.update_album", new { album = smart, put_back = changed["put_back"]!.GetValue<string>() });
        using (var store = new LibraryStore(LibraryFile))
        {
            Assert.Equal(filter.ToJson(), store.Album(smart)!.Filter!.ToJson());
        }

        Assert.Equal("en", (await agent.Run("app.set_language", new { language = "es" }))["was"]!.GetValue<string>());
        Assert.Empty(agent.Asked);
    }

    private static IEnumerable<long> Items(System.Text.Json.Nodes.JsonNode changes, string tag)
    {
        return changes.AsArray().Single(c => c!["tag"]!.GetValue<string>() == tag)!["items"]!.AsArray().Select(i => i!.GetValue<long>()).Order();
    }

    [Fact]
    public async Task ThePlacesOfTheLibraryCannotBeGuessedThroughAFilter()
    {
        File.Copy(Path.Combine(_world.In, "photo4.jpg"), Path.Combine(_world.Private, "secret.jpg"));
        long mine;
        await using (var agent = await Filled())
        {
            using (var store = new LibraryStore(LibraryFile))
            {
                store.ScanFolder(store.AddFolder(_world.Private), CancellationToken.None);
                var rows = store.Query(new LibraryFilter());
                store.SetMetadata(new[] { new LibraryStore.Metadata(rows.Single(r => Path.GetFileName(r.Path) == "photo1.jpg").Id, 1722679200, "exif", 0, 0, 0, 43.3, -5.8, "Oviedo, Asturias, España", "España") });
                Person(store, "secret.jpg", "Carla", 0);
                store.ChangeTags(new[] { rows.Single(r => Path.GetFileName(r.Path) == "secret.jpg").Id }, new[] { "hidden" }, Array.Empty<string>());
                // the person wrote this one, and it is theirs to say what is in it
                mine = store.CreateAlbum("North", "smart", new LibraryFilter { Text = "oviedo" }, null);
            }

            foreach (var part in new[] { "ovi", "madrid" })
            {
                Assert.Equal("off-by-configuration", await agent.Refused("library.find", new { filter = new { place = part } }));
                Assert.Equal("off-by-configuration", await agent.Refused("library.create_album", new { name = "x", filter = new { place = part } }));
                Assert.Equal("off-by-configuration", await agent.Refused("clocks.devices", new { of = new { filter = new { place = part } } }));
            }

            // a word that is a place, or somebody or a tag outside the allowed folders, is as any other
            var other = (await agent.Run("library.find", new { filter = new { text = "qwerty" } })).ToJsonString();
            foreach (var word in new[] { "oviedo", "carla", "hidden" })
            {
                Assert.Equal(other, (await agent.Run("library.find", new { filter = new { text = word } })).ToJsonString());
                Assert.Equal(4, (await agent.Run("library.create_album", new { name = word, filter = new { text = word } }))["count"]!.GetValue<int>());
            }

            Assert.Single(await Ids(agent, new { album = mine }));
        }

        await using var allowed = await AgentClient.StartAsync(_world, _bundle, new[] { "--place-names" });
        Assert.Single(await Ids(allowed, new { filter = new { place = "ovi" } }));
    }

    [Fact]
    public async Task LookingAtAFolderReadsNoFileOfTheOthers()
    {
        File.Copy(Path.Combine(_world.In, "photo4.jpg"), Path.Combine(_world.Private, "secret.jpg"));
        using var store = new LibraryStore(LibraryFile);
        store.ScanFolder(store.AddFolder(_world.Private), CancellationToken.None);

        await using var agent = await Filled();
        await agent.Run("library.scan", new { });

        Assert.Equal("secret.jpg", Path.GetFileName(Assert.Single(store.PendingMetadata(10)).Path));
        Assert.Equal(0, (await agent.Run("library.status", new { }))["still_to_look_at"]!.GetValue<int>());
    }

    /// <summary>Somebody whose face is in one photo.</summary>
    private static long Person(LibraryStore store, string photo, string? name, int which)
    {
        var face = new float[4];
        face[which] = 1;
        store.SetAnalysis(store.Query(new LibraryFilter()).Single(r => Path.GetFileName(r.Path) == photo).Id, photo, null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, face) });
        var person = store.AssignFaces(null, new[] { store.UnassignedFaces()[0].Id }, face, 1);
        return name is null ? person : store.NamePerson(person, name);
    }

    [Fact]
    public async Task PicturesAndFilmsComeOutOfTheLibrary()
    {
        await using var agent = await Filled();
        var ids = await Ids(agent, new { });

        var sheet = await agent.Run("library.sheet", new { items = ids });
        Assert.True(File.Exists(sheet["picture"]!.GetValue<string>()));
        Assert.False(sheet["shown_to_the_agent"]!.GetValue<bool>());
        Assert.Equal("too-few-values", await agent.Refused("library.sheet", new { items = Array.Empty<long>() }));

        var film = await agent.Run("library.create_film", new { title = "Trip", @out = "trip", from = new { items = ids.Take(3) }, use_ai = "off", music = new[] { Path.Combine(_world.In, "song1.mp3") } });
        Assert.Equal(Path.Combine(_world.Out, "trip.muninn"), film["film"]!["path"]!.GetValue<string>());
        Assert.Equal("one-selection", await agent.Refused("library.create_film", new { title = "Trip", @out = "b", from = new { }, use_ai = "off" }));
        Assert.Equal("nothing-selected", await agent.Refused("library.create_film", new { title = "Trip", @out = "b", from = new { filter = new { min_stars = 5 } }, use_ai = "off" }));
        Assert.Equal("unknown-memory", await agent.Refused("library.dismiss_memory", new { memory = "nothing" }));
        Assert.NotNull((await agent.Run("library.memories", new { }))["memories"]);
        Assert.Equal("unknown-person", await agent.Refused("library.name_person", new { person = 1, name = "Ana" }));
        Assert.Equal("unknown-person", await agent.Refused("library.hide_person", new { person = 1 }));
        Assert.Equal("unknown-person", await agent.Refused("library.join_people", new { person = 1, into = 2 }));
        Assert.Equal("bad-day", await agent.Refused("library.find", new { filter = new { from = "yesterday" } }));
    }

    /// <summary>A Windows without the permission to make symbolic links: the folder of the selection has hard links, or copies.</summary>
    [Fact]
    public async Task AFilmIsMadeOfTheLibraryWhereNoLinksCanBeMade()
    {
        await using var agent = await Filled(new Dictionary<string, string?> { ["MUNINN_NO_SYMLINKS"] = "1" });
        var ids = await Ids(agent, new { });

        var film = await agent.Run("library.create_film", new { title = "Trip", @out = "trip", from = new { items = ids.Take(3) }, use_ai = "off", music = new[] { Path.Combine(_world.In, "song1.mp3") } });

        var project = Muninn.Core.Model.ProjectPackage.Read(film["film"]!["path"]!.GetValue<string>());
        var drawn = project.Films[0].Tracks.Visual.Select(c => c.Source).Concat(project.Films[0].Excluded.Select(e => e.Source)).ToList();
        Assert.Equal(3, drawn.Count);
        // the film names the photos of the person, not what goes away with the folder
        Assert.All(drawn, f => Assert.Equal(Path.GetFullPath(_world.In), Path.GetDirectoryName(Path.GetFullPath(f))));
    }

    [Fact]
    public async Task PhotosAreImportedAndScannedOnlyIfThePersonAllowsIt()
    {
        var card = Directory.CreateDirectory(Path.Combine(_world.Root, "card", "DCIM", "100TEST")).FullName;
        File.Copy(Path.Combine(_world.In, "photo1.jpg"), Path.Combine(card, "IMG_0001.JPG"));
        var dated = Tag(Path.Combine(card, "IMG_0001.JPG"), "One", "2024:08:01 10:00:00");
        File.Copy(Path.Combine(_world.In, "photo2.jpg"), Path.Combine(_world.Root, "page.jpg"));
        var target = Directory.CreateDirectory(Path.Combine(_world.In, "imported")).FullName;
        await using var agent = await Start();

        var devices = await agent.Run("import.devices", new { });
        var device = Assert.Single(devices["devices"]!.AsArray())!["device"]!.GetValue<string>();
        // the folder of the library is not one the person allowed
        Assert.Null(devices["copied_to"]);
        Assert.Equal("import-destination", await agent.Refused("import.start", new { device }));
        Assert.Equal("unknown-device", await agent.Refused("import.start", new { device = "other", destination = target }));
        await agent.NotAllowed("import.start", new { device, destination = target });
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));

        var imported = await agent.Run("import.start", new { device, destination = target });
        Assert.Single(Directory.GetFiles(target, "*", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(card, "IMG_0001.JPG")), imported.ToJsonString());
        // it is looked through at once: what was taken in August is found in August
        Assert.True(imported["looked"]!["indexed"]!.GetValue<int>() >= 1);
        Assert.Equal(dated ? 1 : 0, (await Ids(agent, new { filter = new { from = "2024-08-01", to = "2024-08-01" } })).Count);
        Assert.Equal("nothing-to-import", await agent.Refused("import.start", new { device, destination = target }));

        await agent.NotAllowed("import.set_destination", new { folder = target });
        await agent.Run("import.set_destination", new { folder = target });
        Assert.Equal(target, (await agent.Run("import.devices", new { }))["copied_to"]!.GetValue<string>());

        Assert.Single((await agent.Run("scan.devices", new { }))["scanners"]!.AsArray());
        await agent.NotAllowed("scan.start", new { });
        Assert.Equal("no-scanner", await agent.Refused("scan.start", new { scanner = "other" }));
        var page = await agent.Run("scan.start", new { });
        Assert.StartsWith(target, page["path"]!.GetValue<string>());
        Assert.True(page["looked"]!["indexed"]!.GetValue<int>() >= 1);
    }

    [Fact]
    public async Task ASoundIsCleanedInACopy()
    {
        await using var agent = await Start();
        var song = Path.Combine(_world.In, "song1.mp3");
        var before = File.ReadAllBytes(song);

        var made = await agent.Run("media.clean", new { file = song, @out = "clean", even_volume = true });

        Assert.StartsWith(_world.Out, made["path"]!.GetValue<string>());
        Assert.True(File.Exists(made["path"]!.GetValue<string>()));
        Assert.Equal(before, File.ReadAllBytes(song));
        Assert.Equal("already-exists", await agent.Refused("media.clean", new { file = song, @out = "clean", even_volume = true }));
        Assert.Equal("unknown-option", await agent.Refused("media.clean", new { file = song, @out = "b", steady = "very" }));
        Assert.Equal("not-media", await agent.Refused("media.clean", new { file = _world.File(_world.In, "a.txt"), @out = "b", even_volume = true }));
    }

    [Fact]
    public async Task TheClocksChangeTheDatesOnlyIfThePersonAllowsIt()
    {
        // the engine takes no notice of a camera with fewer than three photos
        _world.Media(photos: 6);
        var tagged = new[] { ("photo1", "One", 9), ("photo2", "One", 10), ("photo3", "One", 11), ("photo4", "Two", 11), ("photo5", "Two", 12), ("photo6", "Two", 13) }
            .All(p => Tag(Path.Combine(_world.In, p.Item1 + ".jpg"), p.Item2, $"2024:08:01 {p.Item3:00}:00:00"));

        await using var agent = await Filled();
        var of = new { filter = new { } };
        if (!tagged)
        {
            // without exiv2 the photos have no camera
            Assert.Equal("one-device", await agent.Refused("clocks.align", new { of }));
            return;
        }

        var devices = (await agent.Run("clocks.devices", new { of }))["devices"]!.AsArray();
        Assert.Equal(2, devices.Count);
        Assert.All(devices, d => Assert.Null(d!["clock"]));
        var two = devices.Single(d => d!["name"]!.GetValue<string>().Contains("Two"))!["device"]!.GetValue<string>();
        var one = devices.Single(d => d!["device"]!.GetValue<string>() != two)!["device"]!.GetValue<string>();
        var clocks = new object[] { new { device = one, add_seconds = 0, right = true }, new { device = two, add_seconds = -7200 } };
        Assert.NotNull(await agent.Run("clocks.align", new { of }));
        Assert.NotNull(await agent.Run("clocks.same_moments", new { of, clocks }));
        await agent.NotAllowed("clocks.apply", new { of, clocks });

        // how far the dates go is in the question, and a drift cannot be counted from another year
        agent.Says = "decline";
        await agent.Refused("clocks.apply", new { of, clocks });
        Assert.Contains("2024-08-01 11:00 – 2024-08-01 13:00", Assert.Single(agent.Asked));
        Assert.Contains("2024-08-01 09:00 – 2024-08-01 11:00", agent.Asked[0]);
        agent.Says = "accept";
        agent.Asked.Clear();
        Assert.Equal("counted-from-other-days", await agent.Refused("clocks.apply", new { of, clocks = new[] { new { device = two, add_seconds = 0, add_seconds_per_day = 60, counted_from = -2_000_000_000L } } }));
        Assert.Empty(agent.Asked);
        Assert.Equal("unknown-device", await agent.Refused("clocks.apply", new { of, clocks = new[] { new { device = "device-0", add_seconds = 1 } } }));
        Assert.Equal("no-clocks", await agent.Refused("clocks.reset", new { of }));

        var applied = (await agent.Run("clocks.apply", new { of, clocks }))["devices"]!.AsArray();
        Assert.Equal(-7200, applied.Single(d => d!["device"]!.GetValue<string>() == two)!["clock"]!["adds_seconds"]!.GetValue<long>());
        Assert.Equal(new[] { "2024-08-01 09:00", "2024-08-01 09:00", "2024-08-01 10:00", "2024-08-01 10:00", "2024-08-01 11:00", "2024-08-01 11:00" }, await Dates(agent));

        agent.Says = "decline";
        agent.Asked.Clear();
        await agent.Refused("clocks.reset", new { of });
        Assert.Contains("2024-08-01 09:00 – 2024-08-01 11:00", Assert.Single(agent.Asked));
        Assert.Contains("2024-08-01 11:00 – 2024-08-01 13:00", agent.Asked[0]);
        agent.Says = "accept";
        agent.Asked.Clear();
        await agent.Run("clocks.reset", new { of });
        Assert.Equal("2024-08-01 13:00", (await Dates(agent))[^1]);
    }

    private static async Task<IReadOnlyList<string>> Dates(AgentClient agent)
    {
        return (await agent.Run("library.find", new { sort = "date-asc" }))["items"]!.AsArray().Select(i => i!["taken"]!.GetValue<string>()).ToList();
    }

    /// <summary>Writes the camera and the date in a photo, if this computer has what does it.</summary>
    private static bool Tag(string photo, string model, string date)
    {
        try
        {
            using var exif = System.Diagnostics.Process.Start("exiv2", new[] { "-M", "set Exif.Image.Make Test", "-M", $"set Exif.Image.Model {model}", "-M", $"set Exif.Photo.DateTimeOriginal {date}", photo });
            exif.WaitForExit();
            return exif.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private Task<AgentClient> Start(IReadOnlyDictionary<string, string?>? environment = null)
    {
        return AgentClient.StartAsync(_world, _bundle, environment: environment);
    }

    private async Task<AgentClient> Filled(IReadOnlyDictionary<string, string?>? environment = null)
    {
        var agent = await Start(environment);
        await agent.Run("library.add_folder", new { folder = _world.In });
        agent.Asked.Clear();
        return agent;
    }

    private static async Task<IReadOnlyList<long>> Ids(AgentClient agent, object args)
    {
        return (await agent.Run("library.find", args))["items"]!.AsArray().Select(i => i!["item"]!.GetValue<long>()).ToList();
    }
}
