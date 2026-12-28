using System.Diagnostics;

namespace Muninn.Server.Mcp;

/// <summary>Everything the agent server is made of, put together from its configuration: the same in the server and in the process of a job.</summary>
public sealed class AgentServices : IDisposable
{
    public AgentServices(McpSettings settings, AgentRegistry? registry = null, Func<JobFolder, ProcessStartInfo>? jobs = null, RulesHost? rules = null)
    {
        Settings = settings;
        Muninn.Core.Media.PictureSize.Limit = Muninn.Core.Media.PictureSize.ForAgents;
        StateFiles.PrivateFolder(settings.StateDir);
        Registry = registry ?? AgentRegistry.Default();
        Rules = rules ?? new RulesHost();
        var paths = new PathGate(settings);
        Engine = new Engine(settings.CacheDir, paths);
        Films = new FilmSessions(settings.StateDir, paths, Engine, Rules);
        Jobs = new JobStore(settings, jobs);
        Context = new AgentContext { Settings = settings, Paths = paths, Films = Films, Engine = Engine, Jobs = Jobs, Registry = Registry, Rules = Rules };
        Runner = new AgentRunner(Registry, new Confirmations(settings.StateDir), Context);
    }

    public McpSettings Settings { get; }

    public AgentRegistry Registry { get; }

    public AgentRunner Runner { get; }

    public AgentContext Context { get; }

    public FilmSessions Films { get; }

    public JobStore Jobs { get; }

    public Engine Engine { get; }

    public RulesHost Rules { get; }

    public void Dispose()
    {
        Rules.Dispose();
        Engine.Dispose();
    }
}
