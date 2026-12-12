using System.Text.Json.Nodes;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>A photo job token that is unknown or was replaced is not reported as done (BE-14).</summary>
public sealed class PreviewPhotoJobTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly AppMethods _methods;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-photojob-tests-" + Guid.NewGuid().ToString("N"));

    public PreviewPhotoJobTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        _methods = new AppMethods(Path.Combine(_dir, "cache"));
        _methods.Register(_rpc);
    }

    public void Dispose()
    {
        _methods.ReleaseLocks();
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task An_unknown_photo_job_token_answers_replaced_not_done()
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "preview.photos", ["params"] = new JsonObject { ["token"] = "no-such-job" } };
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(request.ToJsonString());
        JsonObject reply;
        lock (_lines)
        {
            reply = JsonNode.Parse(_lines.Last())!.AsObject();
        }

        Assert.NotNull(reply["error"]);
        Assert.Equal(Muninn.Core.Localization.Loc.T("server.preview.jobReplaced"), reply["error"]!["message"]!.GetValue<string>());
    }
}
