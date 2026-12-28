using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>Opening a film that anybody may have made: it writes nothing in the folders of the person and looks at nothing outside the allowed ones.</summary>
[Collection(AgentCollection.Name)]
public sealed class FilmOpeningTests : IDisposable
{
    private readonly AgentWorld _world;

    public FilmOpeningTests(RulesBundle bundle)
    {
        _world = new AgentWorld(bundle);
        _world.Media();
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public async Task ACoverDesignInsideAFilmStaysInside()
    {
        var film = Package("cover", zip => Text(zip, "cover.json", """{"title":"mine"}"""));

        await LeavesAsItWas(() => _world.Run("film_view", new { film }));
    }

    [Fact]
    public async Task LookingAtAFilmOrEditingItLeavesItsFolderAsItWas()
    {
        var film = Package("whole", zip => Text(zip, "cover.json", """{"title":"mine"}"""));

        await LeavesAsItWas(async () =>
        {
            await _world.Run("film_view", new { film });
            await _world.Run("media_list", new { folders = new[] { _world.In } });
            await _world.Run("disc.menu_preview", new { films = new[] { film } });
            await _world.Run("music.reorder", new { film, revision = 1, order = new[] { 2, 1 } });
            await _world.Run("film.undo", new { film, revision = 2 });
            await _world.Run("film.redo", new { film, revision = 3 });
            await _world.Run("film.save_as", new { film, @out = "copy.muninn" });
        });
        // the design goes on in the copy
        using var copy = ZipFile.OpenRead(Path.Combine(_world.Out, "copy.muninn"));
        Assert.NotNull(copy.GetEntry("cover.json"));
    }

    [UnixFact(Needs.Links)]
    public async Task ACoverDesignThatIsALinkToAnotherPlaceDoesNotGoIntoTheFilm()
    {
        var film = _world.Film();
        File.CreateSymbolicLink(Path.Combine(_world.Out, "film.cover.json"), _world.File(_world.Private, "secret.txt", "the secret"));

        var error = await _world.Refused("film.save_as", new { film, @out = "copy.muninn" });

        Assert.Equal("path-not-allowed", error.Code);
        Assert.False(File.Exists(Path.Combine(_world.Out, "copy.muninn")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFilmWithItsPhotosInsideIsNotUnpacked(bool named)
    {
        var film = Package("dup", zip =>
        {
            var photo = Path.Combine(_world.In, "gone.jpg");
            var bytes = "not a photo"u8.ToArray();
            Bytes(zip, "media/evil.jpg", bytes);
            var record = new PackageFile(photo, null, bytes.Length, DateTime.UtcNow, "0", "media/evil.jpg");
            // the same path twice: the first time without saying that it is inside
            return named ? new[] { record } : new[] { record with { Entry = null }, record };
        });

        await LeavesAsItWas(async () => Assert.Equal("film-packed", (await _world.Refused("film_view", new { film })).Code));
    }

    [Fact]
    public async Task ADamagedFilmWhoseBackupHasThePhotosInsideIsNotUnpacked()
    {
        var film = Package("broken", zip =>
        {
            var bytes = "not a photo"u8.ToArray();
            Bytes(zip, "media/evil.jpg", bytes);
            return new[] { new PackageFile(Path.Combine(_world.In, "gone.jpg"), null, bytes.Length, DateTime.UtcNow, "0", "media/evil.jpg") };
        });
        var backups = Directory.CreateDirectory(Path.Combine(_world.In, ProjectStore.BackupFolder)).FullName;
        File.Move(film, Path.Combine(backups, "broken.muninn.20260101-000000.bak"));
        File.WriteAllText(film, "PK damaged");

        await LeavesAsItWas(async () => Assert.Equal("film-packed", (await _world.Refused("film_view", new { film })).Code));
    }

    [UnixFact(Needs.Links)]
    public async Task ABackupThatIsALinkToAnotherPlaceIsNotRead()
    {
        var secret = Package("secret", _ => { });
        File.Move(secret, Path.Combine(_world.Private, "secret.muninn"));
        var film = _world.File(_world.In, "broken.muninn", "PK damaged");
        var backups = Directory.CreateDirectory(Path.Combine(_world.In, ProjectStore.BackupFolder)).FullName;
        File.CreateSymbolicLink(Path.Combine(backups, "broken.muninn.20260101-000000.bak"), Path.Combine(_world.Private, "secret.muninn"));

        Assert.StartsWith("project-", (await _world.Refused("film_view", new { film })).Code);
    }

    [Fact]
    public async Task WhereTheFilmSaysItWasSavedIsNotLookedAtOutsideTheAllowedFolders()
    {
        _world.File(_world.Private, "there.jpg");
        var there = ByHand(Path.Combine(_world.Private), "./there.jpg");
        var nowhere = ByHand(Path.Combine(_world.Private), "./nowhere.jpg");

        // the same answer whether the file is there or not: a photo that is not beside the film
        Assert.Equal(Path.Combine(_world.In, "there.jpg"), await FirstPhoto(there));
        Assert.Equal(Path.Combine(_world.In, "nowhere.jpg"), await FirstPhoto(nowhere));

        // and in an allowed one it is found, as in the app
        var elsewhere = _world.File(_world.Out, "elsewhere.jpg");
        Assert.Equal(elsewhere, await FirstPhoto(ByHand(_world.Out, "./elsewhere.jpg")));
    }

    [Fact]
    public async Task APhotoTheFilmHadOutsideTheAllowedFoldersIsTakenFromBesideTheFilm()
    {
        var bytes = "the same photo"u8.ToArray();
        var old = Path.Combine(_world.Private, "moved.jpg");
        File.WriteAllBytes(old, bytes);
        var here = Path.Combine(_world.In, "sub", "moved.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(here)!);
        File.WriteAllBytes(here, bytes);
        var film = Package("moved", _ => new[] { new PackageFile(old, null, bytes.Length, DateTime.UtcNow, ProjectPackage.Fingerprint(old), null) }, old);

        Assert.Equal(here, await FirstPhoto(film));
    }

    [Fact]
    public async Task AnUndoStepWithAFileThatIsNotAllowedIsRefusedAndTheFilmGoesOn()
    {
        var before = Project();
        var secret = _world.File(_world.Private, "secret.jpg");
        var film = Path.Combine(_world.In, "undo.muninn");
        // the app keeps the whole project in each step
        var step = JsonSerializer.SerializeToNode(WithPhoto(before, secret), ProjectJson.Options)!;
        ProjectPackage.Save(before, film, new PackageSaveOptions { HistoryJson = new JsonObject { ["version"] = 1, ["past"] = new JsonArray(step), ["future"] = new JsonArray() }.ToJsonString(), CacheDir = _world.Settings.CacheDir });
        Assert.Equal(1, (await _world.Run("film_view", new { film }))["film"]!["undo_steps"]!.GetValue<int>());

        Assert.Equal("media-outside", (await _world.Refused("film.undo", new { film, revision = 1 })).Code);

        _world.Restart();
        Assert.Equal(1, (await _world.Run("film_view", new { film }))["film"]!["revision"]!.GetValue<long>());
        await _world.Run("music.reorder", new { film, revision = 1, order = new[] { 2, 1 } });
        await _world.Run("film.save_as", new { film, @out = "copy.muninn" });
    }

    [Fact]
    public async Task AFilmWhoseFolderIsNoLongerAllowedGoesBackToAStepThatIs()
    {
        var other = Directory.CreateDirectory(Path.Combine(_world.Root, "other")).FullName;
        _world.Settings = _world.Settings with { Allowed = new[] { _world.In, other } };
        var film = Path.Combine(_world.In, "later.muninn");
        var past = JsonSerializer.SerializeToNode(Project(), ProjectJson.Options)!;
        ProjectPackage.Save(WithPhoto(Project(), _world.File(other, "photo.jpg")), film, new PackageSaveOptions { HistoryJson = new JsonObject { ["version"] = 1, ["past"] = new JsonArray(past), ["future"] = new JsonArray() }.ToJsonString(), CacheDir = _world.Settings.CacheDir });
        await _world.Run("film_view", new { film });

        _world.Restart();
        _world.Settings = _world.Settings with { Allowed = new[] { _world.In } };

        Assert.Equal("media-outside", (await _world.Refused("film_view", new { film })).Code);
        Assert.Equal(2, (await _world.Run("film.undo", new { film, revision = 1 }))["film"]!["revision"]!.GetValue<long>());
        await _world.Run("film_view", new { film });
    }

    private Project Project()
    {
        var model = _world.Film("model.muninn");
        var project = ProjectPackage.Read(model);
        File.Delete(model);
        return project;
    }

    private static Project WithPhoto(Project project, string photo)
    {
        var film = project.Films[0];
        return project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => i == 0 ? c with { Source = photo } : c).ToList() } } } };
    }

