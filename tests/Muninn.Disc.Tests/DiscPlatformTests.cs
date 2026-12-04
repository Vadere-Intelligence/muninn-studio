using Muninn.Core.Platforms;
using Muninn.Disc.Burning;
using Xunit;

namespace Muninn.Disc.Tests;

public class DiscPlatformTests
{
    [Fact]
    public void EveryOsHasADiscBurnerAndLinuxAndMacAreReady()
    {
        Assert.True(DiscPlatform.Create(OsKind.Linux).Available);
        Assert.True(DiscPlatform.Create(OsKind.MacOS).Available);
        foreach (var os in new[] { OsKind.Windows })
        {
            var burner = DiscPlatform.Create(os);
            Assert.False(burner.Available);
            Assert.Empty(burner.Drives.List());
            Assert.Throws<DiscBurningUnavailableException>(() => burner.CreateRunner());
        }
    }
}
