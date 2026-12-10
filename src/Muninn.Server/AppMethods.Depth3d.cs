using System.Diagnostics;
using Muninn.Analysis.Depth;
using Muninn.Core.Directing;
using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Source">The photo.</param>
public sealed record Depth3dBakeParams(string Source);

/// <param name="Enabled">The film's setting «Fotos en 3D automáticas».</param>
public sealed record Depth3dApplyParams(Project Project, bool Enabled);

/// <param name="Depth3d">The scene's 3D settings; null takes the effect away.</param>
public sealed record Depth3dSetParams(Project Project, string ClipId, Depth3dSpec? Depth3d);

/// <summary>«Foto en 3D»: which models are installed, the baking of the layers of one photo, the setting of a scene and the film's automatic mode.</summary>
public sealed partial class AppMethods
{
    private void RegisterDepth3d(RpcDispatcher rpc)
    {
        rpc.Register("depth3d.info", Depth3dInfo);
        rpc.Register("depth3d.bake", Depth3dBake);
        rpc.Register("depth3d.set", Depth3dSet);
        rpc.Register("depth3d.apply", Depth3dApply);
    }

    /// <summary><c>{ depth, fill, device, motions, licence }</c>: whether the depth model (pack <c>depth</c>) and the model that fills what the camera uncovers (pack <c>erase</c>) are installed.</summary>
    private static Task<object?> Depth3dInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new
        {
            depth = DepthAnythingRunner.ModelInstalled,
            fill = Muninn.Analysis.Erase.LamaInpainter.ModelInstalled,
            device = PhotoDepth3ds.Default is Depth3dBaker baker ? baker.Device : "CPU",
            motions = Depth3dMotions.All,
            defaultAmount = Depth3dPolicy.DefaultAmount,
            licence = "Apache-2.0 (Depth Anything V2 Small), Apache-2.0 (LaMa)",
            files = new[] { DepthAnythingRunner.ModelFile, Muninn.Analysis.Erase.LamaInpainter.ModelFile },
        });
    }

    /// <summary>
    /// <c>depth3d.bake</c>: makes (or finds in the cache) the layers of one photo, so the editor can say how it went before the film is played:
    /// <c>{ depth, background, fill, layered, facts, good, seconds }</c>. -32000 without the depth model.
    /// </summary>
    private async Task<object?> Depth3dBake(RpcContext ctx)
    {
        var p = ctx.Get<Depth3dBakeParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        if (PhotoDepth3ds.Default is not { Available: true } baker)
        {
            throw RpcException.Say(-32000, "server.depth3d.modelMissing");
        }

        var watch = Stopwatch.StartNew();
        var bake = await baker.BakeAsync(p.Source, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        return new
        {
            depth = bake.Depth.Path,
            background = bake.Background.Path,
            fill = bake.Fill,
            layered = Depth3dLayers.Layered(bake.Facts),
            facts = bake.Facts,
            good = Depth3dDirector.IsGoodCandidate(bake.Facts),
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
        };
    }

    /// <summary><c>depth3d.set</c>: the 3D settings of a scene (null takes them away). -32602 for a scene that cannot be 3D: a video, a collage, a diptych or a panorama.</summary>
    private Task<object?> Depth3dSet(RpcContext ctx)
    {
        var p = ctx.Get<Depth3dSetParams>();
        var film = FirstFilm(p.Project);
        var index = film.Tracks.Visual.FindIndex(c => c.Id == p.ClipId);
        if (index < 0)
        {
            throw new RpcException(-32602, $"Unknown scene '{p.ClipId}'.");
        }

        var clip = film.Tracks.Visual[index];
        if (p.Depth3d is { Enabled: true } && !Depth3dPolicy.Compatible(clip))
        {
            throw RpcException.Say(-32602, "server.depth3d.notPossible");
        }

        var spec = p.Depth3d is null ? null : p.Depth3d with { Motion = p.Depth3d.Motion is null ? null : Depth3dMotions.Normalize(p.Depth3d.Motion), Amount = p.Depth3d.Amount is { } a ? Math.Clamp(a, 0, 1) : null, Auto = null };
        var clips = film.Tracks.Visual.ToList();
        clips[index] = spec is null ? clip with { Depth3d = null } : clip with { Depth3d = spec, Locked = true };
        var project = p.Project with { Films = p.Project.Films.Select((f, i) => i == 0 ? f with { Tracks = f.Tracks with { Visual = clips } } : f).ToList() };
        return Task.FromResult<object?>(Reply(project, false));
    }

    /// <summary>
    /// <c>depth3d.apply</c>: the film's setting «Fotos en 3D automáticas». On: the photos with a clear foreground against the background become 3D photos (measured with the cached depth
    /// maps; lengths and cuts are kept; a scene the person set by hand is never touched). Off: only the scenes the director made 3D are put back.
    /// </summary>
    private async Task<object?> Depth3dApply(RpcContext ctx)
    {
        var p = ctx.Get<Depth3dApplyParams>();
        FirstFilm(p.Project);
        var project = await Depth3dDirector.ApplyAsync(p.Project, p.Enabled, _cacheDir, null, ctx.Cancellation).ConfigureAwait(false);
        return Reply(project, false);
    }
}
