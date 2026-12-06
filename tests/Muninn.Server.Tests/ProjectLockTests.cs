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
}
