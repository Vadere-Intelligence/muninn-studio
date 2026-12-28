using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp;

/// <summary>
/// What an action does to the things of the person. Every action says it, there is no usual value, and what it needs before it runs
/// (<see cref="AgentPermission"/>) follows from it and cannot be chosen apart.
/// </summary>
public enum AgentEffect
{
    /// <summary>Looks. At most it leaves something in Muninn's own cache.</summary>
    Reads,

    /// <summary>Changes a film the server holds, one step that can be undone.</summary>
    Edits,

    /// <summary>Changes something Muninn keeps that can be put back in the same way: stars, tags and albums of the library, the language of the answers.</summary>
    Reversible,

    /// <summary>Writes files that did not exist, in the output folder.</summary>
    MakesFiles,

    /// <summary>Stops a job of the agent; what it had half made goes.</summary>
    StopsJob,

    /// <summary>Makes the image of a disc: hours of work.</summary>
    MakesDisc,

    /// <summary>Replaces a file that exists.</summary>
    Overwrites,

    /// <summary>Changes something of the person outside the output folder: their library, the settings, files in their folders.</summary>
    ChangesOutside,

    Deletes,

    /// <summary>Brings programs or models from the internet to this computer, and whoever serves them learns it.</summary>
    Downloads,

    /// <summary>Spends a disc, or loses what is on it.</summary>
    Burns,

    /// <summary>Sends something of the person to another computer.</summary>
    SendsOut,

    /// <summary>Turns the computer off, or puts it to sleep.</summary>
    PowersOff,
}

/// <summary>What an action needs before it runs. It is checked in one place, <see cref="AgentRunner"/>.</summary>
public enum AgentPermission
{
    /// <summary>Nothing: it looks, makes something new, or can be undone.</summary>
    Free,

    /// <summary>The person says yes each time.</summary>
    Ask,

    /// <summary>Off until the person switches it on in the configuration.</summary>
    Configured,

    /// <summary>Both: off until it is switched on, and then the person says yes each time.</summary>
    ConfiguredAndAsk,
}

public static class AgentEffects
{
    /// <summary>Whether the person has to say yes each time.</summary>
    public static bool Asks(this AgentEffect effect)
    {
        return effect switch
        {
            AgentEffect.Reads or AgentEffect.Edits or AgentEffect.Reversible or AgentEffect.MakesFiles or AgentEffect.StopsJob => false,
            _ => true,
        };
    }

    /// <summary>Whether it needs, besides, a setting that the person switches on: a yes given in a hurry is not enough.</summary>
    public static bool NeedsSetting(this AgentEffect effect)
    {
        return effect is AgentEffect.PowersOff;
    }

    /// <summary>
    /// Whether a yes that the agent brings from the chat is enough, when the client cannot ask the person: only for what stays in the output folder. That yes is the
    /// word of the agent, which could give it to itself.
    /// </summary>
    /// <param name="inOutput">The file that is written over is one of the output folder.</param>
    public static bool AcceptsTheChat(this AgentEffect effect, bool inOutput)
    {
        return effect is AgentEffect.MakesDisc || (effect is AgentEffect.Overwrites && inOutput);
    }

    /// <summary>Whether it speaks to another computer.</summary>
    public static bool GoesOut(this AgentEffect effect)
    {
        return effect is AgentEffect.SendsOut or AgentEffect.Downloads;
    }

    /// <summary>Whether something is lost or cannot be taken back, for the hints of the protocol.</summary>
    public static bool IsDestructive(this AgentEffect effect)
    {
        return effect.Asks() && effect is not AgentEffect.MakesDisc;
    }
}

/// <summary>The effect of an action: one, or two when an argument decides (<c>overwrite: true</c>).</summary>
public sealed class EffectOf<TArgs>
    where TArgs : class
{
    private readonly Func<TArgs, AgentEffect> _of;

    private EffectOf(IReadOnlyList<AgentEffect> all, Func<TArgs, AgentEffect> of)
    {
        All = all;
        _of = of;
    }

    public IReadOnlyList<AgentEffect> All { get; }

    public static implicit operator EffectOf<TArgs>(AgentEffect effect)
    {
        return new EffectOf<TArgs>(new[] { effect }, _ => effect);
    }

    public static EffectOf<TArgs> When(Func<TArgs, bool> condition, AgentEffect then, AgentEffect otherwise)
    {
        return new EffectOf<TArgs>(new[] { otherwise, then }, args => condition(args) ? then : otherwise);
    }

    public AgentEffect Of(object args)
    {
        return _of((TArgs)args);
    }
}

