using System.Globalization;
using ModelContextProtocol.Server;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;

namespace Muninn.Server.Mcp;

/// <summary>The two ways <c>muninn-server</c> starts for agents: <c>--mcp</c>, the server the client talks to, and <c>--job</c>, the process of one long job.</summary>
internal static class McpProgram
{
    /// <summary>The exit code, or null when this is the ordinary engine of the app.</summary>
    public static async Task<int?> RunAsync(string[] args)
    {
        return args switch
        {
            ["--job", var folder] => await JobAsync(folder).ConfigureAwait(false),
            _ when args.Contains("--mcp") => await ServeAsync(args).ConfigureAwait(false),
            _ => null,
        };
    }

    private static async Task<int> JobAsync(string folder)
    {
        Engines.Use();
        LocalInputs.Only();
        RendererProcess.Unattended();
        return await JobProcess.RunAsync(folder).ConfigureAwait(false);
    }

    private static async Task<int> ServeAsync(string[] args)
    {
        var protocol = StandardOutput.Take();
        Loc.Current = Loc.FromEnvironment(null, Environment.GetEnvironmentVariable, CultureInfo.CurrentUICulture);
        McpSettings settings;
        try
        {
            settings = McpSettings.Parse(args, PlatformPaths.AppCache());
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        ServerLog.Configure(settings.CacheDir);
        Engines.Use();
        LocalInputs.Only();
        RendererProcess.Unattended();
        OnlineMaps.Apply(settings);
        using var services = new AgentServices(settings);
        _ = Task.Run(() =>
        {
            services.Films.Prune();
            services.Jobs.Prune();
        });
        var input = new WatchedInput(Console.OpenStandardInput());
        await using (var transport = new StreamServerTransport(input, protocol, "muninn"))
        await using (var server = McpServer.Create(transport, new McpHost(services, input.Ended).Options()))
        {
            await server.RunAsync().ConfigureAwait(false);
        }

        // the client has gone: the jobs go on, in their own processes
        ChildProcesses.KillAll();
        return 0;
    }
}
