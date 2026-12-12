using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record StructureApplyParams(Project Project, bool Enabled);

/// <summary>«Seguir la estructura de la canción»: the film's setting. The cuts follow the sections of the music (see <see cref="SongStructureTiming"/>).</summary>
public sealed partial class AppMethods
{
    private void RegisterStructure(RpcDispatcher rpc)
    {
        rpc.Register("structure.apply", StructureApply);
    }

    /// <summary>
    /// <c>structure.apply</c>: sets <c>films[].followSongStructure</c> and re-fits the film to its music (the sections of every song are worked out once and cached). Reply <c>{ project }</c>.
    /// Turning it on is refused (-32602, with the reason) while the photo time is fixed or the film is fitted to its music: those keep their own lengths.
    /// </summary>
    private async Task<object?> StructureApply(RpcContext ctx)
    {
        var p = ctx.Get<StructureApplyParams>();
        FirstFilm(p.Project);
        if (p.Enabled && SongStructureSwitch.WhyNot(p.Project) is { } why)
        {
            throw RpcException.Say(-32602, why == SongStructureSwitch.FixedTime ? "server.structure.fixedTime" : "server.structure.fitted");
        }

        var project = SongStructureSwitch.Set(p.Project, p.Enabled);
        project = await AutoMontage.RetimeAsync(project, null, null, true, _aiCache, null, ctx.Cancellation).ConfigureAwait(false);
        return Reply(AutoText.Refresh(project), false);
    }
}
