using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The tests leave nothing behind.</summary>
public sealed class AgentFixtureTests
{
    [Fact]
    public void WhatARunThatWasStoppedLeftIsRemovedByTheNextOne()
    {
        var temp = Directory.CreateTempSubdirectory("muninn-fixture-").FullName;
        try
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(temp, name, "in")).Parent!.FullName;
            var dead = new[] { Folder("muninn-agent-2147483646-abc"), Folder("muninn-rules-2147483646-abc") };
            var others = new[] { Folder($"muninn-agent-{Environment.ProcessId}-abc"), Folder("muninn-agent-abcdef"), Folder("muninn-tiles-2147483646-abc") };

            TestRun.ClearDeadOnes(temp);

            Assert.All(dead, d => Assert.False(Directory.Exists(d)));
            Assert.All(others, d => Assert.True(Directory.Exists(d)));
        }
        finally
        {
            TestFiles.DeleteDirectory(temp);
        }
    }

    [Fact]
    public void AJobThatIsStillRunningIsStoppedBeforeItsFolderIsDeleted()
    {
        var world = new AgentWorld();
        var job = world.Services.Jobs.Start("test.none", System.Text.Json.JsonSerializer.SerializeToElement(new { }), string.Empty, Array.Empty<OpenFilm>());
        var pid = job.Process!.Value.Pid;

        world.Dispose();

        Assert.False(TestRun.IsRunning(pid));
        Assert.False(Directory.Exists(world.Root));
    }
}
