using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp;

/// <summary>What the person did with a question.</summary>
public enum PersonAnswer
{
    Yes,
    No,
}

/// <summary>Asks the person through the client. Null when the client cannot.</summary>
public delegate Task<PersonAnswer> AskPerson(string question, CancellationToken ct);

/// <summary>
/// Every action runs through here, whatever tool it was called by: the arguments are read, the paths checked, the permission asked for, the long jobs sent to
/// their own process, and the answer cleaned (<see cref="AgentAnswer"/>).
/// </summary>
public sealed class AgentRunner
{
    private readonly AgentRegistry _registry;
    private readonly Confirmations _confirmations;
    private readonly AgentContext _context;
    private readonly JsonSerializerOptions _reading;

    public AgentRunner(AgentRegistry registry, Confirmations confirmations, AgentContext context)
    {
        _registry = registry;
        _confirmations = confirmations;
        _context = context;
        _reading = CheckedPaths.Through(context.Paths);
    }

    public async Task<AgentAnswer> RunAsync(string name, JsonElement arguments, string? confirmation, AskPerson? ask, CancellationToken ct)
    {
        var action = _registry.Find(name);
        if (action.Setting is { } setting && !_context.Settings.Allows(setting))
        {
            throw AgentException.Say("off-by-configuration", ("argument", McpSettings.ArgumentFor(setting)));
        }

        var context = NewContext(null, null);
        var args = Read(action, arguments);
        var plan = await PlanAsync(action, context, args, ct).ConfigureAwait(false);
        var binding = Bind(action, args, plan);
        if (action.AsksFor(args))
        {
            var refusal = await AskAsync(action, args, plan, binding, confirmation, ask, ct).ConfigureAwait(false);
            if (refusal is not null)
            {
                return Answer(refusal);
            }

            // the person may have taken a while: what they said yes to has to be what is there now
            context = NewContext(null, null);
            args = Read(action, arguments);
            plan = await PlanAsync(action, context, args, ct).ConfigureAwait(false);
            if (Bind(action, args, plan) != binding)
            {
                throw AgentException.Say("changed-meanwhile");
            }
        }

        if (!action.LongJob)
        {
            return await DoAsync(action, args, plan, Answer, ct).ConfigureAwait(false);
        }

        var wait = TimeSpan.FromSeconds(Math.Clamp(((LongJobArgs)args).WaitSeconds ?? action.WaitSeconds, 0, LongJobArgs.MostSeconds));
        var job = _context.Jobs.Start(action.Name, arguments, binding, context.Seen.Values);
        return JobReply(job, await _context.Jobs.WaitAsync(job, wait, ct).ConfigureAwait(false));
    }

