using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>What each action does to the things of the person, and what it needs because of it.</summary>
[Collection(AgentCollection.Name)]
public sealed class ActionTableTests : IDisposable
{
    /// <summary>
    /// Every action the agent has. A new one goes here too: whoever reviews it sees in this line what it says it does, what the person will be asked and the
    /// paths it takes, and compares it with its code.
    /// </summary>
    private const string Table = """
        actions_list           | Reads          | Free                   |
        app.info               | Reads          | Free                   |
        app.set_language       | Reversible     | Free                   |
        audio.change           | Edits          | Free                   | Film
        audio.mix              | Edits          | Free                   | Film
        audio.options          | Reads          | Free                   |
        audio.remove           | Edits          | Free                   | Film
        audio.view             | Reads          | Free                   | Film
        burn.cancel            | Burns          | Ask                    |
        burn.drives            | Reads          | Free                   |
        burn.start             | Burns          | Ask                    | DiscImage
        clocks.align           | Reads          | Free                   |
        clocks.apply           | ChangesOutside | Ask                    |
        clocks.devices         | Reads          | Free                   |
        clocks.reset           | ChangesOutside | Ask                    |
        clocks.same_moments    | Reads          | Free                   |
        covers.edit            | Reads          | Free                   | Photo
        covers.export          | MakesFiles     | Free                   | NewFolder
        covers.open            | Reads          | Free                   | Film
        covers.options         | Reads          | Free                   |
        covers.pictures        | Reads          | Free                   |
        covers.preview         | Reads          | Free                   |
        covers.propose         | Reads          | Free                   | Film
        covers.save            | Overwrites     | Ask                    |
        covers.view            | Reads          | Free                   |
        disc.estimate          | Reads          | Free                   | Film
        disc.menu_preview      | Reads          | Free                   | Film Photo Song Video
        disc.options           | Reads          | Free                   |
        disc_create            | MakesDisc      | Ask                    | Film NewFile Photo Song Video
        effect.import          | ChangesOutside | Ask                    | InputFile Picture
        effect.list            | Reads          | Free                   |
        effect.remove          | Deletes        | Ask                    |
        effect.save            | ChangesOutside | Ask                    |
        effect.view            | Reads          | Free                   |
        export.frames          | MakesFiles     | Free                   | Film NewFolder
        export.gif             | MakesFiles     | Free                   | Film NewFile
        export.options         | Reads          | Free                   | Film
        export.picture         | MakesFiles     | Free                   | Film NewName
        export.sound           | MakesFiles     | Free                   | Film NewName
        export.video           | MakesFiles     | Free                   | Film NewName
        extras.download        | Downloads      | Ask                    |
        extras.list            | Reads          | Free                   |
        extras.remove          | Deletes        | Ask                    |
        film.blank             | MakesFiles     | Free                   | InputFolder NewFile Song
        film.copy_with_media   | MakesFiles     | Free                   | Film NewFile
        film.estimate          | Reads          | Free                   | InputFolder Song
        film.find_files        | Edits          | Free                   | Film InputFolder
        film.missing_files     | Reads          | Free                   | Film
        film.recent            | Reads          | Free                   |
        film.redo              | Edits          | Free                   | Film
        film.save              | Overwrites     | Ask                    | Film
        film.save_as           | MakesFiles     | Free                   | Film NewFile
        film.undo              | Edits          | Free                   | Film
        film_create            | MakesFiles     | Free                   | InputFolder NewFile Song
        film_preview           | Reads          | Free                   | Film
        film_view              | Reads          | Free                   | Film
        import.devices         | Reads          | Free                   |
        import.set_destination | ChangesOutside | Ask                    | InputFolder
        import.start           | ChangesOutside | Ask                    | InputFolder
        job_cancel             | StopsJob       | Free                   |
        job_status             | Reads          | Free                   |
        layer.add              | Edits          | Free                   | Film Picture
        layer.blur_faces       | Edits          | Free                   | Film
        layer.collage_create   | Edits          | Free                   | Film
        layer.collage_set      | Edits          | Free                   | Film
        layer.options          | Reads          | Free                   |
        layer.order            | Edits          | Free                   | Film
        layer.remove           | Edits          | Free                   | Film
        layer.set              | Edits          | Free                   | Film
        layer.view             | Reads          | Free                   | Film
        library.add_folder     | ChangesOutside | Ask                    | InputFolder
        library.create_album   | Reversible     | Free                   |
        library.create_film    | MakesFiles     | Free                   | NewFile Song
        library.delete_album   | Deletes        | Ask                    |
        library.dismiss_memory | Deletes        | Ask                    |
        library.facets         | Reads          | Free                   |
        library.find           | Reads          | Free                   |
        library.hide_person    | Deletes        | Ask                    |
        library.item           | Reads          | Free                   |
        library.join_people    | Deletes        | Ask                    |
        library.memories       | Reads          | Free                   |
        library.name_person    | Reversible     | Free                   |
        library.rate           | Reversible     | Free                   |
        library.remove_folder  | Deletes        | Ask                    |
        library.scan           | ChangesOutside | Ask                    |
        library.sheet          | Reads          | Free                   |
        library.status         | Reads          | Free                   |
        library.tag            | Reversible     | Free                   |
        library.update_album   | Reversible     | Free                   |
        look.auto              | Edits          | Free                   | Film
        look.background_blur   | Edits          | Free                   | Film
        look.check             | Reads          | Free                   | Film
        look.compare           | Reads          | Free                   | Film
        look.erase             | Edits          | Free                   | Film
        look.erase_change      | Edits          | Free                   | Film
        look.history           | Edits          | Free                   | Film
        look.import_lut        | Edits          | Free                   | Film InputFile
        look.mask_add          | Edits          | Free                   | Film
        look.mask_remove       | Edits          | Free                   | Film
        look.mask_select       | Edits          | Free                   | Film
        look.mask_set          | Edits          | Free                   | Film
        look.match             | Edits          | Free                   | Film
        look.options           | Reads          | Free                   |
        look.paste             | Edits          | Free                   | Film
        look.people            | Reads          | Free                   | Film
        look.picture           | Reads          | Free                   | Film
        look.portrait          | Edits          | Free                   | Film
        look.red_eye           | Edits          | Free                   | Film
        look.retouch_add       | Edits          | Free                   | Film
        look.retouch_change    | Edits          | Free                   | Film
        look.set               | Edits          | Free                   | Film
        look.straighten_auto   | Edits          | Free                   | Film
        look.view              | Reads          | Free                   | Film
        map.auto               | Edits          | Free                   | Film
        map.clear_route        | Edits          | Free                   | Film
        map.corner             | Edits          | Free                   | Film
        map.import_route       | Edits          | Free                   | Film InputFile
        map.offline            | Edits          | Free                   | Film
        map.online             | Edits          | Configured OnlineMaps  | Film
        map.options            | Reads          | Free                   |
        map.set                | Edits          | Free                   | Film
        map.view               | Reads          | Free                   | Film
        media.clean            | MakesFiles     | Free                   | Media NewName
        media_list             | Reads          | Free                   | InputFolder
        muninn_check           | Reads          | Free                   |
        music.add              | Edits          | Free                   | Film Song
        music.fit              | Edits          | Free                   | Film
        music.list             | Reads          | Free                   |
        music.listen           | Reads          | Free                   | Song
        music.remove           | Edits          | Free                   | Film
        music.reorder          | Edits          | Free                   | Film
        music.set              | Edits          | Free                   | Film
        music.suggest          | Reads          | Free                   | Film InputFolder
        music.view             | Reads          | Free                   | Film
        photobook.edit         | Reads          | Free                   |
        photobook.export       | MakesFiles     | Free                   | NewFile
        photobook.options      | Reads          | Free                   |
        photobook.preview      | Reads          | Free                   |
        photobook.propose      | Reads          | Free                   | Film
        photobook.view         | Reads          | Free                   |
        power.when_done        | PowersOff      | ConfiguredAndAsk Power |
        scan.devices           | Reads          | Free                   |
        scan.start             | ChangesOutside | Ask                    | InputFolder
        scene.add_media        | Edits          | Free                   | Film InputFolder Picture
        scene.auto_camera      | Edits          | Free                   | Film
        scene.bring_back       | Edits          | Free                   | Film
        scene.camera           | Edits          | Free                   | Film
        scene.copy             | Edits          | Free                   | Film
        scene.depth            | Edits          | Free                   | Film
        scene.find_moments     | Reads          | Free                   | Film
        scene.find_panoramas   | Reads          | Free                   | Film
        scene.join_panorama    | Edits          | Free                   | Film
        scene.keep_moments     | Edits          | Free                   | Film
        scene.left_out         | Reads          | Free                   | Film
        scene.length           | Edits          | Free                   | Film
        scene.list             | Reads          | Free                   | Film
        scene.motion           | Edits          | Free                   | Film
        scene.move             | Edits          | Free                   | Film
        scene.opening          | Edits          | Free                   | Film
        scene.options          | Reads          | Free                   |
        scene.pair             | Edits          | Free                   | Film
        scene.panorama         | Edits          | Free                   | Film
        scene.people           | Reads          | Free                   | Film
        scene.prepare_search   | Reads          | Free                   | Film
        scene.remove           | Edits          | Free                   | Film
        scene.search           | Reads          | Free                   | Film
        scene.sound            | Edits          | Free                   | Film
        scene.split            | Edits          | Free                   | Film
        scene.transition       | Edits          | Free                   | Film
        scene.trim             | Edits          | Free                   | Film
        scene.vary_transitions | Edits          | Free                   | Film
        scene.view             | Reads          | Free                   | Film
        section.add            | Edits          | Free                   | Film
        section.move           | Edits          | Free                   | Film
        section.move_scenes    | Edits          | Free                   | Film
        section.remove         | Edits          | Free                   | Film
        section.rename         | Edits          | Free                   | Film
        settings.automatic     | Edits          | Free                   | Film
        settings.options       | Reads          | Free                   |
        settings.set           | Edits          | Free                   | Film
        settings.shape         | Edits          | Free                   | Film
        settings.view          | Reads          | Free                   | Film
        sound.add              | Edits          | Free                   | Film
        sound.list             | Reads          | Free                   |
        subtitles.change       | Edits          | Free                   | Film
        subtitles.generate     | Edits          | Free                   | Film
        subtitles.remove       | Edits          | Free                   | Film
        subtitles.save         | MakesFiles     | Free                   | Film NewFile
        subtitles.style        | Edits          | Free                   | Film
        subtitles.view         | Reads          | Free                   | Film
        subtitles.write        | Edits          | Free                   | Film
        text.add               | Edits          | Free                   | Film
        text.automatic         | Edits          | Free                   | Film
        text.chapter_name      | Edits          | Free                   | Film
        text.options           | Reads          | Free                   |
        text.remove            | Edits          | Free                   | Film
        text.set               | Edits          | Free                   | Film
        text.suggest           | Reads          | Configured PlaceNames  | Film
        text.view              | Reads          | Free                   | Film
        video.chapter_add      | Edits          | Free                   | Film
        video.chapter_change   | Edits          | Free                   | Film
        video.check            | Reads          | Free                   | Film
        video.erase            | Edits          | Configured VideoErase  | Film
        video.erase_change     | Edits          | Configured VideoErase  | Film
        video.face_change      | Edits          | Free                   | Film
        video.follow           | Edits          | Free                   | Film
        video.follow_change    | Edits          | Free                   | Film
        video.freeze_frame     | Edits          | Free                   | Film
        video.hide_faces       | Edits          | Free                   | Film
        video.hide_region      | Edits          | Free                   | Film
        video.options          | Reads          | Free                   |
        video.save_frame       | MakesFiles     | Free                   | Film NewFile
        video.separate_sound   | Edits          | Free                   | Film
        video.set              | Edits          | Free                   | Film
        video.view             | Reads          | Free                   | Film
        voice.add              | Edits          | Free                   | Film Song
        voice.say              | Edits          | Free                   | Film
        """;

