using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>
/// The real server, spoken to by the client of the SDK, in an environment of its own: its library, a camera, a scanner, a disc drive and a power switch that are
/// pretended. No test can reach those of the computer.
/// </summary>
internal sealed class AgentClient : IAsyncDisposable
{
    private readonly McpClient _client;
    private readonly AgentWorld _world;

    private AgentClient(McpClient client, AgentWorld world)
    {
        _client = client;
        _world = world;
    }

    /// <summary>What the person answers.</summary>
    public string Says { get; set; } = "accept";

    /// <summary>What happens while the person thinks about it.</summary>
    public Action? Meanwhile { get; set; }

    /// <summary>What the person was asked.</summary>
    public List<string> Asked { get; } = new();

    public static async Task<AgentClient> StartAsync(AgentWorld world, RulesBundle bundle, IReadOnlyList<string>? more = null, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var variables = new Dictionary<string, string?>
        {
            [RulesHost.BundleEnv] = bundle.Path,
            ["MUNINN_LIBRARY"] = Path.Combine(world.Root, "library.db"),
            ["MUNINN_AUDIO_LIBRARY"] = Path.Combine(world.Root, "sounds"),
            ["MUNINN_MODELS"] = Path.Combine(world.Root, "models"),
            ["MUNINN_IMPORT_DEST"] = null,
            ["MUNINN_FAKE_CAMERA"] = Path.Combine(world.Root, "card"),
            ["MUNINN_FAKE_SCANNER"] = Path.Combine(world.Root, "page.jpg"),
            ["MUNINN_FAKE_DRIVE"] = "1",
            ["MUNINN_BURN_DRYRUN"] = "1",
            ["MUNINN_FAKE_POWER"] = "1",
            ["MUNINN_FAKE_POWER_FILE"] = PowerFile(world),
            ["MUNINN_FONT"] = Path.Combine(Muninn.Core.Pipeline.RendererLocator.FindRepoRoot(), "src", "Muninn.Core", "Covers", "Fonts", "PlusJakartaSans-Regular.ttf"),
            ["MUNINN_USER_DATA"] = Path.Combine(world.Root, "app"),
            ["XDG_DATA_HOME"] = Path.Combine(world.Root, "data"),
        };
        foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
        {
            variables[name] = value;
        }

        AgentClient? self = null;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = Path.Combine(AppContext.BaseDirectory, "muninn-server" + (OperatingSystem.IsWindows() ? ".exe" : string.Empty)),
            Arguments = new[] { "--mcp", "--allow", world.In, "--output", world.Out, "--cache", world.Settings.CacheDir }.Concat(more ?? Array.Empty<string>()).ToArray(),
            EnvironmentVariables = variables,
        });
        self = new AgentClient(await McpClient.CreateAsync(transport, new McpClientOptions
        {
            Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() } },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    self!.Asked.Add(request!.Message);
                    self.Meanwhile?.Invoke();
                    return ValueTask.FromResult(new ElicitResult { Action = self.Says });
                },
            },
        }), world);
        return self;
    }

    public static string PowerFile(AgentWorld world)
    {
        return Path.Combine(world.Root, "power.log");
    }

    /// <summary>What an action answers; of a long job, what it gives when it is done.</summary>
    public async Task<JsonNode> Run(string action, object args)
    {
        var (answer, error) = await Call(action, args);
        Assert.False(error, answer.ToJsonString());
        while (answer["job_id"] is { } job && answer["status"]!.GetValue<string>() is "queued" or "running")
        {
            (answer, _) = await Call("job_status", new { job_id = job.GetValue<string>(), wait_seconds = 45 });
        }

        if (answer["job_id"] is null || action is "job_status" or "job_cancel" or "burn.cancel")
        {
            return answer;
        }

        return await _world.Done(answer);
    }

    /// <summary>The answer as it comes: of a long job, the job.</summary>
    public async Task<(JsonNode Answer, bool Error)> Call(string action, object args)
    {
        var parameters = JsonSerializer.SerializeToElement(args);
        var tool = action.Contains('.') ? "action_run" : action;
        var given = action.Contains('.')
            ? new Dictionary<string, object?> { ["action"] = action, ["args"] = parameters }
            : parameters.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        var result = await _client.CallToolAsync(tool, given);
        return (JsonSerializer.SerializeToNode(result.StructuredContent)!, result.IsError == true);
    }

    /// <summary>The code of the error, once it is sure that it comes with a sentence.</summary>
    public async Task<string> Refused(string action, object args)
    {
        var (answer, _) = await Call(action, args);
        var error = answer["error"];
        Assert.True(error is not null, answer.ToJsonString());
        Assert.DoesNotContain("mcp.", error["message"]!.GetValue<string>());
        return error["code"]!.GetValue<string>();
    }

    /// <summary>The person says no: the action has to ask, and nothing may happen.</summary>
    public async Task NotAllowed(string action, object args)
    {
        Says = "decline";
        Asked.Clear();
        Assert.Equal("person-said-no", await Refused(action, args));
        Assert.DoesNotContain("mcp.", Assert.Single(Asked));
        Says = "accept";
        Asked.Clear();
    }

    public ValueTask DisposeAsync()
    {
        return _client.DisposeAsync();
    }
}
