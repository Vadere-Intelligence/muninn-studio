using System.ComponentModel;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Following the long jobs.</summary>
internal static class JobArea
{
    /// <summary>What a job gets to stop by itself before its process is ended.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private const int Listed = 20;

    public sealed record StatusArgs : LongJobArgs
    {
        [Description("The job. Without it, the latest jobs are listed, also those of earlier conversations, but not those made with folders or settings that are not on now.")]
        [AgentText]
        public string? JobId { get; init; }
    }

    public sealed record CancelArgs
    {
        [Description("The job to stop.")]
        [AgentText]
        public required string JobId { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<StatusArgs>("job_status", "How a long job is going and, when it is over, its result. Jobs go on when the conversation is closed.", AgentEffect.Reads, StatusAsync, tool: true);
        yield return AgentAction.Create<CancelArgs>("job_cancel", "Stops a job that is waiting or running. What it had half made is removed. A burn is stopped with burn.cancel.", AgentEffect.StopsJob, CancelAsync, tool: true);
    }

    private static async Task<AgentReply> StatusAsync(AgentContext context, StatusArgs args, CancellationToken ct)
    {
        if (args.JobId is null)
        {
            return new AgentReply(new { jobs = context.Jobs.Told().Reverse().Take(Listed).Select(j => JobViews.Of(j, context.Jobs.Check(j) with { Answer = null })) });
        }

        var job = context.Jobs.Find(args.JobId);
        var state = await context.Jobs.WaitAsync(job, TimeSpan.FromSeconds(args.WaitSeconds ?? 0), ct).ConfigureAwait(false);
        return new AgentReply(JobViews.Of(job, state), state.Answer?.Images);
    }

    private static async Task<AgentReply> CancelAsync(AgentContext context, CancelArgs args, CancellationToken ct)
    {
        var job = context.Jobs.Find(args.JobId);
        if (job.Request?.Action == BurnArea.Start && !context.Jobs.Check(job).IsOver)
        {
            // it may ruin a disc: only with the person's permission
            throw AgentException.Say("use-burn-cancel");
        }

        return new AgentReply(JobViews.Of(job, await context.Jobs.CancelAsync(job, Patience, ct).ConfigureAwait(false)));
    }
}
