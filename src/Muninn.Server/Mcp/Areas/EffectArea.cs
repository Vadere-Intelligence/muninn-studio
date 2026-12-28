using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The transitions Muninn has, and the transitions and effects the person has added to it.</summary>
internal static class EffectArea
{
    /// <summary>The last code that the compiler took.</summary>
    private static volatile string? _compiled;

    public enum EffectKind
    {
        Transition,
        Effect,
    }

    public sealed record ListArgs
    {
        [Description("Only the transitions of this family, by its id or its name.")]
        [AgentText]
        [MaxLength(60)]
        public string? Family { get; init; }
    }

    public sealed record ViewArgs
    {
        [Description("Its id in effect.list, which starts with user:.")]
        [AgentText]
        public required string Effect { get; init; }
    }

    public sealed record ImportArgs
    {
        [Description("Full path of a .glsl file (a transition or an effect), in an allowed folder.")]
        [AgentPath(PathRole.InputFile, ".glsl")]
        public CheckedPath? Code { get; init; }

        [Description("Instead of it, full path of a picture that becomes a wipe: what is dark in it changes first.")]
        [AgentPath(PathRole.Picture)]
        public CheckedPath? Picture { get; init; }
    }

    public sealed record SaveArgs
    {
        [Description("Its name. One of the person's with the same name is replaced.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(60)]
        public required string Name { get; init; }

        [Description("transition, or effect for the look of photos and videos.")]
        public required EffectKind Kind { get; init; }

        [Description("GLSL code, 24000 characters at most. A transition defines vec4 transition(vec2 uv), with getFromColor(uv), getToColor(uv) and progress from 0 to 1; an effect defines vec4 effect(vec2 uv). No preprocessor lines, no samplers, and only for loops from one constant to another that go round 1024 times at most.")]
        [AgentText]
        [MinLength(10)]
        [MaxLength(UserShaders.MaxChars)]
        public required string Code { get; init; }
    }

    public sealed record RemoveArgs
    {
        [Description("Its id in effect.list, which starts with user:.")]
        [AgentText]
        public required string Effect { get; init; }
    }

    private sealed record NamedView(string Id, string Name);

    private sealed record FamilyView(string Id, string Name, IReadOnlyList<NamedView> Transitions);

    private sealed record MineView(string Id, string Name, string Kind);

    private sealed record ListView(IReadOnlyList<FamilyView> Families, IReadOnlyList<MineView> Mine);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<ListArgs>("effect.list", "The transitions there are, by family, and the transitions and effects the person has added, with their ids.", AgentEffect.Reads, ListAsync);
        yield return AgentAction.Create<ViewArgs>("effect.view", "The code of a transition or an effect of the person, to make another one from it. Replacing or deleting one cannot be undone: keep its code first.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Planned<ImportArgs>("effect.import", "Adds a transition or an effect from a file to those of the person, for all their films. A picture makes a wipe. Code that does not compile is refused with what the compiler says. Try it on a scene and look at it with film_preview.", AgentEffect.ChangesOutside, longJob: false, PlanImportAsync);
        yield return AgentAction.Planned<SaveArgs>("effect.save", "Adds a transition or an effect written by you to those of the person, for all their films. Code that does not compile is refused with what the compiler says. Try it on a scene and look at it with film_preview.", AgentEffect.ChangesOutside, longJob: false, PlanSaveAsync);
        yield return AgentAction.Planned<RemoveArgs>("effect.remove", "Deletes a transition or an effect of the person. The films that use it show a plain dissolve, or no effect.", AgentEffect.Deletes, longJob: false, PlanRemoveAsync);
    }

    private static async Task<AgentReply> ListAsync(AgentContext context, ListArgs args, CancellationToken ct)
    {
        var list = (await context.Engine.CallAsync("transition.list", new { }, null, ct).ConfigureAwait(false)).GetProperty("transitions");
        var mine = (await context.Engine.CallAsync("shaders.list", new { }, null, ct).ConfigureAwait(false)).GetProperty("shaders");
        var said = await PictureSupport.ReadAsync<ListView>(context, "effect.list", null, null, new { list, mine, args.Family }, ct).ConfigureAwait(false);
        return new AgentReply(new { said.Families, said.Mine });
    }

    private static Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var found = Mine(args.Effect);
        return Task.FromResult(new AgentReply(new { effect = found.Id, name = found.Label, kind = found.Kind, made_of_a_picture = found.Mask is null ? (bool?)null : true, code = Lines(found.Glsl) }));
    }

    /// <summary>The code in lines short enough to go whole: a longer one goes on in the next, where GLSL does not mind. A comment is one there too.</summary>
    private static List<string> Lines(string glsl)
    {
        var lines = new List<string>();
        foreach (var line in glsl.ReplaceLineEndings("\n").Split('\n'))
        {
            var rest = line;
            while (rest.Length > Untrusted.MaxLength && rest.LastIndexOf(' ', Untrusted.MaxLength) is > 3 and var end)
            {
                lines.Add(rest[..end]);
                var comment = rest.IndexOf("//", StringComparison.Ordinal);
                rest = (comment >= 0 && comment < end ? "// " : string.Empty) + rest[(end + 1)..];
            }

            lines.Add(rest);
        }

        return lines;
    }