    private readonly AgentWorld _world;
    private int _done;

    public ActionTableTests()
    {
        _world = new AgentWorld(actions: new[]
        {
            AgentAction.Planned<WriteArgs>("test.write", "x", EffectOf<WriteArgs>.When(a => a.Overwrite, AgentEffect.Overwrites, otherwise: AgentEffect.MakesFiles), longJob: false, (_, args, _) => Task.FromResult(Done("Write", args.Target))),
            AgentAction.Planned<NoArgs>("test.off", "x", AgentEffect.PowersOff, longJob: false, (_, _, _) => Task.FromResult(Done("Turn the computer off")), setting: AgentSetting.PlaceNames),
        });
    }

    public sealed record NoArgs;

    public sealed record WriteArgs
    {
        [AgentPath(PathRole.OutputFile, ".mp4")]
        public required CheckedPath Target { get; init; }

        public bool Overwrite { get; init; }
    }

    public sealed record NewArgs
    {
        [AgentPath(PathRole.NewFile, ".mp4")]
        public required CheckedPath Target { get; init; }
    }

    [Fact]
    public void AnAgentIsToldOfEveryAreaBeforeItAsksForTheActions()
    {
        // who only knows the tools would not guess that there is a library, or that a disc can be burned
        var registry = AgentRegistry.Default();
        foreach (var text in new[] { McpHost.Instructions, registry.Find("actions_list").Description })
        {
            Assert.Empty(registry.Actions.Select(a => a.Area).Distinct().Where(a => !System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{a} \(")));
        }
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public void EveryActionSaysWhatItDoes()
    {
        var registry = AgentRegistry.Default();
        var actions = registry.Tools.Concat(registry.Actions).OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => string.Join(" | ", a.Name, string.Join(" ", a.Effects), a.Setting is null ? a.Permission : $"{a.Permission} {a.Setting}", string.Join(" ", a.Paths.Select(p => p.ToString()).Order(StringComparer.Ordinal))).Trim());

        Assert.Equal(Table.Split('\n').Select(l => string.Join(" | ", l.Split('|').Select(c => c.Trim())).Trim()), actions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AToolSaysWhetherItSpeaksToOtherComputers(bool maps)
    {
        using var world = new AgentWorld(change: s => s with { OnlineMaps = maps });
        var tools = new McpHost(world.Services).Tools().ToDictionary(t => t.Name, t => t.Annotations!.OpenWorldHint);

        // through it the extras are downloaded, a list of films is sent and the internet draws the maps
        Assert.True(tools[McpHost.RunTool]);
        Assert.False(tools["media_list"]);
        Assert.Equal(maps, tools["film_preview"]);
        Assert.Equal(maps, tools["disc_create"]);

        // the downloads are enough
        using var downloads = new AgentWorld(actions: new[] { AgentAction.Planned<NoArgs>("test.download", "x", AgentEffect.Downloads, longJob: false, (_, _, _) => Task.FromResult(Done("Download"))) });
        Assert.True(new McpHost(downloads.Services).Tools().Single(t => t.Name == McpHost.RunTool).Annotations!.OpenWorldHint);
    }

    [Fact]
    public void EveryEffectHasItsPermission()
    {
        // written out: a new effect that lands in the wrong row has to be seen
        var asks = Enum.GetValues<AgentEffect>().Where(e => e.Asks());
        Assert.Equal(new[] { AgentEffect.MakesDisc, AgentEffect.Overwrites, AgentEffect.ChangesOutside, AgentEffect.Deletes, AgentEffect.Downloads, AgentEffect.Burns, AgentEffect.SendsOut, AgentEffect.PowersOff }, asks);
        Assert.Equal(new[] { AgentEffect.PowersOff }, Enum.GetValues<AgentEffect>().Where(e => e.NeedsSetting()));
    }

    [Fact]
    public void ADeclarationThatDoesNotAgreeWithItselfStopsTheServer()
    {
        static Task<AgentReply> Run<T>(AgentContext context, T args, CancellationToken ct) => throw new NotSupportedException();
        static Task<AgentPlan> Plan<T>(AgentContext context, T args, CancellationToken ct) => throw new NotSupportedException();

        // nothing would be asked
        Assert.Throws<InvalidOperationException>(() => AgentAction.Create<NoArgs>("test.x", "x", AgentEffect.Deletes, Run));
        // a yes is not enough
        Assert.Throws<InvalidOperationException>(() => AgentAction.Planned<NoArgs>("test.x", "x", AgentEffect.PowersOff, false, Plan));
        // it takes a file to write
        Assert.Throws<InvalidOperationException>(() => AgentAction.Create<NewArgs>("test.x", "x", AgentEffect.Reads, Run));
        Assert.Throws<InvalidOperationException>(() => AgentAction.Create<NewArgs>("test.x", "x", AgentEffect.Edits, Run));
        // that may be there
        Assert.Throws<InvalidOperationException>(() => AgentAction.Create<WriteArgs>("test.x", "x", AgentEffect.MakesFiles, Run));
    }

    [Fact]
    public async Task AnArgumentCanMakeAnActionAsk()
    {
        await _world.Run("test.write", new { target = "new" });
        Assert.Equal(1, _done);

        _world.File(_world.Out, "there.mp4");
        Assert.Equal("already-exists", (await _world.Refused("test.write", new { target = "there" })).Code);
        Assert.Equal(1, _done);

        var asked = await _world.Run("test.write", new { target = "there", overwrite = true });
        Assert.Equal("needs-permission", asked["status"]!.GetValue<string>());
        Assert.Equal(1, _done);

        await _world.Run("test.write", new { target = "there", overwrite = true }, asked["confirmation"]!.GetValue<string>());
        Assert.Equal(2, _done);
    }

    [Fact]
    public async Task WhatIsSwitchedOnCanStillAskEachTime()
    {
        Assert.Equal("off-by-configuration", (await _world.Refused("test.off", new { }, ask: (_, _) => Task.FromResult(PersonAnswer.Yes))).Code);

        _world.Restart();
        _world.Settings = _world.Settings with { PlaceNames = true };
        Assert.Equal("client-cannot-ask", (await _world.Refused("test.off", new { })).Code);
        Assert.Equal("person-said-no", (await _world.Refused("test.off", new { }, ask: (_, _) => Task.FromResult(PersonAnswer.No))).Code);
        Assert.Equal(0, _done);
        await _world.Run("test.off", new { }, ask: (_, _) => Task.FromResult(PersonAnswer.Yes));
        Assert.Equal(1, _done);
    }

    private AgentPlan Done(string what, string? over = null)
    {
        return new AgentPlan(_ =>
        {
            _done++;
            return Task.FromResult(new AgentReply(new { ok = true }));
        }, new[] { Question.Say("mcp.ask.title", ("title", Question.Name(what))) }, WritesOver: over);
    }
}
