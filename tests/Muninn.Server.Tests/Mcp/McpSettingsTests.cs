using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

public class McpSettingsTests
{
    [Fact]
    public void NothingIsAllowedUntilThePersonSaysSo()
    {
        var settings = McpSettings.Parse(new[] { "--mcp" }, "/cache");

        Assert.Empty(settings.Allowed);
        Assert.Null(settings.Output);
        Assert.False(settings.ConfirmInChat);
        Assert.All(Enum.GetValues<AgentSetting>(), s => Assert.False(settings.Allows(s)));
    }

    [UnixFact(Needs.Paths)]
    public void TheArgumentsAreRead()
    {
        var settings = McpSettings.Parse(new[] { "--mcp", "--allow", "/a", "--output", "/o", "--allow", "~/b", "--previews", "--place-names", "--online-maps", "--video-erase", "--power", "--confirm-in-chat", "--cache", "/c" }, "/cache");

        Assert.Equal(new[] { "/a", Path.Combine(Muninn.Core.Platforms.PlatformPaths.Home, "b") }, settings.Allowed);
        Assert.Equal("/o", settings.Output);
        Assert.Equal("/c", settings.CacheDir);
        Assert.True(settings.ConfirmInChat);
        Assert.Contains("[--confirm-in-chat]", McpSettings.Usage);
        Assert.All(Enum.GetValues<AgentSetting>(), s => Assert.True(settings.Allows(s)));
        Assert.All(Enum.GetValues<AgentSetting>(), s => Assert.Contains($"[{McpSettings.ArgumentFor(s)}]", McpSettings.Usage));
    }

    [Theory]
    [InlineData("--allow")]
    [InlineData("--allow", "--output")]
    [InlineData("--allow", "photos")]
    [InlineData("--alow", "/a")]
    [InlineData("--output", "/a", "--output", "/b")]
    public void WhatIsNotUnderstoodStopsTheServer(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => McpSettings.Parse(args, "/cache"));
    }
}
