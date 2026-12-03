using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Camera path with a speed per stretch and pauses (KenBurns.Timing), and its parity with renderer/src/kenburns.ts.</summary>
public class KenBurnsPathTests
{
    private static readonly JsonSerializerOptions Web = ProjectJson.Options;

    private static Rect R(double x, double y, double w) => new(x, y, w, w);

    private static KenBurns Path(params (Rect Rect, double Hold, double Speed)[] stops)
    {
        return new KenBurns
        {
            From = stops[0].Rect,
            To = stops[^1].Rect,
            Via = stops.Length > 2 ? stops.Skip(1).Take(stops.Length - 2).Select(s => s.Rect).ToList() : null,
            Easing = Easing.EaseInOut,
            Timing = stops.Select(s => new KenBurnsStop { Hold = s.Hold, Speed = s.Speed }).ToList(),
        };
    }

    [Fact]
    public void WithoutTimingTheOldMathsApplies()
    {
        var kb = new KenBurns { From = R(0, 0, 1), To = R(0.2, 0.1, 0.8), Via = new() { R(0.5, 0.5, 0.4) }, Easing = Easing.Linear };
        var mid = TimelineResolver.KenBurnsAt(kb, 50, 101, 25);
        Assert.Equal(0.5, mid.X, 9);
        Assert.Equal(0.4, mid.W, 9);
    }

    [Fact]
    public void OldProjectFilesLoadWithoutTiming()
    {
        var kb = JsonSerializer.Deserialize<KenBurns>("""{"from":{"x":0,"y":0,"w":1,"h":1},"to":{"x":0.1,"y":0.1,"w":0.8,"h":0.8},"easing":"ease-in-out"}""", Web)!;
        Assert.Null(kb.Timing);
        var withTiming = JsonSerializer.Deserialize<KenBurns>("""{"from":{"x":0,"y":0,"w":1,"h":1},"to":{"x":0.1,"y":0.1,"w":0.8,"h":0.8},"easing":"linear","timing":[{"hold":1},{"speed":0.5}]}""", Web)!;
        Assert.Equal(1, withTiming.Timing![0].Hold);
        Assert.Equal(1, withTiming.Timing[0].Speed);
        Assert.Equal(0.5, withTiming.Timing[1].Speed);
    }

    [Fact]
    public void ThePathStartsAndEndsOnItsEndpoints()
    {
        var kb = Path((R(0, 0, 1), 0, 1), (R(0.3, 0.2, 0.5), 0, 1), (R(0.1, 0.1, 0.7), 0, 1));
        var start = TimelineResolver.KenBurnsAt(kb, 0, 101, 25);
        var end = TimelineResolver.KenBurnsAt(kb, 100, 101, 25);
        Assert.Equal(0, start.X, 9);
        Assert.Equal(1, start.W, 9);
        Assert.Equal(0.1, end.X, 9);
        Assert.Equal(0.7, end.W, 9);
    }

    [Fact]
    public void AHoldKeepsTheWindowStillForItsSeconds()
    {
        // 6 s at 25 fps; 1 s pause on the middle point.
        var kb = Path((R(0, 0, 1), 0, 1), (R(0.3, 0.2, 0.5), 1, 1), (R(0.1, 0.1, 0.7), 0, 1));
        var frames = 151;
        var windows = Enumerable.Range(0, frames).Select(f => TimelineResolver.KenBurnsAt(kb, f, frames, 25)).ToList();
        var still = 0;
        for (var i = 1; i < frames; i++)
        {
            if (windows[i] == windows[i - 1])
            {
                still++;
            }
        }

        Assert.InRange(still, 24, 26);
        Assert.Contains(windows, w => Math.Abs(w.X - 0.3) < 1e-9 && Math.Abs(w.W - 0.5) < 1e-9);
    }

