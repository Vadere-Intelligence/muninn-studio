using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>What the check of an imported shader lets through. A shader that never ends takes the graphics card of the person with it.</summary>
public sealed class ShaderCheckTests
{
    private const string End = "\nvec4 effect(vec2 uv) { return vec4(z()); }";

    /// <summary>As an agent brings it.</summary>
    private static List<string> Effect(string code)
    {
        return UserShaders.Check("effect", code, strict: true);
    }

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
    [InlineData("#line 1\nfloat z(){ return 1.0; }" + End)]
    [InlineData("float z(){ do s(); while(true); return 1.0; }" + End)]
    [InlineData("uniform float x; float z(){ while(true){} return 1.0; }" + End)]
    [InlineData("float z(){ return 1.0; } /* never closed" + End)]
    public void ALoopCannotBeHidden(string code)
    {
        Assert.NotEmpty(Effect(code));
        // nor from the check of what a person brings: only a directive that defines nothing is let through there
        Assert.Equal(code.StartsWith("#line", StringComparison.Ordinal), UserShaders.Check("effect", code).Count == 0);
    }

    [Theory]
    [InlineData("int i = 0; i < 5000; i++")]
    [InlineData("int i = 0; i < 1025; i += STEP")]
    [InlineData("int i = first; i < 8; i++", "s += 0.1;", "int first = 2;")]
    [InlineData("float a = s; a < 6; a += uv.y + 0.1")]
    [InlineData("int i = 0; i < 1000; i++", "for (int j = 0; j < 1000; j++) s += 0.1;")]
    [InlineData("int i = 0; i < 8; i++", "if (s > 1.0) i = 8;")]
    [InlineData("int i = 0; i < N; i++", "s += 0.1;", "uniform int N; // = 8")]
    [InlineData("int i = 0; i < N; i++", "s += 0.1;", "// Autoría: ñ\nuniform int N; // = 8", "transition")]
    public void WhatAPersonWritesInTheAppHasTheRulesItHasAlwaysHad(string parts, string body = "s += 0.1;", string before = "", string kind = "effect")
    {
        var code = Loop(parts, body, before).Replace("vec4 effect(", $"vec4 {kind}(", StringComparison.Ordinal);
        Assert.Empty(UserShaders.Check(kind, code));
    }

    [Theory]
    [InlineData("int i = 0; i < n; i++")]
    [InlineData("int i = 0; ; i++")]
    public void ALoopWithoutAnyLimitIsRefusedInTheAppToo(string parts)
    {
        Assert.Equal(new[] { Loc.T("core.shader.loops") }, UserShaders.Check("effect", Loop(parts)));
    }

    [Theory]
    [InlineData("int i = 0; i < 2000000000; i++")]
    [InlineData("int i = 0; i < 1025; i++")]
    [InlineData("int i = 0; i < 10; i--")]
    [InlineData("int i = 10; i > 0; i++")]
    [InlineData("int i = 0; i != 5; i += 2")]
    [InlineData("uint i = 5u; i >= 0u; i--")]
    [InlineData("float i = 0.0; i < 1.0; i += 0.00001")]
    [InlineData("float i = 100000000.0; i < 100000010.0; i++")]
    [InlineData("float i = 0.0; i < 1.0 / 0.0; i++")]
    [InlineData("int i = 1; i < 10; i *= 1")]
    [InlineData("int i = 0; i < 0x7fffffff; i++")]
    public void ALoopThatIsTooLongIsRefused(string parts)
    {
        Assert.Contains(Loc.T("core.shader.loopTooLong", ("max", 1024)), Effect(Loop(parts)));
    }

    [Theory]
    [InlineData("int i = 0; i < 8; ", "s += 0.1;")]
    [InlineData("int i = 0; i < 8; i++", "i = 0;")]
    [InlineData("int i = 0; i < 8; i++", "(i)--;")]
    [InlineData("int i = 0; i < 8; i++", "back(i);", "void back(inout int n) { n = 0; }")]
    [InlineData("int i = 0; i < 8; i++", "back((i));", "void back(out int n) { n = 0; }")]
    [InlineData("float i = 0.0; i < 8.0; i++", "s += modf(s, i);")]
    [InlineData("int i = 0; i < 8 || true; i++")]
    [InlineData("int i = 0; i < 8 ? true : true; i++")]
    [InlineData("int i = 0; i < 8 && s < 1.0 || true; i++")]
    [InlineData("int i = 0; i-- < 8; i++")]
    [InlineData("int i = 0; true; i++")]
    [InlineData("int i = 0; i < 8, true; i++")]
    [InlineData("int i = 0; i < 8; i++, i--")]
    [InlineData("int i = 0; i < 8; i++, i--, i--")]
    [InlineData("int i = 0; i < 8; s++")]
    [InlineData("int i = 0; i < N; i++")]
    [InlineData("int i = int(uv.x); i < 8; i++")]
    [InlineData("int i = 0; i < N; i++", "s++;", "const int N = 4; void other() { int N = 2000000000; }")]
    [InlineData("i = 0; i < 8; i++", "back();", "int i; void back() { i = 0; }")]
    // two names that the renderer makes one
    [InlineData("int time = 0; time < 8; time++", "uTime = 0;")]
    public void ALoopWithoutALimitOfItsOwnIsRefused(string parts, string body = "s += 0.1;", string before = "")
    {
        Assert.Contains(Loc.T("core.shader.loopWithoutLimit"), Effect(Loop(parts, body, before)));
    }

