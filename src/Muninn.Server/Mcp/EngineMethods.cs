using System.Text.Json;

namespace Muninn.Server.Mcp;

/// <summary>
/// What each method of the engine does to the things of the person. The engine was written for the app, where a person presses the button; here an action may
/// only call what its declared effect covers. A method that is not here cannot be called: say first what it does (a test keeps the list whole).
/// </summary>
internal static class EngineMethods
{
    /// <summary>They look, work something out, or keep something in Muninn's own cache. Those that change a film give it back changed and keep nothing.</summary>
    private const string Reads = """
        audio.credits audio.fromRecording audio.import audio.tools blur.faces burn.devices canvas.list canvas.set collage.create collage.templates
        covers.analyze covers.basics covers.formats covers.load covers.palettes covers.preview covers.propose
        depth3d.apply depth3d.bake depth3d.info depth3d.set devices.align devices.groups devices.list devices.preview disc.estimate disc.menuPreview disc.themes
        erase.info erase.people erase.preview erase.select erase.variants export.formats faceblur.addRegion faceblur.analyze gpx.clear gpx.import import.devices
        library.facets library.item library.list library.preview library.query library.status library.use
        look.auto look.autoAll look.colorInfo look.faces look.importLut look.match look.restoreInfo look.restorePreview look.styleInfo look.stylePreview look.upscaleInfo
        map.stops map.suggest masks.info masks.select media.dates media.info media.list media.people media.prepareSearch media.search media.songPreview media.songs media.thumbnail media.waveform
        memories.list miniMap.set models.status music.suggest overlay.create overlay.stickers pair.apply pair.join pair.split pair.swap pano.detect pano.stitch
        perspective.detect photo.autoCamera photo.faces photo.tiles photobook.edit photobook.formats photobook.plan photobook.preview preview.audio preview.detail preview.photos preview.prepare
        project.addMedia project.autoText project.blank project.close project.excluded project.mediaSize project.missing project.new project.relink project.retime project.sections project.update
        render.estimate render.limits retouch.faces retouch.info retouch.preview scan.devices server.info shaders.compile shaders.list share.plan sound.separate sound.separateInfo
        structure.apply subtitles.generate system.check text.create text.suggest text.templates theme.apply theme.list track.start transition.list tts.speak tts.voices
        video.bestFrame video.highlights video.motion video.shake videoErase.cleanup videoErase.info videoErase.propagate videoErase.run videoErase.select videoErase.status
        """;

    private static readonly Dictionary<string, Func<JsonElement, Needs>> Known = Build();

    /// <param name="Effect">The least an action has to declare to call it.</param>
    /// <param name="Target">The file or the folder it writes, when the call says which.</param>
    internal sealed record Needs(AgentEffect Effect, string? Target = null);

    internal static IReadOnlyCollection<string> Names => Known.Keys;

    /// <summary>Stops a call that does more than the action that is running has declared.</summary>
    /// <returns>What it needs, for <see cref="Done"/>.</returns>
    public static Needs Check(string method, JsonElement parameters, PathGate gate)
    {
        var needs = Known.TryGetValue(method, out var of) ? of(parameters) : throw new InvalidOperationException($"{method} is not in {nameof(EngineMethods)}: say there what it does to the things of the person before an action uses it.");
        RunningAction.Require(needs.Effect, method);
        if (needs.Target is not null)
        {
            gate.RequireWritable(needs.Target, method);
        }

        return needs;
    }

    /// <summary>
    /// The method has ended well: what it did to the things of the person stays, whatever happens to the action. Files without a place named here are in
    /// Muninn's own folders.
    /// </summary>
    public static void Done(Needs needs, PathGate gate)
    {
        if (needs.Target is { } target)
        {
            if (!gate.IsState(target) && !JobFolder.IsStaging(target))
            {
                RunningAction.Did(target);
            }
        }
        else if (needs.Effect is not (AgentEffect.Reads or AgentEffect.MakesFiles or AgentEffect.StopsJob))
        {
            RunningAction.Did();
        }
    }

    private static Dictionary<string, Func<JsonElement, Needs>> Build()
    {
        var known = new Dictionary<string, Func<JsonElement, Needs>>(StringComparer.Ordinal);
        void Is(AgentEffect effect, string methods)
        {
            foreach (var method in methods.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                known.Add(method, _ => new Needs(effect));
            }
        }

        // where it writes is a parameter; without it these write in a place of their own choosing, in the folders of the person
        void Writes(string parameter, string methods, AgentEffect effect = AgentEffect.Reads)
        {
            foreach (var method in methods.Split(' '))
            {
                known.Add(method, p => Text(p, parameter) is { } target ? new Needs(effect, target) : new Needs(AgentEffect.ChangesOutside));
            }
        }

        Is(AgentEffect.Reads, Reads);
        Is(AgentEffect.StopsJob, "disc.cancel render.cancel");
        Is(AgentEffect.Reversible, "app.setLocale library.albumCreate library.albumUpdate library.rate library.tag transition.setPrefs");
        Is(AgentEffect.ChangesOutside, "memories.create devices.apply devices.reset import.start library.addFolder library.scan project.open scan.start shaders.import shaders.save");
        Is(AgentEffect.Deletes, "library.albumDelete library.hidePerson library.joinPeople library.removeFolder memories.dismiss shaders.delete");
        Is(AgentEffect.Burns, "burn.cancel burn.start");
        Writes("out", "audio.export export.extra export.frame photobook.export render.start");
        Writes("out", "disc.start", AgentEffect.MakesDisc);
        Writes("outDir", "covers.export disc.artwork");
        Writes("output", "media.clean");
        Writes("path", "covers.save project.save subtitles.save");
        // «forFilm» goes to the cache
        known.Add("video.still", p => Value(p, "forFilm") is { ValueKind: JsonValueKind.True } ? new Needs(AgentEffect.Reads) : Text(p, "out") is { } target ? new Needs(AgentEffect.Reads, target) : new Needs(AgentEffect.ChangesOutside));
        // two people who are joined cannot be told apart again
        known.Add("library.namePerson", p => new Needs(Value(p, "join") is { ValueKind: JsonValueKind.False } ? AgentEffect.Reversible : AgentEffect.Deletes));
        // asking for it is looking; giving one changes it
        known.Add("import.destination", p => new Needs(Text(p, "path") is null ? AgentEffect.Reads : AgentEffect.ChangesOutside));
        // a selection is links to photos in Muninn's own folder; lining up the clocks of the phones is kept in the library
        known.Add("library.stage", p => new Needs(Value(p, "alignClocks") is { ValueKind: JsonValueKind.False } ? AgentEffect.MakesFiles : AgentEffect.ChangesOutside));
        return known;
    }

    private static string? Text(JsonElement parameters, string name)
    {
        return Value(parameters, name) is { ValueKind: JsonValueKind.String } value && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
    }

    /// <summary>A parameter as the engine reads it: whatever the case of its name.</summary>
    private static JsonElement? Value(JsonElement parameters, string name)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var found = parameters.EnumerateObject().Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).ToList();
        return found.Count <= 1 ? found.Cast<JsonElement?>().FirstOrDefault() : throw new InvalidOperationException($"'{name}' is given twice.");
    }
}
