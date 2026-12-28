using System.Diagnostics;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>A film with photos and a video of places, for the areas of pictures, video, texts, maps and layers. Its jobs run in their real processes.</summary>
internal sealed class PictureWorld : IDisposable
{
    public const string Place = "Cudillero";

    private readonly bool _searched;
    private readonly bool _diptych;
    private readonly int? _songSeconds;

    /// <param name="searched">The faces of the scenes have been looked for already, and there are none: what comes after can be tried without the models.</param>
    /// <param name="diptych">The first scene has another photo at its right.</param>
    /// <param name="songSeconds">Length of the only song, when the usual few seconds would leave no room for the scenes.</param>
    public PictureWorld(RulesBundle bundle, Func<McpSettings, McpSettings>? change = null, bool searched = false, bool diptych = false, int? songSeconds = null)
    {
        (_searched, _diptych, _songSeconds) = (searched, diptych, songSeconds);
        World = new AgentWorld(bundle, change);
        World.Media(photos: 2, songs: 1);
        if (songSeconds is { } seconds)
        {
            Ffmpeg("-f", "lavfi", "-i", $"sine=frequency=200:duration={seconds}", "-metadata", "title=Song 1", In("song1.mp3"));
        }

        // a clear sky over a meadow, leaning
        Ffmpeg("-f", "lavfi", "-i", "gradients=s=640x480:c0=0x3f7fdf:c1=0x9fc4f0:x0=320:y0=0:x1=320:y1=260:d=1:speed=0.00001", "-vf", "drawbox=y=280:h=200:color=0x4f8f3f:t=fill", "-frames:v", "1", In("photo3.jpg"));
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=6", "-f", "lavfi", "-i", "sine=frequency=300:duration=6", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", In("video1.mp4"));
        FilmPath = World.Film(change: Fill);
    }

    public AgentWorld World { get; }

    public string FilmPath { get; }

    /// <summary>The revision the next edit is for.</summary>
    public long Revision { get; private set; } = 1;

    public string In(string name)
    {
        return Path.GetFullPath(Path.Combine(World.In, name));
    }

    public async Task<JsonNode> Edit(string action, object args)
    {
        var reply = await Result(await World.Run(action, With(args)));
        Revision = reply["film"]!["revision"]!.GetValue<long>();
        return reply;
    }

    public async Task<string> Refused(string action, object args)
    {
        try
        {
            var reply = await World.Run(action, With(args));
            return reply["error"]?["code"]?.GetValue<string>() ?? "accepted";
        }
        catch (AgentException ex)
        {
            Assert.DoesNotContain("mcp.", ex.Message);
            Assert.DoesNotMatch(@"\{[a-z]+\}", ex.Message);
            return ex.Code;
        }
    }

    public async Task<JsonNode> Read(string action, object args)
    {
        var node = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args))!.AsObject();
        node["film"] = FilmPath;
        return await Result(await World.Run(action, node));
    }

    public async Task<Project> Project()
    {
        return (await World.Services.Films.OpenAsync(World.Checked(FilmPath), CancellationToken.None)).Project;
    }

    public async Task<Clip> Scene(string id)
    {
        return (await Project()).Films[0].Tracks.Visual.Single(c => c.Id == id);
    }

    /// <summary>What is so already is no edit: the answer says so, and there is nothing more to undo.</summary>
    public async Task IsNoEdit(string action, object args)
    {
        var before = Revision;
        var reply = await Edit(action, args);
        Assert.False(reply["changed"]!.GetValue<bool>(), $"{action} says that it changed something");
        Assert.Equal(before, Revision);
    }

    /// <summary>One step back leaves the film as it was.</summary>
    public async Task UndoneInOneStep(string action, object args)
    {
        var before = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await Project(), RpcJson.Options));
        var edited = await Edit(action, args);
        Assert.True(edited["changed"]!.GetValue<bool>());
        Revision = (await World.Run("film.undo", new { film = FilmPath, revision = Revision }))["film"]!["revision"]!.GetValue<long>();
        Assert.True(JsonNode.DeepEquals(before, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await Project(), RpcJson.Options))));
        Revision = (await World.Run("film.redo", new { film = FilmPath, revision = Revision }))["film"]!["revision"]!.GetValue<long>();
    }

    public void Dispose()
    {
        World.Dispose();
    }

    internal static void Ffmpeg(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("ffmpeg", new[] { "-v", "error", "-y" }.Concat(args)))!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private JsonNode With(object args)
    {
        var node = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args))!.AsObject();
        node["film"] = FilmPath;
        node["revision"] ??= Revision;
        return node;
    }

    /// <summary>What a job made, or what an action answered at once.</summary>
    private async Task<JsonNode> Result(JsonNode reply)
    {
        reply = await World.Ended(reply);
        // where the photos were taken is never told; a length may begin like their latitude
        var text = System.Text.RegularExpressions.Regex.Replace(reply.ToJsonString(), "\"[a-z_]*seconds[a-z_]*\":[0-9.]+", "\"seconds\":0");
        // and so may the ending of the folder of the test, which Windows makes up with a point in it
        text = text.Replace(Path.GetFileName(World.Root), "world", StringComparison.Ordinal);
        Assert.DoesNotContain("43.", text);
        Assert.DoesNotContain("\"lat\"", text);
        Assert.DoesNotContain("\"lon\"", text);
        if (reply["job_id"] is null)
        {
            return reply;
        }

        return await World.Done(reply);
    }

    private Project Fill(Project project)
    {
        var film = project.Films[0];
        var places = new[] { new ClipPlace(Place, "Asturias", "España", 43.5631, -6.1452), new ClipPlace("Luarca", "Asturias", "España", 43.5421, -6.5357), new ClipPlace("Oviedo", "Asturias", "España", 43.3614, -5.8494), new ClipPlace("Oviedo", "Asturias", "España", 43.3614, -5.8494) };
        var visual = film.Tracks.Visual.Take(3).Select((c, i) => i == 2 ? c with { SourceWidth = 640, SourceHeight = 480 } : c)
            .Append(new Clip { Id = "v001", Kind = ClipKind.Video, Source = In("video1.mp4"), SourceWidth = 320, SourceHeight = 240, Duration = 4, HasAudio = true, In = 0.5 })
            .Select((c, i) => c with { Place = places[i], TakenAt = new DateTime(2026, 7, 1 + i, 12, 0, 0), FaceBlur = _searched ? new FaceBlurSpec { Enabled = false, Analysis = new FaceAnalysisData { Seconds = 6 } } : null }).ToList();
        if (_diptych)
        {
            visual[0] = visual[0] with { Pair = new PairSpec { Source = In("photo2.jpg"), SourceWidth = 320, SourceHeight = 240 } };
        }

        return project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual, Audio = film.Tracks.Audio.Select(t => t with { Songs = t.Songs.Take(1).Select(s => s with { Duration = _songSeconds ?? s.Duration }).ToList() }).ToList() } } } };
    }
}
