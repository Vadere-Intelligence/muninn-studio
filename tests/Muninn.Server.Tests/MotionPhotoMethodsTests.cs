using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Tests;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Motion photos through the JSON-RPC methods the app uses: a new film, the preview, adding photos, the library.</summary>
public sealed class MotionPhotoMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-methods-" + Guid.NewGuid().ToString("N"));

    public MotionPhotoMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache"), Path.Combine(_dir, "data", "library.db")).Register(_rpc);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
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
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private static JsonNode Ok(JsonObject reply)
    {
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }

    private static Project ProjectOf(JsonNode result)
    {
        return JsonSerializer.Deserialize<Project>(result["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    /// <summary>A folder with a Samsung photo with a moving clip, a Pixel one with a clip where nothing happens, a Live Photo and a plain photo.</summary>
    private async Task<string> FolderAsync()
    {
        var media = Path.Combine(_dir, "media");
        Directory.CreateDirectory(media);
        var stills = Path.Combine(_dir, "parts");
        Directory.CreateDirectory(stills);
        var jpeg = await MotionSamples.JpegAsync(stills);
        var moving = File.ReadAllBytes(await MotionSamples.VideoAsync(stills, "moving"));
        var still = File.ReadAllBytes(await MotionSamples.VideoAsync(stills, "static"));
        File.WriteAllBytes(Path.Combine(media, "a-samsung.jpg"), MotionSamples.Samsung(jpeg, moving));
        File.WriteAllBytes(Path.Combine(media, "b-pixel.jpg"), MotionSamples.GoogleContainer(jpeg, still, 1_000_000));
        File.WriteAllBytes(Path.Combine(media, "c-plain.jpg"), jpeg);
        File.WriteAllBytes(Path.Combine(media, "IMG_0004.jpg"), jpeg);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=15:d=2", "-pix_fmt", "yuv420p", "-c:v", "libx264", Path.Combine(media, "IMG_0004.MOV") });
        return media;
    }

    [Fact]
    public async Task ANewFilmKeepsTheMotionOfItsPhotosAndLeavesTheLivePhotoVideoOut()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var media = await FolderAsync();
        var result = Ok(await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(), ["useAi"] = false, ["motionPhotos"] = "motion-still" }));
        var project = ProjectOf(result);
        var film = project.Films[0];
        Assert.Equal(MotionModes.MotionStill, film.MotionPhotos);
        Assert.Equal(4, film.Tracks.Visual.Count);
        Assert.DoesNotContain(film.Tracks.Visual, c => c.Kind == ClipKind.Video);
        Assert.Contains(film.Excluded, e => e.Source.EndsWith("IMG_0004.MOV", StringComparison.Ordinal) && e.Reasons.Contains("live-photo"));

        Clip Of(string name) => film.Tracks.Visual.First(c => Path.GetFileName(c.Source) == name);
        Assert.Equal(MotionKinds.Samsung, Of("a-samsung.jpg").Motion!.Kind);
        Assert.Equal(MotionModes.MotionStill, Of("a-samsung.jpg").Motion!.Mode);
        Assert.Equal(MotionKinds.Google, Of("b-pixel.jpg").Motion!.Kind);
        Assert.Equal(MotionModes.Still, Of("b-pixel.jpg").Motion!.Mode); // the clip does not move
        Assert.Null(Of("c-plain.jpg").Motion);
        Assert.Equal(MotionKinds.Apple, Of("IMG_0004.jpg").Motion!.Kind);

        // the same call without the option gives the film of a project that has never heard of motion photos
        var plain = ProjectOf(Ok(await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(), ["useAi"] = false })));
        Assert.Null(plain.Films[0].MotionPhotos);
        Assert.All(plain.Films[0].Tracks.Visual.Where(c => c.Motion is not null), c => Assert.Null(c.Motion!.Mode));
    }

    [Fact]
    public async Task ThePreviewOfThatFilmPlaysTheClips()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var media = await FolderAsync();
        var project = ProjectOf(Ok(await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(), ["useAi"] = false, ["motionPhotos"] = "motion-still" })));
        var preview = Ok(await Call("preview.prepare", new JsonObject { ["project"] = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options)), ["width"] = 320 }));
        var clips = preview["plan"]!["clips"]!.AsArray();
        Assert.Equal(4, clips.Count);
        var withMotion = clips.Where(c => c!["motion"] is not null).ToList();

        // the Samsung photo and the Live Photo move; the Pixel clip does not and the plain photo has none
        Assert.Equal(2, withMotion.Count);
        Assert.All(withMotion, c =>
        {
            Assert.Equal("motion-still", c!["motion"]!["mode"]!.GetValue<string>());
            Assert.True(File.Exists(c["motion"]!["asset"]!.GetValue<string>()));
            Assert.True(c["motion"]!["frames"]!.GetValue<int>() > 0);
        });
    }

    [Fact]
    public async Task APhotoAddedToAFilmThatPlaysMotionIsMeasuredLikeTheDirectorDoes()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var media = await FolderAsync();
        var first = Path.Combine(_dir, "first");
        Directory.CreateDirectory(first);
        File.Copy(Path.Combine(media, "c-plain.jpg"), Path.Combine(first, "c-plain.jpg"));
        var project = ProjectOf(Ok(await Call("project.new", new JsonObject { ["mediaFolder"] = first, ["songs"] = new JsonArray(), ["useAi"] = false, ["motionPhotos"] = "motion-still" })));
        Assert.Equal(MotionModes.MotionStill, project.Films[0].MotionPhotos);

        var added = ProjectOf(Ok(await Call("project.addMedia", new JsonObject
        {
            ["project"] = JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options)),
            ["sources"] = new JsonArray(Path.Combine(media, "a-samsung.jpg"), Path.Combine(media, "b-pixel.jpg")),
            ["useAi"] = false,
        })));
        Clip Of(string name) => added.Films[0].Tracks.Visual.First(c => Path.GetFileName(c.Source) == name);
        Assert.Null(Of("a-samsung.jpg").Motion!.Mode); // moves: follows the film
        Assert.Equal(MotionModes.Still, Of("b-pixel.jpg").Motion!.Mode); // does not
        Assert.True(Of("a-samsung.jpg").Motion!.Moving);
        Assert.Equal(MotionModes.MotionStill, MotionScenes(added.Films[0], Of("a-samsung.jpg")));
    }

    private static string MotionScenes(Film film, Clip clip)
    {
        return Muninn.Core.Timeline.MotionScenes.ModeOf(film, clip);
    }

    [Fact]
    public async Task TheLibraryFlagsMotionPhotosAfterTheMetadataPass()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var media = await FolderAsync();
        Ok(await Call("library.addFolder", new JsonObject { ["path"] = media }));
        Ok(await Call("library.scan", new JsonObject { ["index"] = true }));
        for (var i = 0; i < 100; i++)
        {
            var status = Ok(await Call("library.status", null));
            if (!status["scan"]!["running"]!.GetValue<bool>())
            {
                break;
            }

            await Task.Delay(100);
        }

        var status2 = Ok(await Call("library.status", null));
        Assert.Equal(3, status2["counts"]!["motionPhotos"]!.GetValue<int>());
        var rows = Ok(await Call("library.query", new JsonObject { ["filter"] = new JsonObject() }))["items"]!.AsArray();
        Assert.Contains(rows, r => r!["path"]!.GetValue<string>().EndsWith("a-samsung.jpg", StringComparison.Ordinal) && r["motion"]!.GetValue<bool>());
        Assert.Contains(rows, r => r!["path"]!.GetValue<string>().EndsWith("IMG_0004.jpg", StringComparison.Ordinal) && r["motion"]!.GetValue<bool>());
        Assert.Contains(rows, r => r!["path"]!.GetValue<string>().EndsWith("c-plain.jpg", StringComparison.Ordinal) && !r["motion"]!.GetValue<bool>());
    }
}
