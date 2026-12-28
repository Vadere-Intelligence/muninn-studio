using System.Text.Json;
using System.Text.RegularExpressions;

namespace Muninn.Server.Mcp;

/// <summary>
/// What is wrong in the arguments of a call. The reader says it for a programmer, with the names of the types of .NET, and an agent has to put it right: it is told
/// which argument, and gets the shape of that one, for the arguments of some actions are longer than all the rest of the conversation.
/// </summary>
internal static partial class WrongArguments
{
    public static AgentException Explain(AgentAction action, JsonException ex)
    {
        var names = action.Schema.TryGetProperty("properties", out var all) ? all.EnumerateObject().Select(p => p.Name).ToList() : new List<string>();
        var path = ex.Path is { } at ? Untrusted.Text(at.TrimStart('$', '.')) : string.Empty;
        var top = FirstName().Match(path).Value;
        var known = names.Contains(top);
        if (Unknown().Match(ex.Message) is { Success: true } unknown)
        {
            var inside = known && path != unknown.Groups[1].Value;
            return new AgentException("invalid-arguments", Muninn.Core.Localization.Loc.T(inside ? "mcp.error.unknown-argument-in" : "mcp.error.unknown-argument", ("name", Untrusted.Text(unknown.Groups[1].Value)), ("in", top)))
            {
                Details = inside ? Shape(action, top) : new { arguments = names },
            };
        }

        if (Missing().Match(ex.Message) is { Success: true } missing)
        {
            var needed = Quoted().Matches(missing.Groups[1].Value).Select(m => m.Groups[1].Value).ToList();
            return new AgentException("invalid-arguments", Muninn.Core.Localization.Loc.T("mcp.error.missing-argument", ("names", string.Join(", ", needed))))
            {
                Details = Shape(action, known ? new[] { top } : needed.ToArray()),
            };
        }

        // what the gate and the readers of here say is for the agent already
        return known ? new AgentException("invalid-arguments", Muninn.Core.Localization.Loc.T("mcp.error.wrong-argument", ("name", path))) { Details = Shape(action, top) }
            : new AgentException("invalid-arguments", Muninn.Core.Localization.Loc.T("mcp.error.wrong-arguments")) { Details = new { arguments = names } };
    }

    private static object Shape(AgentAction action, params string[] names)
    {
        return new { schema = OwnJson.ArgumentsOf(action, names) };
    }

    [GeneratedRegex(@"^\w+")]
    private static partial Regex FirstName();

    [GeneratedRegex("^The JSON property '(.*?)' could not be mapped")]
    private static partial Regex Unknown();

    [GeneratedRegex("missing required properties including: (.*?)\\.( Path|$)")]
    private static partial Regex Missing();

    [GeneratedRegex("'(.*?)'")]
    private static partial Regex Quoted();
}
