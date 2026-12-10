using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server;

public sealed record SharePlanParams(Project Project, string Preset);

/// <summary>One-click exports for WhatsApp, Telegram and a TV's USB stick (see <see cref="SharePresets"/>).</summary>
public sealed partial class AppMethods
{
    private void RegisterShare(RpcDispatcher rpc)
    {
        rpc.Register("share.plan", SharePlanCall);
    }

    /// <summary>The plan of a preset for this film, as <c>render.start</c> with the same <c>preset</c> will carry it out.</summary>
    private static SharePlan PlanShare(Project project, string preset)
    {
        if (!SharePresets.IsPreset(preset))
        {
            throw new RpcException(-32602, $"Unknown preset '{preset}': use {string.Join(", ", SharePresets.All)}.");
        }

        var film = FirstFilm(project);
        var seconds = PreviewBuilder.SourcePlan(film, project.Output).Duration;
        return SharePresets.Plan(preset, project.Output.Width, project.Output.Height, project.Output.Fps.Value, seconds);
    }

    /// <summary><c>share.plan</c>: <c>{ preset, width, height, resolution, fps, videoKbps, maxrateKbps, audioKbps, limitBytes, estimatedBytes, seconds, blocked, warnings[], suggestedName }</c>.</summary>
    private static Task<object?> SharePlanCall(RpcContext ctx)
    {
        var p = ctx.Get<SharePlanParams>();
        var plan = PlanShare(p.Project, p.Preset);
        var name = SharePresets.SafeFileName(p.Project.Name, FirstFilm(p.Project).Name);
        return Task.FromResult<object?>(new
        {
            preset = plan.Preset,
            width = plan.Width,
            height = plan.Height,
            resolution = plan.Resolution,
            fps = plan.Fps,
            videoKbps = plan.TwoPass ? plan.VideoKbps : plan.MaxrateKbps,
            maxrateKbps = plan.MaxrateKbps,
            audioKbps = plan.AudioKbps,
            limitBytes = plan.LimitBytes,
            estimatedBytes = plan.EstimatedBytes,
            seconds = plan.Seconds,
            blocked = plan.Blocked,
            warnings = plan.Warnings.Select(w => new { code = w.Code, values = w.Values }),
            suggestedName = name,
        });
    }
}
