using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class PairMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-pair-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);

    public PairMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(_rpc);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last())!.AsObject();
        }
    }

    private static JsonNode Node(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    private static Project Back(JsonObject reply)
    {
        return JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    private string Picture(string name, string size)
    {
        var path = Path.Combine(_dir, name);
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc=size={size}:rate=1", "-frames:v", "1", path })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    /// <summary>Portrait photos taken a minute apart; every third one is a landscape photo.</summary>
    private Project Film(int photos, bool paired = false, int width = 1920, int height = 1080)
    {
        var visual = Enumerable.Range(1, photos).Select(i =>
        {
            var landscape = i % 3 == 0;
            return new Clip
            {
                Id = $"c{i:D3}",
                Kind = ClipKind.Photo,
                Source = Picture($"p{i}.png", landscape ? "480x320" : "320x480"),
                SourceWidth = landscape ? 480 : 320,
                SourceHeight = landscape ? 320 : 480,
                Duration = 4,
                Fit = FitMode.Cover,
                TakenAt = T0.AddMinutes(i),
                Transition = i < photos ? new Transition { Name = "fade", Duration = 1 } : null,
            };
        }).ToList();
        var film = new Film { Id = "f1", Name = "t", PairPortraits = paired ? true : null, Tracks = new FilmTracks { Visual = visual }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return new Project { Name = "t", Output = new OutputSettings { Width = width, Height = height }, Films = new List<Film> { film } };
    }

    [Fact]
    public async Task The_setting_pairs_portrait_scenes_that_belong_together_and_turning_it_off_splits_them()
    {
        var project = Film(8);
        var on = Back(await Call("pair.apply", new JsonObject { ["project"] = Node(project), ["enabled"] = true }));
        var film = on.Films[0];
        Assert.True(film.PairPortraits);
        Assert.Contains(film.Tracks.Visual, c => c.Pair is not null);
        Assert.All(film.Tracks.Visual.Where(c => c.Pair is not null), c => Assert.True(c.SourceWidth < c.SourceHeight && c.Pair!.SourceWidth < c.Pair.SourceHeight));
        var shown = film.Tracks.Visual.SelectMany(c => c.Pair is { } p ? new[] { c.Source, p.Source } : new[] { c.Source }).ToList();
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => c.Source), shown);

        var off = Back(await Call("pair.apply", new JsonObject { ["project"] = Node(on), ["enabled"] = false }));
        Assert.False(off.Films[0].PairPortraits);
        Assert.All(off.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => c.Source), off.Films[0].Tracks.Visual.Select(c => c.Source));
    }

    [Fact]
    public async Task Joining_splitting_and_swapping_two_scenes()
    {
        var project = Film(2);
        var joined = Back(await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }));
        var scene = Assert.Single(joined.Films[0].Tracks.Visual);
        Assert.Equal(project.Films[0].Tracks.Visual[1].Source, scene.Pair!.Source);
        Assert.Equal(7, scene.Duration);

        var swapped = Back(await Call("pair.swap", new JsonObject { ["project"] = Node(joined), ["clipId"] = "c001" })).Films[0].Tracks.Visual[0];
        Assert.Equal(project.Films[0].Tracks.Visual[1].Source, swapped.Source);
        Assert.Equal(project.Films[0].Tracks.Visual[0].Source, swapped.Pair!.Source);

        var split = Back(await Call("pair.split", new JsonObject { ["project"] = Node(joined), ["clipId"] = "c001" })).Films[0].Tracks.Visual;
        Assert.Equal(2, split.Count);
        Assert.All(split, c => Assert.Null(c.Pair));
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => c.Source), split.Select(c => c.Source));
    }

    [Fact]
    public async Task Scenes_that_cannot_be_joined_or_split_are_refused()
    {
        var project = Film(3);
        // c002 (portrait) and c003 (landscape)
        Assert.NotNull((await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c002" }))["error"]);
        // the last scene has no next one
        Assert.NotNull((await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c003" }))["error"]);
        // a single photo cannot be split or swapped
        Assert.NotNull((await Call("pair.split", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }))["error"]);
        Assert.NotNull((await Call("pair.swap", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }))["error"]);
        // a vertical canvas shows photos one by one
        var vertical = Film(2, width: 1080, height: 1920);
        Assert.NotNull((await Call("pair.join", new JsonObject { ["project"] = Node(vertical), ["clipId"] = "c001" }))["error"]);
    }

    [Fact]
    public async Task A_diptych_reaches_the_plan_with_both_photos_and_the_layout()
    {
        var project = Film(2);
        var joined = Back(await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }));
        var plan = (await Call("project.update", new JsonObject { ["project"] = Node(joined), ["includePlan"] = true }))["result"]!["plan"]!;
        var clip = plan["clips"]![0]!;
        var pair = clip["pair"]!;
        Assert.Equal(project.Films[0].Tracks.Visual[1].Source, pair["asset"]!.GetValue<string>());
        Assert.Equal(1920, pair["leftWidth"]!.GetValue<int>() + pair["gutter"]!.GetValue<int>() + pair["rightWidth"]!.GetValue<int>());
        Assert.True(pair["staggerFrames"]!.GetValue<int>() > 0);
    }

    [Fact]
    public async Task The_preview_makes_a_thumbnail_and_a_proxy_for_the_second_photo()
    {
        var project = Film(2);
        var joined = Back(await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }));
        var result = (await Call("preview.prepare", new JsonObject { ["project"] = Node(joined), ["width"] = 320, ["deferAudio"] = true }))["result"]!;
        var thumbs = result["thumbnails"]!.AsObject();
        Assert.True(thumbs.ContainsKey("c001"));
        Assert.True(thumbs.ContainsKey("c001#pair"));
        Assert.True(File.Exists(thumbs["c001#pair"]!.GetValue<string>()));
        var pair = result["plan"]!["clips"]![0]!["pair"]!;
        Assert.True(File.Exists(pair["asset"]!.GetValue<string>()));
        Assert.NotEqual(project.Films[0].Tracks.Visual[1].Source, pair["asset"]!.GetValue<string>());
    }

    [Fact]
    public async Task Changing_the_canvas_to_vertical_splits_the_pairs()
    {
        var project = Film(2);
        var joined = Back(await Call("pair.join", new JsonObject { ["project"] = Node(project), ["clipId"] = "c001" }));
        var vertical = Back(await Call("canvas.set", new JsonObject { ["project"] = Node(joined), ["aspect"] = "9:16", ["includePlan"] = false }));
        Assert.Equal(2, vertical.Films[0].Tracks.Visual.Count);
        Assert.All(vertical.Films[0].Tracks.Visual, c => Assert.Null(c.Pair));
        Assert.False(vertical.Films[0].PairPortraits);
        Assert.True(vertical.Output.Height > vertical.Output.Width);
    }
}
