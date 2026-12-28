using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>What the check of an imported shader lets through. A shader that never ends takes the graphics card of the person with it.</summary>
public sealed class ShaderCheckTests
{
    private const string End = "\nvec4 effect(vec2 uv) { return vec4(z()); }";

    /// <summary>An effect with a loop, whose three parts and body are given.</summary>
    private static string Loop(string parts, string body = "s += 0.1;", string before = "")
    {
        return $"{before}\nvec4 effect(vec2 uv) {{ float s = 0.0; for ({parts}) {{ {body} }} return vec4(s); }}";
    }

    [Theory]
    // what the check took for a comment was not one, or the other way round
    [InlineData("/* // */ float z(){ while(true){} return 1.0; }" + End)]
    [InlineData("// /*\nfloat z(){ while(true){} return 1.0; } // */" + End)]
    [InlineData("/* */ float z(){ whi\\\nle(true){} return 1.0; }" + End)]
    [InlineData("// a line that goes on \\\n nothing here\nfloat z(){ while(true){} return 1.0; }" + End)]
    [InlineData("#def\\\nine L while(true){}\nfloat z(){ L return 1.0; }" + End)]
    [InlineData("#/**/define L while(true){}\nfloat z(){ L return 1.0; }" + End)]
    [InlineData("float z(){ do s(); while(true); return 1.0; }" + End)]
    [InlineData("uniform float x; float z(){ while(true){} return 1.0; }" + End)]
    [InlineData("float z(){ return 1.0; } /* never closed" + End)]
    public void ALoopCannotBeHidden(string code)
    {
        Assert.NotEmpty(UserShaders.Check("effect", code));
    }

    [Theory]
    [InlineData("while (true) { s += 0.1; }")]
    [InlineData("do { s += 0.1; } while (s > 0.0);")]
    public void AWhileIsRefused(string body)
    {
        Assert.NotEmpty(UserShaders.Check("effect", Loop("int i = 0; i < 8; i++", body)));
    }

    [Theory]
    [InlineData("int i = 0; i < n; i++")]
    [InlineData("int i = 0; ; i++")]
    public void ALoopWithoutALimitIsRefused(string parts)
    {
        Assert.Equal(new[] { Loc.T("core.shader.loops") }, UserShaders.Check("effect", Loop(parts)));
    }

    [Theory]
    [InlineData("s += 0.1;", "")]
    [InlineData("s += 0.1; // a line that goes on \\\n while(true)", "")]
    [InlineData("s += N * 0.1;", "// Autoría: ñ, «#define» y while(true)\n/* for(;;) // */\nuniform float N; // = 8")]
    public void AnOrdinaryLoopIsAccepted(string body, string before)
    {
        Assert.Empty(UserShaders.Check("effect", Loop("int i = 0; i < 8; i++", body + "\n", before)));
    }

    /// <summary>The renderer draws the text that was checked: both take the comments away in the same way (<c>renderer/test/shaderText.test.ts</c> reads the same file).</summary>
    [Fact]
    public void TheCommentsAreTakenAwayAsTheRendererDoes()
    {
        using var cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository(), "tests", "fixtures", "shader-text.json")));
        Assert.All(cases.RootElement.EnumerateArray(), c => Assert.Equal(c.GetProperty("plain").GetString(), ShaderCode.Plain(c.GetProperty("code").GetString()!)));
    }

    private static string Repository()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Muninn.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new InvalidOperationException("Not in the repository.");
        }

        return folder;
    }
}
