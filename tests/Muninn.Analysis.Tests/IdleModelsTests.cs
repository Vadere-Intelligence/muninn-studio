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

    [Fact]
    public void TheDiffusionFillFreesTheOtherIdleModelsKeepsItselfAndRetriesOnceAfterRunningOutOfGraphicsMemory()
    {
        var other = new IdleModel<FakeModel>(() => new FakeModel());
        var diffusion = new IdleModel<FakeModel>(() => new FakeModel());
        using (other.Use())
        {
        }

        using (diffusion.Use())
        {
        }

        var calls = 0;
        var result = Muninn.Analysis.Erase.LamaEraser.FillWithRoom(diffusion, () =>
        {
            calls++;
            Assert.False(other.Loaded);
            if (calls == 1)
            {
                Assert.True(diffusion.Loaded);
                throw new InvalidOperationException("[ErrorCode:RuntimeException] BFCArena::AllocateRawInternal Failed to allocate memory for requested buffer");
            }

            return new Muninn.Analysis.Imaging.RgbImage(1, 1, new byte[3]);
        });

        Assert.Equal(2, calls);
        Assert.Equal(1, result.Width);
    }

    [Fact]
    public void TheDiffusionFillDoesNotRetryOtherFailures()
    {
        var diffusion = new IdleModel<FakeModel>(() => new FakeModel());
        var calls = 0;
        Assert.Throws<ArgumentException>(() => Muninn.Analysis.Erase.LamaEraser.FillWithRoom(diffusion, () =>
        {
            calls++;
            throw new ArgumentException("bad picture");
        }));
        Assert.Equal(1, calls);
    }
}
