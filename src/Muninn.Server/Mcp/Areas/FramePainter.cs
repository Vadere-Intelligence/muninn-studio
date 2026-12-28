using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Single frames of a film, painted as the export paints them. Only in a job: the renderer takes seconds to start.</summary>
internal static class FramePainter
{
    /// <param name="film">A section, as the person has it.</param>
    /// <param name="name">A folder of its own in the work of the job.</param>
    /// <param name="which">Which frames.</param>
    public static async Task<IReadOnlyList<string>> PaintAsync(AgentContext context, Project film, string name, RenderOptions which, CancellationToken ct)
    {
        context.Progress(new JobProgress("render"));
        var view = OnlineMaps.Drawn(context.Settings, film);
        // as an export does: a face the film hides must not be seen here either
        view = (await AppMethods.CheckFaceBlurAsync(new List<DiscBuilder.FilmSource> { new(view, view.Films[0]) }, context.Settings.CacheDir, ct).ConfigureAwait(false))[0].Project;
        var folder = Path.Combine(context.Job!.Work, name);
        var results = await RenderPipeline.RenderAsync(view, which with
        {
            OutputPath = Path.Combine(folder, "film.mp4"),
            CacheDir = context.Settings.CacheDir,
            WorkDir = Path.Combine(folder, "render"),
            PreviewDir = folder,
        }, Console.Error.WriteLine, ct).ConfigureAwait(false);
        return results[0].PreviewFiles;
    }

    /// <summary>One frame of a scene.</summary>
    /// <param name="typed">What the agent has written in the film.</param>
    /// <param name="fraction">Which moment of the scene, 0 its beginning and 1 its end.</param>
    public static async Task<Frame> PaintAsync(AgentContext context, Project film, TypedTexts typed, string scene, double fraction, string name, CancellationToken ct)
    {
        fraction = Math.Clamp(fraction, 0.02, 0.98);
        var pictures = await PaintAsync(context, film, name, new RenderOptions { OutputPath = name, PreviewFrames = 1, PreviewClips = new[] { scene }, PreviewFraction = fraction }, ct).ConfigureAwait(false);
        return new Frame(pictures.FirstOrDefault() ?? throw AgentException.Say("no-frame", ("scene", scene)), !PaintedPlaces.InScene(film, scene, fraction, typed));
    }

    public static Task<AgentReply> ReplyAsync(AgentContext context, Project film, IReadOnlyList<Frame> frames, string name, CancellationToken ct)
    {
        return ReplyAsync(context, film, frames.Select(f => f.Path).ToList(), name, frames.All(f => f.NoPlaces), ct);
    }

    /// <summary>The frames in one picture. The agent sees it only if the person switched pictures on.</summary>
    /// <param name="film">What was painted, as the person has it, to say how its maps are.</param>
    /// <param name="noPlaces">No frame shows the name of a place Muninn worked out; see <see cref="PaintedPlaces"/>.</param>
    /// <param name="seconds">Which moment of the film each picture is, when it was Muninn who chose them.</param>
    public static async Task<AgentReply> ReplyAsync(AgentContext context, Project film, IReadOnlyList<string> pictures, string name, bool noPlaces, CancellationToken ct, IReadOnlyList<double>? seconds = null)
    {
        var sheet = await AreaTools.SheetAsync(context, pictures, name, ct, height: AreaTools.FrameHeight(film)).ConfigureAwait(false);
        return AreaTools.Pictured(context, sheet, "image/jpeg", noPlaces, new { pictures = pictures.Count, at_seconds = seconds, maps = AreaTools.Maps(context, film) });
    }

    /// <summary>A painted frame, and that it shows no name of a place Muninn worked out.</summary>
    internal sealed record Frame(string Path, bool NoPlaces);
}