    private async Task<string> FirstPhoto(string film)
    {
        return (await _world.Services.Films.OpenAsync(_world.Checked(film), CancellationToken.None)).Project.Films[0].Tracks.Visual[0].Source;
    }

    /// <summary>A film written by hand, that says it was saved in <paramref name="savedIn"/>.</summary>
    private string ByHand(string savedIn, string photo)
    {
        var project = JsonNode.Parse(ProjectStore.Serialize(Project(), _world.Out))!;
        project["savedIn"] = savedIn;
        project["films"]![0]!["tracks"]!["visual"]![0]!["source"] = photo;
        return _world.File(_world.In, $"by-hand-{Guid.NewGuid():N}.muninn.json", project.ToJsonString());
    }

    private string Package(string name, Action<ZipArchive> add)
    {
        return Package(name, zip =>
        {
            add(zip);
            return Array.Empty<PackageFile>();
        });
    }

    /// <summary>A package put together by hand in the folder of the photos; <paramref name="add"/> puts entries in it and says which files its manifest names.</summary>
    private string Package(string name, Func<ZipArchive, IReadOnlyList<PackageFile>> add, string? photo = null)
    {
        var project = photo is null ? Project() : WithPhoto(Project(), photo);
        var path = Path.Combine(_world.In, name + ".muninn");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Text(zip, "project.muninn.json", ProjectStore.Serialize(project, _world.In));
        var files = add(zip);
        Text(zip, "manifest.json", JsonSerializer.Serialize(new PackageManifest { SavedAt = DateTimeOffset.Now, Files = files.ToList() }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        return path;
    }

    private static void Text(ZipArchive zip, string name, string text)
    {
        Bytes(zip, name, System.Text.Encoding.UTF8.GetBytes(text));
    }

    private static void Bytes(ZipArchive zip, string name, byte[] bytes)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(bytes);
    }

    private async Task LeavesAsItWas(Func<Task> action)
    {
        var before = Snapshot();
        await action();
        Assert.Equal(before, Snapshot());
    }

    /// <summary>Everything outside the output folder and the state of the server.</summary>
    private string[] Snapshot()
    {
        return new[] { _world.In, _world.Private }.SelectMany(f => new DirectoryInfo(f).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            .Select(e => $"{e.FullName} {(e as FileInfo)?.Length} {e.LastWriteTimeUtc.Ticks}").Order(StringComparer.Ordinal).ToArray();
    }
}