/// <summary>A picture that goes with an answer. The agent gets it only when the person switched on what it needs (<see cref="Lacks"/>); otherwise, only its path.</summary>
/// <param name="NoPlaces">
/// No text painted in it is the name of a place Muninn worked out. The action has to say so (<see cref="PaintedPlaces"/> knows, for what Muninn paints), or the
/// picture stays here while <see cref="AgentSetting.PlaceNames"/> is off.
/// </param>
public sealed record AgentImage(string Path, string MediaType, bool NoPlaces = false)
{
    /// <summary>The setting that keeps it from the agent, or null when it can be sent.</summary>
    public AgentSetting? Lacks(McpSettings settings)
    {
        return !settings.Allows(AgentSetting.Previews) ? AgentSetting.Previews
            : !NoPlaces && !settings.Allows(AgentSetting.PlaceNames) ? AgentSetting.PlaceNames
            : null;
    }

    /// <summary>For the answer: why the agent does not get it and which setting changes that, or null when it does.</summary>
    public SentenceText? WhyNot(McpSettings settings)
    {
        return Lacks(settings) switch
        {
            null => null,
            AgentSetting.PlaceNames => Out.Say(Loc.T("mcp.preview.places", ("argument", McpSettings.PlaceNamesArg))),
            _ => Out.Say(Loc.T("mcp.preview.off", ("argument", McpSettings.PreviewsArg))),
        };
    }
}

/// <summary>What an action answers. <see cref="AgentAnswer"/> cleans it and takes out what the agent may not have before it leaves.</summary>
public sealed record AgentReply(object Data, IReadOnlyList<AgentImage>? Images = null);

/// <summary>An action ready to run: everything is checked and nothing is done yet.</summary>
/// <param name="Summary">What the person is asked about, in sentences, for an action that asks.</param>
/// <param name="Binding">What the answer is about, besides the arguments: a fingerprint of the content. Another content needs another yes.</param>
/// <param name="WritesOver">The file that is replaced, for one that <see cref="AgentEffect.Overwrites"/>: in the output folder it is less than elsewhere.</param>
public sealed record AgentPlan(Func<CancellationToken, Task<AgentReply>> Execute, IReadOnlyList<Question>? Summary = null, string Binding = "", string? WritesOver = null);

public delegate Task<AgentPlan> AgentPlanner(AgentContext context, object args, CancellationToken ct);

/// <summary>
/// Something the agent can do. An area of Muninn declares its actions in <c>Areas/</c>; the tools, the list of actions, the checks of paths and permissions and
/// the jobs all work from this declaration.
/// </summary>
public sealed class AgentAction
{
    private readonly ArgumentShape _shape;
    private readonly Func<object, AgentEffect> _effectOf;
    private JsonElement? _schema;

    private AgentAction(string name, string description, Type args, IReadOnlyList<AgentEffect> effects, Func<object, AgentEffect> effectOf, AgentSetting? setting, bool longJob, AgentPlanner planner)
    {
        Name = name;
        Description = description;
        ArgsType = args;
        Effects = effects;
        _effectOf = effectOf;
        Setting = setting;
        LongJob = longJob;
        Plan = planner;
        _shape = ArgumentShape.Of(name, args);
        RequireTheEffectToBeTrue();
    }

    /// <summary><c>area.verb</c>; the ones that are a tool of their own have the name of the tool.</summary>
    public string Name { get; }

    public string Area => Name.Split('.')[0];

    public string Description { get; }

    public Type ArgsType { get; }

    public JsonElement Schema => _schema ??= AgentJson.SchemaOf(ArgsType, LongJob ? WaitSeconds : null);

    public AgentPlanner Plan { get; }

    /// <summary>Everything it can do to the things of the person, the mildest first; more than one when an argument decides.</summary>
    public IReadOnlyList<AgentEffect> Effects { get; }

    /// <summary>The strictest permission it can need. What one call needs is <see cref="AsksFor"/>.</summary>
    public AgentPermission Permission => (Setting is not null, CanAsk) switch
    {
        (false, false) => AgentPermission.Free,
        (false, true) => AgentPermission.Ask,
        (true, false) => AgentPermission.Configured,
        (true, true) => AgentPermission.ConfiguredAndAsk,
    };

    /// <summary>Whether some call of it has to be allowed by the person.</summary>
    public bool CanAsk => Effects.Any(e => e.Asks());

    /// <summary>What the person has to switch on before it runs at all.</summary>
    public AgentSetting? Setting { get; }

    /// <summary>Where its code is written: a test reads it (<c>AreaCodeTests</c>). That of <see cref="Edit"/> is here.</summary>
    internal Type? Code { get; private init; }

    /// <summary>It runs in a process of its own (<see cref="JobStore"/>), and goes on when the client closes.</summary>
    public bool LongJob { get; }

