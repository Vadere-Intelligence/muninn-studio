using System.Diagnostics;
using System.Runtime.InteropServices;
using Muninn.Core.Localization;
using Muninn.Core.Processing;

namespace Muninn.Server.Mcp;

/// <summary>The process of one long job (<c>muninn-server --job FOLDER</c>): waits its turn, does the work and writes how it went.</summary>
internal static class JobProcess
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    /// <summary>A film has thousands of frames: the state is written at most this often.</summary>
    private static readonly TimeSpan BetweenWrites = TimeSpan.FromMilliseconds(500);

    public static async Task<int> RunAsync(string folder)
    {
        StandardOutput.LeaveTheClient();
        var job = new JobFolder(Path.GetFullPath(folder));
        StandardOutput.SendToFile(job.LogFile);
        using var alive = await StateFiles.LockAsync(job.AliveLock, CancellationToken.None).ConfigureAwait(false);
        job.Process = (Environment.ProcessId, LocksWork(job.AliveLock));
        if (job.Request is not { } request || job.State.IsOver)
        {
            return 1;
        }

        Loc.Current = request.Language;
        ServerLog.Configure(request.Settings.CacheDir);
        OnlineMaps.Apply(request.Settings);
        try
        {
            // the computer stays usable; ffmpeg and the renderer inherit it
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            // it runs as it is
        }

        using var stop = new CancellationTokenSource();
        using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        using var watching = new CancellationTokenSource();
        var watch = WatchForCancelAsync(job, stop, watching.Token);
        var state = new JobState(JobStatus.Queued);
        try
        {
            using var turn = await WaitForTurnAsync(job, request.Settings, stop.Token).ConfigureAwait(false);
            state = await WorkAsync(job, request, stop.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            state = Failed(job.State, ex, job.CancelAsked, stop.IsCancellationRequested);
        }

        ChildProcesses.KillAll();
        job.CleanUp();
        job.State = state with { Finished = DateTimeOffset.UtcNow, Progress = null };
        await watching.CancelAsync().ConfigureAwait(false);
        await watch.ConfigureAwait(false);
        return state.Status == JobStatus.Done ? 0 : 1;
    }

    /// <summary>How a job ends that has not finished its work. One that was cancelled too late says what it has made: that nothing is left would be false.</summary>
    internal static JobState Failed(JobState state, Exception exception, bool cancelAsked, bool stopped)
    {
        var error = AgentException.From(exception);
        if (error.Code == AgentException.AlreadyDoneCode)
        {
            return state with { Status = JobStatus.Failed, Error = new JobError(error.Code, error.Message) };
        }

        return state with
        {
            Status = cancelAsked ? JobStatus.Cancelled : JobStatus.Failed,
            Error = cancelAsked ? null : stopped ? new JobError("job-stopped", Loc.T("mcp.error.job-stopped")) : new JobError(error.Code, error.Message),
        };
    }

    private static async Task<JobState> WorkAsync(JobFolder job, JobRequest request, CancellationToken ct)
    {
        var gate = new object();
        var state = new JobState(JobStatus.Running, Started: DateTimeOffset.UtcNow);
        var written = Stopwatch.StartNew();
        job.State = state;
        void Progress(JobProgress progress)
        {
            lock (gate)
            {
                var another = progress.Stage != state.Progress?.Stage || progress.Film != state.Progress?.Film;
                state = state with { Progress = progress, StageStarted = another ? DateTimeOffset.UtcNow : state.StageStarted };
                if (another || written.Elapsed >= BetweenWrites)
                {
                    job.State = state;
                    written.Restart();
                }
            }
        }

        // the job that suspends the computer cannot be the one that keeps it awake
        using var awake = request.Action == Areas.PowerArea.WhenDone ? null : KeepAwake.Start();
        using var services = new AgentServices(request.Settings);
        var answer = await services.Runner.RunJobAsync(job, Progress, ct).ConfigureAwait(false);
        lock (gate)
        {
            return state with { Status = JobStatus.Done, Answer = answer };
        }
    }

    /// <summary>One heavy job at a time, in the order they were asked for.</summary>
    private static async Task<FileStream> WaitForTurnAsync(JobFolder job, McpSettings settings, CancellationToken ct)
    {
        var store = new JobStore(settings);
        while (true)
        {
            if (!store.All().TakeWhile(j => j.Id != job.Id).Any(j => !store.Check(j).IsOver) && StateFiles.TryLock(store.HeavyLock) is { } turn)
            {
                return turn;
            }

            await Task.Delay(Poll, ct).ConfigureAwait(false);
        }
    }

    private static async Task WatchForCancelAsync(JobFolder job, CancellationTokenSource stop, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (job.CancelAsked)
            {
                await stop.CancelAsync().ConfigureAwait(false);
                return;
            }

            await Task.Delay(Poll, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Some network disks take every lock and hold none: there, only the number of the process tells whether the job lives.</summary>
    private static bool LocksWork(string held)
    {
        using var second = StateFiles.TryLock(held);
        return second is null;
    }
}
