using System.Text.Json;
using Muninn.Server.Mcp.Areas;

namespace Muninn.Server.Mcp;

/// <summary>
/// The actions of every area. A client lists only a few tools (a model chooses worse among hundreds, and each one costs it reading): those with
/// <see cref="AgentAction.Tool"/> and <c>action_run</c>, which runs any of the others by name.
/// </summary>
public sealed class AgentRegistry
{
    private readonly Dictionary<string, AgentAction> _actions = new(StringComparer.Ordinal);

    public AgentRegistry(IEnumerable<AgentAction> actions)
    {
        foreach (var action in actions)
        {
            if (!_actions.TryAdd(action.Name, action))
            {
                throw new InvalidOperationException($"The action {action.Name} is declared twice.");
            }
        }
    }

    public IEnumerable<AgentAction> Tools => _actions.Values.Where(a => a.Tool);

    internal IEnumerable<AgentAction> All => _actions.Values;

    /// <summary>The actions that are not tools.</summary>
    public IEnumerable<AgentAction> Actions => _actions.Values.Where(a => !a.Tool);

    /// <summary>Every area of Muninn the agent can use. A new area is a file in <c>Areas/</c> and a line here.</summary>
    public static AgentRegistry Default()
    {
        return new AgentRegistry(new Func<IEnumerable<AgentAction>>[]
        {
            CheckArea.Actions, ActionsArea.Actions, JobArea.Actions, AppArea.Actions, ExtrasArea.Actions, PowerArea.Actions,
            MediaArea.Actions, LibraryArea.Actions, ImportArea.Actions, ClocksArea.Actions,
            FilmArea.Actions, NewFilmArea.Actions, SettingsArea.Actions, SectionArea.Actions, SceneArea.Actions, EffectArea.Actions,
            MusicArea.Actions, AudioArea.Actions, SubtitleArea.Actions,
            LookArea.Actions, VideoArea.Actions, TextArea.Actions, MapArea.Actions, LayerArea.Actions,
            ExportArea.Actions, DiscArea.Actions, DiscMenuArea.Actions, BurnArea.Actions, CoversArea.Actions, PhotobookArea.Actions,
        }.SelectMany(area => area()));
    }

    public AgentAction Find(string name)
    {
        return _actions.TryGetValue(name, out var action) ? action : throw AgentException.Say("unknown-action", ("action", Untrusted.Text(name)));
    }

    /// <summary>The arguments of an action, with the code of a permission when it needs one.</summary>
    public static JsonElement SchemaFor(AgentAction action)
    {
        if (!action.CanAsk)
        {
            return action.Schema;
        }

        var schema = JsonSerializer.SerializeToNode(action.Schema)!.AsObject();
        schema["properties"]!.AsObject()[ConfirmationArg] = JsonSerializer.SerializeToNode(new { type = "string", description = "Only after an answer with status needs-permission: the code it gave, once the person has read the summary and said yes." });
        return JsonSerializer.SerializeToElement(schema);
    }

    public const string ConfirmationArg = "confirmation";
}
