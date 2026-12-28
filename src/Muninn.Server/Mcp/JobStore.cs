using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

public enum JobStatus
{
    Queued,
    Running,
    Done,
    Failed,
    Cancelled,
}

/// <param name="Stage">What it is doing (<c>probing</c>, <c>render</c>, <c>encode</c>, <c>menus</c>, <c>authoring</c>, <c>verify</c>...).</param>
public sealed record JobProgress(string Stage, long Done = 0, long Total = 0, int? Film = null, int? Films = null);

public sealed record JobError(string Code, string Message);

/// <summary>What was asked for, written once.</summary>
public sealed record JobRequest(string Id, string Action, JsonElement Args, string Binding, McpSettings Settings, string Language, DateTimeOffset Created);

/// <summary>How a job is going, written by its process (and by whoever finds out that the process is gone).</summary>
public sealed record JobState(JobStatus Status, JobProgress? Progress = null, DateTimeOffset? Started = null, DateTimeOffset? StageStarted = null, DateTimeOffset? Finished = null, JobError? Error = null, StoredAnswer? Answer = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOver => Status is JobStatus.Done or JobStatus.Failed or JobStatus.Cancelled;
}

/// <summary>The folder where a job keeps its state (<c>agent/jobs/&lt;id&gt;</c>).</summary>
public sealed class JobFolder
{
    public JobFolder(string path)
    {
        Path = path;
    }

    public string Path { get; }

    public string Id => System.IO.Path.GetFileName(Path);

    public string AliveLock => In("alive.lock");

    public string LogFile => In("job.log");

    /// <summary>What the job needs while it runs; it is removed at the end.</summary>
    public string Work => Directory.CreateDirectory(In("work")).FullName;

    public JobRequest? Request
    {
        get => StateFiles.Read<JobRequest>(In("job.json"));
        set => StateFiles.Write(In("job.json"), value);
    }

    public JobState State
    {
        get => StateFiles.Read<JobState>(In("state.json")) ?? new JobState(JobStatus.Queued);
        set => StateFiles.Write(In("state.json"), value);
    }

    public bool CancelAsked => File.Exists(In("cancel"));

    /// <summary>The number of its process, and whether the lock of a file tells here if it lives.</summary>
    public (int Pid, bool LocksWork)? Process
    {
        get
        {
            try
            {
                var parts = File.ReadAllText(In("process")).Split(' ');
                return (int.Parse(parts[0], CultureInfo.InvariantCulture), parts.Length < 2);
            }
            catch (Exception ex) when (ex is IOException or FormatException)
            {
                return null;
            }
        }

        set => StateFiles.Write(In("process"), value is { } p ? p.Pid.ToString(CultureInfo.InvariantCulture) + (p.LocksWork ? string.Empty : " no-locks") : string.Empty);
    }

    public void AskToCancel()
    {
        File.WriteAllText(In("cancel"), string.Empty);
    }

    /// <summary>The film as it was when the job was asked for.</summary>
    public OpenFilm? Film(string handle)
    {
        return StateFiles.Read<Snapshot>(In($"{handle}.json")) is { } s ? new OpenFilm(handle, s.Path, s.Revision, s.Json, s.Json.Deserialize<Project>(RpcJson.Options)!, 0, 0, false, false) { Typed = new TypedTexts(s.Typed) } : null;
    }

    public void Keep(OpenFilm film)
    {
        StateFiles.Write(In($"{film.Handle}.json"), new Snapshot(film.Path, film.Revision, film.Json, film.Typed.Texts));
    }

