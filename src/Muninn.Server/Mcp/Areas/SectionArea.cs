using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The sections of a film: each one with its own scenes, music and style, one after the other in the same project.</summary>
internal static class SectionArea
{
    public sealed record AddArgs : FilmJobArgs
    {
        [Description("Another film (its handle or its .muninn file), for instance one just made with film_create. Its sections go after those there are; its file is not changed.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath From { get; init; }
    }

    public sealed record RenameArgs : FilmEditArgs
    {
        [Description("The new name of the section.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(120)]
        public required string Title { get; init; }
    }

    public sealed record MoveArgs : FilmEditArgs
    {
        [Description("The place it goes to, from 1.")]
        [Range(1, 999)]
        public required int Position { get; init; }
    }

    public sealed record RemoveArgs : FilmEditArgs;

    public sealed record MoveScenesArgs : FilmEditArgs
    {
        [Description(MontageSupport.ScenesHelp + " Their texts and layers go with them.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Scenes { get; init; }

        [Description("The section they go to, from 1. They go at its end.")]
        public required int ToSection { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Planned<AddArgs>("section.add", "Adds the sections of another film at the end of this one, with their music and style. They take the picture shape of this film. film_view says how long each section is.", AgentEffect.Edits, longJob: true, PlanAddAsync);
        yield return Arranged<RenameArgs>("section.rename", "Changes the name of a section.");
        yield return Arranged<MoveArgs>("section.move", "Puts a section in another place. The others keep their order.");
        yield return Arranged<RemoveArgs>("section.remove", "Takes a section out of the film, with everything in it (film.undo brings it back). The last one stays.");
        yield return Arranged<MoveScenesArgs>("section.move_scenes", "Moves scenes to the end of another section. Both sections are fitted to their music again.");
    }

    /// <summary>An action that is one rule for the sections, called as the action.</summary>
    private static AgentAction Arranged<TArgs>(string name, string description)
        where TArgs : FilmEditArgs
    {
        return AgentAction.Create<TArgs>(name, description, AgentEffect.Edits, (context, args, ct) => MontageSupport.ArrangeAsync(context, args, name, ct));
    }

    private static async Task<AgentPlan> PlanAddAsync(AgentContext context, AddArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var from = await context.OpenAsync(args.From, ct).ConfigureAwait(false);
        return new AgentPlan(work => AddAsync(context, args, from, work), Binding: $"{film.Handle} {film.Revision} {from.Handle} {from.Revision}");
    }

    private static Task<AgentReply> AddAsync(AgentContext context, AddArgs args, OpenFilm from, CancellationToken ct)
    {
        return MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            // both are drawn on the same picture
            var (project, output) = (from.Json, draft.Project.Output);
            var aspect = CanvasAspects.Name(output.Width, output.Height);
            if (aspect != "custom" && (from.Project.Output.Width != output.Width || from.Project.Output.Height != output.Height))
            {
                project = (await context.Engine.CallAsync("canvas.set", new { project, aspect, reframe = draft.Project.Reframe, includePlan = false }, null, ct).ConfigureAwait(false)).GetProperty("project");
            }

            await draft.ArrangeAsync("section.add", new { film = project }, ct).ConfigureAwait(false);
        }, ct);
    }
}
