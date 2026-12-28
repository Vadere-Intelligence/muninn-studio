using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What the areas that put a film together (sections, scenes, settings, music and sound) share.</summary>
internal static class MontageSupport
{
    public const string ScenesHelp = "The scenes, by their id in scene.list.";

    /// <summary>An edit of several steps, or one made by the engine: one step to undo. New scenes are told with their ids.</summary>
    /// <param name="more">What to tell besides the summary of the film.</param>
    public static async Task<AgentReply> EditAsync(AgentContext context, CheckedPath film, long revision, Func<FilmDraft, Task> change, CancellationToken ct, Func<OpenFilm, object?>? more = null)
    {
        var before = new HashSet<(string Section, string Scene)>();
        var edit = await context.Films.EditAsync(film, revision, async draft =>
        {
            before = SceneIds(draft.Film);
            await change(draft).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        var added = SceneIds(edit.Film).Where(s => !before.Contains(s)).Select(s => s.Scene).Take(100).ToList();
        var notes = edit.Changed ? await NotesAsync(context, edit.Was, edit.Film, ct).ConfigureAwait(false) : null;
        return new AgentReply(new { edit.Changed, new_scenes = added.Count > 0 ? added : null, notes, result = more?.Invoke(edit.Film), also = FilmViews.Also(edit), film = FilmViews.Summary(edit.Film) });
    }

    /// <summary>An edit of a section by a rule of the app that may change how long things last.</summary>
    public static Task<AgentReply> RuleAsync<T>(AgentContext context, T args, string rule, CancellationToken ct, Func<OpenFilm, object?>? more = null)
        where T : FilmEditArgs
    {
        return EditAsync(context, args.Film, args.Revision, draft => draft.RuleAsync(args.Section, rule, args, ct), ct, more);
    }

    /// <summary>What the editor says once after the engine has worked on a film whose songs were changed: right, but not what one would expect.</summary>
    private static async Task<IReadOnlyList<SentenceText>?> NotesAsync(AgentContext context, OpenFilm was, OpenFilm edited, CancellationToken ct)
    {
        var said = new List<string>();
        foreach (var (now, i) in edited.Project.Films.Select((f, i) => (f, i)))
        {
            if (now.TimedTo is { Arranged: true } && was.Project.Films.FirstOrDefault(f => f.Id == now.Id) is { } before)
            {
                said.AddRange(ReadViews.To<Notices>(await context.Films.ReadAsync("music.notices", edited, i + 1, new { was = JsonSerializer.SerializeToElement(before, RpcJson.Options) }, ct).ConfigureAwait(false)).Said);
            }
        }

        return said.Count > 0 ? said.Distinct().Select(k => Say(k)).ToList() : null;
    }

    private sealed record Notices(IReadOnlyList<string> Said);

    /// <summary>That the seconds just asked for are not those the scenes get, because the film is kept as long as its music. Null when they are.</summary>
    public static object? KeptFitted(OpenFilm film, int? section)
    {
        return film.Section(section).Timing.FitToMusic ? new { note = Say("kept-fitted") } : null;
    }

    /// <summary>An edit of the sections by a rule of the app.</summary>
    public static Task<AgentReply> ArrangeAsync(AgentContext context, FilmEditArgs args, string rule, CancellationToken ct)
    {
        return EditAsync(context, args.Film, args.Revision, draft =>
        {
            // with several, it has to be said which
            draft.Film.Section(args.Section);
            return draft.ArrangeAsync(rule, args, ct);
        }, ct);
    }

    /// <summary>When each scene comes in and when it leaves, in seconds of the film: what the editor takes from the plan of its preview.</summary>
    public static (IReadOnlyList<object> Starts, IReadOnlyList<object> Ends) Times(Project project, Film film)
    {
        var plan = PreviewBuilder.SourcePlan(film, project.Output);
        var rate = plan.TotalFrames > 0 ? plan.Duration / plan.TotalFrames : 0;
        return (plan.Clips.Select(c => (object)new { scene = c.Id, seconds = c.StartFrame * rate }).ToList(), plan.Clips.Select(c => (object)new { scene = c.Id, seconds = (c.StartFrame + c.Frames) * rate }).ToList());
    }

    /// <summary>The scenes named, for the engine: once each, and all of them there.</summary>
    public static List<string> Scenes(Film film, IReadOnlyList<string> ids)
    {
        var known = film.Tracks.Visual.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var missing = ids.FirstOrDefault(id => !known.Contains(id));
        return missing is null ? ids.Distinct(StringComparer.Ordinal).ToList() : throw AgentException.Say("no-scene", ("scene", Untrusted.Text(missing)));
    }

    /// <summary>A sentence of Muninn from the catalogue.</summary>
    public static SentenceText Say(string key, params (string Name, object? Value)[] args)
    {
        return Out.Say(Loc.T("mcp.montage." + key, args))!;
    }

    private static HashSet<(string Section, string Scene)> SceneIds(OpenFilm film)
    {
        return film.Project.Films.SelectMany(f => f.Tracks.Visual.Select(c => (f.Id, c.Id))).ToHashSet();
    }
}
