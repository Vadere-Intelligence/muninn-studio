using Muninn.Core.Localization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <summary>JSON options of the wire: the project JSON conventions (camelCase, kebab-case enums), compact.</summary>
public static class RpcJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(ProjectJson.Options) { WriteIndented = false };
        return options;
    }
}

/// <summary>A JSON-RPC error with its code (-32601 unknown method, -32602 invalid params, -32000 application error).</summary>
public sealed class RpcException : Exception
{
    public RpcException(int code, string message, object? data = null)
        : base(message)
    {
        Code = code;
        Data = data;
    }

    public int Code { get; }

    public new object? Data { get; }

    /// <summary>True when the message was written for people in the language in use (from the catalogue): the UI shows it as it is.</summary>
    public bool Localized { get; init; }

    /// <summary>An error whose message is the catalogue text <paramref name="key"/> in the current language.</summary>
    public static RpcException Say(int code, string key, params (string Name, object? Value)[] args)
    {
        return new RpcException(code, Muninn.Core.Localization.Loc.T(key, args)) { Localized = true };
    }

    /// <summary>Like <see cref="Say"/>, with data attached to the error.</summary>
    public static RpcException SayWith(int code, string key, object? data, params (string Name, object? Value)[] args)
    {
        return new RpcException(code, Muninn.Core.Localization.Loc.T(key, args), data) { Localized = true };
    }
}

/// <summary>What a handler gets: its params, a way to send notifications and the cancellation token of the request.</summary>
public sealed class RpcContext
{
    private readonly Action<string, object> _notify;

    public RpcContext(JsonElement parameters, object? id, Action<string, object> notify, CancellationToken cancellation)
    {
        Params = parameters;
        Id = id;
        _notify = notify;
        Cancellation = cancellation;
    }

    public JsonElement Params { get; }

    public object? Id { get; }

    public CancellationToken Cancellation { get; }

    /// <summary>Sends a notification (no reply expected) to the client.</summary>
    public void Notify(string method, object payload)
    {
        _notify(method, payload);
    }

    public T Get<T>()
    {
        if (Params.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            throw new RpcException(-32602, "Missing params.");
        }

        T value;
        try
        {
            value = Params.Deserialize<T>(RpcJson.Options) ?? throw new RpcException(-32602, "Empty params.");
        }
        catch (JsonException ex)
        {
            throw new RpcException(-32602, "Invalid params: " + ex.Message);
        }

        if (RequiredParams.FirstMissing(value) is { } missing)
        {
            // an answer the client can act on, not a NullReferenceException deep in the handler with a stack trace in the log
            throw new RpcException(-32602, $"Invalid params: '{JsonNamingPolicy.CamelCase.ConvertName(missing)}' is required.");
        }

        return value;
    }
}

/// <summary>
/// The members of a params record that a client must send: constructor parameters with no default whose type cannot be null (a positional
/// record leaves an absent list or string null, whatever its declared type says).
/// </summary>
internal static class RequiredParams
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (string Name, System.Reflection.PropertyInfo Property)[]> Cache = new();

    /// <summary>The name of the first required member that is null, or null when every one is there.</summary>
    public static string? FirstMissing(object value)
    {
        foreach (var (name, property) in Cache.GetOrAdd(value.GetType(), Find))
        {
            if (property.GetValue(value) is null)
            {
                return name;
            }
        }

        return null;
    }

    private static (string Name, System.Reflection.PropertyInfo Property)[] Find(Type type)
    {
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        if (constructor is null || type.IsValueType)
        {
            return Array.Empty<(string, System.Reflection.PropertyInfo)>();
        }

        var nullability = new System.Reflection.NullabilityInfoContext();
        var list = new List<(string, System.Reflection.PropertyInfo)>();
        foreach (var parameter in constructor.GetParameters())
        {
            if (parameter.HasDefaultValue || parameter.ParameterType.IsValueType || parameter.Name is null)
            {
                continue;
            }

            var property = type.GetProperty(parameter.Name);
            if (property is not null && nullability.Create(parameter).WriteState == System.Reflection.NullabilityState.NotNull)
            {
                list.Add((parameter.Name, property));
            }
        }

        return list.ToArray();
    }
}

public delegate Task<object?> RpcHandler(RpcContext context);

/// <summary>
/// JSON-RPC 2.0 over newline-delimited JSON. Requests run concurrently; <c>$/cancel</c> {id} cancels one in flight. Everything written
/// goes through <c>write</c> (one line per message), serialised by a lock.
/// </summary>
public sealed class RpcDispatcher
{
    private readonly Dictionary<string, RpcHandler> _handlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _inFlight = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private readonly Action<string> _write;

    public RpcDispatcher(Action<string> write)
    {
        _write = write;
    }

