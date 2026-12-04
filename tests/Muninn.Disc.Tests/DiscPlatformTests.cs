using Muninn.Core.Platforms;
using Muninn.Disc.Burning;
using Xunit;

namespace Muninn.Disc.Tests;

public class DiscPlatformTests
{
    [Fact]
    public void EveryOsHasADiscBurnerAndOnlyLinuxIsReady()
    {
        Assert.True(DiscPlatform.Create(OsKind.Linux).Available);
        foreach (var os in new[] { OsKind.Windows, OsKind.MacOS })
        {
            var burner = DiscPlatform.Create(os);
            Assert.False(burner.Available);
            Assert.Empty(burner.Drives.List());
            Assert.Throws<DiscBurningUnavailableException>(() => burner.CreateRunner());
        }
    }
}
