using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>
/// <c>tests/fixtures/look-roundtrip.json</c>: looks as the app's builders make them (<c>app</c>, checked by <c>app/test/retouchHistory.test.ts</c>) and the same
/// looks as the server sends them back (<c>server</c>, checked here). The app's retouch history must see both as the same look (R1-5); when the server's
/// shape changes (a new field with a default value), this test fails and the fixture is written again with <c>MUNINN_UPDATE_FIXTURES=1</c>, so the app's
/// test sees the new shape too (R2-8).
/// </summary>
public sealed class LookRoundTripTests
{
    private static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "fixtures")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "fixtures", "look-roundtrip.json");
    }

    [Fact]
    public void TheServerHalfOfTheFixtureIsWhatTheServerSendsBack()
    {
        var path = FixturePath();
        var fixture = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var app = fixture["app"]!.AsObject();
        var server = new JsonObject();
        foreach (var (name, look) in app)
        {
            var parsed = look.Deserialize<Look>(ProjectJson.Options) ?? throw new InvalidDataException(name);
            server[name] = JsonSerializer.SerializeToNode(parsed, ProjectJson.Options);
        }

        if (Environment.GetEnvironmentVariable("MUNINN_UPDATE_FIXTURES") == "1")
        {
            fixture["server"] = server;
            File.WriteAllText(path, fixture.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            return;
        }

        Assert.True(JsonNode.DeepEquals(server, fixture["server"]), "The server sends looks back in another shape: run this test with MUNINN_UPDATE_FIXTURES=1 and then the app's tests.\n" + server.ToJsonString());
    }
}
