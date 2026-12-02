using System.Text.Json.Nodes;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Malformed and duplicate requests get an answer instead of crashing the server (BE-24).</summary>
public sealed class RpcMalformedRequestTests
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;

    public RpcMalformedRequestTests()
    {
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        _rpc.Register("test.wait", async ctx =>
        {
            await Task.Delay(Timeout.Infinite, ctx.Cancellation);
            return null;
        });
    }

    private List<JsonObject> Sent()
    {
        lock (_lines)
        {
            return _lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        }
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":777,"method":5}""")]
    [InlineData("""{"jsonrpc":"2.0","id":777,"method":{"a":1}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":777,"method":["x"]}""")]
    [InlineData("""{"jsonrpc":"2.0","id":777,"method":true}""")]
    public async Task A_method_that_is_not_a_string_is_an_invalid_request(string line)
    {
        await _rpc.HandleLineAsync(line);
        var reply = Assert.Single(Sent());
        Assert.Equal(777, reply["id"]!.GetValue<int>());
        Assert.Equal(-32600, reply["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_duplicate_id_in_flight_is_rejected_and_the_first_request_keeps_running()
    {
        var first = _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":5,"method":"test.wait"}""");
        await Task.Delay(100);
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":5,"method":"test.wait"}""");
        var reply = Assert.Single(Sent());
        Assert.Equal(-32600, reply["error"]!["code"]!.GetValue<int>());
        Assert.False(first.IsCompleted);

        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","method":"$/cancel","params":{"id":5}}""");
        await first;
        Assert.Equal(2, Sent().Count);
        Assert.Equal(-32800, Sent()[1]["error"]!["code"]!.GetValue<int>());
    }
}
