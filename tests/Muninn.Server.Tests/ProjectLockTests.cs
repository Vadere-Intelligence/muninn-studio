using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>A lock left by a crashed Muninn is not kept alive by an unrelated process that later got the same number.</summary>
public class ProjectLockTests
{
    [Fact]
    public void AProcessThatStartedAfterTheLockCannotOwnIt()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.True(AppMethods.StartedAfter(self, self.StartTime.AddHours(-1)));
        Assert.False(AppMethods.StartedAfter(self, DateTimeOffset.Now));
    }

    [Fact]
    public async Task AProjectThatFailsToOpenKeepsTheLockOfTheOneShown()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var first = new AppMethods(Path.Combine(dir, "cache1"));
        var second = new AppMethods(Path.Combine(dir, "cache2"));
        try
        {
            var shown = Path.Combine(dir, "shown.json");
            var broken = Path.Combine(dir, "nofilm.json");
            new Project { Name = "a", Films = new List<Film> { new() { Id = "f1", Name = "a", Chapters = new List<Chapter> { new("Uno", 0) } } } }.Save(shown);
            new Project { Name = "b", Films = new List<Film>() }.Save(broken);
            var windowOne = Window(first);
            var windowTwo = Window(second);

            Assert.Null((await windowOne.Call("project.open", shown))["error"]);
            Assert.NotNull((await windowOne.Call("project.open", broken))["error"]);

            // window one still shows the first project: a second window must not get it
            var other = await windowTwo.Call("project.open", shown);
            Assert.Equal("project-locked", other["error"]?["data"]?["code"]?.GetValue<string>());
        }
        finally
        {
            first.ReleaseLocks();
            second.ReleaseLocks();
            TestFiles.DeleteDirectory(dir);
        }
    }

    private static (RpcDispatcher Rpc, List<string> Lines) Make(AppMethods methods)
    {
        var lines = new List<string>();
        var rpc = new RpcDispatcher(line =>
        {
            lock (lines)
            {
                lines.Add(line);
            }
        });
        methods.Register(rpc);
        return (rpc, lines);
    }

    private static Opener Window(AppMethods methods)
    {
        var (rpc, lines) = Make(methods);
        return new Opener(rpc, lines);
    }

    private sealed record Opener(RpcDispatcher Rpc, List<string> Lines)
    {
        public async Task<JsonObject> Call(string method, string path)
        {
            await Rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = new JsonObject { ["path"] = path } }.ToJsonString());
            lock (Lines)
            {
                return JsonNode.Parse(Lines[^1])!.AsObject();
            }
        }
    }
}
