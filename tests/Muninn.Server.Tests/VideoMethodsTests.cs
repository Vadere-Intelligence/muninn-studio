using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class VideoMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-video-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _stills;

    public VideoMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _stills = Path.Combine(_dir, "stills");
        Environment.SetEnvironmentVariable("MUNINN_STILLS", _stills);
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
        Environment.SetEnvironmentVariable("MUNINN_STILLS", null);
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

    private static Project Read(JsonObject reply)
    {
        return JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    private static void Ffmpeg(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-v");
        info.ArgumentList.Add("error");
        info.ArgumentList.Add("-y");
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
    }

    private Project Film()
    {
        var song = Path.Combine(_dir, "s.mp3");
        Ffmpeg("-f", "lavfi", "-i", "sine=frequency=330:duration=60", song);
        var video = Path.Combine(_dir, "v.mp4");
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=10", "-pix_fmt", "yuv420p", video);
        var photo = Path.Combine(_dir, "p.jpg");
        Ffmpeg("-f", "lavfi", "-i", "color=c=teal:size=320x240", "-frames:v", "1", photo);
        var clips = new List<Clip>
        {
            new() { Id = "c001", Kind = ClipKind.Photo, Source = photo, SourceWidth = 320, SourceHeight = 240, Duration = 5, Fit = FitMode.Cover, Transition = new Transition { Name = "fade", Duration = 1 } },
            new() { Id = "c002", Kind = ClipKind.Video, Source = video, SourceWidth = 320, SourceHeight = 180, In = 1, Duration = 6, Fit = FitMode.Cover, Transition = new Transition { Name = "fade", Duration = 1 }, DurationLocked = true },
            new() { Id = "c003", Kind = ClipKind.Photo, Source = photo, SourceWidth = 320, SourceHeight = 240, Duration = 5, Fit = FitMode.Cover },
        };
        var music = new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = song, Duration = 60, Title = "Tema" } } };
        var film = new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = clips, Audio = new List<AudioTrack> { music } } };
        return new Project { Name = "Prueba", Films = new List<Film> { film } };
    }

    [Fact]
    public async Task Server_info_lists_the_video_methods()
    {
        var reply = await Call("server.info", new JsonObject());
        var methods = reply["result"]!["methods"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        foreach (var m in new[] { "video.still", "video.shake", "video.motion" })
        {
            Assert.Contains(m, methods);
        }
    }

    [Fact]
    public async Task Video_edits_travel_through_project_update_and_keep_their_length()
    {
        var project = Film();
        var film = project.Films[0];
        var edited = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == "c002" ? c with { Video = new VideoEdit { Speed = 0.5, Stabilize = StabilizeLevel.Soft } } : c).ToList() } } } };
        var reply = await Call("project.update", new JsonObject { ["project"] = Node(edited), ["durations"] = new JsonObject { ["c002"] = 8 }, ["useAi"] = false });
        var result = Read(reply);
        var clip = result.Films[0].Tracks.Visual.First(c => c.Id == "c002");
        Assert.Equal(0.5, clip.Video!.Speed);
        Assert.Equal(StabilizeLevel.Soft, clip.Video.Stabilize);
        Assert.True(clip.DurationLocked);
        Assert.Equal(8, Muninn.Core.Directing.ClipTimes.Visible(result.Films[0])[1], 1);
    }

    [Fact]
    public async Task A_speed_ramp_travels_through_project_update_and_keeps_the_length_asked_for()
    {
        var project = Film();
        var film = project.Films[0];
        var ramp = new List<SpeedKey> { new(0, 1), new(0.4, 0.3), new(0.6, 0.3), new(1, 1) };
        var edited = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == "c002" ? c with { Video = new VideoEdit { Ramp = ramp } } : c).ToList() } } } };
        var reply = await Call("project.update", new JsonObject { ["project"] = Node(edited), ["durations"] = new JsonObject { ["c002"] = 6 }, ["useAi"] = false });
        var clip = Read(reply).Films[0].Tracks.Visual.First(c => c.Id == "c002");
        Assert.Equal(4, clip.Video!.Ramp!.Count);
        Assert.Equal(0.3, clip.Video.Ramp[1].Speed);
        Assert.Equal(6, Muninn.Core.Directing.ClipTimes.Visible(Read(reply).Films[0])[1], 1);
    }

    [Fact]
    public async Task A_slowed_video_keeps_the_length_asked_for_even_when_the_pictures_outlast_the_music()
    {
        var project = Film();
        var film = project.Films[0];
        var photo = film.Tracks.Visual[0];
        var many = Enumerable.Range(0, 9).Select(i => photo with { Id = $"p{i}", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } }).ToList();
        var visual = many.Concat(film.Tracks.Visual.Skip(1).Select(c => c.Id == "c002" ? c with { Video = new VideoEdit { Speed = 0.5 } } : c)).ToList();
        var edited = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };
        var reply = await Call("project.update", new JsonObject { ["project"] = Node(edited), ["durations"] = new JsonObject { ["c002"] = 10 }, ["useAi"] = false });
        var result = Read(reply);
        var index = result.Films[0].Tracks.Visual.FindIndex(c => c.Id == "c002");
        Assert.Equal(10, Muninn.Core.Directing.ClipTimes.Visible(result.Films[0])[index], 1);
    }

    [Fact]
    public async Task A_frozen_frame_for_the_film_goes_to_the_stills_folder_and_is_reused()
    {
        var film = Film();
        var reply = await Call("video.still", new JsonObject { ["project"] = Node(film), ["clipId"] = "c002", ["at"] = 2.0, ["forFilm"] = true });
        var path = reply["result"]!["path"]!.GetValue<string>();
        Assert.StartsWith(_stills, path, StringComparison.Ordinal);
        Assert.True(File.Exists(path));
        Assert.Equal(320, reply["result"]!["width"]!.GetValue<int>());
        Assert.Equal(180, reply["result"]!["height"]!.GetValue<int>());
        var written = File.GetLastWriteTimeUtc(path);
        var again = await Call("video.still", new JsonObject { ["project"] = Node(film), ["clipId"] = "c002", ["at"] = 2.0, ["forFilm"] = true });
        Assert.Equal(path, again["result"]!["path"]!.GetValue<string>());
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task A_frame_can_be_saved_as_a_photo()
    {
        var target = Path.Combine(_dir, "out", "frame.jpg");
        var reply = await Call("video.still", new JsonObject { ["project"] = Node(Film()), ["clipId"] = "c002", ["at"] = 1.0, ["out"] = target });
        Assert.Equal(target, reply["result"]!["path"]!.GetValue<string>());
        Assert.True(new FileInfo(target).Length > 500);
        var bad = await Call("video.still", new JsonObject { ["project"] = Node(Film()), ["clipId"] = "c002", ["at"] = 1.0, ["out"] = Path.Combine(_dir, "x.bmp") });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Shake_is_measured_without_a_project()
    {
        var video = Path.Combine(_dir, "shaky.mp4");
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=4", "-vf", "crop=w=560:h=300:x='40+30*sin(n*1.9)':y='30+20*sin(n*1.3)'", "-pix_fmt", "yuv420p", video);
        var shaky = await Call("video.shake", new JsonObject { ["path"] = video });
        Assert.True(shaky["result"]!["shake"]!.GetValue<double>() > 0.4);
        var still = Path.Combine(_dir, "still.mp4");
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=4", "-pix_fmt", "yuv420p", still);
        var calm = await Call("video.shake", new JsonObject { ["path"] = still });
        Assert.False(calm["result"]!["shaky"]!.GetValue<bool>());
    }
}
