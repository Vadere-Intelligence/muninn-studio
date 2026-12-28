using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The real server, started as a client starts it, spoken to with the client of the official SDK in the two generations of the protocol.</summary>
[Collection(AgentCollection.Name)]
public sealed class McpProtocolTests : IDisposable
{
    public const string Handshake = "2025-11-25";
    public const string PerRequest = "2026-07-28";

    private readonly RulesBundle _bundle;
    private readonly AgentWorld _world;

    public McpProtocolTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _world = new AgentWorld(bundle);
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    [Theory]
    [InlineData(Handshake)]
    [InlineData(PerRequest)]
    public async Task TheToolsAreListedAndCalled(string version)
    {
        await using var client = await Connect(version);

        var tools = await client.ListToolsAsync();
        Assert.Equal(
            new[] { "action_run", "actions_list", "disc_create", "film_create", "film_preview", "film_view", "job_cancel", "job_status", "media_list", "muninn_check" },
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.Equal("object", t.JsonSchema.GetProperty("type").GetString()));

        var check = await client.CallToolAsync("muninn_check");
        Assert.NotEqual(true, check.IsError);
        Assert.Equal(_world.In, check.StructuredContent!.Value.GetProperty("allowed_folders")[0].GetString());

        var refused = await client.CallToolAsync("media_list", new Dictionary<string, object?> { ["folders"] = new[] { _world.Private } });
        Assert.True(refused.IsError);
        Assert.Equal("path-not-allowed", refused.StructuredContent!.Value.GetProperty("error").GetProperty("code").GetString());

        // an argument in the wrong place is not passed over
        var misplaced = await client.CallToolAsync("action_run", new Dictionary<string, object?> { ["action"] = "film.recent", ["arguments"] = new { count = 1 } });
        Assert.Equal("unknown-run-argument", misplaced.StructuredContent!.Value.GetProperty("error").GetProperty("code").GetString());

        var actions = await client.CallToolAsync("actions_list", new Dictionary<string, object?> { ["of"] = "music.reorder" });
        Assert.True(actions.StructuredContent!.Value.GetProperty("actions")[0].GetProperty("args").GetProperty("properties").TryGetProperty("order", out _));
    }

    [Theory]
    [InlineData(Handshake, "accept", true)]
    [InlineData(Handshake, "decline", false)]
    [InlineData(Handshake, "cancel", false)]
    [InlineData(PerRequest, "accept", true)]
    [InlineData(PerRequest, "decline", false)]
    public async Task AClientThatCanAskThePersonAsksThem(string version, string answer, bool saved)
    {
        _world.Media();
        var film = _world.Film();
        var before = File.ReadAllBytes(film);
        var asked = new List<string>();
        await using var client = await Connect(version, request =>
        {
            asked.Add(request.Message);
            return new ElicitResult { Action = answer };
        });
        await client.CallToolAsync("film_view", new Dictionary<string, object?> { ["film"] = film });
        var edited = await RunAction(client, "music.reorder", new { film, revision = 1, order = new[] { 2, 1 } });
        Assert.NotEqual(true, edited.IsError);

        var result = await RunAction(client, "film.save", new { film, revision = 2 });

        Assert.Contains("Summer", Assert.Single(asked));
        Assert.Equal(!saved, result.IsError == true);
        Assert.Equal(saved, !before.SequenceEqual(File.ReadAllBytes(film)));
    }