    [Fact]
    public void ASlowStretchTakesLongerThanANormalOne()
    {
        var normal = Path((R(0, 0, 0.5), 0, 1), (R(0.5, 0, 0.5), 0, 1), (R(0, 0, 0.5), 0, 1));
        var slow = Path((R(0, 0, 0.5), 0, 1), (R(0.5, 0, 0.5), 0, 0.5), (R(0, 0, 0.5), 0, 1));
        Assert.True(KenBurnsPath.NaturalSeconds(slow) > KenBurnsPath.NaturalSeconds(normal));

        // In a fixed duration the slow stretch gets the larger share: a quarter of the way in, the camera has gone less far.
        var frames = 251;
        var inNormal = TimelineResolver.KenBurnsAt(normal, 62, frames, 25);
        var inSlow = TimelineResolver.KenBurnsAt(slow, 62, frames, 25);
        Assert.True(inSlow.X < inNormal.X);
    }

    [Fact]
    public void ALongPanTakesLongerThanATinyOne()
    {
        var tiny = Path((R(0.10, 0.1, 0.5), 0, 1), (R(0.12, 0.1, 0.5), 0, 1));
        var big = Path((R(0, 0.1, 0.5), 0, 1), (R(0.5, 0.1, 0.5), 0, 1));
        Assert.True(KenBurnsPath.NaturalSeconds(big) > 2 * KenBurnsPath.NaturalSeconds(tiny));
    }

    [Fact]
    public void NaturalSecondsAddHoldsAndStretches()
    {
        var kb = Path((R(0, 0, 0.5), 0.5, 1), (R(0.5, 0, 0.5), 2, 2));
        var expected = 2.5 + (KenBurnsPath.SecondsPerUnit * (KenBurnsPath.MinDistance + 0.5) / 2);
        Assert.Equal(expected, KenBurnsPath.NaturalSeconds(kb), 9);
    }

    [Fact]
    public void HoldsLongerThanTheClipAreSqueezed()
    {
        var kb = Path((R(0, 0, 0.5), 30, 1), (R(0.5, 0, 0.5), 30, 1));
        var frames = 101;
        var last = TimelineResolver.KenBurnsAt(kb, frames - 1, frames, 25);
        Assert.Equal(0.5, last.X, 9);
    }

    [Fact]
    public void TheWindowStaysInsideThePictureAndTheSpeedNeverJumps()
    {
        // Sharp turn in the path: a naive spline would overshoot the picture.
        var kb = Path((R(0, 0, 0.4), 0, 1), (R(0.6, 0.6, 0.4), 0, 2), (R(0, 0.6, 0.4), 0, 0.5), (R(0.6, 0, 0.4), 0, 1));
        var frames = 401;
        Rect? prev = null;
        double prevSpeed = 0;
        var worstJump = 0.0;
        for (var f = 0; f < frames; f++)
        {
            var w = TimelineResolver.KenBurnsAt(kb, f, frames, 25);
            Assert.InRange(w.X, -1e-12, 1 - w.W + 1e-12);
            Assert.InRange(w.Y, -1e-12, 1 - w.H + 1e-12);
            if (prev is not null)
            {
                var speed = Math.Sqrt(Math.Pow(w.X - prev.X, 2) + Math.Pow(w.Y - prev.Y, 2));
                if (f > 2)
                {
                    worstJump = Math.Max(worstJump, Math.Abs(speed - prevSpeed));
                }

                prevSpeed = speed;
            }

            prev = w;
        }

        Assert.True(worstJump < 0.002, $"speed jumped by {worstJump}");
    }

    [Fact]
    public void TheZoomIsUniformInLogSpace()
    {
        // One stretch with eased ends: halfway through the time the size is the geometric mean.
        var kb = Path((R(0.25, 0.25, 0.5), 0, 1), (R(0, 0, 1), 0, 1));
        var mid = TimelineResolver.KenBurnsAt(kb, 125, 251, 25);
        Assert.Equal(Math.Sqrt(0.5), mid.W, 6);
    }

    // ---- parity with the renderer (tests/fixtures/kenburns-parity.json is read by renderer/test/kenburns.test.ts too) ----