    public void Register(string method, RpcHandler handler)
    {
        _handlers[method] = handler;
    }

    public IReadOnlyCollection<string> Methods => _handlers.Keys;

    public void Notify(string method, object payload)
    {
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = JsonSerializer.SerializeToNode(payload, RpcJson.Options) });
    }

    /// <summary>Handles one line. The reply (if the message is a request) is written when the handler finishes.</summary>
    public async Task HandleLineAsync(string line)
    {
        try
        {
            await HandleCoreAsync(line).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Whatever is wrong with a message, it never escapes on a pool thread and the caller always gets an answer.
            ServerLog.Write("Invalid request", ex.Message, ex);
            try
            {
                SendError(TryReadId(line), -32600, "Invalid request.");
            }
            catch (Exception)
            {
                // the output is gone: nothing else to do
            }
        }
    }

    private static JsonNode? TryReadId(string line)
    {
        try
        {
            return (JsonNode.Parse(line) as JsonObject)?["id"]?.DeepClone();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task HandleCoreAsync(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        JsonObject message;
        try
        {
            message = JsonNode.Parse(line) as JsonObject ?? throw new JsonException("The message is not a JSON object.");
        }
        catch (JsonException ex)
        {
            SendError(null, -32700, "Parse error: " + ex.Message);
            return;
        }

        var idNode = message["id"];
        var hasId = message.ContainsKey("id") && idNode is not null;
        string? method = null;
        if (message["method"] is JsonValue methodNode && !methodNode.TryGetValue(out method))
        {
            method = null;
        }

        if (method is null)
        {
            if (hasId)
            {
                SendError(idNode, -32600, "Invalid request: no method.");
            }

            return;
        }

        var parameters = message["params"] is { } p ? JsonSerializer.SerializeToElement(p) : default;

        if (method == "$/cancel")
        {
            // the same form as the in-flight key (the id's JSON text: 7 or "abc"), so text ids match too
            var target = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("id", out var t) ? t.GetRawText() : null;
            lock (_lock)
            {
                if (target is not null && _inFlight.TryGetValue(target, out var cts))
                {
                    cts.Cancel();
                }
            }

            return;
        }

        if (!_handlers.TryGetValue(method, out var handler))
        {
            if (hasId)
            {
                SendError(idNode, -32601, $"Method not found: {method}");
            }

            return;
        }

        using var cancellation = new CancellationTokenSource();
        var key = hasId ? idNode!.ToJsonString() : null;
        if (key is not null)
        {
            var duplicate = false;
            lock (_lock)
            {
                duplicate = !_inFlight.TryAdd(key, cancellation);
            }

            if (duplicate)
            {
                SendError(idNode, -32600, "Invalid request: a request with this id is still running.");
                return;
            }
        }

        try
        {
            var context = new RpcContext(parameters, hasId ? idNode!.ToJsonString() : null, Notify, cancellation.Token);
            var result = await handler(context).ConfigureAwait(false);
            if (hasId)
            {
                Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = idNode!.DeepClone(), ["result"] = JsonSerializer.SerializeToNode(result, RpcJson.Options) });
            }
        }
        catch (OperationCanceledException)
        {
            if (hasId)
            {
                SendError(idNode, -32800, ErrorCatalog.Message(ErrorCatalog.Cancelled), new ErrorData(ErrorCatalog.Cancelled, null, null, null));
            }
        }
        catch (Exception ex)
        {
            // Every failure leaves with a catalogue code and a sentence for people; the technical text goes to the log and to data.detail.
            var error = ErrorCatalog.Translate(ex);
            var data = error.Data as ErrorData;
            if (ex is not RpcException || data?.Detail is not null || error.Code != -32602)
            {
                ServerLog.Write($"{method} failed [{data?.Code}] {error.Message}", data?.Detail, ex is RpcException ? null : ex);
            }

            if (hasId)
            {
                SendError(idNode, error.Code, error.Message, data is null ? error.Data : data with { LogFile = ServerLog.Path });
            }
        }
        finally
        {
            if (key is not null)
            {
                lock (_lock)
                {
                    _inFlight.Remove(key);
                }
            }
        }
    }

    /// <summary>Cancels every request in flight (the client has gone: nothing should keep working for nobody).</summary>
    public int CancelAll()
    {
        lock (_lock)
        {
            foreach (var cts in _inFlight.Values)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            return _inFlight.Count;
        }
    }

    private void SendError(JsonNode? id, int code, string message, object? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
        {
            error["data"] = JsonSerializer.SerializeToNode(data, RpcJson.Options);
        }

        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error });
    }

    private void Send(JsonObject message)
    {
        var text = message.ToJsonString(RpcJson.Options);
        lock (_lock)
        {
            _write(text);
        }
    }
}