    private static UserShader Mine(string id)
    {
        return UserShaders.Find(id) ?? throw AgentException.Say("no-effect", ("effect", Untrusted.Text(id)));
    }

    private static async Task<AgentPlan> PlanImportAsync(AgentContext context, ImportArgs args, CancellationToken ct)
    {
        if ((args.Code is null) == (args.Picture is null))
        {
            throw AgentException.Say("one-of", ("fields", "code, picture"));
        }

        if (args.Code is { } file)
        {
            var code = await context.Files.ReadTextAsync(file, UserShaders.MaxChars * 4, ct).ConfigureAwait(false);
            var kind = UserShaders.DetectKind(code) ?? throw new AgentException("bad-effect", Loc.T("server.shader.noFunction"));
            // what the person says yes to is what has been read here, whatever the file says later
            return await AddAsync(context, kind, UserShaders.LabelFor(code, file), code, Path.GetFileName(file), ct).ConfigureAwait(false);
        }

        string path = args.Picture!;
        if (!UserShaders.IsImage(path))
        {
            throw AgentException.Say("wipe-picture", ("path", Untrusted.Text(path, 300)));
        }

        var name = UserShaders.LabelFor(string.Empty, path);
        return new AgentPlan(async work => Added(await context.Engine.CallAsync("shaders.import", new { path }, null, work).ConfigureAwait(false)), Summary(name, Path.GetFileName(path)), Binding: context.Files.Stamp(path) + Replaced(name));
    }

    private static Task<AgentPlan> PlanSaveAsync(AgentContext context, SaveArgs args, CancellationToken ct)
    {
        return AddAsync(context, args.Kind == EffectKind.Transition ? "transition" : "effect", args.Name, args.Code, null, ct);
    }

    private static async Task<AgentPlan> AddAsync(AgentContext context, string kind, string name, string glsl, string? file, CancellationToken ct)
    {
        if (UserShaders.Check(kind, glsl, strict: true) is { Count: > 0 } problems)
        {
            throw new AgentException("bad-effect", string.Join(" ", problems));
        }

        await CompileAsync(context, kind, glsl, ct).ConfigureAwait(false);
        var label = Untrusted.Text(name);
        return new AgentPlan(async work => Added(await context.Engine.CallAsync("shaders.save", new { kind, label, glsl, strict = true }, null, work).ConfigureAwait(false)), Summary(label, file), Binding: glsl + Replaced(label));
    }

    /// <summary>The person is only asked about code that draws something. What compiled a moment ago is not compiled again when they have said yes.</summary>
    private static async Task CompileAsync(AgentContext context, string kind, string glsl, CancellationToken ct)
    {
        var code = $"{kind}\n{glsl}";
        if (_compiled == code)
        {
            return;
        }

        Preflight.Require(Preflight.Rendering());
        if ((await context.Engine.CallAsync("shaders.compile", new { kind, glsl, strict = true }, null, ct).ConfigureAwait(false)).TryGetProperty("problem", out var problem))
        {
            throw AgentException.Say("does-not-compile", ("problem", Untrusted.Text(problem.GetString(), 300)));
        }

        _compiled = code;
    }

    private static Task<AgentPlan> PlanRemoveAsync(AgentContext context, RemoveArgs args, CancellationToken ct)
    {
        var found = Mine(args.Effect);
        return Task.FromResult(new AgentPlan(async work =>
        {
            var deleted = (await context.Engine.CallAsync("shaders.delete", new { id = found.Id }, null, work).ConfigureAwait(false)).GetProperty("deleted").GetBoolean();
            return new AgentReply(new { deleted, effect = found.Id });
        }, new[] { Question.Say("mcp.montage.effect-remove", ("name", Question.Name(found.Label))) }, Binding: found.Label + found.Glsl));
    }

    /// <summary>What the person is asked: what comes in, from where, and which of theirs it replaces.</summary>
    private static IReadOnlyList<Question> Summary(string name, string? file)
    {
        var said = new List<Question> { file is null ? Question.Say("mcp.montage.effect-save", ("name", Question.Name(name))) : Question.Say("mcp.montage.effect-import", ("name", Question.Name(name)), ("file", Question.Name(file))) };
        if (Named(name) is { } old)
        {
            said.Add(Question.Say("mcp.montage.effect-replace", ("name", Question.Name(old.Label))));
        }

        return said;
    }

    /// <summary>The one of the person's that a new one of this name takes the place of.</summary>
    private static UserShader? Named(string name)
    {
        return UserShaders.Find(UserShaders.Prefix + UserShaders.Slug(Untrusted.Text(name)));
    }

    /// <summary>The permission is for losing that one, as it is now.</summary>
    private static string Replaced(string name)
    {
        return Named(name) is { } old ? $"\n{old.Label}\n{old.Glsl}" : string.Empty;
    }

    private static AgentReply Added(JsonElement reply)
    {
        var shader = reply.GetProperty("shader");
        return new AgentReply(new { effect = shader.GetProperty("id").GetString(), name = shader.GetProperty("label").GetString(), kind = shader.GetProperty("kind").GetString() });
    }
}
