using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Lot 6d: <c>track.start</c> on a real (synthetic) video, and the probe of the sound of a video laid on top.</summary>
public sealed class TrackingMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-track-tests-" + Guid.NewGuid().ToString("N"));
    private string? _video;

    public TrackingMethodsTests()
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

    /// <summary>3 seconds, 320x180 at 25 fps with a 36 px textured square that goes right (x = 20 + 70 t) over a gradient, and a sine tone.</summary>
    private string Video()
    {
        if (_video is not null)
        {
            return _video;
        }

        var path = Path.Combine(_dir, "moving.mp4");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[]
                 {
                     "-v", "error", "-y", "-f", "lavfi", "-i", "gradients=s=320x180:r=25:d=3:speed=0.01", "-f", "lavfi", "-i", "testsrc=s=36x36:r=25",
                     "-f", "lavfi", "-i", "sine=f=440:d=3", "-filter_complex", "[0:v][1:v]overlay=x='20+70*t':y=70:shortest=1,format=yuv420p[v]",
                     "-map", "[v]", "-map", "2:a", "-t", "3", "-c:v", "libx264", "-preset", "veryfast", "-c:a", "aac", path,
                 })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(File.Exists(path), "ffmpeg could not make the test video");
        _video = path;
        return path;
    }

    private Project Film(Clip clip)
    {
        return new Project { Name = "t", Films = new List<Film> { new() { Id = "f1", Name = "t", Tracks = new FilmTracks { Visual = new List<Clip> { clip } }, Chapters = new List<Chapter> { new("Uno", 0) } } } };
    }

    private Clip VideoClip(double speed = 1)
    {
        return new Clip { Id = "c001", Kind = ClipKind.Video, Source = Video(), SourceWidth = 320, SourceHeight = 180, Duration = 3, Fit = FitMode.ContainBlur, HasAudio = true, Speed = speed };
    }

    private static JsonNode Node(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    [Fact]
    public async Task The_square_is_followed_through_the_scene()
    {
        // At t = 1 s the square covers x = 90..126, y = 70..106.
        var reply = await Call("track.start", new JsonObject
        {
            ["project"] = Node(Film(VideoClip())),
            ["clipId"] = "c001",
            ["at"] = 1.0,
            ["box"] = new JsonObject { ["x"] = 90 / 320.0, ["y"] = 70 / 180.0, ["w"] = 36 / 320.0, ["h"] = 36 / 180.0 },
        });
        Assert.Null(reply["error"]);
        var track = JsonSerializer.Deserialize<TrackSpec>(reply["result"]!["track"]!.ToJsonString(), RpcJson.Options)!;
        Assert.Equal("c001", track.ClipId);
        Assert.InRange(track.Keyframes.Count, 55, 80);
        foreach (var k in track.Keyframes)
        {
            var cx = (20 + 70 * k.T + 18) / 320.0;
            Assert.InRange(Math.Abs(k.X - cx) * 320, 0, 6);
            Assert.InRange(Math.Abs(k.Y - 88.0 / 180) * 180, 0, 6);
        }
    }

    [Fact]
    public async Task A_sped_up_scene_is_tracked_in_source_time()
    {
        var reply = await Call("track.start", new JsonObject
        {
            ["project"] = Node(Film(VideoClip(speed: 2))),
            ["clipId"] = "c001",
            ["at"] = 0.0,
            ["seconds"] = 1.0,
            ["box"] = new JsonObject { ["x"] = 20 / 320.0, ["y"] = 70 / 180.0, ["w"] = 36 / 320.0, ["h"] = 36 / 180.0 },
        });
        var track = JsonSerializer.Deserialize<TrackSpec>(reply["result"]!["track"]!.ToJsonString(), RpcJson.Options)!;
        // One second on the film at twice the speed is two seconds of source.
        Assert.InRange(track.Keyframes[^1].T, 1.9, 2.1);
    }

    [Fact]
    public async Task Only_videos_with_a_good_box_can_be_tracked()
    {
        var photo = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = Video(), SourceWidth = 320, SourceHeight = 180, Duration = 3 };
        var onPhoto = await Call("track.start", new JsonObject { ["project"] = Node(Film(photo)), ["clipId"] = "c001", ["box"] = new JsonObject { ["x"] = 0.2, ["y"] = 0.2, ["w"] = 0.2, ["h"] = 0.2 } });
        Assert.NotNull(onPhoto["error"]);
        var missing = await Call("track.start", new JsonObject { ["project"] = Node(Film(VideoClip())), ["clipId"] = "nope", ["box"] = new JsonObject { ["x"] = 0.2, ["y"] = 0.2, ["w"] = 0.2, ["h"] = 0.2 } });
        Assert.NotNull(missing["error"]);
        var tiny = await Call("track.start", new JsonObject { ["project"] = Node(Film(VideoClip())), ["clipId"] = "c001", ["box"] = new JsonObject { ["x"] = 0.2, ["y"] = 0.2, ["w"] = 0.001, ["h"] = 0.2 } });
        Assert.NotNull(tiny["error"]);
        var outside = await Call("track.start", new JsonObject { ["project"] = Node(Film(VideoClip())), ["clipId"] = "c001", ["box"] = new JsonObject { ["x"] = 0.9, ["y"] = 0.2, ["w"] = 0.3, ["h"] = 0.2 } });
        Assert.NotNull(outside["error"]);
    }

    [Fact]
    public async Task A_video_on_top_remembers_that_it_has_sound()
    {
        var reply = await Call("overlay.create", new JsonObject { ["project"] = Node(Film(VideoClip())), ["source"] = Video() });
        var item = JsonSerializer.Deserialize<OverlayItem>(reply["result"]!["item"]!.ToJsonString(), RpcJson.Options)!;
        Assert.Equal(OverlayKind.Video, item.Kind);
        Assert.True(item.HasAudio);
        Assert.Equal(1, item.Volume);
        Assert.Equal("original", item.AudioTrack);
    }
}
