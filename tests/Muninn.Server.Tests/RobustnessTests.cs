using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>
/// The library and the project files as they really are: damaged, empty, renamed, moved, cut short, open twice. Fixtures are made here with ffmpeg
/// (the same kinds as the review corpus, make-corpus.sh), small enough to run in seconds.
/// </summary>
public sealed class RobustnessTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly AppMethods _methods;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-robust-tests-" + Guid.NewGuid().ToString("N"));

    public RobustnessTests()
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
        _methods.ReleaseLocks();
        foreach (var file in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        foreach (var dir in Directory.EnumerateDirectories(_dir, "*", SearchOption.AllDirectories))
        {
            new DirectoryInfo(dir).Attributes = FileAttributes.Normal;
            Chmod(dir, "755");
        }

        // A background ffmpeg that was cancelled with the test can still hold a .part file for a moment; Windows will not delete an open file.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(_dir, true);
                return;
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void Run(string tool, params string[] args)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{tool} failed: {err}");
    }

    private static void Ffmpeg(params string[] args)
    {
        Run("ffmpeg", new[] { "-v", "error", "-y" }.Concat(args).ToArray());
    }

    private static void Chmod(string path, string mode)
    {
        Run("chmod", mode, path);
    }

    private string Photo(string dir, string name, string color = "red")
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        Ffmpeg("-f", "lavfi", "-i", $"color=c={color}:s=640x480:d=1", "-frames:v", "1", path);
        return path;
    }

    private string Video(string dir, string name, double seconds, bool audioOnly = false)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        var s = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (audioOnly)
        {
            Ffmpeg("-f", "lavfi", "-i", $"sine=frequency=440:duration={s}", "-c:a", "aac", path);
        }
        else
        {
            Ffmpeg("-f", "lavfi", "-i", $"testsrc=s=320x240:r=25:d={s}", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-preset", "ultrafast", path);
        }

        return path;
    }

    private string Song(string name, double seconds)
    {
        var path = Path.Combine(_dir, name);
        Ffmpeg("-f", "lavfi", "-i", $"sine=frequency=330:duration={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}", path);
        return path;
    }

    private string Garbage(string dir, string name, int bytes = 4096)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        var data = new byte[bytes];
        new Random(7).NextBytes(data);
        File.WriteAllBytes(path, data);
        return path;
    }

    private async Task<JsonObject> Call(string method, JsonNode? p, AppMethods? other = null)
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

    private static string ErrorCode(JsonObject reply)
    {
        Assert.True(reply["error"] is not null, "expected an error: " + reply.ToJsonString());
        return reply["error"]!["data"]!["code"]!.GetValue<string>();
    }

    private async Task<Project> NewProject(string folder, params string[] songs)
    {
        var reply = await Call("project.new", new JsonObject { ["mediaFolder"] = folder, ["songs"] = new JsonArray(songs.Select(s => (JsonNode)s).ToArray()), ["useAi"] = false });
        return FromReply(reply);
    }

    [Fact]
    public async Task One_bad_file_never_stops_the_film_and_every_skipped_file_is_listed_with_its_reason()
    {
        var media = Path.Combine(_dir, "media");
        Photo(media, "good1.jpg", "red");
        Photo(media, "good2.jpg", "blue");
        File.WriteAllBytes(Path.Combine(media, "cero_bytes.jpg"), Array.Empty<byte>());
        Garbage(media, "basura.mp4");
        Garbage(media, "basura.heic");
        File.WriteAllText(Path.Combine(media, "texto.jpg"), "this is plain text, not a picture\n");
        Video(media, "solo_audio.mp4", 2, audioOnly: true);
        Video(media, "corto_0.3s.mp4", 0.3);
        var song = Song("song.mp3", 20);
        var bad = Garbage(_dir, "basura.mp3");

        var reply = await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(song, bad), ["useAi"] = false });
        var project = FromReply(reply);
        var sources = project.Films[0].Tracks.Visual.Select(c => Path.GetFileName(c.Source)).ToList();
        Assert.Contains("good1.jpg", sources);
        Assert.Contains("good2.jpg", sources);
        Assert.DoesNotContain("texto.jpg", sources);
        Assert.DoesNotContain("corto_0.3s.mp4", sources);

        var skipped = reply["result"]!["skipped"]!.AsArray().ToDictionary(s => s!["name"]!.GetValue<string>(), s => s!["reason"]!.GetValue<string>());
        Assert.Equal("empty-file", skipped["cero_bytes.jpg"]);
        Assert.Equal("unreadable", skipped["basura.mp4"]);
        Assert.Equal("unreadable", skipped["basura.heic"]);
        Assert.Equal("unreadable", skipped["texto.jpg"]);
        Assert.Equal("audio-only", skipped["solo_audio.mp4"]);
        Assert.Equal("too-short", skipped["corto_0.3s.mp4"]);
        Assert.Equal("unreadable-song", skipped["basura.mp3"]);
        Assert.All(reply["result"]!["skipped"]!.AsArray(), s => Assert.False(string.IsNullOrWhiteSpace(s!["message"]!.GetValue<string>())));

        // the unusable photos and videos also stay in the film's "Fuera" list, songs do not
        var excluded = project.Films[0].Excluded.ToDictionary(e => Path.GetFileName(e.Source), e => e.Reasons);
        Assert.Contains("unreadable", excluded["basura.mp4"]);
        Assert.False(excluded.ContainsKey("basura.mp3"));
        Assert.Single(project.Films[0].Tracks.Audio.Where(t => t.Kind == AudioTrackKind.Music).SelectMany(t => t.Songs));

        // the preview of that film opens
        var preview = await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320, ["deferAudio"] = true });
        Assert.True(preview["error"] is null, preview.ToJsonString());
    }

    [Fact]
    public async Task A_folder_where_nothing_can_be_read_or_no_readable_song_gets_a_plain_error()
    {
        var media = Path.Combine(_dir, "bad");
        Garbage(media, "a.jpg");
        Garbage(media, "b.mp4");
        var song = Song("song.mp3", 10);
        var reply = await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(song), ["useAi"] = false });
        Assert.Equal("no-usable-media", ErrorCode(reply));
        Assert.DoesNotContain("ffprobe", reply["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var good = Path.Combine(_dir, "good");
        Photo(good, "a.jpg");
        var noSong = await Call("project.new", new JsonObject { ["mediaFolder"] = good, ["songs"] = new JsonArray(Garbage(_dir, "x.mp3"), Path.Combine(_dir, "gone.mp3")), ["useAi"] = false });
        Assert.Equal("no-songs", ErrorCode(noSong));
    }

    [Fact]
    public async Task A_live_photo_is_one_memory_the_photo_stays_and_its_short_video_is_left_out()
    {
        var media = Path.Combine(_dir, "iphone");
        Photo(media, "IMG_0001.jpg", "red");
        Video(media, "IMG_0001.mov", 2);
        Photo(media, "IMG_0002.jpg", "blue");
        Video(media, "paseo.mp4", 2);
        var project = await NewProject(media, Song("s.mp3", 20));
        var sources = project.Films[0].Tracks.Visual.Select(c => Path.GetFileName(c.Source)).ToList();
        Assert.Contains("IMG_0001.jpg", sources);
        Assert.DoesNotContain("IMG_0001.mov", sources);
        Assert.Contains("paseo.mp4", sources);
        Assert.Contains(project.Films[0].Excluded, e => Path.GetFileName(e.Source) == "IMG_0001.mov" && e.Reasons.Contains("live-photo"));
        Assert.Equal("live-photo", Muninn.Core.Directing.ExcludedReasons.Describe("live-photo").Code);
    }

    [Fact]
    public async Task A_missing_song_plays_as_silence_in_the_preview()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var song = Song("cancion.mp3", 8);
        var project = WithSong(ProjectOf((photo, ClipKind.Photo), (photo, ClipKind.Photo)), song, 6);
        File.Delete(song);
        var preview = await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320 });
        Assert.True(preview["error"] is null, preview.ToJsonString());
        Assert.Equal(new[] { song }, preview["result"]!["missing"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.True(File.Exists(preview["result"]!["audio"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Gps_with_a_zero_denominator_is_no_gps_and_never_breaks_the_reply()
    {
        var media = Path.Combine(_dir, "media");
        var photo = Photo(media, "gps_division_cero.jpg");
        Photo(media, "other.jpg", "blue");
        try
        {
            Run("exiv2", "-M", "set Exif.GPSInfo.GPSLatitude Rational 43/0 0/0 0/0", "-M", "set Exif.GPSInfo.GPSLatitudeRef N", "-M", "set Exif.GPSInfo.GPSLongitude Rational 5/1 0/1 0/1", "-M", "set Exif.GPSInfo.GPSLongitudeRef W", photo);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return; // exiv2 not installed
        }

        var reply = await Call("project.new", new JsonObject { ["mediaFolder"] = media, ["songs"] = new JsonArray(Song("s.mp3", 10)), ["useAi"] = true });
        Assert.True(reply["error"] is null, reply.ToJsonString());
    }

    [Fact]
    public void Numbers_that_are_not_finite_are_written_as_zero_or_null()
    {
        var json = JsonSerializer.Serialize(new { a = double.PositiveInfinity, b = (double?)double.NaN, c = 1.5, d = float.NegativeInfinity }, RpcJson.Options);
        Assert.Equal("""{"a":0,"c":1.5,"d":0}""", json.Replace("\"b\":null,", string.Empty, StringComparison.Ordinal));
        Assert.False(Muninn.Analysis.Pipeline.MediaMetadata.IsValidCoordinate(double.PositiveInfinity, 0));
        Assert.False(Muninn.Analysis.Pipeline.MediaMetadata.IsValidCoordinate(999, 0));
        Assert.Null(Muninn.Analysis.Pipeline.MediaMetadata.ParseIso6709("+999.0000-005.8482/"));
        Assert.NotNull(Muninn.Analysis.Pipeline.MediaMetadata.ParseIso6709("+43.5530-005.8482+012.000/"));
    }

    private Project ProjectOf(params (string Source, ClipKind Kind)[] clips)
    {
        var visual = clips.Select((c, i) => new Clip
        {
            Id = $"c{i + 1:D3}",
            Kind = c.Kind,
            Source = c.Source,
            // the sizes of `Photo` and `Video`
            SourceWidth = c.Kind == ClipKind.Video ? 320 : 640,
            SourceHeight = c.Kind == ClipKind.Video ? 240 : 480,
            Duration = 3,
            Fit = FitMode.Cover,
            Transition = i < clips.Length - 1 ? new Transition { Name = "fade", Duration = 0.5 } : null,
        }).ToList();
        return new Project { Name = "Prueba", Films = new List<Film> { new() { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = visual } } } };
    }

    private static Project WithSong(Project project, string song, double seconds)
    {
        var music = new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = song, Duration = seconds } } };
        return project with { Films = project.Films.Select(f => f with { Tracks = f.Tracks with { Audio = new List<AudioTrack> { music } } }).ToList() };
    }

    [Fact]
    public async Task Missing_files_open_with_placeholders_and_relink_finds_them_in_the_new_folder()
    {
        var media = Path.Combine(_dir, "fotos");
        var a = Photo(media, "a.jpg", "red");
        var b = Photo(Path.Combine(media, "dia2"), "b.jpg", "blue");
        var v = Video(media, "clip.mp4", 2);
        var song = Song("cancion.mp3", 12);
        var project = WithSong(ProjectOf((a, ClipKind.Photo), (b, ClipKind.Photo), (v, ClipKind.Video)), song, 9);
        var path = Path.Combine(_dir, "proyecto.muninn.json");
        project.Save(path);

        // the photos folder is renamed and the song deleted
        var moved = Path.Combine(_dir, "fotos-movidas");
        Directory.Move(media, moved);
        File.Delete(song);

        var opened = await Call("project.open", new JsonObject { ["path"] = path });
        Assert.True(opened["error"] is null, opened.ToJsonString());
        Assert.Equal(4, opened["result"]!["missing"]!.AsArray().Count);

        var preview = await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(FromReply(opened)), ["width"] = 320 });
        Assert.True(preview["error"] is null, preview.ToJsonString());
        Assert.Equal(4, preview["result"]!["missing"]!.AsArray().Count);
        Assert.Equal(3, preview["result"]!["thumbnails"]!.AsObject().Count);

        // exporting refuses before drawing anything, naming the files
        var render = await Call("render.start", new JsonObject { ["project"] = ProjectNode(FromReply(opened)), ["out"] = Path.Combine(_dir, "out", "film.mp4") });
        Assert.Equal("missing-files", ErrorCode(render));
        Assert.Equal(4, render["error"]!["data"]!["files"]!.AsArray().Count);
        Assert.False(Directory.Exists(Path.Combine(_dir, "out", "work")));

        var relinked = await Call("project.relink", new JsonObject { ["project"] = ProjectNode(FromReply(opened)), ["folder"] = moved });
        Assert.Equal(3, relinked["result"]!["relinked"]!.GetValue<int>());
        var still = relinked["result"]!["missing"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(new[] { song }, still);
        var fixedProject = FromReply(relinked);
        Assert.Equal(Path.Combine(moved, "dia2", "b.jpg"), fixedProject.Films[0].Tracks.Visual[1].Source);
    }

    [Fact]
    public async Task A_muninn_tells_where_its_missing_files_were_and_relinks_them_folder_by_folder()
    {
        var media = Path.Combine(_dir, "trip", "fotos");
        var a = Photo(media, "IMG_0001.jpg", "red");
        var b = Photo(media, "IMG_0002.jpg", "blue");
        var v = Video(media, "clip.mp4", 2);
        var song = Song("cancion.mp3", 12);
        var saved = Path.Combine(_dir, "trip", "viaje.muninn");
        WithSong(ProjectOf((a, ClipKind.Photo), (b, ClipKind.Photo), (v, ClipKind.Video)), song, 9).Save(saved);

        // the project goes alone to another folder, and the photos to two others, next to different ones with the same names
        var path = Path.Combine(_dir, "docs", "viaje.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Move(saved, path);
        var first = Path.Combine(_dir, "disk1");
        var second = Path.Combine(_dir, "disk2");
        File.SetLastWriteTimeUtc(Photo(first, "IMG_0002.jpg", "green"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(second);
        File.Move(a, Path.Combine(first, "IMG_0001.jpg"));
        File.Move(b, Path.Combine(second, "IMG_0002.jpg"));
        File.Move(v, Path.Combine(second, "renamed.mp4"));

        var opened = (await Call("project.open", new JsonObject { ["path"] = path }))["result"]!;
        var missing = opened["missing"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(3, missing.Count);
        Assert.Equal(4, opened["mediaTotal"]!.GetValue<int>());
        Assert.Equal(new[] { a, b, v }, missing.Select(m => opened["lastPlaces"]![m]?.GetValue<string>() ?? m));

        JsonObject Ask(JsonNode project, string folder) => new() { ["project"] = project.DeepClone(), ["folder"] = folder, ["path"] = path, ["includePlan"] = false };
        var one = (await Call("project.relink", Ask(opened["project"]!, first)))["result"]!;
        Assert.Equal(Path.Combine(first, "IMG_0001.jpg"), Assert.Single(one["found"]!.AsObject()).Value!.GetValue<string>());
        Assert.Equal(missing.Skip(1), one["missing"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("different", one["doubts"]![missing[1]]!.GetValue<string>());

        var two = (await Call("project.relink", Ask(one["project"]!, second)))["result"]!;
        Assert.Empty(two["missing"]!.AsArray());
        var clips = two["project"]!["films"]![0]!["tracks"]!["visual"]!.AsArray().Select(c => c!["source"]!.GetValue<string>());
        Assert.Equal(new[] { Path.Combine(first, "IMG_0001.jpg"), Path.Combine(second, "IMG_0002.jpg"), Path.Combine(second, "renamed.mp4") }, clips);
    }

    [Fact]
    public async Task In_an_old_project_a_picture_of_another_size_or_a_shorter_song_is_not_the_missing_one()
    {
        var media = Path.Combine(_dir, "fotos");
        var a = Photo(media, "IMG_0001.jpg");
        var song = Song("cancion.mp3", 12);
        var path = Path.Combine(_dir, "viejo.muninn.json");
        var project = WithSong(ProjectOf((a, ClipKind.Photo)), song, 9);
        project.Save(path);
        Directory.Delete(media, true);
        File.Delete(song);

        var other = Path.Combine(_dir, "otra");
        Directory.CreateDirectory(other);
        Ffmpeg("-f", "lavfi", "-i", "color=c=red:s=800x600:d=1", "-frames:v", "1", Path.Combine(other, "IMG_0001.jpg"));
        Ffmpeg("-f", "lavfi", "-i", "sine=frequency=330:duration=4", Path.Combine(other, "cancion.mp3"));
        var opened = (await Call("project.open", new JsonObject { ["path"] = path }))["result"]!;
        JsonObject Ask() => new() { ["project"] = opened["project"]!.DeepClone(), ["folder"] = other, ["path"] = path };
        var wrong = (await Call("project.relink", Ask()))["result"]!;
        Assert.Empty(wrong["found"]!.AsObject());
        Assert.Equal(2, wrong["doubts"]!.AsObject().Count);

        Photo(Path.Combine(other, "buenas"), "IMG_0001.jpg");
        Ffmpeg("-f", "lavfi", "-i", "sine=frequency=330:duration=12", Path.Combine(other, "buenas", "cancion.mp3"));
        Assert.Empty((await Call("project.relink", Ask()))["result"]!["missing"]!.AsArray());
    }

    [Fact]
    public void Paths_inside_the_project_folder_are_relative_so_project_and_photos_can_move_together()
    {
        var root = Path.Combine(_dir, "viaje");
        var photo = Photo(Path.Combine(root, "fotos"), "a.jpg");
        var outside = Photo(Path.Combine(_dir, "otras"), "b.jpg");
        var path = Path.Combine(root, "viaje.muninn.json");
        ProjectOf((photo, ClipKind.Photo), (outside, ClipKind.Photo)).Save(path);
        var text = File.ReadAllText(path);
        Assert.Contains("\"./fotos/a.jpg\"", text, StringComparison.Ordinal);
        // Paths outside the project folder stay absolute (JSON-escaped, so backslashes are doubled on Windows).
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(outside), text, StringComparison.Ordinal);

        var elsewhere = Path.Combine(_dir, "disco-externo", "viaje");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        Directory.Move(root, elsewhere);
        var loaded = Project.Load(Path.Combine(elsewhere, "viaje.muninn.json"));
        Assert.Equal(Path.Combine(elsewhere, "fotos", "a.jpg"), loaded.Films[0].Tracks.Visual[0].Source);
        Assert.Equal(outside, loaded.Films[0].Tracks.Visual[1].Source);
    }

    [Fact]
    public void Only_the_project_file_moved_still_finds_the_photos_where_it_was_saved()
    {
        var root = Path.Combine(_dir, "viaje");
        var photo = Photo(Path.Combine(root, "fotos"), "a.jpg");
        var path = Path.Combine(root, "viaje.muninn.json");
        ProjectOf((photo, ClipKind.Photo)).Save(path);
        var copy = Path.Combine(_dir, "copia.muninn.json");
        File.Copy(path, copy);
        Assert.Equal(photo, Project.Load(copy).Films[0].Tracks.Visual[0].Source);
    }

    [Fact]
    public async Task Saves_are_atomic_keep_backups_and_a_cut_project_opens_from_the_last_backup()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var path = Path.Combine(_dir, "p.muninn.json");
        var first = ProjectOf((photo, ClipKind.Photo));
        first.Save(path);
        first.Save(path);
        Assert.Single(ProjectStore.Backups(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        // a power cut in the middle of a write: half a file
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text[..(text.Length / 2)]);
        var opened = await Call("project.open", new JsonObject { ["path"] = path });
        Assert.True(opened["error"] is null, opened.ToJsonString());
        Assert.NotNull(opened["result"]!["recoveredFrom"]);
        Assert.Equal(photo, FromReply(opened).Films[0].Tracks.Visual[0].Source);

        // no backup and not JSON: a plain error, not the parser's text
        var junk = Path.Combine(_dir, "junk.muninn.json");
        File.WriteAllText(junk, "{\"films\": [");
        var bad = await Call("project.open", new JsonObject { ["path"] = junk });
        Assert.Equal("project-invalid", ErrorCode(bad));
        Assert.DoesNotContain("LineNumber", bad["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void Backups_are_capped()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var path = Path.Combine(_dir, "p.muninn.json");
        var project = ProjectOf((photo, ClipKind.Photo));
        project.Save(path);
        var dir = Path.Combine(_dir, ProjectStore.BackupFolder);
        Directory.CreateDirectory(dir);
        for (var i = 0; i < 15; i++)
        {
            var old = Path.Combine(dir, $"p.muninn.json.2020010{i % 10}-0000{i:D2}.bak");
            File.WriteAllText(old, "{}");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1 - i));
        }

        project.Save(path);
        Assert.Equal(ProjectStore.BackupsKept, ProjectStore.Backups(path).Count);
    }

    [Fact]
    public void Absurd_values_are_brought_into_range_on_loading()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var path = Path.Combine(_dir, "p.muninn.json");
        var project = ProjectOf((photo, ClipKind.Photo), (photo, ClipKind.Video));
        project = project with { Films = project.Films.Select(f => f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select((c, i) => i == 0 ? c with { Duration = 1e9 } : c with { In = 1e12, Speed = 0 }).ToList() } }).ToList() };
        project.Save(path);
        var loaded = Project.Load(path).Films[0].Tracks.Visual;
        Assert.Equal(ProjectSanitizer.MaxStillSeconds, loaded[0].Duration);
        Assert.Equal(ProjectSanitizer.MaxSourceOffset, loaded[1].In);
        Assert.Equal(0.1, loaded[1].Speed);
    }

    [Fact]
    public async Task Two_windows_on_the_same_project_the_second_is_told_and_a_crashed_lock_is_taken_over()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var path = Path.Combine(_dir, "p.muninn.json");
        ProjectOf((photo, ClipKind.Photo)).Save(path);
        Assert.True((await Call("project.open", new JsonObject { ["path"] = path }))["error"] is null);
        Assert.True(File.Exists(AppMethods.LockPathFor(path)));

        var otherLines = new List<string>();
        var otherRpc = new RpcDispatcher(line => otherLines.Add(line));
        var other = new AppMethods(Path.Combine(_dir, "cache2"));
        other.Register(otherRpc);
        await otherRpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "project.open", ["params"] = new JsonObject { ["path"] = path } }.ToJsonString());
        var refused = JsonNode.Parse(otherLines.Last())!.AsObject();
        Assert.Equal("project-locked", ErrorCode(refused));
        Assert.Contains("otra ventana", refused["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        // saving over it is refused too
        await otherRpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "project.save", ["params"] = new JsonObject { ["path"] = path, ["project"] = ProjectNode(ProjectOf((photo, ClipKind.Photo))) } }.ToJsonString());
        Assert.Equal("project-locked", ErrorCode(JsonNode.Parse(otherLines.Last())!.AsObject()));

        // the first window closes: the second can open it
        _methods.ReleaseLocks();
        Assert.False(File.Exists(AppMethods.LockPathFor(path)));
        await otherRpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 3, ["method"] = "project.open", ["params"] = new JsonObject { ["path"] = path } }.ToJsonString());
        Assert.Null(JsonNode.Parse(otherLines.Last())!["error"]);
        other.ReleaseLocks();

        // a lock left by a Muninn that crashed (its process is gone) does not block
        File.WriteAllText(AppMethods.LockPathFor(path), JsonSerializer.Serialize(new { Pid = 999_999_999, Host = Environment.MachineName, Instance = "gone", Since = DateTimeOffset.Now }));
        var third = new AppMethods(Path.Combine(_dir, "cache3"));
        var thirdLines = new List<string>();
        var thirdRpc = new RpcDispatcher(line => thirdLines.Add(line));
        third.Register(thirdRpc);
        await thirdRpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "project.open", ["params"] = new JsonObject { ["path"] = path } }.ToJsonString());
        Assert.Null(JsonNode.Parse(thirdLines.Last())!["error"]);
        third.ReleaseLocks();
    }

    [Fact]
    public async Task Songs_are_answered_one_by_one_and_a_damaged_one_is_marked()
    {
        var good = Song("good.mp3", 5);
        var bad = Garbage(_dir, "basura.mp3");
        File.WriteAllBytes(Path.Combine(_dir, "cero.mp3"), Array.Empty<byte>());
        var reply = await Call("media.songs", new JsonObject { ["files"] = new JsonArray(good, bad, Path.Combine(_dir, "cero.mp3"), Path.Combine(_dir, "gone.mp3")) });
        var songs = reply["result"]!["songs"]!.AsArray();
        Assert.Equal(4, songs.Count);
        Assert.Null(songs[0]!["error"]);
        Assert.True(songs[0]!["duration"]!.GetValue<double>() > 4.5);
        Assert.Equal("unreadable-song", songs[1]!["errorCode"]!.GetValue<string>());
        Assert.Equal("unreadable-song", songs[2]!["errorCode"]!.GetValue<string>());
        Assert.Equal("missing-song", songs[3]!["errorCode"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_export_that_cannot_be_written_fails_before_drawing_with_a_plain_reason()
    {
        var photo = Photo(Path.Combine(_dir, "media"), "a.jpg");
        var project = WithSong(ProjectOf((photo, ClipKind.Photo)), Song("s.mp3", 5), 3);
        var longName = string.Concat(Enumerable.Repeat("ñandú😀", 40)) + ".mp4";
        var tooLong = await Call("render.start", new JsonObject { ["project"] = ProjectNode(project), ["out"] = Path.Combine(_dir, "out", longName) });
        Assert.Equal("name-too-long", ErrorCode(tooLong));

        if (Environment.UserName == "root" || OperatingSystem.IsWindows())
        {
            return; // root writes anywhere; Windows has no POSIX modes to take the write right away
        }

        var ro = Path.Combine(_dir, "ro-out");
        Directory.CreateDirectory(ro);
        Chmod(ro, "555");
        var denied = await Call("render.start", new JsonObject { ["project"] = ProjectNode(project), ["out"] = Path.Combine(ro, "film.mp4") });
        Assert.Equal("cannot-write", ErrorCode(denied));
        Assert.Contains("ro-out", denied["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("Access to the path", denied["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void Error_catalogue_turns_internal_failures_into_plain_spanish()
    {
        var tool = new Muninn.Core.Processing.ToolFailedException("ffmpeg", 69, "ffmpeg -i /a/texto.jpg out.png", "No JPEG data found in image", "/a/texto.jpg");
        var e = ErrorCatalog.Translate(tool);
        var data = Assert.IsType<ErrorData>(e.Data);
        Assert.Equal("missing-file", data.Code); // /a/texto.jpg does not exist
        Assert.Contains("ffmpeg -i", data.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("ffmpeg", e.Message, StringComparison.Ordinal);

        var existing = Photo(Path.Combine(_dir, "m"), "x.jpg");
        var processing = ErrorCatalog.Translate(new Muninn.Core.Processing.ToolFailedException("ffmpeg", 1, "ffmpeg -i " + existing, "Invalid data", existing));
        Assert.Equal("processing-failed", ((ErrorData)processing.Data!).Code);
        Assert.Contains("x.jpg", processing.Message, StringComparison.Ordinal);

        Assert.Equal("cannot-write", ((ErrorData)ErrorCatalog.Translate(new UnauthorizedAccessException("Access to the path '/ro/out/work' is denied.")).Data!).Code);
        Assert.Equal("disk-full", ((ErrorData)ErrorCatalog.Translate(new IOException("No space left on device : '/x'")).Data!).Code);
        Assert.Equal("out-of-memory", ((ErrorData)ErrorCatalog.Translate(new InvalidOperationException("onnxruntime BFCArena::AllocateRawInternal Failed to allocate memory for requested buffer of size 16777216")).Data!).Code);
        Assert.Equal("missing-file", ((ErrorData)ErrorCatalog.Translate(new FileNotFoundException("Could not find file '/a/b.jpg'.", "/a/b.jpg")).Data!).Code);
        Assert.Equal("internal", ((ErrorData)ErrorCatalog.Translate(new NullReferenceException()).Data!).Code);
        Assert.All(ErrorCatalog.All.Values, m => Assert.DoesNotMatch("[A-Z][a-z]+ (failed|not found|is missing)", m));
    }

    [Fact]
    public async Task Cancelling_is_reported_as_cancelled_with_its_code()
    {
        _rpc.Register("test.slowtool", async ctx =>
        {
            await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("sleep", new[] { "30" }, null, ctx.Cancellation);
            return null;
        });
        var call = _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":5,"method":"test.slowtool"}""");
        await Task.Delay(300);
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","method":"$/cancel","params":{"id":5}}""");
        await call.WaitAsync(TimeSpan.FromSeconds(10));
        JsonObject reply;
        lock (_lines)
        {
            reply = JsonNode.Parse(_lines.Last())!.AsObject();
        }

        Assert.Equal(-32800, reply["error"]!["code"]!.GetValue<int>());
        Assert.Equal("cancelled", reply["error"]!["data"]!["code"]!.GetValue<string>());
        Assert.Equal("Cancelado.", reply["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Shutting_down_cancels_every_request_in_flight()
    {
        _rpc.Register("test.slowtool", async ctx =>
        {
            await Muninn.Core.Processing.ProcessRunner.RunAsync("sleep", new[] { "60" }, cancellationToken: ctx.Cancellation);
            return null;
        });
        var call = _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":9,"method":"test.slowtool"}""");
        await Task.Delay(300);
        Assert.Equal(1, _rpc.CancelAll());
        await call.WaitAsync(TimeSpan.FromSeconds(10));
        lock (_lines)
        {
            Assert.Equal(-32800, JsonNode.Parse(_lines.Last())!["error"]!["code"]!.GetValue<int>());
        }
    }
}

/// <summary>Runs alone: killing every child of the test process would kill the ffmpeg of other tests running in parallel.</summary>
[CollectionDefinition("children", DisableParallelization = true)]
public sealed class ChildrenCollection
{
}

[Collection("children")]
public sealed class ChildProcessTests
{
    [Fact]
    public async Task Kill_all_stops_every_tool_still_running()
    {
        var running = Muninn.Core.Processing.ProcessRunner.RunAsync("sleep", new[] { "60" });
        await Task.Delay(300);
        Assert.True(Muninn.Core.Processing.ChildProcesses.Count >= 1);
        Assert.True(Muninn.Core.Processing.ChildProcesses.KillAll() >= 1);
        var result = await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEqual(0, result.ExitCode);
        Assert.Equal(0, Muninn.Core.Processing.ChildProcesses.Count);
    }
}