    /// <summary>How long the call waits for the job by itself: most films are made in less, and a disc never is.</summary>
    public int WaitSeconds { get; private init; }

    /// <summary>It changes nothing, not even what can be undone.</summary>
    public bool ReadOnly => Effects.All(e => e == AgentEffect.Reads);

    /// <summary>It is one of the tools the client lists; the rest are found with <c>actions_list</c>.</summary>
    public bool Tool { get; private init; }

    /// <summary>The roles of the paths it takes.</summary>
    public IReadOnlySet<PathRole> Paths => _shape.Paths;

    public AgentEffect EffectWith(object args)
    {
        return _effectOf(args);
    }

    /// <summary>Whether a call with these arguments has to be allowed by the person.</summary>
    public bool AsksFor(object args)
    {
        return EffectWith(args).Asks();
    }

    /// <summary>Checks what the types do not say: the numbers with limits, and that a file is written over only when that is what the call does.</summary>
    internal void Check(object args)
    {
        _shape.Check(args, EffectWith(args) == AgentEffect.Overwrites);
    }

    /// <summary>An action that runs at once.</summary>
    /// <param name="setting">What the person has to switch on first, if anything.</param>
    public static AgentAction Create<TArgs>(string name, string description, EffectOf<TArgs> effect, Func<AgentContext, TArgs, CancellationToken, Task<AgentReply>> run, bool tool = false, AgentSetting? setting = null)
        where TArgs : class
    {
        if (effect.All.Any(e => e.Asks()))
        {
            throw new InvalidOperationException($"{name} has to be allowed by the person: declare it with {nameof(Planned)}, whose plan says what it is about to do.");
        }

        return new AgentAction(name, description, typeof(TArgs), effect.All, effect.Of, setting, false, (context, args, _) => Task.FromResult(new AgentPlan(ct => run(context, (TArgs)args, ct)))) { Tool = tool, Code = WriterOf(run) };
    }

    /// <summary>
    /// An action with a plan: what can be checked before (<paramref name="plan"/>) goes apart from the work. It is what a long job needs, to say what is wrong
    /// at once, and what an action that asks the person needs, to say what it is about to do.
    /// </summary>
    public static AgentAction Planned<TArgs>(string name, string description, EffectOf<TArgs> effect, bool longJob, Func<AgentContext, TArgs, CancellationToken, Task<AgentPlan>> plan, bool tool = false, AgentSetting? setting = null, int waitSeconds = LongJobArgs.MostSeconds - 5)
        where TArgs : class
    {
        if (longJob && !typeof(LongJobArgs).IsAssignableFrom(typeof(TArgs)))
        {
            throw new InvalidOperationException($"{name}: the arguments of a long job are {nameof(LongJobArgs)}.");
        }

        return new AgentAction(name, description, typeof(TArgs), effect.All, effect.Of, setting, longJob, (context, args, ct) => plan(context, (TArgs)args, ct)) { Tool = tool, WaitSeconds = waitSeconds, Code = WriterOf(plan) };
    }

    /// <summary>
    /// An edit of the film with one of the app's own rules (<c>app/src/agent/rules.ts</c>), called as the action, which gets the
    /// arguments with their names in camelCase.
    /// </summary>
    public static AgentAction Edit<TArgs>(string name, string description)
        where TArgs : FilmEditArgs
    {
        return Create<TArgs>(name, description, AgentEffect.Edits, async (context, args, ct) =>
        {
            var edit = await context.Films.EditAsync(args.Film, args.Revision, args.Section, name, JsonSerializer.SerializeToElement(args, args.GetType(), AgentJson.Rule), ct).ConfigureAwait(false);
            return new AgentReply(new { edit.Changed, also = FilmViews.Also(edit), film = FilmViews.Summary(edit.Film) });
        });
    }