    /// <summary>
    /// A hidden folder beside a result, in the output folder, for what is not finished. It is written down first: whoever finds the job dead removes it.
    /// </summary>
    public string Staging(string besideFile)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(besideFile)!, StagingName);
        StateFiles.Write(In("staging"), folder);
        return Directory.CreateDirectory(folder).FullName;
    }

    /// <summary>Removes everything the job had half done.</summary>
    public void CleanUp()
    {
        AppMethods.DeleteQuietly(In("work"));
        if (File.Exists(In("staging")) && File.ReadAllText(In("staging")) is var staging && System.IO.Path.GetFileName(staging) == StagingName)
        {
            AppMethods.DeleteQuietly(staging);
        }
    }

    /// <summary>How the name of a <see cref="Staging"/> folder begins.</summary>
    internal const string StagingPrefix = ".muninn-";

    /// <summary>Whether a path is in one of those folders, or is a file being written beside its name: nobody has it yet.</summary>
    internal static bool IsStaging(string path)
    {
        return path.Split('/', '\\').Any(p => p.StartsWith(StagingPrefix, StringComparison.Ordinal));
    }

    private string StagingName => StagingPrefix + Id;

    private sealed record Snapshot(string Path, long Revision, JsonElement Json, Dictionary<string, List<string>>? Typed = null);

    private string In(string name)
    {
        return System.IO.Path.Combine(Path, name);
    }
}

/// <summary>
/// The long jobs. Each one runs in a process of its own (<c>muninn-server --job</c>) that does not belong to the client: closing the chat closes the server
/// and not the job. All is on disk, so any server started later with the same cache follows it. One heavy job runs at a time; the others wait their turn.
/// </summary>
public sealed class JobStore
{
    public const string IdEnv = "MUNINN_AGENT_JOB";

    private const int MostWaiting = 10;

    /// <summary>A process that has not taken its lock after this long never will.</summary>
    private static readonly TimeSpan StartsWithin = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan ForgottenAfter = TimeSpan.FromDays(30);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private readonly McpSettings _settings;
    private readonly PathGate _gate;
    private readonly Func<JobFolder, ProcessStartInfo> _command;

    public JobStore(McpSettings settings, Func<JobFolder, ProcessStartInfo>? command = null)
    {
        _settings = settings;
        _gate = new PathGate(settings);
        _command = command ?? Command;
        Root = StateFiles.PrivateFolder(RootOf(settings));
    }

    internal static string RootOf(McpSettings settings)
    {
        return Path.Combine(settings.StateDir, "jobs");
    }

    public string Root { get; }

    public string HeavyLock => Path.Combine(Root, "heavy.lock");

    public JobFolder Start(string action, JsonElement args, string binding, IEnumerable<OpenFilm> films)
    {
        if (All().Count(j => !Check(j).IsOver) >= MostWaiting)
        {
            throw AgentException.Say("too-many-jobs", ("count", MostWaiting));
        }

        var now = DateTimeOffset.UtcNow;
        // the name starts with the time: the order of the names is the order of the queue
        var job = new JobFolder(StateFiles.PrivateFolder(Path.Combine(Root, $"job-{now:yyyyMMddHHmmssfff}-{Guid.NewGuid().ToString("N")[..4]}")));
        foreach (var film in films)
        {
            job.Keep(film);
        }

        job.State = new JobState(JobStatus.Queued);
        job.Request = new JobRequest(job.Id, action, args, binding, _settings, Loc.Current, now);
        var info = _command(job);
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.WorkingDirectory = job.Path;
        info.Environment[IdEnv] = job.Id;
        using var process = Process.Start(info) ?? throw AgentException.Say("job-not-started");
        job.Process ??= (process.Id, true);
        return job;
    }

    /// <summary>A job the agent asks about. One that <see cref="Told"/> does not have is, for it, not there.</summary>
    public JobFolder Find(string id)
    {
        // an id is a plain name: anything else is not looked for
        var folder = id.StartsWith("job-", StringComparison.Ordinal) && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? Path.Combine(Root, id) : null;
        return folder is not null && Directory.Exists(folder) && new JobFolder(folder) is var job && IsTold(job) ? job : throw AgentException.Say("unknown-job", ("job", Untrusted.Text(id)));
    }

    /// <summary>The jobs the agent may know of, the oldest first: not those that were made with folders or settings that are not on now.</summary>
    public IEnumerable<JobFolder> Told()
    {
        return All().Where(IsTold);
    }

    private bool IsTold(JobFolder job)
    {
        return job.Request is { } request && _gate.Covers(request.Settings);
    }