    [Theory]
    [InlineData(Handshake)]
    [InlineData(PerRequest)]
    public async Task AClientThatCannotAskGetsTheSummaryAndACode(string version)
    {
        _world.Media();
        var film = _world.Film();
        await using var client = await Connect(version);
        await client.CallToolAsync("film_view", new Dictionary<string, object?> { ["film"] = film });

        var result = await RunAction(client, "film.save", new { film, revision = 1 });

        Assert.Equal("needs-permission", result.StructuredContent!.Value.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ClosingTheClientDoesNotStopTheJob()
    {
        _world.Media(photos: 3, songs: 1);
        string job;
        using (StateFiles.TryLock(_world.Services.Jobs.HeavyLock))
        {
            await using var client = await Connect(Handshake);
            var asked = await client.CallToolAsync("film_create", new Dictionary<string, object?> { ["title"] = "Summer", ["folders"] = new[] { _world.In }, ["out"] = "summer", ["use_ai"] = "off", ["wait_seconds"] = 0 });
            job = asked.StructuredContent!.Value.GetProperty("job_id").GetString()!;
        }

        await using var again = await Connect(PerRequest);
        var over = await again.CallToolAsync("job_status", new Dictionary<string, object?> { ["job_id"] = job, ["wait_seconds"] = 45 });

        Assert.Equal("done", over.StructuredContent!.Value.GetProperty("status").GetString());
    }

    [UnixFact(Needs.CleanExit)]
    public async Task OnlyTheProtocolGoesToTheStandardOutput()
    {
        _world.Media(photos: 2, songs: 1);
        var info = new ProcessStartInfo(Server(), Arguments()) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment[RulesHost.BundleEnv] = _bundle.Path;
        using var server = Process.Start(info)!;
        var errors = server.StandardError.ReadToEndAsync();
        async Task Send(object message)
        {
            await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
        }

        await Send(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = Handshake, capabilities = new { }, clientInfo = new { name = "t", version = "1" } } });
        await Send(new { jsonrpc = "2.0", method = "notifications/initialized" });
        await Send(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = "film_create", arguments = new { title = "a", folders = new[] { _world.In }, @out = "a", use_ai = "off", wait_seconds = 45 } } });
        await Send(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = "nothing", arguments = new { } } });
        var ids = new List<int>();
        while (ids.Count < 3)
        {
            using var line = JsonDocument.Parse((await server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)))!);
            Assert.Equal("2.0", line.RootElement.GetProperty("jsonrpc").GetString());
            ids.Add(line.RootElement.GetProperty("id").GetInt32());
        }

        if (OperatingSystem.IsLinux())
        {
            // as a native library does, that knows nothing of the console of .NET: straight to the descriptor
            await using var output = new FileStream($"/proc/{server.Id}/fd/1", FileMode.Open, FileAccess.Write);
            await output.WriteAsync("from a native library\n"u8.ToArray());
        }

        server.StandardInput.Close();
        Assert.Equal(string.Empty, await server.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(20)));
        await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, server.ExitCode);
        var said = await errors;
        Assert.True(!OperatingSystem.IsLinux() || said.Contains("from a native library"), said);
    }

    [Fact]
    public async Task AClientThatGoesAwayWithoutAnsweringTheQuestionIsNotWaitedFor()
    {
        _world.Media();
        var film = _world.Film();
        var before = File.ReadAllBytes(film);
        var start = new ProcessStartInfo(Server(), Arguments()) { RedirectStandardInput = true, RedirectStandardOutput = true, Environment = { [RulesHost.BundleEnv] = _bundle.Path } };
        using var server = Process.Start(start)!;
        try
        {
            async Task Send(object message)
            {
                await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
            }

            await Send(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = Handshake, capabilities = new { elicitation = new { } }, clientInfo = new { name = "t", version = "1" } } });
            await Send(new { jsonrpc = "2.0", method = "notifications/initialized" });
            await Send(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = "action_run", arguments = new { action = "film.save", args = new { film, revision = 1 } } } });
            while (!(await server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)))!.Contains("elicitation/create", StringComparison.Ordinal))
            {
            }

            server.StandardInput.Close();
            await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            server.Kill(entireProcessTree: true);
        }

        Assert.Equal(0, server.ExitCode);
        Assert.Equal(before, File.ReadAllBytes(film));
    }

    [Fact]
    public void AWrongConfigurationStopsTheServerAndSaysWhy()
    {
        using var server = Process.Start(new ProcessStartInfo(Server(), new[] { "--mcp", "--alow", "/a" }) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;

        Assert.Contains("--alow", server.StandardError.ReadToEnd());
        server.WaitForExit();
        Assert.Equal(2, server.ExitCode);
        Assert.Equal(string.Empty, server.StandardOutput.ReadToEnd());
    }

    private static async Task<CallToolResult> RunAction(McpClient client, string action, object args)
    {
        return await client.CallToolAsync("action_run", new Dictionary<string, object?> { ["action"] = action, ["args"] = args });
    }

    private static string Server()
    {
        return Path.Combine(AppContext.BaseDirectory, "muninn-server" + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
    }

    private string[] Arguments()
    {
        return new[] { "--mcp", "--allow", _world.In, "--output", _world.Out, "--cache", _world.Settings.CacheDir };
    }

    private Task<McpClient> Connect(string version, Func<ElicitRequestParams, ElicitResult>? answer = null)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = Server(), Arguments = Arguments(), EnvironmentVariables = new Dictionary<string, string?> { [RulesHost.BundleEnv] = _bundle.Path } });
        var options = new McpClientOptions { ProtocolVersion = version };
        if (answer is not null)
        {
            options.Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() } };
            options.Handlers = new McpClientHandlers { ElicitationHandler = (request, _) => ValueTask.FromResult(answer(request!)) };
        }

        return McpClient.CreateAsync(transport, options);
    }
}
