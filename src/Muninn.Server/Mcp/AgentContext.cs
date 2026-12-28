namespace Muninn.Server.Mcp;

/// <summary>What an action works with.</summary>
public sealed class AgentContext
{
    public required McpSettings Settings { get; init; }

    public required PathGate Paths { get; init; }

    public required FilmSessions Films { get; init; }

    public required Engine Engine { get; init; }

    public required JobStore Jobs { get; init; }

    public required AgentRegistry Registry { get; init; }

    /// <summary>What the app decides in TypeScript (<see cref="RulesHost.QueryAsync"/>).</summary>
    public required RulesHost Rules { get; init; }

    /// <summary>In a job: where it tells how far it is. In a call, nobody listens.</summary>
    public Action<JobProgress> Progress { get; init; } = _ => { };

    /// <summary>The job this is running in, if it is one.</summary>
    public JobFolder? Job { get; init; }

    /// <summary>The disk, for what the action has declared. An area does not use <c>File</c>, <c>Directory</c> or a process by itself.</summary>
    public AgentFiles Files => new(Settings, Paths);

    /// <summary>The films the action has looked at: a job gets them as they were when it was asked for.</summary>
    public Dictionary<string, OpenFilm> Seen { get; } = new(StringComparer.Ordinal);

    /// <summary>A film to look at or to work on without changing it.</summary>
    public async Task<OpenFilm> OpenAsync(CheckedPath film, CancellationToken ct)
    {
        var handle = FilmSessions.IsHandle(film) ? film : FilmSessions.HandleFor(film);
        if (!Seen.TryGetValue(handle, out var open))
        {
            if (Job?.Film(handle) is { } asked)
            {
                // it was checked when it was asked for, and the job may have waited since: a photo can be a link to another place by now
                Paths.CheckMedia(asked.Project);
                open = asked;
            }
            else
            {
                open = await Films.OpenAsync(film, ct).ConfigureAwait(false);
            }

            Seen[handle] = open;
        }

        return open;
    }
}
