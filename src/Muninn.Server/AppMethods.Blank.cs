using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server;

/// <param name="MediaFolder">Optional: its photos and videos go in by capture date, with no selection, no music and no automatic editing.</param>
/// <param name="Name">The film's name; empty = «Mi película».</param>
/// <param name="Songs">Optional songs for the music track, in this order; nothing is fitted to them.</param>
/// <param name="UseAi">Face / saliency framing of the photos (as when they are added in the editor). The analysis that chooses and orders the film never runs.</param>
public sealed record BlankProjectParams(string? MediaFolder = null, string? Name = null, List<string>? Songs = null, string Resolution = "1080p", string? Aspect = null, bool UseAi = true);

/// <summary>«Empezar desde cero»: a film the person puts together by hand (see <see cref="BlankProject"/>).</summary>
public sealed partial class AppMethods
{
    private void RegisterBlank(RpcDispatcher rpc)
    {
        rpc.Register("project.blank", NewBlankProject);
    }

    private async Task<object?> NewBlankProject(RpcContext ctx)
    {
        var p = ctx.Get<BlankProjectParams>();
        if (!OutputSettings.TryParseResolution(p.Resolution, out _, out _))
        {
            throw new RpcException(-32602, $"Unknown resolution '{p.Resolution}'.");
        }

        var name = string.IsNullOrWhiteSpace(p.Name) ? Loc.T("analysis.project.defaultName") : p.Name.Trim();
        var output = new OutputSettings().WithResolution(p.Resolution);
        output = string.IsNullOrWhiteSpace(p.Aspect) ? output : output.WithCanvas(p.Aspect);
        var project = BlankProject.Create(name, output);
        var skipped = new List<SkippedMedia>();
        if (!string.IsNullOrWhiteSpace(p.MediaFolder))
        {
            if (!Directory.Exists(p.MediaFolder))
            {
                throw ErrorCatalog.Error(ErrorCatalog.MissingFolder, p.MediaFolder, rpcCode: -32602);
            }

            var files = MediaProbe.FindMedia(p.MediaFolder).ToList();
            if (files.Count == 0)
            {
                throw ErrorCatalog.Error(ErrorCatalog.NoMedia, p.MediaFolder);
            }

            (project, skipped) = await InsertMediaAsync(
                project,
                files,
                p.UseAi,
                skipUnusable: true,
                (stage, done, total, current) => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage, done, total, current }),
                ctx.Cancellation).ConfigureAwait(false);
            LogSkipped(ctx, "project.blank", skipped);
            var leftOut = skipped.Where(u => u.Kind is not null).Select(u => new ExcludedMedia(u.File, u.Kind!.Value, new List<string> { u.Reason })).ToList();
            if (leftOut.Count > 0)
            {
                project = project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Excluded = f.Excluded.Concat(leftOut).ToList() } : f).ToList() };
            }
        }

        if (p.Songs is { Count: > 0 } chosen)
        {
            var songs = chosen.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Select(f => new Song { File = f, Duration = 0 }).ToList();
            project = project with
            {
                Films = project.Films.Select(f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(a => a.Kind == AudioTrackKind.Music ? a with { Songs = songs } : a).ToList() } }).ToList(),
            };
        }

        project = await FillSongLengths(project, ctx.Cancellation).ConfigureAwait(false);
        project = await NormalizeAndRetime(project, null, null, null, p.UseAi, ctx.Cancellation).ConfigureAwait(false);
        // songs of Muninn's own music keep their credit, as in a film made by the director
        project = AutoMontage.AttachLibraryCredits(project, new Muninn.Core.Audio.AudioLibrary());
        return new { project, plan = PreviewBuilder.SourcePlan(FirstFilm(project), project.Output), skipped = SkippedReply(skipped) };
    }

    /// <summary>Why each file was left out, which the answer says in a word: in the log of the server and to whoever called, that may have one of its own (a job of an agent).</summary>
    private static void LogSkipped(RpcContext ctx, string method, IEnumerable<SkippedMedia> skipped)
    {
        foreach (var s in skipped)
        {
            ServerLog.Write($"{method} skipped [{s.Reason}] {s.File}", s.Detail);
            ctx.Notify("log", new { requestId = ctx.Id, line = $"skipped {s.File}: {s.Detail}" });
        }
    }

    /// <summary>A film with no scenes cannot be exported: the person is told so instead of getting an empty video.</summary>
    private static void RequireScenes(Project project)
    {
        if (project.Films.All(f => f.Tracks.Visual.Count == 0))
        {
            throw RpcException.Say(-32602, "server.film.noScenes");
        }
    }
}
