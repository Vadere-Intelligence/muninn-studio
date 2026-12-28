using System.Text.Json.Nodes;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The settings of a film and the effects of the person through the agent server.</summary>
[Collection(AgentCollection.Name)]
public sealed class SettingsAreaTests : IDisposable
{
    private const string Fade = "// @name Slow fade\nvec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), progress); }";

    private readonly PictureWorld _film;
    private readonly string? _shaders = Environment.GetEnvironmentVariable("MUNINN_SHADERS");

    public SettingsAreaTests(RulesBundle bundle)
    {
        _film = new PictureWorld(bundle, songSeconds: 60);
        // here nobody can be asked
        _film.World.Settings = _film.World.Settings with { ConfirmInChat = true };
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", Path.Combine(_film.World.Root, "shaders"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", _shaders);
        _film.Dispose();
    }

    [Fact]
    public async Task WhatTheFilmIsLikeIsReadAndWhatThereIsToChoose()
    {
        var view = await _film.Read("settings.view", new { });
        Assert.Equal("Summer", view["title"]!.GetValue<string>());
        var settings = view["settings"]!;
        Assert.Equal("soft", settings["pace"]!.GetValue<string>());
        Assert.Equal("16:9", settings["shape"]!.GetValue<string>());
        Assert.Null(settings["photo_seconds"]);
        Assert.True(settings["pairs"]!["possible"]!.GetValue<bool>());
        Assert.Equal(6, settings["long_videos"]!["seconds"]!.GetValue<double>());

        var options = await _film.World.Run("settings.options", new { });
        Assert.Equal(FilmThemes.All.Select(t => t.Id), options["themes"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()));
        Assert.Contains("9:16", options["shapes"]!.AsArray().Select(s => s!.GetValue<string>()));
    }

    [Fact]
    public async Task TheTitleIsOfTheWholeFilmAndTheRestOfASection()
    {
        await _film.Edit("section.add", new { from = _film.World.Film("other.muninn") });
        await _film.Edit("settings.set", new { title = "Our summer" });
        Assert.Equal("Our summer", (await _film.Project()).Name);
        Assert.Equal("section-needed", await _film.Refused("settings.set", new { title = "Ours", photo_seconds = 4.0 }));
        Assert.Equal("Our summer", (await _film.Project()).Name);
        await _film.Edit("settings.set", new { section = 1, photo_seconds = 4.0 });
    }

    [Fact]
    public async Task TheSongsThatNoLongerFitAreTold()
    {
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=500:duration=8", "-metadata", "title=Second", _film.In("second.mp3"));
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=400:duration=5", "-metadata", "title=First", _film.In("first.mp3"));
        var film = _film.World.Film("songs.muninn", change: p => p with { Films = p.Films.Select(f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t with { Songs = new List<Song> { new() { File = _film.In("first.mp3"), Duration = 5, Title = "First" }, new() { File = _film.In("second.mp3"), Duration = 8, Title = "Second" } } }).ToList() } }).ToList() });
        var longer = await _film.World.Run("settings.set", new { film, revision = 1, photo_seconds = 4.0 });
        Assert.Null(longer["also"]?["no_longer_there"]);

        var shorter = await _film.World.Run("settings.set", new { film, revision = longer["film"]!["revision"]!.GetValue<long>(), photo_seconds = 1.0 });

        Assert.Equal("Second", Assert.Single(shorter["also"]!["no_longer_there"]!["songs"]!.AsArray())!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task SeveralSettingsChangeInOneStep()
    {
        var theme = FilmThemes.All[1].Id;
        await _film.UndoneInOneStep("settings.set", new { title = "Our summer", theme, photo_seconds = 6.0, transition_seconds = 0.5, long_videos = new { cut = false, seconds = 9 }, motion_photos = "motion-still" });

        var project = await _film.Project();
        var film = project.Films[0];
        Assert.Equal(("Our summer", theme), (project.Name, film.Theme));
        Assert.Equal((TimeSetting.Fixed(6), TimeSetting.Fixed(0.5)), (film.Timing.PhotoSeconds, film.Timing.TransitionSeconds));
        Assert.InRange((await _film.Read("scene.list", new { scenes = new[] { "c002" } }))["scenes"]![0]!["seconds"]!.GetValue<double>(), 5.5, 6.5);
        var view = (await _film.Read("settings.view", new { }))["settings"]!;
        Assert.False(view["long_videos"]!["cut"]!.GetValue<bool>());
        Assert.Equal(9, view["long_videos"]!["seconds"]!.GetValue<double>());

        await _film.Edit("settings.set", new { theme = "none", pace = "energetic", photo_seconds_automatic = true });
        project = await _film.Project();
        Assert.Equal(("energetic", (string?)null), (project.Style, project.Films[0].Theme));
        Assert.Equal((TimeSetting.Auto, TimeSetting.Fixed(0.5)), (project.Films[0].Timing.PhotoSeconds, project.Films[0].Timing.TransitionSeconds));

        Assert.False((await _film.Edit("settings.set", new { pace = "energetic" }))["changed"]!.GetValue<bool>());
        Assert.Equal("unknown-theme", await _film.Refused("settings.set", new { theme = "nothing-like-it" }));
        Assert.Equal("one-of", await _film.Refused("settings.set", new { photo_seconds = 4.0, photo_seconds_automatic = true }));
        Assert.Equal("out-of-range", await _film.Refused("settings.set", new { photo_seconds = 40.0 }));
        Assert.Equal("empty-value", await _film.Refused("settings.set", new { title = "   " }));
        Assert.Equal("no-section", await _film.Refused("settings.set", new { section = 3, pace = "soft" }));
    }

    [Fact]
    public async Task ThePictureTakesAnotherShape()
    {
        await _film.UndoneInOneStep("settings.shape", new { shape = "9:16", wait_seconds = 45 });
        var project = await _film.Project();
        Assert.True(project.Output.Height > project.Output.Width);
        var view = (await _film.Read("settings.view", new { }))["settings"]!;
        Assert.Equal("9:16", view["shape"]!.GetValue<string>());
        Assert.False(view["pairs"]!["possible"]!.GetValue<bool>());

        var bands = await _film.Edit("settings.shape", new { misfit = "bands", wait_seconds = 45 });
        Assert.Equal(project.Output.Width, bands["result"]!["width"]!.GetValue<int>());
        Assert.Equal("bands", (await _film.Read("settings.view", new { }))["settings"]!["misfit"]!.GetValue<string>());

        Assert.Equal("pairs-only-wide", await _film.Refused("settings.automatic", new { pairs = true }));
        Assert.Equal("unknown-option", await _film.Refused("settings.shape", new { shape = "3:1" }));
        Assert.Equal("one-of", await _film.Refused("settings.shape", new { }));
    }

    [Fact]
    public async Task WhatMuninnDoesByItselfIsSwitchedOnAndOff()
    {
        var paired = await _film.Edit("settings.automatic", new { pairs = false, wait_seconds = 45 });
        Assert.Equal(0, paired["result"]!["scenes_of_two_photos"]!.GetValue<int>());
        Assert.False((await _film.Read("settings.view", new { }))["settings"]!["pairs"]!["on"]!.GetValue<bool>());

        await _film.UndoneInOneStep("settings.automatic", new { song_structure = true, wait_seconds = 45 });
        Assert.True((await _film.Project()).Films[0].FollowSongStructure);
        Assert.Null((await _film.Edit("settings.set", new { photo_seconds = 4.0 }))["result"]);
        await _film.Edit("music.fit", new { how = "keep" });
        Assert.NotNull((await _film.Edit("settings.set", new { photo_seconds = 5.0 }))["result"]!["note"]);
        await _film.Edit("music.fit", new { how = "stop-keeping" });
        await _film.Edit("settings.set", new { photo_seconds = 4.0 });
        await _film.Edit("settings.automatic", new { song_structure = false, wait_seconds = 45 });
        Assert.Equal("structure-needs-automatic", await _film.Refused("settings.automatic", new { song_structure = true }));

        Assert.Equal("model-missing", await _film.Refused("settings.automatic", new { depth = true }));
        Assert.Equal("one-of", await _film.Refused("settings.automatic", new { }));
    }

    [UnixFact(Needs.Script)]
    public async Task AnEffectIsAddedUsedAndTakenOutOnlyIfThePersonSaysYes()
    {
        using var compiler = FakeRenderer.Compiler(Path.Combine(_film.World.Root, "renderer"));
        var file = _film.World.File(_film.World.In, "slow.glsl", Fade);
        var asked = await _film.World.Run("effect.import", new { code = file });
        Assert.Equal("needs-permission", asked["status"]!.GetValue<string>());
        Assert.Contains("Slow fade", asked["summary"]![0]!.GetValue<string>());
        Assert.Empty(UserShaders.List());

        // what was asked about is what is added: the file has changed
        await File.WriteAllTextAsync(file, Fade + "// more");
        asked = await _film.World.Run("effect.import", new { code = file }, asked["confirmation"]!.GetValue<string>());
        Assert.Equal("needs-permission", asked["status"]!.GetValue<string>());
        var added = await _film.World.Run("effect.import", new { code = file }, asked["confirmation"]!.GetValue<string>());
        Assert.Equal(("user:slow-fade", "transition"), (added["effect"]!.GetValue<string>(), added["kind"]!.GetValue<string>()));

        await _film.Edit("scene.vary_transitions", new { seed = 7 });
        await _film.Edit("scene.transition", new { scenes = new[] { "c001" }, transition = "user:slow-fade" });
        Assert.Equal("user:slow-fade", (await _film.Scene("c001")).Transition!.Name);

        var code = (await _film.World.Run("effect.view", new { effect = "user:slow-fade" }))["code"]!.AsArray().Select(l => l!.GetValue<string>());
        Assert.Equal(Fade + "// more", string.Join('\n', code));

        // a line that is too long to go whole goes on in the next, and the code is still the same
        var comment = "// " + string.Concat(Enumerable.Repeat("a long remark ", 20));
        await Allowed("effect.save", new { name = "Long", kind = "transition", code = $"vec4 transition(vec2 uv) {{ {comment}\nreturn mix(getFromColor(uv), getToColor(uv),{new string(' ', 5)}clamp(progress, 0.0, 1.0) + 0.0 * dot(uv, vec2(0.299, 0.587)) + 0.0 * dot(uv, vec2(0.114, 0.299)));\n}}" });
        var lines = (await _film.World.Run("effect.view", new { effect = "user:long" }))["code"]!.AsArray().Select(l => l!.GetValue<string>()).ToList();
        Assert.All(lines, l => Assert.True(l.Length <= Untrusted.MaxLength && !l.EndsWith('…')));
        Assert.Contains(lines, l => l.StartsWith("// ", StringComparison.Ordinal));
        Assert.Empty(UserShaders.Check("transition", string.Join('\n', lines)));
        await Allowed("effect.remove", new { effect = "user:long" });

        // one of the same name takes its place, and the person is told
        var again = await _film.World.Run("effect.save", new { name = "Slow Fade", kind = "transition", code = Fade });
        Assert.Equal(2, again["summary"]!.AsArray().Count);

        var wipe = await Allowed("effect.import", new { picture = Gradient() });
        Assert.Equal("transition", wipe["kind"]!.GetValue<string>());
        var list = await _film.World.Run("effect.list", new { });
        Assert.Equal(2, list["mine"]!.AsArray().Count);
        Assert.Contains(list["families"]!.AsArray(), f => f!["id"]!.GetValue<string>() == "3D");

        Assert.True((await Allowed("effect.remove", new { effect = "user:slow-fade" }))["deleted"]!.GetValue<bool>());
        Assert.Single(UserShaders.List());
    }

    [Fact]
    public async Task AnEffectThatCannotBeUsedIsRefusedBeforeAsking()
    {
        Assert.Equal("bad-effect", (await _film.World.Refused("effect.save", new { name = "x", kind = "transition", code = "vec4 effect(vec2 uv) { return vec4(0.0); }" })).Code);
        Assert.Equal("bad-effect", (await _film.World.Refused("effect.save", new { name = "x", kind = "effect", code = "#define A 1\nvec4 effect(vec2 uv) { return vec4(0.0); }" })).Code);
        Assert.Equal("bad-effect", (await _film.World.Refused("effect.import", new { code = _film.World.File(_film.World.In, "no.glsl", "float nothing() { return 0.0; }") })).Code);
        Assert.Equal("one-of", (await _film.World.Refused("effect.import", new { })).Code);
        Assert.Equal("no-effect", (await _film.World.Refused("effect.remove", new { effect = "user:none" })).Code);
        Assert.Equal("no-family", (await _film.World.Refused("effect.list", new { family = "none like it" })).Code);
        Assert.Equal("path-not-allowed", (await _film.World.Refused("effect.import", new { code = _film.World.File(_film.World.Private, "slow.glsl", Fade) })).Code);
    }

    [UnixFact(Needs.Script)]
    public async Task AnEffectThatDoesNotCompileIsRefusedWithWhatTheCompilerSays()
    {
        const string code = "vec4 effect(vec2 uv) { return missing_name; }";
        using (FakeRenderer.Compiler(Path.Combine(_film.World.Root, "renderer")))
        {
            foreach (var (action, args) in new (string, object)[] { ("effect.save", new { name = "x", kind = "effect", code }), ("effect.import", new { code = _film.World.File(_film.World.In, "x.glsl", code) }) })
            {
                var refused = await _film.World.Refused(action, args);
                Assert.Equal("does-not-compile", refused.Code);
                Assert.Contains("'missing_name' : undeclared identifier", refused.Message);
            }
        }

        // without what compiles it, it is not taken for good
        using (new FakeRenderer(Path.Combine(_film.World.Root, "none"), string.Empty))
        {
            Environment.SetEnvironmentVariable("DISPLAY", null);
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
            Assert.Equal(OperatingSystem.IsLinux() ? "not-ready" : "internal", (await _film.World.Refused("effect.save", new { name = "x", kind = "effect", code })).Code);
        }

        Assert.Empty(UserShaders.List());
    }

    private string Gradient()
    {
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "gradients=s=320x180:c0=black:c1=white:d=1", "-frames:v", "1", _film.In("wipe.png"));
        return _film.In("wipe.png");
    }

    private async Task<JsonNode> Allowed(string action, object args)
    {
        var asked = await _film.World.Run(action, args);
        Assert.Equal("needs-permission", asked["status"]!.GetValue<string>());
        return await _film.World.Run(action, args, asked["confirmation"]!.GetValue<string>());
    }
}