    /// <summary>Every job that is remembered, the oldest first: for the queue and for what waits for all of them, and not for the agent.</summary>
    public IReadOnlyList<JobFolder> All()
    {
        return Directory.EnumerateDirectories(Root, "job-*").Order(StringComparer.Ordinal).Select(d => new JobFolder(d)).ToList();
    }

    /// <summary>How a job is, once it is sure that its process lives: one that died without a word has failed, and what it left half done is removed.</summary>
    public JobState Check(JobFolder job)
    {
        var state = job.State;
        if (state.IsOver || IsAlive(job))
        {
            return state;
        }

        // it may have ended between the two looks
        state = job.State;
        if (state.IsOver)
        {
            return state;
        }

        KillOrphans(job);
        job.CleanUp();
        state = job.CancelAsked
            ? state with { Status = JobStatus.Cancelled, Finished = DateTimeOffset.UtcNow }
            : state with { Status = JobStatus.Failed, Finished = DateTimeOffset.UtcNow, Error = new JobError("job-died", Loc.T("mcp.error.job-died")) };
        job.State = state;
        return state;
    }

    public async Task<JobState> WaitAsync(JobFolder job, TimeSpan time, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            var state = Check(job);
            if (state.IsOver || watch.Elapsed >= time)
            {
                return state;
            }

            await Task.Delay(Poll, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Asks the job to stop, and stops its process if it does not in <paramref name="patience"/>.</summary>
    public async Task<JobState> CancelAsync(JobFolder job, TimeSpan patience, CancellationToken ct)
    {
        if (Check(job) is { IsOver: true } over)
        {
            return over;
        }

        job.AskToCancel();
        var state = await WaitAsync(job, patience, ct).ConfigureAwait(false);
        if (!state.IsOver && job.Process is { } process && IsAlive(job))
        {
            Kill(process.Pid);
            state = await WaitAsync(job, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }

        return state;
    }

    /// <summary>Forgets the jobs that ended a month ago; their results in the output folder stay.</summary>
    public void Prune()
    {
        foreach (var job in All())
        {
            if (Check(job) is { IsOver: true, Finished: { } finished } && DateTimeOffset.UtcNow - finished > ForgottenAfter)
            {
                AppMethods.DeleteQuietly(job.Path);
            }
        }
    }

    private static bool IsAlive(JobFolder job)
    {
        if (job.Process is { } process && !IsRunning(process.Pid))
        {
            return false;
        }

        if (job.Process is { LocksWork: false })
        {
            return true;
        }

        if (StateFiles.TryLock(job.AliveLock) is not { } free)
        {
            return true;
        }

        free.Dispose();
        return DateTime.UtcNow - Directory.GetCreationTimeUtc(job.Path) < StartsWithin;
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Windows gave the number to a process of the system that this one may not look at: the one of the job has ended, for that one was ours
            return false;
        }
    }

    private static void Kill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // it had already ended
        }
    }

    /// <summary>
    /// The renderer and ffmpeg of a job that died go on for nobody. They carry the id of the job in their environment, so nothing else can be taken for them.
    /// Only Linux lets one read it.
    /// </summary>
    private static void KillOrphans(JobFolder job)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var mark = $"{IdEnv}={job.Id}\0";
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid == Environment.ProcessId)
            {
                continue;
            }

            try
            {
                if (File.ReadAllText(Path.Combine(folder, "environ")).Contains(mark, StringComparison.Ordinal))
                {
                    Kill(pid);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // another person's process, or one that has just ended
            }
        }
    }

    private static ProcessStartInfo Command(JobFolder job)
    {
        var own = Path.Combine(AppContext.BaseDirectory, "muninn-server" + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        var info = File.Exists(own) ? new ProcessStartInfo(own) : new ProcessStartInfo("dotnet") { ArgumentList = { Path.Combine(AppContext.BaseDirectory, "muninn-server.dll") } };
        info.ArgumentList.Add("--job");
        info.ArgumentList.Add(job.Path);
        return info;
    }
}
