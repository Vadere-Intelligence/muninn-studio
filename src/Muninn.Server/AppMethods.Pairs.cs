using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record PairApplyParams(Project Project, bool Enabled);

public sealed record PairClipParams(Project Project, string ClipId);

/// <summary>«Juntar fotos verticales»: two portrait photos side by side in one scene. The edits that change which photos share a scene (they need the framing worked out again).</summary>
public sealed partial class AppMethods
{
    private void RegisterPairs(RpcDispatcher rpc)
    {
        rpc.Register("pair.apply", PairApply);
        rpc.Register("pair.join", PairJoin);
        rpc.Register("pair.split", PairSplit);
        rpc.Register("pair.swap", PairSwap);
    }

    /// <summary>The faces, subject and CLIP embedding of the portrait photos of the film (cached by file hash; without the models the framing is random and only time decides the pairs).</summary>
    private async Task<IReadOnlyDictionary<string, PhotoInsight>> PairInsightsAsync(Project project, RpcContext ctx)
    {
        var photos = FirstFilm(project).Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo)
            .SelectMany(c => c.Pair is { } pair ? new[] { c.Source, pair.Source } : new[] { c.Source })
            .Distinct(StringComparer.Ordinal)
            .Where(File.Exists)
            .ToList();
        return await Task.Run(() => PhotoFocusService.Analyze(photos, _aiCache, null, ctx.Cancellation, (done, total, current) => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = "photos", done, total, current })), ctx.Cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>pair.apply</c>: the film's setting. On: the scenes the rules allow are paired (lengths are kept). Off: every pair is split into two scenes.
    /// A scene without a capture time (a film made without analysis) takes the one of its file (clocks corrected), as the director does; without any, it is not paired.
    /// </summary>
    private async Task<object?> PairApply(RpcContext ctx)
    {
        var p = ctx.Get<PairApplyParams>();
        var film = FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx).ConfigureAwait(false);
        if (!p.Enabled)
        {
            return Reply(PortraitPairs.UnpairAll(p.Project, insights), false);
        }

        var clocks = new DeviceClockSet(p.Project.Devices, p.Project.DeviceFiles);
        var taken = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
        foreach (var clip in film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo && c.Pair is null && c.TakenAt is null))
        {
            if (!taken.ContainsKey(clip.Source))
            {
                taken[clip.Source] = await CapturedAsync(clip.Source, ctx.Cancellation, clocks).ConfigureAwait(false);
            }
        }

        return Reply(PortraitPairs.PairAll(p.Project, insights, source => taken.GetValueOrDefault(source)), false);
    }

    /// <summary><c>pair.join</c>: the scene and the next one become one scene. -32602 when they are not two plain portrait photos on a landscape canvas.</summary>
    private async Task<object?> PairJoin(RpcContext ctx)
    {
        var p = ctx.Get<PairClipParams>();
        FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx).ConfigureAwait(false);
        var project = PortraitPairs.Join(p.Project, p.ClipId, insights) ?? throw new RpcException(-32602, "These two scenes cannot share a scene.");
        return Reply(project, false);
    }

    /// <summary><c>pair.split</c>: a scene with two photos becomes two scenes.</summary>
    private async Task<object?> PairSplit(RpcContext ctx)
    {
        var p = ctx.Get<PairClipParams>();
        FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx).ConfigureAwait(false);
        var project = PortraitPairs.Split(p.Project, p.ClipId, insights) ?? throw new RpcException(-32602, "The scene has only one photo.");
        return Reply(project, false);
    }

    /// <summary><c>pair.swap</c>: the left and the right photo change sides.</summary>
    private Task<object?> PairSwap(RpcContext ctx)
    {
        var p = ctx.Get<PairClipParams>();
        FirstFilm(p.Project);
        var project = PortraitPairs.Swap(p.Project, p.ClipId) ?? throw new RpcException(-32602, "The scene has only one photo.");
        return Task.FromResult<object?>(Reply(project, false));
    }
}
