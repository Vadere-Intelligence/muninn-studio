using Muninn.Analysis.Runtime;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Interactive models leave memory after a while without use, never while one is running.</summary>
public class IdleModelsTests
{
    private sealed class FakeModel : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    [Fact]
    public void AModelIsFreedOnlyWhenIdleAndNeverWhileInUse()
    {
        var made = new List<FakeModel>();
        var holder = new IdleModel<FakeModel>(() =>
        {
            var m = new FakeModel();
            made.Add(m);
            return m;
        });
        Assert.False(holder.Loaded);

        using (var lease = holder.Use())
        {
            Assert.True(holder.Loaded);
            Assert.False(holder.ReleaseIfIdle(TimeSpan.Zero));
            Assert.False(lease.Value.Disposed);
        }

        Assert.False(holder.ReleaseIfIdle(TimeSpan.FromHours(1)));
        Assert.True(holder.ReleaseIfIdle(TimeSpan.Zero));
        Assert.True(made[0].Disposed);
        Assert.False(holder.Loaded);

        // the next use loads it again
        using (holder.Use())
        {
            Assert.Equal(2, made.Count);
        }

        Assert.True(IdleModels.ReleaseIdle(TimeSpan.Zero) >= 1);
        Assert.True(made[1].Disposed);
    }
}
