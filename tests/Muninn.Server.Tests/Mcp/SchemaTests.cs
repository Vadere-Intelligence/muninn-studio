using System.Text.Json;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>What the agent reads of an argument is all that it knows of it.</summary>
public class SchemaTests
{
    [Fact]
    public void WhatAnArgumentIsWithoutBeingGivenIsInItsSchema()
    {
        var create = Properties("film_create");
        Assert.True(create.GetProperty("intro").GetProperty("default").GetBoolean());
        Assert.Equal("1080p", create.GetProperty("resolution").GetProperty("default").GetString());
        Assert.Equal("auto", create.GetProperty("use_ai").GetProperty("default").GetString());
        Assert.Equal(AgentRegistry.Default().Find("film_create").WaitSeconds, create.GetProperty("wait_seconds").GetProperty("default").GetInt32());
        // what has to be given has no default, nor what is worked out when it is not
        Assert.False(create.GetProperty("title").TryGetProperty("default", out _));
        Assert.False(create.GetProperty("photo_seconds").TryGetProperty("default", out _));
    }

    /// <summary>Y was told as "0 = top edge", as in a point of a photo: a curve that had to darken made it lighter.</summary>
    [Fact]
    public void ACurveSaysWhichWayIsLighter()
    {
        var curve = AgentJson.Whole(AgentRegistry.Default().Find("look.set").Schema, Properties("look.set").GetProperty("curve"));

        Assert.Contains("lighter", curve.GetRawText());
        Assert.DoesNotContain("edge", curve.GetRawText());
    }

    private static JsonElement Properties(string action)
    {
        return AgentRegistry.Default().Find(action).Schema.GetProperty("properties");
    }
}