    /// <summary>The work of a job, in its own process: planned again, it must be what was asked for.</summary>
    public async Task<StoredAnswer> RunJobAsync(JobFolder job, Action<JobProgress> progress, CancellationToken ct)
    {
        var request = job.Request ?? throw AgentException.Say("unknown-job", ("job", job.Id));
        var action = _registry.Find(request.Action);
        var args = Read(action, request.Args);
        var plan = await PlanAsync(action, NewContext(job, progress), args, ct).ConfigureAwait(false);
        if (Bind(action, args, plan) != request.Binding)
        {
            throw AgentException.Say("changed-meanwhile");
        }

        return await DoAsync(
            action,
            args,
            plan,
            reply =>
            {
                // as it will be sent: what is refused in an answer has to be found now, while the edits can still be forgotten
                Answer(reply);
                return StoredAnswer.Of(reply, _context.Settings);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>A plan only looks, whatever the action does later: the person may not have said yes yet.</summary>
    private static async Task<AgentPlan> PlanAsync(AgentAction action, AgentContext context, object args, CancellationToken ct)
    {
        using var running = RunningAction.Enter(action.Name, AgentEffect.Reads);
        return await action.Plan(context, args, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Does the work and writes its answer. The edits of a film count only once there is an answer: if anything fails before, the film is as it was. What cannot
    /// be forgotten (a file, a disc) is told in the error, so that the agent does not do it twice.
    /// </summary>
    private static async Task<T> DoAsync<T>(AgentAction action, object args, AgentPlan plan, Func<AgentReply, T> answer, CancellationToken ct)
    {
        using var running = RunningAction.Enter(action.Name, action.EffectWith(args), TypedTexts.Given(args));
        try
        {
            var written = answer(await plan.Execute(ct).ConfigureAwait(false));
            running.Commit();
            return written;
        }
        catch (Exception ex) when (running.HasDone)
        {
            throw AgentException.AlreadyDone(running.Written, ex);
        }
    }

    /// <summary>What the agent is told about a job, with its result when it is over.</summary>
    private AgentAnswer JobReply(JobFolder job, JobState state)
    {
        return Answer(new AgentReply(JobViews.Of(job, state), state.Answer?.Images));
    }

    private AgentContext NewContext(JobFolder? job, Action<JobProgress>? progress)
    {
        return new AgentContext { Settings = _context.Settings, Paths = _context.Paths, Films = _context.Films, Engine = _context.Engine, Jobs = _context.Jobs, Registry = _registry, Rules = _context.Rules, Job = job, Progress = progress ?? (_ => { }) };
    }

    /// <summary>Null = the person said yes. Otherwise nothing is done, and this is the answer.</summary>
    private async Task<AgentReply?> AskAsync(AgentAction action, object args, AgentPlan plan, string binding, string? confirmation, AskPerson? ask, CancellationToken ct)
    {
        // it names films and files written by others, and it is a list of facts for the person: one line each
        var summary = plan.Summary is { Count: > 0 } lines ? lines.Select(l => Out.Say(l.Text)!).ToList() : throw new InvalidOperationException($"{action.Name} asks for permission and does not say for what.");
        if (ask is not null)
        {
            // a client that can ask is always asked, whatever code comes: the code proves less
            var question = Loc.T("mcp.permission.question") + "\n\n" + string.Join("\n", summary);
            return await ask(question, ct).ConfigureAwait(false) == PersonAnswer.Yes ? null : throw AgentException.Say("person-said-no");
        }

        if (!_context.Settings.ConfirmInChat && !action.EffectWith(args).AcceptsTheChat(plan.WritesOver is { } file && _context.Paths.IsInOutput(file)))
        {
            throw AgentException.Say("client-cannot-ask", ("action", action.Name), ("argument", McpSettings.ConfirmInChatArg));
        }

        if (!string.IsNullOrEmpty(confirmation) && _confirmations.Use(confirmation, binding))
        {
            return null;
        }

        return new AgentReply(new
        {
            status = "needs-permission",
            done = false,
            note = Out.Say(Loc.T(string.IsNullOrEmpty(confirmation) ? "mcp.permission.show" : "mcp.permission.again")),
            summary,
            confirmation = _confirmations.Issue(binding),
            valid_minutes = (int)Confirmations.Lifetime.TotalMinutes,
        });
    }

    /// <summary>What the agent is told about an error, cleaned like everything else.</summary>
    public AgentAnswer Answer(AgentException error)
    {
        return AgentAnswer.Of(error, _context.Settings);
    }

    private AgentAnswer Answer(AgentReply reply)
    {
        return AgentAnswer.Of(reply, _context.Settings, _context.Paths);
    }

    private object Read(AgentAction action, JsonElement arguments)
    {
        object args;
        try
        {
            args = JsonSerializer.Deserialize(arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "{}" : arguments.GetRawText(), action.ArgsType, _reading)!;
        }
        catch (JsonException ex)
        {
            throw WrongArguments.Explain(action, ex);
        }

        action.Check(args);
        return args;
    }

    /// <summary>A fingerprint of exactly what is going to be done: the action, its arguments with the real paths, and the content the plan names.</summary>
    private static string Bind(AgentAction action, object args, AgentPlan plan)
    {
        var given = JsonSerializer.SerializeToNode(args, args.GetType(), AgentJson.Options)!.AsObject();
        // how long the call waits says nothing about what is done
        given.Remove("wait_seconds");
        var text = string.Join('\n', action.Name, given.ToJsonString(), plan.Binding, string.Join('\n', plan.Summary ?? Array.Empty<Question>()));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