    private static Type? WriterOf(Delegate code)
    {
        var type = code.Method.DeclaringType;
        while (type?.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    /// <summary>What the arguments say has to agree with what the action says it does.</summary>
    private void RequireTheEffectToBeTrue()
    {
        if (Effects.Any(e => e.NeedsSetting()) && Setting is null)
        {
            throw new InvalidOperationException($"{Name}: {string.Join(", ", Effects)} needs a setting the person switches on.");
        }

        // read from the arguments, so that it cannot be forgotten
        if (Paths.Overlaps(new[] { PathRole.NewFile, PathRole.NewName, PathRole.NewFolder, PathRole.OutputFile }) && Effects.Any(e => e is AgentEffect.Reads or AgentEffect.Edits or AgentEffect.Reversible or AgentEffect.StopsJob))
        {
            throw new InvalidOperationException($"{Name} takes the path of a file to write, and says that it only {string.Join(", ", Effects)}.");
        }

        if (Paths.Contains(PathRole.OutputFile) && !Effects.Contains(AgentEffect.Overwrites))
        {
            throw new InvalidOperationException($"{Name} takes a file that may be there already ({PathRole.OutputFile}), and does not say that it {AgentEffect.Overwrites}.");
        }
    }
}

/// <summary>What every edit of a film needs.</summary>
public record FilmEditArgs
{
    [Description("The film: its handle, or the path of its .muninn file.")]
    [AgentPath(PathRole.Film)]
    public required CheckedPath Film { get; init; }

    [Description("The revision of the film this edit was thought for (from film_view or the last edit).")]
    public required long Revision { get; init; }

    [Description("Which section of the film, from 1. Needed only when the film has several.")]
    public int? Section { get; init; }
}

/// <summary>What every long job takes.</summary>
public record LongJobArgs
{
    /// <summary>Some clients end a call after a minute.</summary>
    public const int MostSeconds = 45;

    [Description("Seconds to wait for the end before answering, 0 to 45. The job goes on by itself: follow it with job_status.")]
    [System.ComponentModel.DataAnnotations.Range(0, MostSeconds)]
    public int? WaitSeconds { get; init; }
}

/// <summary>How arguments and answers are written: snake_case, and an argument nobody knows is an error instead of being passed over.</summary>
public static class AgentJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    /// <summary>The arguments for a rule of the app, whose names are those of TypeScript.</summary>
    public static readonly JsonSerializerOptions Rule = new(Options) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <param name="wait">How long the call waits by itself, for a long job.</param>
    public static JsonElement SchemaOf(Type args, int? wait = null)
    {
        return AIJsonUtilities.CreateJsonSchema(args, serializerOptions: Options, inferenceOptions: new AIJsonSchemaCreateOptions
        {
            TransformSchemaNode = (context, schema) => WithDefault(context, PathsAreTexts(context, schema), wait),
            TransformOptions = new AIJsonSchemaTransformOptions { DisallowAdditionalProperties = true },
        });
    }

    /// <summary>What an argument is when it is not given, as its record says it. A yes or no that is no by itself says nothing: they are most of them.</summary>
    private static JsonNode WithDefault(AIJsonSchemaCreateContext context, JsonNode schema, int? wait)
    {
        if (schema is not JsonObject said || (context.PropertyInfo?.AttributeProvider as System.Reflection.PropertyInfo) is not { DeclaringType: { } home } property || home.GetConstructor(Type.EmptyTypes) is null)
        {
            return schema;
        }

        var value = property.DeclaringType == typeof(LongJobArgs) ? wait : property.GetValue(Activator.CreateInstance(home));
        if (!context.PropertyInfo.IsRequired && value is string { Length: > 0 } or int or long or double or true or Enum)
        {
            said["default"] = JsonSerializer.SerializeToNode(value, value!.GetType(), Options);
        }

        return schema;
    }

    /// <summary>A piece of a schema by itself: what it takes from another place of it (<c>$ref</c>) is put in.</summary>
    internal static JsonElement Whole(JsonElement schema, JsonElement piece)
    {
        JsonNode? Fill(JsonNode? node, int depth)
        {
            switch (node)
            {
                case JsonObject o when o["$ref"] is JsonValue reference && depth < 8:
                    var at = JsonSerializer.SerializeToNode(schema);
                    foreach (var step in reference.GetValue<string>().Split('/').Skip(1))
                    {
                        at = at is JsonArray list ? list[int.Parse(step, System.Globalization.CultureInfo.InvariantCulture)] : at![step];
                    }

                    return Fill(at, depth + 1);
                case JsonObject o:
                    return new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Fill(p.Value, depth))));
                case JsonArray a:
                    return new JsonArray(a.Select(i => Fill(i, depth)).ToArray());
                default:
                    return node?.DeepClone();
            }
        }

        return JsonSerializer.SerializeToElement(Fill(JsonSerializer.SerializeToNode(piece), 0));
    }

    /// <summary>A checked path has a converter, so the exporter does not know that it is written as a text.</summary>
    private static JsonNode PathsAreTexts(AIJsonSchemaCreateContext context, JsonNode schema)
    {
        var type = context.TypeInfo.Type;
        var isList = context.TypeInfo.ElementType == typeof(CheckedPath);
        if (type != typeof(CheckedPath) && !isList)
        {
            return schema;
        }

        var said = schema as JsonObject ?? new JsonObject();
        if (isList)
        {
            said["items"] = new JsonObject { ["type"] = "string" };
        }
        else
        {
            said["type"] = "string";
        }

        return said;
    }
}
