using System.ComponentModel;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Finding the actions that are not a tool of their own.</summary>
internal static class ActionsArea
{
    /// <summary>What an agent is told before it asks. A new area goes here too (a test looks).</summary>
    public const string Areas = "film (recent films, how long one would be, undo, save, files that moved), settings (style, pace, shape of the picture), section (the parts of a film), "
        + "scene (its photos and videos: order, length, camera, transitions, what was left out), effect (transitions and effects), "
        + "music (the songs, Muninn's own, fitting the film to them), audio (the mix), voice (voices over the film), sound (sound effects), subtitles (written or heard), look (light, colour, crop, retouching and removals of a photo, pictures of scenes), "
        + "video (speed, shake, hidden faces, chapters inside), text (titles and captions), map (the journey), layer (pictures, stickers and blur on top, collages), "
        + "export (videos, pictures, sound), covers (posters and cases), photobook (printed books), disc (what fits, menus), "
        + "burn (discs in the drive), library (finding photos by date, person, tag or album, and films from them), clocks (phones with another time), import (cameras and cards), scan (paper photos), "
        + "media (cleaning a video or a sound), extras (optional downloads), app (state and language), power (turning the computer off at the end)";

    public sealed record ListArgs
    {
        [Description("An area, or the full name of an action, to get the arguments of its actions. Without it: every action with one line.")]
        [AgentText]
        public string? Of { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<ListArgs>("actions_list", $"Lists all that Muninn can do besides the other tools, with the films and without them. The areas: {Areas}. Run an action with action_run.", AgentEffect.Reads, (context, args, _) => Task.FromResult(List(context, args)), tool: true);
    }

    private static AgentReply List(AgentContext context, ListArgs args)
    {
        var all = context.Registry.Actions.ToList();
        if (string.IsNullOrWhiteSpace(args.Of))
        {
            return new AgentReply(new { areas = all.GroupBy(a => a.Area).Select(g => new { area = g.Key, actions = g.Select(a => new { a.Name, description = Out.Say(a.Description), a.Permission }) }) });
        }

        var found = all.Where(a => a.Name == args.Of || a.Area == args.Of).ToList();
        if (found.Count == 0)
        {
            throw AgentException.Say("unknown-action", ("action", Untrusted.Text(args.Of)));
        }

        return new AgentReply(new
        {
            actions = found.Select(a => new
            {
                a.Name,
                description = Out.Say(a.Description),
                does = a.Effects,
                a.Permission,
                switched_on = a.Setting is { } setting ? context.Settings.Allows(setting) : (bool?)null,
                long_job = a.LongJob,
                args = OwnJson.ArgumentsOf(a),
            }),
        });
    }
}