    [Fact]
    public void LoopsAndCallsThatMultiplyEachOtherAreRefused()
    {
        var nested = Loop("int i = 0; i < 1000; i++", "for (int j = 0; j < 1000; j++) s += 0.1;");
        var called = Loop("int i = 0; i < 1000; i++", "s += far();", "float far() { float s = 0.0; for (int j = 0; j < 1000; j++) s += 0.1; return s; }");
        var doubled = "float f0() { return 1.0; }\n" + string.Concat(Enumerable.Range(1, 30).Select(i => $"float f{i}() {{ return f{i - 1}() + f{i - 1}(); }}\n")) + "vec4 effect(vec2 uv) { return vec4(f30()); }";
        var itself = "float b(); float a() { return b(); } float b() { return a(); }\nvec4 effect(vec2 uv) { return vec4(a()); }";
        Assert.All(new[] { nested, called, doubled, itself }, code => Assert.Contains(Loc.T("core.shader.tooMuchWork"), Effect(code)));
    }

    [Theory]
    [InlineData("int i = 0; i < 8; i++")]
    [InlineData("int i = 0; i < 8; ++i", "if (s > 0.5) break; else continue;")]
    [InlineData("int i = -8; i <= 8; i += 2")]
    [InlineData("int i = 8; i > 0; i--")]
    [InlineData("int i = 0; 8 > i; i = i + 1")]
    [InlineData("highp int i = 0; (i < 0x10) && s < 1.0; i++")]
    [InlineData("float i = 0.; i < 2. * PI; i+=deg", "s += i;", "const float PI = 3.14159, deg = PI / 16.0;")]
    [InlineData("int i = 0, j = 3; i < STEPS; i++, j--", "s += float(i * j);", "#STEPS")]
    [InlineData("int i = 1; i < 1024; i *= 2")]
    [InlineData("int i = 0; i < passes; i++", "s += 0.1;", "uniform int passes; // = 6\nuniform float x; // = 0.5")]
    [InlineData("int i = 0; i < 3; i++", "for (int j = 0; j < 3; j++) if (i == j) { s += rand(float(i)); }", "float rand(float n) { return fract(n); } float rand(vec2 n) { return rand(n.x); }")]
    [InlineData("int i = 0; i < 3; i++", "switch (i) { case 0: s = 1.0; break; default: s = 2.0; }")]
    public void AnOrdinaryLoopIsAccepted(string parts, string body = "s += 0.1;", string before = "")
    {
        Assert.Empty(Effect(Loop(parts, body, before.Replace("#STEPS", "const int STEPS = 5 * 2;"))));
    }

    [Fact]
    public void WhatIsInACommentDoesNotCount()
    {
        Assert.Empty(Effect("// Autoría: ñ, «#define» y while(true)\n/* for(;;) // */\nvec4 effect(vec2 uv) { return getColor(uv); }"));
    }

    [Fact]
    public void AVariableOutsideTheLoopCanCount()
    {
        Assert.Empty(Effect("vec4 effect(vec2 uv) { int i; float s = 0.0; for (i = 0; i < 4; i++) { s += 0.1; } return vec4(s); }"));
    }

    [Fact]
    public void AParameterOfATransitionIsNoLimit()
    {
        // a film gives it the value it wants
        const string code = "uniform int N; // = 8\nvec4 transition(vec2 uv) { vec4 c = vec4(0.0); for (int i = 0; i < N; i++) { c += getToColor(uv); } return c; }";
        Assert.Contains(Loc.T("core.shader.loopWithoutLimit"), UserShaders.Check("transition", code, strict: true));
    }

    /// <summary>The transitions that Muninn brings are what people write: those that could be imported before the loops were followed still can.</summary>
    [Fact]
    public void TheTransitionsOfMuninnWithoutDirectivesNorPicturesAreAccepted()
    {
        var source = File.ReadAllText(Path.Combine(Repository(), "renderer", "src", "transitions.generated.ts"));
        var code = Regex.Matches(source, @"""glsl"": (""(?:[^""\\]|\\.)*"")").Select(m => JsonSerializer.Deserialize<string>(m.Groups[1].Value)!).ToList();
        Assert.True(code.Count > 150);
        var refused = code.Select(c => (Code: c, Problems: UserShaders.Check("transition", c, strict: true))).Where(c => c.Problems.Count > 0).ToList();
        var others = refused.Where(c => !c.Problems.Any(p => p.Contains("#define", StringComparison.Ordinal) || p.Contains("sampler2D", StringComparison.Ordinal))).ToList();
        Assert.True(others.Count == 0, string.Join("\n\n", others.Select(c => string.Join(" ", c.Problems) + "\n" + c.Code[..Math.Min(400, c.Code.Length)] + "\n" + string.Join("\n", Regex.Matches(c.Code, @"for\s*\([^\n]*").Select(m => m.Value)))));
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
