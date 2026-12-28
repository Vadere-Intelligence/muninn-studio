using System.ComponentModel;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp.Areas;

/// <summary>«Apagar al terminar»: the computer goes down when the work is done.</summary>
internal static class PowerArea
{
    public const string WhenDone = "power.when_done";

    /// <summary>As in the app: a minute to say no.</summary>
    internal const int CountdownSeconds = 60;

    public sealed record WhenDoneArgs : LongJobArgs
    {
        [Description("shutdown or suspend.")]
        [AgentText]
        public required string Action { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Planned<WhenDoneArgs>(WhenDone, "Shuts down or suspends the computer once the jobs running and waiting now have ended, a minute later and only if all of them went well. Ask for it after the jobs. It is a job itself: job_cancel stops it, also in that minute.", AgentEffect.PowersOff, longJob: true, Plan, setting: AgentSetting.Power, waitSeconds: 0);
    }

    private static Task<AgentPlan> Plan(AgentContext context, WhenDoneArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("action", args.Action, new[] { "shutdown", "suspend" });
        // of the job itself, those that were there when it was asked for: the names go by time
        var others = context.Jobs.All().TakeWhile(j => j.Id != context.Job?.Id).Select(j => (Job: j, State: context.Jobs.Check(j))).ToList();
        if (context.Job is { } self)
        {
            RequireWell(others, self.Request!.Created);
        }
        else
        {
            var waiting = others.Where(j => !j.State.IsOver).ToList();
            if (waiting.Count == 0)
            {
                throw AgentException.Say("nothing-running");
            }

            if (waiting.Any(j => j.Job.Request?.Action == WhenDone))
            {
                throw AgentException.Say("power-already-asked");
            }
        }

        return Task.FromResult(new AgentPlan(
            token => RunAsync(context, args.Action, token),
            new[] { Question.Say(args.Action == "shutdown" ? "mcp.ask.shutdown" : "mcp.ask.suspend"), Question.Say("mcp.ask.powerOthers") },
            // the yes is for these jobs going well: one that ends well changes nothing, and another one, or one that does not go well, does
            string.Join('\n', others.Select(j => $"{j.Job.Id} {(j.State.Status is JobStatus.Failed or JobStatus.Cancelled ? "bad" : "well")}"))));
    }

    private static async Task<AgentReply> RunAsync(AgentContext context, string action, CancellationToken ct)
    {
        var asked = context.Job!.Request!.Created;
        for (var left = CountdownSeconds; left > 0; left--)
        {
            RequireAllWell(context, asked);
            context.Progress(new JobProgress("power", CountdownSeconds - left, CountdownSeconds));
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }

        RequireAllWell(context, asked);
        ct.ThrowIfCancellationRequested();
        var fake = Environment.GetEnvironmentVariable("MUNINN_FAKE_POWER") == "1" ? Environment.GetEnvironmentVariable("MUNINN_FAKE_POWER_FILE") ?? Path.Combine(context.Settings.StateDir, "fake-power.log") : null;
        await context.Rules.QueryAsync("power.request", new { action, fakeFile = fake }, ct, repeat: false).ConfigureAwait(false);
        return new AgentReply(new { asked = action });
    }

    /// <summary>The jobs that had not ended when this was asked for must have ended well, and no other may have come after.</summary>
    private static void RequireAllWell(AgentContext context, DateTimeOffset asked)
    {
        var others = context.Jobs.All().Where(j => j.Id != context.Job!.Id).Select(j => (Job: j, State: context.Jobs.Check(j))).ToList();
        if (others.Any(j => !j.State.IsOver))
        {
            throw AgentException.Say("power-more-jobs");
        }

        RequireWell(others, asked);
    }

    private static void RequireWell(IEnumerable<(JobFolder Job, JobState State)> jobs, DateTimeOffset asked)
    {
        foreach (var (job, state) in jobs)
        {
            if (state.IsOver && state.Finished > asked && state.Status != JobStatus.Done)
            {
                throw AgentException.Say("power-job-failed", ("job", job.Id));
            }
        }
    }
}
