using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>A GIF, the pictures of the film and a single frame render the film too: they share the one render slot of <c>render.start</c> (review 03, finding 24).</summary>
public sealed class RenderSlotTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly AppMethods _methods;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-render-slot-tests-" + Guid.NewGuid().ToString("N"));

    public RenderSlotTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        _methods = new AppMethods(Path.Combine(_dir, "cache"));
        _methods.Register(_rpc);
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
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private static JsonNode OnePhotoProject()
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/definitely/not/here.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = 4 };
        var project = new Project { Name = "Prueba", Films = new List<Film> { new() { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } } } };
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    [Fact]
    public async Task AFrameOrAGifWaitsForTheRenderThatIsRunning()
    {
        using (_methods.TakeRenderSlot(CancellationToken.None))
        {
            var frame = await Call("export.frame", new JsonObject { ["project"] = OnePhotoProject(), ["at"] = 1.0, ["out"] = Path.Combine(_dir, "frame.png") });
            Assert.Equal("render-busy", frame["error"]!["data"]!["code"]!.GetValue<string>());

            var gif = await Call("export.extra", new JsonObject { ["kind"] = "gif", ["project"] = OnePhotoProject(), ["out"] = Path.Combine(_dir, "film.gif") });
            Assert.Equal("render-busy", gif["error"]!["data"]!["code"]!.GetValue<string>());

            // render.cancel reaches whoever holds the slot
            var cancel = await Call("render.cancel", new JsonObject());
            Assert.True(cancel["result"]!["cancelled"]!.GetValue<bool>());
        }

        // given back: the next render may start
        using (var again = _methods.TakeRenderSlot(CancellationToken.None))
        {
            Assert.False(again.Token.IsCancellationRequested);
        }
    }

    [Fact]
    public async Task APictureOfAPanelGivesWayToWhatThePersonAsksFor()
    {
        var picture = _methods.TakeRenderSlot(CancellationToken.None, picture: true);
        var gif = Call("export.extra", new JsonObject { ["kind"] = "gif", ["project"] = OnePhotoProject(), ["out"] = Path.Combine(_dir, "film.gif") });
        Assert.True(picture.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)), "the picture is told to stop");
        Assert.False(gif.IsCompleted, "the GIF waits until the picture has let go");

        picture.Dispose();
        var answer = await gif.WaitAsync(TimeSpan.FromSeconds(60));
        // the photo does not exist, so the GIF fails, but not because the server was busy
        Assert.NotEqual("render-busy", answer["error"]!["data"]?["code"]?.GetValue<string>());
        await _methods.PictureGivesWayAsync(CancellationToken.None);
    }

    /// <summary>A picture that waits for a file to be prepared ends inside the cancellation itself: giving way failed with a null reference (R6-1).</summary>
    [Fact]
    public async Task APictureThatIsPreparingItsFilesGivesWayToo()
    {
        for (var round = 0; round < 5; round++)
        {
            var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var waiting = new CountdownEvent(4);
            async Task Picture()
            {
                using var slot = _methods.TakeRenderSlot(CancellationToken.None, picture: true);
                // the way the pipeline prepares the photos and videos of a film
                await Parallel.ForEachAsync(Enumerable.Range(0, 4), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = slot.Token }, async (_, token) =>
                {
                    var wait = CacheFile.SingleFlightAsync("render-slot-" + Guid.NewGuid(), _ => never.Task, token);
                    waiting.Signal();
                    await wait.ConfigureAwait(false);
                }).ConfigureAwait(false);
            }

            var picture = Task.Run(Picture);
            Assert.True(waiting.Wait(TimeSpan.FromSeconds(30)));
            await Task.Delay(50);
            await _methods.PictureGivesWayAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => picture);
            using var next = _methods.TakeRenderSlot(CancellationToken.None);
        }
    }
}
