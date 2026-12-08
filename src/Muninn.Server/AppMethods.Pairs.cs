using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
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
    private async Task<IReadOnlyDictionary<string, PhotoInsight>> PairInsightsAsync(Project project, CancellationToken ct)
    {
        var photos = FirstFilm(project).Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo)
            .SelectMany(c => c.Pair is { } pair ? new[] { c.Source, pair.Source } : new[] { c.Source })
            .Distinct(StringComparer.Ordinal)
            .Where(File.Exists)
            .ToList();
        return await Task.Run(() => PhotoFocusService.Analyze(photos, _aiCache, null, ct), ct).ConfigureAwait(false);
    }

    /// <summary><c>pair.apply</c>: the film's setting. On: the scenes the rules allow are paired (lengths are kept). Off: every pair is split into two scenes.</summary>
    private async Task<object?> PairApply(RpcContext ctx)
    {
        var p = ctx.Get<PairApplyParams>();
        FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx.Cancellation).ConfigureAwait(false);
        var project = p.Enabled ? PortraitPairs.PairAll(p.Project, insights) : PortraitPairs.UnpairAll(p.Project, insights);
        return Reply(project, false);
    }

    /// <summary><c>pair.join</c>: the scene and the next one become one scene. -32602 when they are not two plain portrait photos on a landscape canvas.</summary>
    private async Task<object?> PairJoin(RpcContext ctx)
    {
        var p = ctx.Get<PairClipParams>();
        FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx.Cancellation).ConfigureAwait(false);
        var project = PortraitPairs.Join(p.Project, p.ClipId, insights) ?? throw new RpcException(-32602, "These two scenes cannot share a scene.");
        return Reply(project, false);
    }

    /// <summary><c>pair.split</c>: a scene with two photos becomes two scenes.</summary>
    private async Task<object?> PairSplit(RpcContext ctx)
    {
        var p = ctx.Get<PairClipParams>();
        FirstFilm(p.Project);
        var insights = await PairInsightsAsync(p.Project, ctx.Cancellation).ConfigureAwait(false);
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
