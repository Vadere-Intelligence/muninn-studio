using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Disc;
using Muninn.Server.Mcp;
using Muninn.Server.Mcp.Areas;

namespace Muninn.Server.Tests.Mcp;

/// <summary>A fact that draws films; skipped where there is nothing to draw them with (a runner without a screen).</summary>
public sealed class RendererFactAttribute : FactAttribute
{
    public RendererFactAttribute()
    {
        if (Preflight.Rendering() is { Count: > 0 } missing)
        {
            Skip = string.Join(' ', missing);
        }
    }
}

public sealed class RendererTheoryAttribute : TheoryAttribute
{
    public RendererTheoryAttribute()
    {
        Skip = new RendererFactAttribute().Skip;
    }
}

/// <summary>What comes out of a film, through the server: videos, covers, photobook, discs; and the extras and the power switch.</summary>
[Collection(AgentCollection.Name)]
public sealed class OutputAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly AgentWorld _world;
    private readonly string _film;

    public OutputAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _world = new AgentWorld(bundle);
        _world.Media();
        _film = _world.Film();
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    // ---- exports ----

    [Fact]
    public async Task ExportsAreExplainedAndCheckedBeforeTheyStart()
    {
        await using var agent = await Start();

        var options = await agent.Run("export.options", new { film = _film });
        Assert.Equal(new[] { "hq", "small", "mobile", "youtube", "whatsapp", "telegram", "tv" }.Order(), options["profiles"]!.AsArray().Select(p => p!["profile"]!.GetValue<string>()).Order());
        Assert.All(options["profiles"]!.AsArray(), p => Assert.True(p!["bytes_to"]!.GetValue<long>() > 0));

        Assert.Equal("unknown-option", await agent.Refused("export.video", new { film = _film, @out = "a", profile = "best" }));
        Assert.Equal("custom-profile", await agent.Refused("export.video", new { film = _film, @out = "a", profile = "custom" }));
        Assert.Equal("custom-profile", await agent.Refused("export.video", new { film = _film, @out = "a", custom = new { size = "720p" } }));
        Assert.Equal("one-or-each", await agent.Refused("export.video", new { film = _film, @out = "a", section = 1, each_section = true }));
        Assert.Equal("outside-output", await agent.Refused("export.video", new { film = _film, @out = Path.Combine(_world.Private, "a") }));
        Assert.Equal("path-not-allowed", await agent.Refused("export.video", new { film = Path.Combine(_world.Private, "a.muninn"), @out = "a" }));
        Assert.Equal("out-of-range", await agent.Refused("export.gif", new { film = _film, @out = "a", seconds = 100 }));
        Assert.Equal("after-the-end", await agent.Refused("export.gif", new { film = _film, @out = "a", start = 500 }));
        Assert.Equal("after-the-end", await agent.Refused("export.picture", new { film = _film, @out = "a", at = 500 }));
        Assert.Equal("unknown-option", await agent.Refused("export.sound", new { film = _film, @out = "a", format = "ogg" }));
        Assert.Equal("unknown-option", await agent.Refused("export.frames", new { film = _film, out_folder = "a", format = "bmp" }));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_world.Out).Where(f => f != _film));
    }

    [RendererFact]
    public async Task AFilmIsExportedAsVideosPicturesAndSound()
    {
        await using var agent = await Start();

        Assert.Equal("hevc-needed", await agent.Refused("export.video", new { film = _film, @out = "a", profile = "custom", custom = new { size = "4320p" } }));
        Assert.Equal("needs-extra", await agent.Refused("export.video", new { film = _film, @out = "a", profile = "custom", custom = new { smooth = true } }));
        var video = Assert.Single((await agent.Run("export.video", new { film = _film, @out = "small", profile = "custom", custom = new { size = "720p", quality = "light", fps = "24" } }))["videos"]!.AsArray())!;
        Assert.Equal(Path.Combine(_world.Out, "small.mp4"), video["path"]!.GetValue<string>());
        Assert.StartsWith("1280,720,24/1", Probe(video["path"]!.GetValue<string>()));
        Assert.Equal("already-exists", await agent.Refused("export.video", new { film = _film, @out = "small" }));

        var shared = Assert.Single((await agent.Run("export.video", new { film = _film, @out = "send", profile = "whatsapp", each_section = true }))["videos"]!.AsArray())!;
        Assert.Equal("send - 1 Summer.mp4", Path.GetFileName(shared["path"]!.GetValue<string>()));

        Assert.EndsWith(".gif", (await agent.Run("export.gif", new { film = _film, @out = "moment", seconds = 1, width = 240 }))["path"]!.GetValue<string>());
        var frames = await agent.Run("export.frames", new { film = _film, out_folder = "stills", per_second = 0.5 });
        Assert.Equal(Directory.GetFiles(Path.Combine(_world.Out, "stills")).Length, frames["pictures"]!.GetValue<int>());
        Assert.True(frames["pictures"]!.GetValue<int>() > 2);
        Assert.Equal("already-exists", await agent.Refused("export.frames", new { film = _film, out_folder = "stills" }));
        Assert.True(File.Exists((await agent.Run("export.sound", new { film = _film, @out = "sound", format = "m4a" }))["path"]!.GetValue<string>()));
        Assert.StartsWith("1920,1080", Probe((await agent.Run("export.picture", new { film = _film, @out = "picture", at = 2, format = "png" }))["picture"]!.GetValue<string>()));
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(_world.Out), f => Path.GetFileName(f).StartsWith('.'));
        Assert.Empty(agent.Asked);
    }

    // ---- covers and photobook ----

    [Fact]
    public async Task ACoverIsDesignedChangedExportedAndSaved()
    {
        await using var agent = await Start();
        Assert.Contains((await agent.Run("covers.options", new { }))["formats"]!.AsArray(), f => f!["format"]!.GetValue<string>() == "dvd-case");
        Assert.Equal("no-saved-cover", await agent.Refused("covers.open", new { film = _film }));

        var proposed = await agent.Run("covers.propose", new { film = _film, count = 2 });
        Assert.True(File.Exists(proposed["picture"]!.GetValue<string>()));
        var first = proposed["about"]!["designs"]![0]!["design"]!.GetValue<string>();
        var view = await agent.Run("covers.view", new { design = first });
        Assert.Equal(4, view["pictures"]!.AsArray().Count);
        // the chapter is called as a place
        Assert.DoesNotContain("Cudillero", view.ToJsonString());
        Assert.NotNull(view["texts_hidden"]);

        var edited = await agent.Run("covers.edit", new { design = first, title = "Our summer", subtitle = "Two weeks", picture = 2, zoom = 1.5, style = "minimal", font = "bebas", back = "grid", colors = new { accent = "#00AA55" } });
        var design = edited["design"]!.GetValue<string>();
        Assert.NotEqual(first, design);
        Assert.Equal(("Our summer", "Two weeks", "minimal", "bebas", "#00aa55"), (Text(edited, "title"), Text(edited, "subtitle"), Text(edited, "style"), Text(edited, "font"), Text(edited["colors"]!, "accent")));
        Assert.Equal(1.5, edited["main"]!["zoom"]!.GetValue<double>());
        // the one before stays as it was
        Assert.NotEqual("Our summer", Text(await agent.Run("covers.view", new { design = first }), "title"));
        var other = await agent.Run("covers.edit", new { design, photo = Path.Combine(_world.In, "photo4.jpg"), palette = 1 });
        Assert.NotNull(other["design"]);

        Assert.Equal("unknown-option", await agent.Refused("covers.edit", new { design, style = "baroque" }));
        Assert.Equal("bad-colour", await agent.Refused("covers.edit", new { design, colors = new { ink = "red" } }));
        Assert.Equal("one-picture", await agent.Refused("covers.edit", new { design, picture = 1, photo = Path.Combine(_world.In, "photo4.jpg") }));
        Assert.Equal("path-not-allowed", await agent.Refused("covers.edit", new { design, photo = Path.Combine(_world.Private, "photo.jpg") }));
        Assert.Equal("unknown-draft", await agent.Refused("covers.view", new { design = "cover-../../x" }));
        Assert.Equal("unknown-option", await agent.Refused("covers.preview", new { design, format = "vhs" }));
        Assert.True(File.Exists((await agent.Run("covers.preview", new { design, format = "disc-print" }))["picture"]!.GetValue<string>()));
        Assert.True(File.Exists((await agent.Run("covers.pictures", new { design }))["picture"]!.GetValue<string>()));

        var files = (await agent.Run("covers.export", new { design, out_folder = "covers", formats = new[] { "bluray-case", "youtube" }, png = false }))["files"]!.AsArray();
        Assert.Equal(new[] { "Our summer-bluray-case.pdf", "Our summer-youtube.jpg" }, files.Select(f => Path.GetFileName(f!["path"]!.GetValue<string>())).Order());
        Assert.Equal("already-exists", await agent.Refused("covers.export", new { design, out_folder = "covers", formats = new[] { "youtube" } }));
        Assert.Equal("nothing-to-write", await agent.Refused("covers.export", new { design, out_folder = "more", formats = new[] { "cd-front" }, pdf = false, png = false }));
        Assert.Empty(agent.Asked);

        var saved = Path.Combine(_world.Out, "film.cover.json");
        await agent.NotAllowed("covers.save", new { design });
        Assert.False(File.Exists(saved));
        await agent.Run("covers.save", new { design });
        Assert.Contains(saved, Assert.Single(agent.Asked));
        Assert.Equal("Our summer", Text(await agent.Run("covers.open", new { film = _film }), "title"));

        // a design somebody else wrote may name any file of the computer
        string Written(string path) => JsonSerializer.Serialize(path, RpcJson.Options);
        var text = File.ReadAllText(saved);
        Assert.Contains(Written(Path.Combine(_world.In, "photo2.jpg")), text);
        File.WriteAllText(saved, text.Replace(Written(Path.Combine(_world.In, "photo2.jpg")), Written(_world.File(_world.Private, "photo2.jpg"))));
        Assert.Equal("media-outside", await agent.Refused("covers.open", new { film = _film }));
        Assert.Equal("media-outside", await agent.Refused("photobook.propose", new { film = _film, format = "booklet-bluray" }));
        File.WriteAllText(saved, "{\"style\":\"poster\",\"hero\":{\"path\":\"photo2.jpg\"}}");
        Assert.Equal("media-not-a-path", await agent.Refused("covers.open", new { film = _film }));
    }

    [Fact]
    public async Task APhotobookIsLaidOutChangedAndPrinted()
    {
        await using var agent = await Start();
        Assert.Equal(7, (await agent.Run("photobook.options", new { }))["formats"]!.AsArray().Count);
        Assert.Equal("unknown-option", await agent.Refused("photobook.propose", new { film = _film, format = "a3" }));
        Assert.Equal("booklets-only", await agent.Refused("photobook.propose", new { film = _film, imposed = true }));
        Assert.Equal("out-of-range", await agent.Refused("photobook.propose", new { film = _film, min_pages = 2 }));

        var made = await agent.Run("photobook.propose", new { film = _film, format = "square-21", min_pages = 4, max_pages = 12, title = "Our book" });
        var book = made["book"]!.GetValue<string>();
        Assert.Equal("Our book", Text(made, "title"));
        Assert.DoesNotContain("Cudillero", made.ToJsonString());
        var pages = made["pages"]!.AsArray();
        var full = pages.First(p => p!["photos"] is not null && p["kind"]!.GetValue<string>() is "photos" or "journal")!;
        var page = full["page"]!.GetValue<int>();

        var edited = await agent.Run("photobook.edit", new { book, changes = new[] { new { kind = "remove", page, slot = 1 } } });
        Assert.Equal(made["photos"]!.GetValue<int>() - 1, edited["photos"]!.GetValue<int>());
        Assert.Equal(made["photos"]!.GetValue<int>(), (await agent.Run("photobook.view", new { book }))["photos"]!.GetValue<int>());
        if (pages.FirstOrDefault(p => p!["other_templates"] is not null) is { } changeable)
        {
            var template = changeable["other_templates"]![0]!.GetValue<string>();
            Assert.NotNull(await agent.Run("photobook.edit", new { book, changes = new[] { new { kind = "template", page = changeable["page"]!.GetValue<int>(), template } } }));
        }

        Assert.Equal("no-such-slot", await agent.Refused("photobook.edit", new { book, changes = new[] { new { kind = "remove", page, slot = 40 } } }));
        Assert.Equal("out-of-range", await agent.Refused("photobook.edit", new { book, changes = new[] { new { kind = "template", page = 300 } } }));
        Assert.Equal("unknown-option", await agent.Refused("photobook.edit", new { book, changes = new[] { new { kind = "burn", page } } }));
        Assert.Equal("no-changes", await agent.Refused("photobook.edit", new { book, changes = Array.Empty<object>() }));
        Assert.Equal("unknown-draft", await agent.Refused("photobook.view", new { book = "cover-000000000000" }));
        Assert.True(File.Exists((await agent.Run("photobook.preview", new { book, page = 2 }))["picture"]!.GetValue<string>()));
        Assert.True(File.Exists((await agent.Run("photobook.preview", new { book, spreads = 3 }))["picture"]!.GetValue<string>()));

        var printed = await agent.Run("photobook.export", new { book, @out = "book" });
        Assert.Equal("%PDF", File.ReadAllText(printed["path"]!.GetValue<string>())[..4]);
        Assert.Equal("already-exists", await agent.Refused("photobook.export", new { book, @out = "book.pdf" }));
        Assert.Equal("outside-output", await agent.Refused("photobook.export", new { book, @out = Path.Combine(_world.In, "book.pdf") }));
    }

    /// <summary>A small file can be an enormous picture. The film that is made of its folder does without it, and is as good as any other.</summary>
    [RendererFact]
    public async Task APictureLeftOutForItsSizeDoesNotStopTheFilm()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_world.In, "sent")).FullName;
        File.Copy(Path.Combine(_world.In, "photo1.jpg"), Path.Combine(folder, "a.jpg"));
        File.Copy(Path.Combine(_world.In, "photo2.jpg"), Path.Combine(folder, "b.jpg"));
        _world.HugePicture(folder, "huge.png");
        await using var agent = await Start();

        var made = await agent.Run("film_create", new { folders = new[] { folder }, title = "Sent", @out = "sent", use_ai = "off", intro = false });
        var film = made["film"]!["path"]!.GetValue<string>();

        Assert.NotNull(await agent.Run("film_preview", new { film, frames = 2 }));
        var video = Assert.Single((await agent.Run("export.video", new { film, @out = "sent", profile = "custom", custom = new { size = "720p", quality = "light", fps = "24" } }))["videos"]!.AsArray())!;
        Assert.True(new FileInfo(video["path"]!.GetValue<string>()).Length > 10_000);
        Assert.Equal("picture-too-big", await agent.Refused("scene.bring_back", new { film, revision = 1, items = new[] { 1 } }));
    }

    // ---- discs ----

    [Fact]
    public async Task ADiscIsEstimatedAndItsMenuPainted()
    {
        await using var agent = await Start();
        Assert.NotEmpty((await agent.Run("disc.options", new { }))["menu_themes"]!.AsArray());
        var size = await agent.Run("disc.estimate", new { films = new[] { _film }, format = "dvd" });
        Assert.True(size["fits"]!.GetValue<bool>());
        Assert.Equal("unknown-format", await agent.Refused("disc.estimate", new { films = new[] { _film }, format = "vhs" }));
        Assert.Equal("unknown-option", await agent.Refused("disc.estimate", new { films = new[] { _film }, medium = "floppy" }));

        var menu = await agent.Run("disc.menu_preview", new { films = new[] { _film }, title = "Our disc", menu = new { words = new { play_all = "Go" }, chapters = new[] { new { film = 1, chapter = 1, name = "The beach", photo = Path.Combine(_world.In, "photo3.jpg") } } } });
        Assert.True(File.Exists(menu["picture"]!.GetValue<string>()));
        Assert.DoesNotContain("Cudillero", menu.ToJsonString());
        Assert.Equal("no-such-part", await agent.Refused("disc.menu_preview", new { films = new[] { _film }, menu = new { films = new[] { new { film = 3, name = "x" } } } }));
        Assert.Equal("path-not-allowed", await agent.Refused("disc.menu_preview", new { films = new[] { _film }, menu = new { background_photo = Path.Combine(_world.Private, "a.jpg") } }));
        Assert.Equal("path-not-allowed", await agent.Refused("disc.menu_preview", new { films = new[] { _film }, menu = new { chapters = new[] { new { film = 1, chapter = 1, photo = Path.Combine(_world.Private, "a.jpg") } } } }));
    }

    [Fact]
    public async Task TheSubtitlesThatADiscWillNotHaveAreTold()
    {
        static Project Written(Project project, bool painted)
        {
            return project with { Films = project.Films.Select(f => f with { Subtitles = new SubtitleTrack { Burn = painted, Cues = new List<SubtitleCue> { new() { Id = "s1", Start = 1, End = 2, Text = "Hello" } } } }).ToList() };
        }

        var film = _world.Film("written.muninn", p => Written(p, painted: false));
        await using var agent = await Start();

        var lost = await agent.Run("disc.estimate", new { films = new[] { film }, format = "dvd" });
        Assert.True(lost["has_subtitles_that_would_be_lost"]!.GetValue<bool>());
        // the box of the window is of no use to an agent
        Assert.Contains("burn_subtitles", lost["warnings"]!.ToJsonString());
        Assert.DoesNotContain(lost["warnings"]!.AsArray(), w => w!.GetValue<string>() == Muninn.Core.Localization.Loc.T("disc.subtitles.notOnDisc", ("film", "Summer")));
        var kept = await agent.Run("disc.estimate", new { films = new[] { film }, format = "dvd", burn_subtitles = true });
        Assert.Null(kept["has_subtitles_that_would_be_lost"]);
        Assert.DoesNotContain("burn_subtitles", kept["warnings"]!.ToJsonString());

        var project = Written(new Project { Films = new List<Film> { new() { Id = "f", Name = "Summer" } } }, painted: false);
        Assert.Equal(Muninn.Core.Localization.Loc.T("mcp.ask.noSubtitles", ("title", "«Summer»")), Assert.Single(DiscArea.AboutSubtitles(false, project.Films)).ToString());
        Assert.Empty(DiscArea.AboutSubtitles(false, Written(project, painted: true).Films));
        Assert.Equal(Muninn.Core.Localization.Loc.T("mcp.ask.subtitles"), Assert.Single(DiscArea.AboutSubtitles(true, project.Films)).ToString());
    }

    [Fact]
    public async Task AMenuWithoutAFontDoesNotBlameThePhotos()
    {
        // a file that is not a font stands for a computer without one
        await using var agent = await Start(environment: new Dictionary<string, string?> { ["MUNINN_FONT"] = _world.File(_world.Root, "broken.ttf") });

        var (answer, error) = await agent.Call("disc.menu_preview", new { films = new[] { _film } });

        Assert.True(error);
        Assert.Contains("MUNINN_FONT", answer["error"]!["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("bd", "viaje", true)]
    [InlineData("dvd", "viaje", false)]
    [InlineData("bd", null, true)]
    public async Task AMenuStartsAsInTheApp(string format, string? theme, bool moves)
    {
        MenuCustomization? menu = null;
        var asked = new DiscMenuArea.MenuArgs();
        var film = _world.Film("themed.muninn", p => p with { Films = new List<Film> { p.Films[0] with { Theme = theme } } });
        using var world = new AgentWorld(_bundle, actions: new[]
        {
            AgentAction.Create<NoArgs>("test.menu", "x", AgentEffect.Reads, async (context, _, ct) =>
            {
                menu = await DiscMenuArea.ReadAsync(context, asked, await context.OpenAsync(context.Paths.Check(PathRole.Film, film), ct), format, ct);
                return new AgentReply(new { });
            }),
        }, change: s => s with { Allowed = new[] { _world.In, _world.Out } });
        var song = Path.Combine(_world.In, "song1.mp3");

        await world.Run("test.menu", new { });
        Assert.Equal((theme ?? "cine", moves, moves ? song : null), (menu!.Template, menu.Animated, menu.MusicFile));

        // what the agent says goes first
        asked = new DiscMenuArea.MenuArgs { Theme = "navidad", Moving = false, Silent = true };
        await world.Run("test.menu", new { });
        Assert.Equal(("navidad", false, null), (menu.Template, menu.Animated, menu.MusicFile));
    }

    [Fact]
    public async Task ADriveWithNothingInItIsSaidAndNotBurned()
    {
        File.WriteAllBytes(Path.Combine(_world.Out, "disc.iso"), new byte[3 * 1024 * 1024]);
        await using var agent = await Start(environment: new Dictionary<string, string?> { ["MUNINN_FAKE_DRIVE"] = "empty" });

        var drive = Assert.Single((await agent.Run("burn.drives", new { }))["drives"]!.AsArray())!;

        Assert.Null(drive["disc"]);
        Assert.NotNull(drive["drive"]);
        Assert.Equal("cannot-burn", await agent.Refused("burn.start", new { image = "disc.iso" }));
        Assert.Empty(agent.Asked);
    }

    [Fact]
    public async Task ADiscIsBurnedOnlyIfThePersonAllowsItAndStoppingItAsksToo()
    {
        var image = Path.Combine(_world.Out, "disc.iso");
        File.WriteAllBytes(image, new byte[3 * 1024 * 1024]);
        await using var agent = await Start();

        var drives = await agent.Run("burn.drives", new { });
        Assert.True(drives["only_rehearses"]!.GetValue<bool>());
        Assert.Single(drives["drives"]!.AsArray());
        Assert.Equal("which-drive", await agent.Refused("burn.start", new { image, drive = "/dev/sda" }));
        Assert.Equal("not-an-image", await agent.Refused("burn.start", new { image = Path.Combine(_world.In, "photo1.jpg") }));
        Assert.Equal("path-not-allowed", await agent.Refused("burn.start", new { image = Path.Combine(_world.Private, "a.iso") }));
        await agent.NotAllowed("burn.start", new { image });
        Assert.Empty((await agent.Run("job_status", new { }))["jobs"]!.AsArray());

        var burned = await agent.Run("burn.start", new { image = "disc.iso", format = "bd" });
        Assert.True(burned["rehearsed"]!.GetValue<bool>());
        // nothing was read back
        Assert.Null(burned["read_back_and_the_same"]);
        Assert.Contains(image, Assert.Single(agent.Asked));

        using var turn = StateFiles.TryLock(_world.Services.Jobs.HeavyLock)!;
        var (waiting, _) = await agent.Call("burn.start", new { image, wait_seconds = 0 });
        var job = waiting["job_id"]!.GetValue<string>();
        Assert.Equal("use-burn-cancel", await agent.Refused("job_cancel", new { job_id = job }));
        await agent.NotAllowed("burn.cancel", new { job_id = job });
        Assert.Equal("cancelled", (await agent.Run("burn.cancel", new { job_id = job }))["status"]!.GetValue<string>());
        Assert.Equal("no-burn-to-cancel", await agent.Refused("burn.cancel", new { job_id = job }));
    }

    // ---- before a film ----

    [Fact]
    public async Task AFilmIsEstimatedAndStartedByHand()
    {
        await using var agent = await Start();
        var songs = new[] { Path.Combine(_world.In, "song1.mp3") };
        var about = await agent.Run("film.estimate", new { folders = new[] { _world.In }, music = songs, pace = "energetic" });
        Assert.Equal(4, about["photos"]!.GetValue<int>());
        Assert.True(about["about_seconds"]!.GetValue<double>() > 0);
        Assert.Equal("no-media", await agent.Refused("film.estimate", new { folders = new[] { Directory.CreateDirectory(Path.Combine(_world.In, "empty")).FullName } }));

        var film = await agent.Run("film.blank", new { title = "By hand", folders = new[] { _world.In }, music = songs, @out = "hand", use_ai = false });
        Assert.Null(film["not_usable"]);
        var path = film["film"]!["path"]!.GetValue<string>();
        var project = ProjectPackage.Read(path);
        Assert.Equal(4, project.Films[0].Tracks.Visual.Count);
        Assert.All(ProjectStore.Paths(project), p => Assert.StartsWith(_world.In, p));
        Assert.NotNull(await agent.Run("film.blank", new { title = "Empty", @out = "empty" }));
        Assert.Equal("already-exists", await agent.Refused("film.blank", new { title = "By hand", @out = "hand" }));
        Assert.Equal("unknown-option", await agent.Refused("film.blank", new { title = "x", @out = "x", shape = "3:1" }));

        Assert.Equal("no-sounds", await agent.Refused("music.list", new { }));
        Assert.Equal("no-sounds", await agent.Refused("music.suggest", new { film = _film }));
        Assert.Equal("film-or-folders", await agent.Refused("music.suggest", new { }));
        Assert.Equal("unknown-song", await agent.Refused("film_create", new { title = "x", folders = new[] { _world.In }, @out = "x", muninn_music = new[] { "calm-1" } }));

        Sounds();
        var known = await agent.Run("music.list", new { category = "music-calm" });
        Assert.Equal("calm-1", Assert.Single(known["songs"]!.AsArray())!["song"]!.GetValue<string>());
        var suggested = await agent.Run("music.suggest", new { folders = new[] { _world.In } });
        Assert.False(suggested["matched_to_the_photos"]!.GetValue<bool>());
        Assert.Equal("calm-1", suggested["songs"]![0]!["song"]!.GetValue<string>());
        var made = await agent.Run("film_create", new { title = "With music", folders = new[] { _world.In }, @out = "music", muninn_music = new[] { "calm-1" }, whole_songs = true, use_ai = "off" });
        Assert.InRange(ProjectPackage.Read(made["film"]!["path"]!.GetValue<string>()).Films[0].Tracks.Visual.Sum(c => c.Duration), 7, 60);
    }

    // ---- extras, power and the app ----

    [Fact]
    public async Task ExtrasAreDownloadedAndDeletedOnlyIfThePersonAllowsIt()
    {
        var content = new byte[300_000];
        new Random(3).NextBytes(content);
        using var web = new HttpListener();
        var address = $"http://127.0.0.1:{FreePort()}/";
        web.Prefixes.Add(address);
        web.Start();
        var asked = 0;
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                var request = await web.GetContextAsync();
                Interlocked.Increment(ref asked);
                request.Response.ContentLength64 = content.Length;
                await request.Response.OutputStream.WriteAsync(content);
                request.Response.Close();
            }
        });
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        object File(string path, string? sha = null)
        {
            return new { path, url = address + path, sha256 = sha ?? hash, size = content.Length };
        }

        var catalogue = _world.File(_world.Root, "extras.json", JsonSerializer.Serialize(new
        {
            packs = new object[]
            {
                new { id = "beats", files = new[] { File("beats.onnx") }, licence = "MIT", download = "free", requires = new[] { "search" } },
                new { id = "search", files = new[] { File("search.onnx") }, licence = "Apache-2.0", download = "free" },
                new { id = "depth", files = new[] { File("depth.onnx", new string('0', 64)) }, licence = "MIT", download = "free" },
                new { id = "faces", files = new[] { File("faces.onnx") }, licence = "MIT", download = "none" },
            },
            library = new { file = "sounds.zip", url = address + "sounds.zip", sha256 = (string?)null, size = (long?)null },
        }));
        await using var agent = await Start(environment: new Dictionary<string, string?> { ["MUNINN_AGENT_EXTRAS"] = catalogue, ["NO_PROXY"] = "127.0.0.1" });
        var models = Path.Combine(_world.Root, "models");

        var before = (await agent.Run("extras.list", new { }))["extras"]!.AsArray();
        Assert.Equal(new[] { "beats", "search", "depth", "faces", "sounds" }, before.Select(e => Text(e!, "extra")));
        Assert.All(before, e => Assert.Equal("missing", Text(e!, "status")));
        await agent.NotAllowed("extras.download", new { extras = new[] { "beats" } });
        Assert.Equal(0, asked);
        Assert.Equal("unknown-extra", await agent.Refused("extras.download", new { extras = new[] { "everything" } }));
        Assert.Equal("extra-by-hand", await agent.Refused("extras.download", new { extras = new[] { "faces" } }));
        Assert.Equal("extra-by-hand", await agent.Refused("extras.download", new { extras = new[] { "sounds" } }));
        Assert.Equal("not-installed", await agent.Refused("extras.remove", new { extra = "beats" }));

        await agent.Run("extras.download", new { extras = new[] { "beats" } });
        // what it needs came with it, and the person was told
        Assert.Contains("Apache-2.0", Assert.Single(agent.Asked));
        Assert.Equal(content, System.IO.File.ReadAllBytes(Path.Combine(models, "beats.onnx")));
        Assert.True(System.IO.File.Exists(Path.Combine(models, "search.onnx")));
        Assert.Equal("already-installed", await agent.Refused("extras.download", new { extras = new[] { "beats", "search" } }));

        var (failed, _) = await agent.Call("extras.download", new { extras = new[] { "depth" }, wait_seconds = 45 });
        Assert.Equal("download-failed", failed["error"]!["code"]!.GetValue<string>());
        Assert.False(System.IO.File.Exists(Path.Combine(models, "depth.onnx")));

        await agent.NotAllowed("extras.remove", new { extra = "beats" });
        Assert.True(System.IO.File.Exists(Path.Combine(models, "beats.onnx")));
        Assert.Equal(content.Length, (await agent.Run("extras.remove", new { extra = "beats" }))["freed_bytes"]!.GetValue<long>());
        Assert.False(System.IO.File.Exists(Path.Combine(models, "beats.onnx")));
        web.Stop();
        await Record.ExceptionAsync(() => serving);
    }

    [Fact]
    public async Task TheComputerIsPoweredOffOnlyWhenConfiguredAllowedAndTheJobsWentWell()
    {
        await using (var off = await Start())
        {
            Assert.Equal("off-by-configuration", await off.Refused("power.when_done", new { action = "suspend" }));
        }

        await using var agent = await Start(McpSettings.PowerArg);
        Assert.Equal("unknown-option", await agent.Refused("power.when_done", new { action = "restart" }));
        Assert.Equal("nothing-running", await agent.Refused("power.when_done", new { action = "suspend" }));
        string first;
        string power;
        using (StateFiles.TryLock(_world.Services.Jobs.HeavyLock))
        {
            first = await JobOf(agent, "film_create", new { title = "a", folders = new[] { _world.In }, @out = "a", use_ai = "off", wait_seconds = 0 });
            await agent.NotAllowed("power.when_done", new { action = "shutdown" });
            power = await JobOf(agent, "power.when_done", new { action = "shutdown" });
            Assert.Single(agent.Asked);
            Assert.Equal("power-already-asked", await agent.Refused("power.when_done", new { action = "suspend" }));
            await agent.Run("job_cancel", new { job_id = first });
        }

        var over = await agent.Run("job_status", new { job_id = power, wait_seconds = 30 });
        Assert.Equal("power-job-failed", over["error"]!["code"]!.GetValue<string>());

        using (StateFiles.TryLock(_world.Services.Jobs.HeavyLock))
        {
            first = await JobOf(agent, "film_create", new { title = "b", folders = new[] { _world.In }, @out = "b", use_ai = "off", wait_seconds = 0 });
            power = await JobOf(agent, "power.when_done", new { action = "shutdown" });
        }

        await _world.Done(await agent.Run("job_status", new { job_id = first, wait_seconds = 45 }));
        await Task.Delay(TimeSpan.FromSeconds(2));
        // in the minute there is to say no
        Assert.Equal("running", Text((await agent.Call("job_status", new { job_id = power })).Answer, "status"));
        Assert.Equal("cancelled", Text(await agent.Run("job_cancel", new { job_id = power }), "status"));
        Assert.False(File.Exists(AgentClient.PowerFile(_world)));
    }

    [Fact]
    public async Task AYesToPowerOffIsForTheJobsThereWereAndOnlyIfTheyGoWell()
    {
        await using var agent = await Start(McpSettings.PowerArg);
        var off = new { action = "shutdown" };
        foreach (var bad in new[] { JobStatus.Failed, JobStatus.Cancelled })
        {
            var (one, other) = (Running(1), Running(2));
            agent.Meanwhile = () => End(one, bad);
            Assert.Equal("changed-meanwhile", await agent.Refused("power.when_done", off));
            Directory.Delete(one.Path, recursive: true);
            Directory.Delete(other.Path, recursive: true);
        }

        var (first, second) = (Running(3), Running(4));
        agent.Meanwhile = () => Running(5);
        Assert.Equal("changed-meanwhile", await agent.Refused("power.when_done", off));
        End(new JobFolder(Path.Combine(_world.Services.Jobs.Root, "job-00000000000000000-0005")), JobStatus.Done);

        // one that goes well in the meantime is what the person said yes to
        agent.Meanwhile = () => End(first, JobStatus.Done);
        var power = await JobOf(agent, "power.when_done", off);
        End(second, JobStatus.Cancelled);
        var over = await agent.Run("job_status", new { job_id = power, wait_seconds = 30 });
        Assert.Equal("power-job-failed", over["error"]!["code"]!.GetValue<string>());
        Assert.False(File.Exists(AgentClient.PowerFile(_world)));
    }

    /// <summary>A job of which this process is the one that works.</summary>
    private JobFolder Running(int number)
    {
        return new JobFolder(Directory.CreateDirectory(Path.Combine(_world.Services.Jobs.Root, $"job-00000000000000000-{number:0000}")).FullName)
        {
            State = new JobState(JobStatus.Running),
            Process = (Environment.ProcessId, false),
        };
    }

    private static void End(JobFolder job, JobStatus status)
    {
        job.State = new JobState(status, Finished: DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task TheFilmsOfAFolderAreListed()
    {
        var old = _world.File(Path.Combine(_world.In, "films"), "asturias.muninn");
        _world.File(_world.In, "asturias.txt");
        await using var agent = await Start();

        Assert.Equal(new[] { old }, (await agent.Run("media_list", new { folders = new[] { _world.In } }))["films"]!.AsArray().Select(f => f!.GetValue<string>()));
        // those the agent made are in the output folder
        Assert.Contains(_film, (await agent.Run("media_list", new { folders = new[] { _world.Out } }))["films"]!.AsArray().Select(f => f!.GetValue<string>()));
    }

    [Fact]
    public async Task TheRecentFilmsAreThoseOfTheAllowedFolders()
    {
        await using var agent = await Start();
        Assert.Empty((await agent.Run("film.recent", new { }))["films"]!.AsArray());

        var list = _world.File(Path.Combine(_world.Root, "app"), "recent.json", JsonSerializer.Serialize(new object?[]
        {
            new { path = _world.File(_world.Private, "secret.muninn"), name = "Secret", openedAt = 1_700_000_100_000, cover = (string?)null, seconds = 9.0 },
            new { path = _film, name = "Summer", openedAt = 1_700_000_000_000, cover = "/cache/cover.jpg", seconds = 12.04 },
            new { path = Path.Combine(_world.Out, "gone.muninn"), name = "Gone", openedAt = 1e30 },
            null,
        }));
        var before = File.ReadAllText(list);
        var recent = await agent.Run("film.recent", new { });
        var film = Assert.Single(recent["films"]!.AsArray())!;
        Assert.Equal((_film, "Summer", "2023-11-14T22:13:20Z"), (Text(film, "film"), Text(film, "title"), Text(film, "last_used")));
        Assert.Equal(1, recent["outside_the_allowed_folders"]!.GetValue<int>());
        Assert.DoesNotContain("ecret", recent.ToJsonString());
        Assert.Equal(before, File.ReadAllText(list));

        File.WriteAllText(list, "[{\"path\":");
        Assert.Empty((await agent.Run("film.recent", new { }))["films"]!.AsArray());
    }

    [Fact]
    public async Task TheAppTellsWhatItFindsAndChangesItsLanguage()
    {
        await using var agent = await Start();
        var info = await agent.Run("app.info", new { });
        Assert.NotEmpty(info["checks"]!.AsArray());
        Assert.All(info["licences"]!.AsArray(), l => Assert.True(File.Exists(l!.GetValue<string>())));

        Assert.Equal("unknown-option", await agent.Refused("app.set_language", new { language = "fr" }));
        await agent.Run("app.set_language", new { language = "es" });
        Assert.Contains("Alta calidad", (await agent.Run("export.options", new { })).ToJsonString());
        await agent.Run("app.set_language", new { language = "en" });
        Assert.DoesNotContain("Alta calidad", (await agent.Run("export.options", new { })).ToJsonString());
    }

    private Task<AgentClient> Start(string? argument = null, IReadOnlyDictionary<string, string?>? environment = null)
    {
        return AgentClient.StartAsync(_world, _bundle, argument is null ? null : new[] { argument }, environment);
    }

    private static async Task<string> JobOf(AgentClient agent, string action, object args)
    {
        var (answer, _) = await agent.Call(action, args);
        Assert.True(answer["job_id"] is not null, answer.ToJsonString());
        return answer["job_id"]!.GetValue<string>();
    }

    private static string? Text(JsonNode node, string name)
    {
        return node[name]?.GetValue<string>();
    }

    /// <summary>The library of sounds, with one calm song.</summary>
    private void Sounds()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_world.Root, "sounds")).FullName;
        File.Copy(Path.Combine(_world.In, "song2.mp3"), Path.Combine(folder, "calm-1.mp3"));
        File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(new
        {
            version = 1,
            items = new[] { new { id = "calm-1", kind = "music", title = "Calm", titleEs = "Calma", category = "music-calm", categoryEs = "Tranquila", file = "calm-1.mp3", duration = 7, license = "CC0-1.0", author = "Somebody" } },
        }));
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string Probe(string file)
    {
        using var probe = Process.Start(new ProcessStartInfo("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height,r_frame_rate", "-of", "csv=p=0", file }) { RedirectStandardOutput = true })!;
        var said = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        return said;
    }
}
