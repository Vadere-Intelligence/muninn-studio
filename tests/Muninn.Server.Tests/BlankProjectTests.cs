using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>«Empezar desde cero»: <c>project.blank</c>, a film made by hand that may have no scenes, and what the rest of the server does with it.</summary>
public sealed class BlankProjectTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-blank-tests-" + Guid.NewGuid().ToString("N"));

    public BlankProjectTests()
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

    private static void Ffmpeg(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y" }.Concat(args))
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private string Photo(string folder, string name, string color, DateTime taken)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        Ffmpeg("-f", "lavfi", "-i", $"color=c={color}:s=640x480:d=1", "-frames:v", "1", path);
        File.SetLastWriteTimeUtc(path, taken);
        return path;
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p };
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(request.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last())!.AsObject();
        }
    }

    private static JsonNode ProjectNode(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    private static Project FromReply(JsonObject reply)
    {
        Assert.True(reply["error"] is null, reply.ToJsonString());
        return JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    private async Task<Project> Blank(JsonObject? p = null)
    {
        return FromReply(await Call("project.blank", p ?? new JsonObject { ["useAi"] = false }));
    }

    [Fact]
    public async Task Blank_without_a_folder_is_an_empty_film_made_by_hand()
    {
        var project = await Blank(new JsonObject { ["name"] = "  Vacaciones  ", ["useAi"] = false });
        var film = Assert.Single(project.Films);
        Assert.True(film.Manual);
        Assert.Empty(film.Tracks.Visual);
        Assert.Equal("Vacaciones", project.Name);
        Assert.False(film.Intro?.Enabled ?? false);
        Assert.Null(film.Theme);
        Assert.Empty(film.Tracks.Audio.SelectMany(a => a.Songs));
        Assert.Equal(BlankProject.PhotoSeconds, film.Timing.PhotoSeconds.Seconds);
        Assert.False(film.Timing.SnapToBeat);
        Assert.Equal((1920, 1080), (project.Output.Width, project.Output.Height));
    }

    [Fact]
    public async Task Blank_takes_the_default_name_and_the_shape_asked()
    {
        var project = await Blank(new JsonObject { ["aspect"] = "9:16", ["useAi"] = false });
        Assert.Equal("Mi película", project.Name);
        Assert.True(project.Output.Height > project.Output.Width);
    }

    [Fact]
    public async Task An_empty_film_made_by_hand_can_be_edited_and_previewed()
    {
        var project = await Blank();
        var updated = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["useAi"] = false }));
        Assert.Empty(updated.Films[0].Tracks.Visual);
        var preview = await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(updated), ["width"] = 320, ["deferAudio"] = true });
        Assert.True(preview["error"] is null, preview.ToJsonString());
        Assert.Empty(preview["result"]!["plan"]!["clips"]!.AsArray());
        if (preview["result"]!["audioPending"]?.GetValue<string>() is { } pending)
        {
            // the silent sound of an empty film is made like any other
            var audio = await Call("preview.audio", new JsonObject { ["path"] = pending });
            Assert.True(audio["error"] is null, audio.ToJsonString());
        }
    }

    [Fact]
    public async Task The_big_photo_editor_gets_one_photo_alone_at_the_size_it_is_looked_at()
    {
        var folder = Path.Combine(_dir, "big");
        Ffmpeg("-f", "lavfi", "-i", "color=c=red:s=3000x2000:d=1", "-frames:v", "1", Path.Combine(Directory.CreateDirectory(folder).FullName, "a.jpg"));
        Photo(folder, "b.jpg", "blue", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var project = FromReply(await Call("project.blank", new JsonObject { ["mediaFolder"] = folder, ["useAi"] = false }));
        var clip = project.Films[0].Tracks.Visual.First(c => c.Source.EndsWith("a.jpg", StringComparison.Ordinal));
        var reply = await Call("preview.detail", new JsonObject { ["project"] = ProjectNode(project), ["clipId"] = clip.Id, ["width"] = 2560 });
        Assert.True(reply["error"] is null, reply.ToJsonString());
        var plan = reply["result"]!["plan"]!;
        Assert.Equal(2560, plan["width"]!.GetValue<int>());
        var only = Assert.Single(plan["clips"]!.AsArray());
        Assert.Equal(clip.Id, only!["id"]!.GetValue<string>());
        // the photo is made at that size, not at the 1280 pixels of the film's preview
        Assert.True(only["assetWidth"]!.GetValue<int>() > 1280, only.ToJsonString());

        var none = await Call("preview.detail", new JsonObject { ["project"] = ProjectNode(project), ["clipId"] = "nope", ["width"] = 2560 });
        Assert.NotNull(none["error"]);
    }

    [Fact]
    public async Task A_folder_added_from_the_editor_leaves_out_what_it_cannot_read_like_starting_from_scratch()
    {
        var project = await Blank();
        var folder = Path.Combine(_dir, "mixed");
        var good = Photo(folder, "a.jpg", "red", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var broken = Path.Combine(folder, "broken.jpg");
        File.WriteAllText(broken, "not a photo");

        // picked one by one, a file that cannot be read fails the call, as before
        var strict = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(good, broken), ["useAi"] = false });
        Assert.NotNull(strict["error"]);

        var reply = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(good, broken), ["useAi"] = false, ["skipUnusable"] = true });
        var added = FromReply(reply);
        Assert.Single(added.Films[0].Tracks.Visual);
        Assert.Equal(1, reply["result"]!["added"]!.GetValue<int>());
        var skipped = Assert.Single(reply["result"]!["skipped"]!.AsArray());
        Assert.Equal(broken, skipped!["file"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_empty_automatic_film_is_still_refused()
    {
        var project = await Blank();
        var automatic = project with { Films = project.Films.Select(f => f with { Manual = false }).ToList() };
        var reply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(automatic), ["useAi"] = false });
        Assert.NotNull(reply["error"]);
    }

    [Fact]
    public async Task Exporting_an_empty_film_says_there_is_nothing_to_export()
    {
        var project = await Blank();
        var reply = await Call("render.start", new JsonObject { ["project"] = ProjectNode(project), ["out"] = Path.Combine(_dir, "out.mp4") });
        var error = reply["error"]!;
        Assert.Contains("no tiene escenas", error["message"]!.GetValue<string>());
        Assert.False(File.Exists(Path.Combine(_dir, "out.mp4")));
    }

    [Fact]
    public async Task Photos_added_by_hand_get_a_plain_fade_and_a_fixed_length()
    {
        var folder = Path.Combine(_dir, "added");
        var a = Photo(folder, "a.jpg", "red", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = Photo(folder, "b.jpg", "blue", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var c = Photo(folder, "c.jpg", "green", new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        var project = await Blank();
        var reply = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(c, a, b), ["useAi"] = false });
        var film = FromReply(reply).Films[0];
        Assert.Equal(new[] { a, b, c }, film.Tracks.Visual.Select(x => x.Source).ToArray());
        Assert.All(film.Tracks.Visual.Take(2), x => Assert.Equal(BlankProject.Transition, x.Transition!.Name));
        Assert.Null(film.Tracks.Visual[^1].Transition);
        var plan = reply["result"]!["plan"]!;
        var fps = plan["fps"]!["num"]!.GetValue<double>() / plan["fps"]!["den"]!.GetValue<double>();
        var seconds = plan["duration"]!.GetValue<double>();
        // three photos of 4 s, each fade shared by two of them
        Assert.InRange(seconds, 3 * BlankProject.PhotoSeconds - 0.5, 3 * BlankProject.PhotoSeconds + (2 * BlankProject.TransitionSeconds) + 0.5);
        Assert.True(fps > 0);
    }

    [Fact]
    public async Task A_folder_goes_in_by_date_without_music_and_a_broken_file_is_left_out()
    {
        var folder = Path.Combine(_dir, "trip");
        var late = Photo(folder, "1-late.jpg", "red", new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc));
        var early = Photo(folder, "2-early.jpg", "blue", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        var middle = Photo(folder, "3-middle.jpg", "green", new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc));
        var broken = Path.Combine(folder, "4-broken.jpg");
        File.WriteAllText(broken, "not a picture");
        var reply = await Call("project.blank", new JsonObject { ["mediaFolder"] = folder, ["useAi"] = false });
        var project = FromReply(reply);
        var film = project.Films[0];
        Assert.True(film.Manual);
        Assert.Equal(new[] { early, middle, late }, film.Tracks.Visual.Select(x => x.Source).ToArray());
        Assert.Empty(film.Tracks.Audio.SelectMany(x => x.Songs));
        Assert.False(film.Intro?.Enabled ?? false);
        Assert.Contains(film.Excluded, e => e.Source == broken);
        Assert.Single(reply["result"]!["skipped"]!.AsArray());
    }

    [Fact]
    public async Task Songs_chosen_first_go_to_the_music_track_without_fitting_the_photos()
    {
        var folder = Path.Combine(_dir, "music");
        Photo(folder, "a.jpg", "red", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        Photo(folder, "b.jpg", "blue", new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc));
        var song = Path.Combine(_dir, "song.wav");
        Ffmpeg("-f", "lavfi", "-i", "sine=frequency=330:duration=30", song);
        var reply = await Call("project.blank", new JsonObject { ["mediaFolder"] = folder, ["songs"] = new JsonArray(song), ["useAi"] = false });
        var film = FromReply(reply).Films[0];
        var music = Assert.Single(film.Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music).SelectMany(a => a.Songs));
        Assert.Equal(song, music.File);
        Assert.True(music.Duration > 0);
        // two photos of 4 s: the film is not stretched to the 30 s of the song
        Assert.InRange(reply["result"]!["plan"]!["duration"]!.GetValue<double>(), 6, 11);
    }

    [Fact]
    public async Task A_folder_with_nothing_to_show_is_refused()
    {
        var folder = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(folder);
        var reply = await Call("project.blank", new JsonObject { ["mediaFolder"] = folder, ["useAi"] = false });
        Assert.NotNull(reply["error"]);
    }

    [Fact]
    public void The_manual_flag_is_only_written_when_set()
    {
        var auto = new Film { Id = "f", Name = "x" };
        Assert.DoesNotContain("manual", JsonSerializer.Serialize(auto, RpcJson.Options), StringComparison.Ordinal);
        var manual = BlankProject.Create("x", new OutputSettings());
        var json = JsonSerializer.Serialize(manual, RpcJson.Options);
        Assert.Contains("\"manual\":true", json, StringComparison.Ordinal);
        Assert.True(JsonSerializer.Deserialize<Project>(json, RpcJson.Options)!.Films[0].Manual);
    }
}
