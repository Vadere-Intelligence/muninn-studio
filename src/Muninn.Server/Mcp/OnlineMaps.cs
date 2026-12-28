using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

/// <summary>
/// The detailed map of a film asks an internet service for its pictures, and that service learns which places are looked at. The person may have it switched on
/// in a film; for the agent it is used only with <c>--online-maps</c>. Whatever draws a film draws <see cref="Drawn"/>, and says <see cref="Note"/>.
/// </summary>
internal static class OnlineMaps
{
    /// <summary>Tells the renderer to ask nothing of the internet, also if somebody forgets <see cref="Drawn"/> (<c>map/tileFetch.ts</c>).</summary>
    public const string OfflineVariable = "MUNINN_OFFLINE";

    /// <summary>For this process and those it starts.</summary>
    public static void Apply(McpSettings settings)
    {
        Environment.SetEnvironmentVariable(OfflineVariable, settings.OnlineMaps ? null : "1");
    }

    /// <summary>The film to draw. It is only for drawing: the film of the person keeps its setting.</summary>
    public static Project Drawn(McpSettings settings, Project film)
    {
        return settings.OnlineMaps || !film.Films.Any(f => f.Map.OnlineTiles)
            ? film
            : film with { Films = film.Films.Select(f => f with { Map = f.Map with { OnlineTiles = false } }).ToList() };
    }

    /// <summary>What the person has to know when a map does not look as in Muninn; null when nothing changes.</summary>
    public static string? Note(McpSettings settings, IEnumerable<Project> films)
    {
        return !settings.OnlineMaps && films.SelectMany(p => p.Films).Any(f => f.Map.OnlineTiles && f.Tracks.Visual.Any(c => c.Kind == ClipKind.Map))
            ? Loc.T("mcp.maps.offline", ("argument", McpSettings.OnlineMapsArg))
            : null;
    }
}
