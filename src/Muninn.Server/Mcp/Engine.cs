using System.Collections.Concurrent;
using System.Text.Json;

namespace Muninn.Server.Mcp;

/// <summary>
/// The engine of the app (<see cref="AppMethods"/>), called in this process by the same methods and with the same parameters the app uses, so the agent goes
/// through the same checks. What the app leaves to the person is checked here: a method that does more than the action declares is not called
/// (<see cref="EngineMethods"/>).
/// </summary>
public sealed class Engine : IDisposable
{
    private readonly RpcDispatcher _rpc;
    private readonly AppMethods _methods;
    private readonly PathGate _gate;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly ConcurrentDictionary<long, Action<string, JsonElement>> _listening = new();
    private long _lastId;

    public Engine(string cacheDir, PathGate gate)
    {
        CacheDir = cacheDir;
        _gate = gate;
        _rpc = new RpcDispatcher(Receive);
        _methods = new AppMethods(cacheDir, null);
        _methods.Register(_rpc);
    }

    public string CacheDir { get; }

    /// <summary>Calls a method; <paramref name="notified"/> gets its notifications (<c>progress</c>, <c>log</c>).</summary>
    public async Task<JsonElement> CallAsync(string method, object parameters, Action<string, JsonElement>? notified, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var given = JsonSerializer.SerializeToElement(parameters, RpcJson.Options);
        var needs = EngineMethods.Check(method, given, _gate);
        var id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        if (notified is not null)
        {
            _listening[id] = notified;
        }

        try
        {
            using var cancelling = ct.Register(() => _ = _rpc.HandleLineAsync(JsonSerializer.Serialize(new { method = "$/cancel", @params = new { id } })));
            var line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = given }, RpcJson.Options);
            await Task.Run(() => _rpc.HandleLineAsync(line), CancellationToken.None).ConfigureAwait(false);
            var result = await answer.Task.ConfigureAwait(false);
            EngineMethods.Done(needs, _gate);
            return result;
        }
        catch (AgentException ex) when (ex.Code == ErrorCatalog.Cancelled && ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ex.Message, ex, ct);
        }
        finally
        {
            _waiting.TryRemove(id, out _);
            _listening.TryRemove(id, out _);
        }
    }

    public void Dispose()
    {
        _rpc.CancelAll();
        _methods.ReleaseLocks();
    }

    private void Receive(string line)
    {
        using var document = JsonDocument.Parse(line);
        var message = document.RootElement;
        if (message.TryGetProperty("method", out var method))
        {
            // notifications carry the id of their request as text
            var parameters = message.GetProperty("params");
            if (parameters.TryGetProperty("requestId", out var request) && long.TryParse(request.ToString(), out var of) && _listening.TryGetValue(of, out var listener))
            {
                listener(method.GetString()!, parameters.Clone());
            }

            return;
        }

        if (!message.TryGetProperty("id", out var id) || !id.TryGetInt64(out var number) || !_waiting.TryGetValue(number, out var answer))
        {
            return;
        }

        if (message.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("code", out var c) ? c.GetString() : null;
            answer.TrySetException(new AgentException(code ?? "engine", error.GetProperty("message").GetString() ?? string.Empty));
        }
        else
        {
            answer.TrySetResult(message.TryGetProperty("result", out var result) ? result.Clone() : default);
        }
    }
}
