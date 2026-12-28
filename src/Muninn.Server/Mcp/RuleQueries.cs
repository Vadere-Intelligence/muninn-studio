namespace Muninn.Server.Mcp;

/// <summary>
/// What each question to the code of the app (<c>app/src/agent/queries.ts</c>) does to the things of the person. Most only work something out, but downloading,
/// deleting an extra and turning the computer off live there too, and an action may only ask for what its effect covers, as with <see cref="EngineMethods"/>.
/// </summary>
internal static class RuleQueries
{
    private const string Reads = """
        covers.change covers.exportPlan covers.palettes covers.saved covers.sidecar covers.styles disc.menu disc.startingMenu disc.unreachable export.params export.profiles extras.list
        film.estimate music.propose photobook.look photobook.pages playlist.leftOut playlist.whole
        """;

    private static readonly Dictionary<string, AgentEffect> Known = Reads.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToDictionary(n => n, _ => AgentEffect.Reads, StringComparer.Ordinal);

    static RuleQueries()
    {
        Known["extras.download"] = AgentEffect.Downloads;
        Known["extras.sounds"] = AgentEffect.Downloads;
        Known["extras.remove"] = AgentEffect.Deletes;
        Known["power.request"] = AgentEffect.PowersOff;
    }

    internal static IReadOnlyCollection<string> Names => Known.Keys;

    /// <summary>Stops a question that does more than the action that is running has declared.</summary>
    /// <returns>What it does.</returns>
    public static AgentEffect Check(string name)
    {
        RunningAction.Require(Known.TryGetValue(name, out var effect) ? effect : throw new InvalidOperationException($"{name} is not in {nameof(RuleQueries)}: say there what it does to the things of the person before an action uses it."), name);
        return effect;
    }
}