    private static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(System.IO.Path.Combine(dir.FullName, "tests", "fixtures")))
        {
            dir = dir.Parent;
        }

        return System.IO.Path.Combine(dir!.FullName, "tests", "fixtures", "kenburns-parity.json");
    }

    private static readonly string[] CaseNames = { "plain-two-stops", "three-points-speeds-and-hold", "pause-at-start-and-end-linear", "sharp-turn", "long-holds-squeezed" };

    private static JsonObject Case(string name)
    {
        var json = name switch
        {
            "plain-two-stops" => """{"from":{"x":0,"y":0,"w":1,"h":1},"to":{"x":0.2,"y":0.1,"w":0.7,"h":0.7},"easing":"ease-in-out","timing":[{},{}]}""",
            "three-points-speeds-and-hold" => """{"from":{"x":0,"y":0,"w":1,"h":1},"via":[{"x":0.3,"y":0.2,"w":0.5,"h":0.5}],"to":{"x":0.1,"y":0.1,"w":0.7,"h":0.7},"easing":"ease-in-out","timing":[{},{"hold":1,"speed":0.5},{"speed":2}]}""",
            "pause-at-start-and-end-linear" => """{"from":{"x":0,"y":0.1,"w":0.6,"h":0.6},"via":[{"x":0.2,"y":0.1,"w":0.6,"h":0.6},{"x":0.4,"y":0.3,"w":0.6,"h":0.6}],"to":{"x":0,"y":0,"w":1,"h":1},"easing":"linear","timing":[{"hold":0.5},{"speed":1},{"speed":0.5},{"hold":1,"speed":2}]}""",
            "sharp-turn" => """{"from":{"x":0,"y":0,"w":0.4,"h":0.4},"via":[{"x":0.6,"y":0.6,"w":0.4,"h":0.4},{"x":0,"y":0.6,"w":0.4,"h":0.4}],"to":{"x":0.6,"y":0,"w":0.4,"h":0.4},"easing":"ease-in","timing":[{},{"speed":2},{"speed":0.5},{}]}""",
            _ => """{"from":{"x":0,"y":0,"w":0.5,"h":0.5},"to":{"x":0.5,"y":0.5,"w":0.5,"h":0.5},"easing":"ease-in-out","timing":[{"hold":30},{"hold":30}]}""",
        };
        return JsonNode.Parse(json)!.AsObject();
    }

    private static JsonArray Compute(JsonObject kbJson, int frames, double fps)
    {
        var kb = kbJson.Deserialize<KenBurns>(Web)!;
        var samples = new JsonArray();
        foreach (var f in new[] { 0, 1, frames / 7, frames / 4, frames / 3, frames / 2, (frames * 2) / 3, (frames * 4) / 5, frames - 2, frames - 1 })
        {
            var w = TimelineResolver.KenBurnsAt(kb, f, frames, fps);
            samples.Add(new JsonObject { ["frame"] = f, ["x"] = w.X, ["y"] = w.Y, ["w"] = w.W, ["h"] = w.H });
        }

        return samples;
    }

    [Fact]
    public void TheRendererMathsMatchesTheFixture()
    {
        var cases = new JsonArray();
        foreach (var name in CaseNames)
        {
            var kb = Case(name);
            var (frames, fps) = name == "plain-two-stops" ? (75, 25.0) : (name == "long-holds-squeezed" ? (101, 25.0) : (180, 30.0));
            var obj = new JsonObject
            {
                ["name"] = name,
                ["frames"] = frames,
                ["fps"] = fps,
                ["kenBurns"] = kb.DeepClone(),
                ["expected"] = Compute(kb, frames, fps),
                ["naturalSeconds"] = KenBurnsPath.NaturalSeconds(kb.Deserialize<KenBurns>(Web)!),
            };
            cases.Add(obj);
        }

        var path = FixturePath();
        if (Environment.GetEnvironmentVariable("KB_REGEN") == "1")
        {
            File.WriteAllText(path, new JsonObject { ["cases"] = cases }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        var stored = JsonNode.Parse(File.ReadAllText(path))!["cases"]!.AsArray();
        for (var i = 0; i < cases.Count; i++)
        {
            var (a, b) = (cases[i]!["expected"]!.AsArray(), stored[i]!["expected"]!.AsArray());
            for (var j = 0; j < a.Count; j++)
            {
                foreach (var key in new[] { "x", "y", "w", "h" })
                {
                    Assert.Equal(b[j]![key]!.GetValue<double>(), a[j]![key]!.GetValue<double>(), 9);
                }
            }

            Assert.Equal(stored[i]!["naturalSeconds"]!.GetValue<double>(), cases[i]!["naturalSeconds"]!.GetValue<double>(), 9);
        }
    }
}
