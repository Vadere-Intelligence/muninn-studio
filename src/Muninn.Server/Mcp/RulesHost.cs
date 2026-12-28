using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;
using Muninn.Core.Platforms;

namespace Muninn.Server.Mcp;

/// <summary>What an editing rule did: the section as it is now and what the engine has to do with it (<c>none</c>, <c>update</c> or <c>retime</c> with its options).</summary>
public sealed record RuleEdit(bool Changed, JsonElement View, JsonElement Step);

/// <summary>
/// The editing rules of the app, run as they are: the TypeScript of <c>app/src/lib</c> bundled in one file (<c>app/src/agent/host.ts</c>) and run by the Electron
/// that Muninn ships, as plain Node. The process keeps nothing: when it dies it is started again and the request, which changes nothing by itself, is repeated.
/// </summary>
public sealed class RulesHost : IDisposable
{
    public const string BundleEnv = "MUNINN_AGENT_RULES";
    public const string BundleName = "agent-rules.cjs";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Func<ProcessStartInfo> _command;
    private readonly TimeSpan _timeout;
    private Process? _process;
    private string? _locale;
    private int _lastId;

    public RulesHost(Func<ProcessStartInfo>? command = null, TimeSpan? timeout = null)
    {
        _command = command ?? Command;
        _timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>The process, while there is one.</summary>
    internal Process? Running => _process;

    public async Task<RuleEdit> EditAsync(JsonElement document, string section, string rule, JsonElement args, CancellationToken ct)
    {
        var reply = await CallAsync("edit", new { document, section, rule, args }, ct).ConfigureAwait(false);
        return reply.GetProperty("changed").GetBoolean() ? new RuleEdit(true, reply.GetProperty("view"), reply.GetProperty("step")) : new RuleEdit(false, default, default);
    }

    /// <summary>Something the rules know (<c>READS</c>), about a section of a film or, without one, about the app.</summary>
    public async Task<JsonElement> ReadAsync(string name, JsonElement? document, string? section, JsonElement args, CancellationToken ct)
    {
        return (await CallAsync("read", new { name, document, section, args }, ct).ConfigureAwait(false)).GetProperty("data");
    }

    /// <summary>An edit of the sections themselves (<c>ARRANGES</c>): the whole film as it leaves it, and the sections whose scenes changed.</summary>
    public async Task<(JsonElement Document, IReadOnlyList<string> Fit)?> ArrangeAsync(JsonElement document, string rule, JsonElement args, CancellationToken ct)
    {
        var reply = await CallAsync("arrange", new { document, rule, args }, ct).ConfigureAwait(false);
        return reply.GetProperty("changed").GetBoolean() ? (reply.GetProperty("document"), reply.GetProperty("fit").EnumerateArray().Select(id => id.GetString()!).ToList()) : null;
    }

    /// <summary>Whether a film says something new after an edit of several steps.</summary>
    public async Task<bool> ChangedAsync(JsonElement before, JsonElement after, CancellationToken ct)
    {
        return (await CallAsync("compare", new { before, after }, ct).ConfigureAwait(false)).GetProperty("changed").GetBoolean();
    }

    /// <summary>The whole film with a section as the engine fitted it, and whether it says anything the film did not say.</summary>
    public async Task<(JsonElement Document, bool Changed)> PutBackAsync(JsonElement document, string section, JsonElement view, CancellationToken ct)
    {
        var reply = await CallAsync("putBack", new { document, section, view }, ct).ConfigureAwait(false);
        return (reply.GetProperty("document"), reply.GetProperty("changed").GetBoolean());
    }

    public async Task<JsonElement> PackHistoryAsync(IReadOnlyList<JsonElement> past, JsonElement present, IReadOnlyList<JsonElement> future, CancellationToken ct)
    {
        return (await CallAsync("packHistory", new { past, present, future }, ct).ConfigureAwait(false)).GetProperty("history");
    }

    public async Task<(IReadOnlyList<JsonElement> Past, IReadOnlyList<JsonElement> Future)> UnpackHistoryAsync(JsonElement present, JsonElement history, CancellationToken ct)
    {
        var reply = await CallAsync("unpackHistory", new { present, history }, ct).ConfigureAwait(false);
        return (reply.GetProperty("past").EnumerateArray().ToList(), reply.GetProperty("future").EnumerateArray().ToList());
    }

    /// <summary>Something the app decides that is not an edit (<c>app/src/agent/queries.ts</c>).</summary>
    /// <param name="progress">For the ones that take long: how far they are. The time limit counts from the last word.</param>
    /// <param name="repeat">Whether it can be asked again when the process dies half way: not when it does something.</param>
    public async Task<JsonElement> QueryAsync(string name, object args, CancellationToken ct, Action<JsonElement>? progress = null, bool repeat = true)
    {
        var effect = RuleQueries.Check(name);
        var result = await CallAsync("query", new { name, args }, ct, progress, repeat).ConfigureAwait(false);
        if (effect != AgentEffect.Reads)
        {
            // an extra that is downloaded or removed stays so, whatever happens to the action
            RunningAction.Did();
        }

        return result;
    }

    public void Dispose()
    {
        Stop();
        _turn.Dispose();
    }

    /// <summary>The bundle: <c>MUNINN_AGENT_RULES</c>, next to the installed app's own files, or where <c>npm run app:build</c> leaves it.</summary>
    public static string? FindBundle()
    {
        if (Environment.GetEnvironmentVariable(BundleEnv) is { Length: > 0 } given)
        {
            return File.Exists(given) ? given : null;
        }

        string root;
        try
        {
            root = RendererLocator.FindRepoRoot();
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        return new[] { Path.Combine(root, BundleName), Path.Combine(root, "app", "dist-electron", BundleName) }.FirstOrDefault(File.Exists);
    }

    private static ProcessStartInfo Command()
    {
        return CommandFor(FindBundle() ?? throw AgentException.Say("no-rules"));
    }

    internal static ProcessStartInfo CommandFor(string bundle)
    {
        string runtime;
        try
        {
            runtime = RendererLocator.Find().Executable;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            runtime = ToolLocator.Find("node") ?? throw AgentException.Say("no-rules");
        }

        var info = new ProcessStartInfo(runtime);
        info.ArgumentList.Add(bundle);
        info.Environment["ELECTRON_RUN_AS_NODE"] = "1";
        return info;
    }

    private async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken ct, Action<JsonElement>? progress = null, bool repeat = true)
    {
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (_process is not { HasExited: false })
                    {
                        Stop();
                        _process = Start();
                        _locale = null;
                    }

                    if (_locale != Loc.Current)
                    {
                        await ExchangeAsync("hello", new { locale = Loc.Current }, null, ct).ConfigureAwait(false);
                        _locale = Loc.Current;
                    }

                    return await ExchangeAsync(method, parameters, progress, ct).ConfigureAwait(false);
                }
                catch (IOException ex) when (attempt == 1 && repeat)
                {
                    ServerLog.Write("agent rules: the process is gone, starting it again", ex.Message);
                    Stop();
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or JsonException or System.ComponentModel.Win32Exception)
                {
                    ServerLog.Write("agent rules failed", ex.Message);
                    Stop();
                    throw AgentException.Say("rules-failed");
                }
            }
        }
        catch (Exception ex) when (ex is not AgentException)
        {
            // whatever was under way, its answer must not be read as that of the next request
            Stop();
            throw;
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<JsonElement> ExchangeAsync(string method, object parameters, Action<JsonElement>? progress, CancellationToken ct)
    {
        var process = _process!;
        var id = ++_lastId;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, method, @params = parameters }).AsMemory(), limit.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(limit.Token).ConfigureAwait(false);
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) ?? throw new IOException("The rules process closed its output.");
                using var reply = JsonDocument.Parse(line);
                var root = reply.RootElement;
                if (root.GetProperty("id").ValueKind != JsonValueKind.Number || root.GetProperty("id").GetInt32() != id)
                {
                    throw new JsonException("The rules process answered another request.");
                }

                if (root.TryGetProperty("progress", out var said))
                {
                    limit.CancelAfter(_timeout);
                    progress?.Invoke(said.Clone());
                    continue;
                }

                return root.TryGetProperty("error", out var error) ? throw Refused(error) : root.GetProperty("result").Clone();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"The rules process did not answer in {_timeout.TotalSeconds:0} s.");
        }
    }

    private static AgentException Refused(JsonElement error)
    {
        var code = error.GetProperty("code").GetString()!;
        if (error.TryGetProperty("detail", out var detail))
        {
            ServerLog.Write("agent rules failed", detail.GetString());
        }

        var args = error.TryGetProperty("params", out var p) ? p.EnumerateObject().Select(v => (v.Name, (object?)v.Value.ToString())).ToArray() : Array.Empty<(string, object?)>();
        return AgentException.Say(code, args);
    }

    private Process Start()
    {
        var info = _command();
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        info.StandardOutputEncoding = new UTF8Encoding(false);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        var process = Process.Start(info) ?? throw new IOException("The rules process did not start.");
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
            {
                Console.Error.WriteLine("agent rules: " + e.Data);
            }
        };
        process.BeginErrorReadLine();
        return process;
    }

    private void Stop()
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // it had already ended
        }

        process.Dispose();
    }
}
