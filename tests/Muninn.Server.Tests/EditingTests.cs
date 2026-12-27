using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Disc;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class EditingTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-edit-tests-" + Guid.NewGuid().ToString("N"));

    public EditingTests()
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

    private string Song(string name, double seconds, string? title = null, string? artist = null)
    {
        var path = Path.Combine(_dir, name);
        var args = new List<string> { "-f", "lavfi", "-i", $"sine=frequency=330:duration={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}" };
        if (title is not null)
        {
            args.AddRange(new[] { "-metadata", $"title={title}", "-metadata", $"artist={artist}" });
        }

        args.Add(path);
        Ffmpeg(args.ToArray());
        return path;
    }

    private string Photo(string name, string color)
    {
        var path = Path.Combine(_dir, name);
        Ffmpeg("-f", "lavfi", "-i", $"color=c={color}:s=640x480:d=1", "-frames:v", "1", path);
        return path;
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p };
        List<string> before;
        lock (_lines)
        {
            before = _lines.ToList();
            _lines.Clear();
        }

        _ = before;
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
        return JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
    }

    private Project Sample(string song, int clips = 4, bool songDurationZero = false)
    {
        var visual = Enumerable.Range(1, clips).Select(i => new Clip
        {
            Id = $"c{i:D3}",
            Kind = ClipKind.Photo,
            Source = $"/x/p{i}.jpg",
            SourceWidth = 640,
            SourceHeight = 480,
            Duration = 5,
            Fit = FitMode.Cover,
            Transition = i < clips ? new Transition { Name = "fade", Duration = 1 } : null,
        }).ToList();
        var music = new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = song, Duration = songDurationZero ? 0 : 20 } } };
        var film = new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = visual, Audio = new List<AudioTrack> { music } } };
        return new Project { Name = "Prueba", Films = new List<Film> { film } };
    }

    [Fact]
    public async Task Songs_reads_the_tags_and_falls_back_to_the_file_name()
    {
        var tagged = Song("a.mp3", 3, "Gymnopédie", "Satie");
        var plain = Song("mi_cancion-nueva.mp3", 2);
        var reply = await Call("media.songs", new JsonObject { ["files"] = new JsonArray(tagged, plain) });
        var songs = reply["result"]!["songs"]!.AsArray();
        Assert.Equal("Gymnopédie", songs[0]!["title"]!.GetValue<string>());
        Assert.Equal("Satie", songs[0]!["artist"]!.GetValue<string>());
        Assert.Equal(3, songs[0]!["duration"]!.GetValue<double>(), 0);
        Assert.Equal("mi cancion nueva", songs[1]!["title"]!.GetValue<string>());
        Assert.Null(songs[1]!["artist"]);
    }

    [Fact]
    public async Task Waveform_returns_peaks_and_duration_and_is_cached()
    {
        var song = Song("w.wav", 4);
        var reply = await Call("media.waveform", new JsonObject { ["file"] = song, ["buckets"] = 50 });
        Assert.Equal(50, reply["result"]!["peaks"]!.AsArray().Count);
        Assert.Equal(4, reply["result"]!["duration"]!.GetValue<double>(), 0);
        Assert.Equal(1.0, reply["result"]!["peaks"]!.AsArray().Max(n => n!.GetValue<double>()), 2);
        var again = await Call("media.waveform", new JsonObject { ["file"] = song, ["buckets"] = 50 });
        Assert.Equal(reply["result"]!.ToJsonString(), again["result"]!.ToJsonString());
    }

    [Fact]
    public async Task Waveform_of_a_clipped_song_with_full_scale_negative_samples_works()
    {
        // a square wave driven far past full scale: the decoder gives runs of -32768
        var clipped = Path.Combine(_dir, "clipped.wav");
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=200:d=2", "-af", "volume=40", "-ac", "1", "-ar", "8000", "-c:a", "pcm_s16le", clipped });
        var reply = await Call("media.waveform", new JsonObject { ["file"] = clipped, ["buckets"] = 20 });
        Assert.Null(reply["error"]);
        Assert.Equal(1.0, reply["result"]!["peaks"]!.AsArray().Max(n => n!.GetValue<double>()), 2);
    }

    [Fact]
    public async Task Waveform_of_an_unreadable_file_is_an_error_and_is_not_cached()
    {
        var bad = Path.Combine(_dir, "bad.wav");
        File.WriteAllText(bad, "this is not audio");
        var reply = await Call("media.waveform", new JsonObject { ["file"] = bad, ["buckets"] = 50 });
        Assert.NotNull(reply["error"]);
        Assert.Null(reply["result"]);
        var cached = Path.Combine(_dir, "cache", "waveforms");
        Assert.True(!Directory.Exists(cached) || Directory.GetFiles(cached).Length == 0);
    }

    [Fact]
    public async Task Song_preview_is_a_copy_inside_the_cache_made_once()
    {
        var song = Song("Jingle Bell Rock #1.mp3", 2);
        var path = (await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]!["path"]!.GetValue<string>();
        Assert.StartsWith(Path.Combine(_dir, "cache"), path);
        Assert.Equal(".mp3", Path.GetExtension(path));
        Assert.Equal(File.ReadAllBytes(song), File.ReadAllBytes(path));
        var made = File.GetLastWriteTimeUtc(path);
        var again = await Call("media.songPreview", new JsonObject { ["file"] = song });
        Assert.Equal(path, again["result"]!["path"]!.GetValue<string>());
        Assert.Equal(made, File.GetLastWriteTimeUtc(path));
    }

    [Theory]
    [InlineData("alac.m4a", "alac")]
    [InlineData("old.wma", "wmav2")]
    public async Task Song_preview_decodes_what_the_interface_cannot_play(string name, string codec)
    {
        var song = Path.Combine(_dir, name);
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=330:d=2", "-c:a", codec, song });
        var path = (await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]!["path"]!.GetValue<string>();
        Assert.Equal("flac", (await Muninn.Core.Media.MediaProbe.ProbeAudioKindAsync(path)).Codec);
        Assert.Equal(2, await Muninn.Core.Media.MediaProbe.ProbeAudioDurationAsync(path), 0);
        var again = await Call("media.songPreview", new JsonObject { ["file"] = song });
        Assert.Equal(path, again["result"]!["path"]!.GetValue<string>());
    }

    [Fact]
    public async Task Song_preview_of_something_without_sound_is_an_error_and_copies_nothing()
    {
        var text = Path.Combine(_dir, "notes.mp3");
        File.WriteAllText(text, "this is not audio");
        Assert.NotNull((await Call("media.songPreview", new JsonObject { ["file"] = text }))["error"]);
        var picture = Path.Combine(_dir, "photo.png");
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=64x64", "-frames:v", "1", picture });
        Assert.NotNull((await Call("media.songPreview", new JsonObject { ["file"] = picture }))["error"]);
        Assert.NotNull((await Call("media.songPreview", new JsonObject { ["file"] = Path.Combine(_dir, "gone.mp3") }))["error"]);
        var cached = Path.Combine(_dir, "cache", "library-preview");
        Assert.True(!Directory.Exists(cached) || Directory.GetFiles(cached).Length == 0);
    }

    [Fact]
    public async Task Song_preview_of_a_read_only_song_is_a_copy_the_cache_can_delete_and_counts_as_used()
    {
        var song = Song("cd.mp3", 2);
        File.SetLastWriteTimeUtc(song, new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetAttributes(song, FileAttributes.ReadOnly);
        try
        {
            var path = (await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]!["path"]!.GetValue<string>();
            Assert.False(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
            Assert.True(Muninn.Core.Processing.CacheFile.LastUsed(new FileInfo(path)) > DateTime.UtcNow.AddMinutes(-5));
            File.SetLastAccessTimeUtc(path, new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            await Call("media.songPreview", new JsonObject { ["file"] = song });
            Assert.True(Muninn.Core.Processing.CacheFile.LastUsed(new FileInfo(path)) > DateTime.UtcNow.AddMinutes(-5));
        }
        finally
        {
            File.SetAttributes(song, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Song_preview_never_copies_a_list_of_files_named_like_a_song()
    {
        Song("real.mp3", 2);
        var list = Path.Combine(_dir, "list.mp3");
        File.WriteAllText(list, "ffconcat version 1.0\nfile real.mp3\n");
        var reply = await Call("media.songPreview", new JsonObject { ["file"] = list });
        if (reply["result"]?["path"]?.GetValue<string>() is { } path)
        {
            Assert.EndsWith("-decoded.flac", path);
        }
    }

    [Fact]
    public async Task Song_preview_follows_a_song_that_changes_on_disk()
    {
        var song = Song("take.mp3", 2);
        var first = (await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]!["path"]!.GetValue<string>();
        File.Delete(song);
        Song("take.mp3", 5);
        var second = (await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]!["path"]!.GetValue<string>();
        Assert.NotEqual(first, second);
        Assert.Equal(File.ReadAllBytes(song), File.ReadAllBytes(second));
    }

    [Fact]
    public async Task Song_preview_asked_for_several_times_at_once_is_one_whole_file()
    {
        var song = Path.Combine(_dir, "many.m4a");
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=330:d=20", "-c:a", "alac", song });
        lock (_lines)
        {
            _lines.Clear();
        }

        await Task.WhenAll(Enumerable.Range(1, 5).Select(id => _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "media.songPreview", ["params"] = new JsonObject { ["file"] = song } }.ToJsonString())));
        var paths = _lines.Select(l => JsonNode.Parse(l)!["result"]?["path"]?.GetValue<string>()).ToList();
        Assert.Equal(5, paths.Count);
        var path = Assert.Single(paths.Distinct())!;
        Assert.Equal(20, await Muninn.Core.Media.MediaProbe.ProbeAudioDurationAsync(path), 0);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!)));
    }

    [Fact]
    public async Task Song_preview_that_is_cancelled_leaves_nothing_half_made_and_can_be_asked_for_again()
    {
        var song = Path.Combine(_dir, "long.m4a");
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "anoisesrc=d=1800:c=pink:r=48000", "-c:a", "alac", song });
        var cache = Path.Combine(_dir, "cache", "library-preview");
        var asked = Call("media.songPreview", new JsonObject { ["file"] = song });
        for (var i = 0; i < 200 && !(Directory.Exists(cache) && Directory.GetFiles(cache, "*.part*").Length > 0); i++)
        {
            await Task.Delay(10);
        }

        await _rpc.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancel\",\"params\":{\"id\":1}}");
        var reply = await asked;

        Assert.NotNull(reply["error"]);
        Assert.Empty(Directory.GetFiles(cache));
        Assert.NotNull((await Call("media.songPreview", new JsonObject { ["file"] = song }))["result"]);
    }

    [Fact]
    public async Task Info_tells_the_kind_and_size()
    {
        var photo = Photo("i.jpg", "red");
        var song = Song("i.wav", 2);
        var p = (await Call("media.info", new JsonObject { ["path"] = photo }))["result"]!;
        Assert.Equal("photo", p["kind"]!.GetValue<string>());
        Assert.Equal(640, p["width"]!.GetValue<int>());
        Assert.Equal(0, p["duration"]!.GetValue<double>());
        var a = (await Call("media.info", new JsonObject { ["path"] = song }))["result"]!;
        Assert.Equal("audio", a["kind"]!.GetValue<string>());
        Assert.Equal(2, a["duration"]!.GetValue<double>(), 0);
    }

    [Fact]
    public async Task Transition_list_has_weights_per_style()
    {
        var list = (await Call("transition.list", new JsonObject()))["result"]!["transitions"]!.AsArray();
        Assert.True(list.Count > 50);
        var fade = list.First(t => t!["name"]!.GetValue<string>() == "fade")!;
        Assert.True(fade["weights"]!["soft"]!.GetValue<double>() > 0);
        Assert.False(fade["banned"]!.GetValue<bool>());
        Assert.Contains(list, t => t!["banned"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Every_transition_has_a_spanish_name_and_a_family()
    {
        var list = (await Call("transition.list", new JsonObject()))["result"]!["transitions"]!.AsArray();
        var families = new[] { "Fundidos", "Deslizamientos", "Zoom", "Formas", "Distorsión", "Efectos", "3D", "Cortinillas", "Mis efectos" };
        Assert.All(list, t =>
        {
            var name = t!["name"]!.GetValue<string>();
            var label = t["labelEs"]!.GetValue<string>();
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.NotEqual(name, label);
            Assert.Contains(t["family"]!.GetValue<string>(), families);
        });
        Assert.Equal("Quemado de película", list.First(t => t!["name"]!.GetValue<string>() == "FilmBurn")!["labelEs"]!.GetValue<string>());
        Assert.Equal(list.Count, list.Select(t => t!["labelEs"]!.GetValue<string>()).Distinct().Count());
    }

    [Fact]
    public async Task Update_normalises_transitions_after_a_move_and_locks_a_duration()
    {
        var song = Song("u.wav", 40);
        var project = Sample(song);
        var clips = project.Films[0].Tracks.Visual.ToList();
        (clips[0], clips[3]) = (clips[3], clips[0]);
        project = project with { Films = new List<Film> { project.Films[0] with { Tracks = project.Films[0].Tracks with { Visual = clips } } } };
        var reply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["durations"] = new JsonObject { ["c002"] = 9.0 }, ["useAi"] = false });
        var result = FromReply(reply);
        var visual = result.Films[0].Tracks.Visual;
        Assert.All(visual.Take(3), c => Assert.NotNull(c.Transition));
        Assert.Null(visual[3].Transition);
        var c2 = visual.First(c => c.Id == "c002");
        Assert.True(c2.DurationLocked);
        Assert.Equal(9.0, Muninn.Core.Directing.ClipTimes.Visible(result.Films[0])[visual.IndexOf(c2)], 1);
        var total = reply["result"]!["plan"]!["duration"]!.GetValue<double>();
        Assert.InRange(total, 19, 21);
        Assert.Equal(4, reply["result"]!["plan"]!["clips"]!.AsArray().Count);
    }

    [Fact]
    public async Task Update_and_retime_leave_the_plan_out_when_the_client_does_not_need_it()
    {
        var song = Song("noplan.wav", 40);
        var project = Sample(song);
        var withPlan = await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["useAi"] = false });
        var withoutPlan = await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["useAi"] = false, ["includePlan"] = false });
        Assert.NotNull(withPlan["result"]!["plan"]);
        Assert.Null(withoutPlan["result"]!["plan"]);
        Assert.Equal(FromReply(withPlan).Films[0].Tracks.Visual.Select(c => c.Id), FromReply(withoutPlan).Films[0].Tracks.Visual.Select(c => c.Id));
        Assert.True(withoutPlan.ToJsonString().Length < withPlan.ToJsonString().Length);

        var retimed = await Call("project.retime", new JsonObject { ["project"] = ProjectNode(project), ["useAi"] = false, ["includePlan"] = false });
        Assert.NotNull(retimed["result"]!["project"]);
        Assert.Null(retimed["result"]!["plan"]);
    }

    [Fact]
    public async Task Fit_to_the_music_works_once_through_retime_and_stays_on_through_update()
    {
        var song = Song("fit.wav", 40);
        var project = Sample(song, 6);

        // Once: the film becomes exactly as long as the 20 s of music asked for, the mode stays off.
        var once = await Call("project.retime", new JsonObject { ["project"] = ProjectNode(project), ["useAi"] = false, ["fitNow"] = true, ["includePlan"] = false });
        var onceFilm = FromReply(once).Films[0];
        Assert.False(onceFilm.Timing.FitToMusic);
        Assert.Equal(20, Muninn.Core.Timeline.TimelineResolver.TotalDuration(onceFilm), 1);
        Assert.NotNull(onceFilm.Tracks.Visual[0].FitWeight);

        // Persistent: every later edit keeps it fitted, a time typed by hand keeps its proportion.
        var on = project with { Films = new List<Film> { project.Films[0] with { Timing = project.Films[0].Timing with { FitToMusic = true, FitScope = "photos" } } } };
        var reply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(on), ["durations"] = new JsonObject { ["c002"] = 8.0 }, ["useAi"] = false });
        var film = FromReply(reply).Films[0];
        Assert.True(film.Timing.FitToMusic);
        Assert.Equal("photos", film.Timing.FitScope);
        Assert.Equal(20, Muninn.Core.Timeline.TimelineResolver.TotalDuration(film), 1);
        var visible = Muninn.Core.Directing.ClipTimes.Visible(film);
        Assert.True(visible[1] > visible[0] * 1.5);
        Assert.Equal(20, reply["result"]!["plan"]!["duration"]!.GetValue<double>(), 1);
    }

    [Fact]
    public async Task Update_with_new_music_keeps_an_added_song_that_the_pace_would_leave_out()
    {
        // three photos need some 16 s of music and the film has 40: the second song went as soon as it was added
        var project = Sample(Song("n1.wav", 40), 3);
        var second = Song("n2.wav", 30);
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var more = music with { Songs = music.Songs.Append(new Song { File = second, Duration = 0, Whole = true }).ToList() };
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? more : t).ToList() } } } };

        var reply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["newMusic"] = true, ["useAi"] = false });

        var track = FromReply(reply).Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        Assert.True(FromReply(reply).Films[0].TimedTo!.Arranged);
        Assert.Equal(new[] { "n1.wav", "n2.wav" }, track.Songs.Select(s => Path.GetFileName(s.File)));
        Assert.Equal(30, track.Songs[1].Duration, 1);

        var later = await Call("project.update", new JsonObject { ["project"] = ProjectNode(FromReply(reply)), ["useAi"] = false });
        Assert.Equal(2, FromReply(later).Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Count);
    }

    [Fact]
    public async Task A_film_saved_halfway_through_a_change_of_songs_is_put_together_when_it_opens()
    {
        // closed right after moving a song: the file has it without a length, over the pictures of the old list
        var project = Sample(Song("h1.wav", 20), 12);
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var songs = new List<Song> { new() { File = Song("h2.wav", 25), Duration = 0 }, music.Songs[0], new() { File = Song("h3.wav", 22), Duration = 22 } };
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? music with { Songs = songs } : t).ToList() } } } };
        var path = Path.Combine(Path.GetDirectoryName(songs[0].File)!, "half.muninn.json");
        project.Save(path);

        var opened = FromReply(await Call("project.open", new JsonObject { ["path"] = path }));
        Assert.Equal(25, opened.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs[0].Duration, 1);
        var first = opened.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        Assert.Equal(first.Songs.Sum(s => s.Duration) - (2 * first.Crossfade), Muninn.Core.Timeline.TimelineResolver.TotalDuration(opened.Films[0]), 1);
        var titled = opened with { Films = new List<Film> { opened.Films[0] with { Name = "x" } } };

        foreach (var method in new[] { "project.update", "project.retime" })
        {
            var after = FromReply(await Call(method, new JsonObject { ["project"] = ProjectNode(titled), ["useAi"] = false })).Films[0];
            var track = after.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
            Assert.Equal(new[] { "h2.wav", "h1.wav", "h3.wav" }, track.Songs.Select(s => Path.GetFileName(s.File)));
            Assert.Equal(track.Songs.Sum(s => s.Duration) - (2 * track.Crossfade), Muninn.Core.Timeline.TimelineResolver.TotalDuration(after), 1);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_film_on_new_songs_left_halfway_through_an_edit_is_put_right_when_it_opens(bool withItsSongs)
    {
        var project = Sample(Song("w1.wav", 60), 14);
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var second = Song("w2.wav", 40);
        var more = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? music with { Songs = music.Songs.Prepend(new Song { File = second, Duration = 0, Whole = true }).ToList() } : t);
        var made = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Audio = more.ToList() } } } }), ["newMusic"] = true, ["useAi"] = false })).Films[0];
        var over = made.Tracks.Visual[9].Id;
        var starts = Muninn.Core.Timeline.TimelineResolver.ClipStarts(made);
        made = made with { TextItems = new List<TextItem> { new() { Id = "t", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(starts[9] + 1.5, 3), Duration = 0.5 } } };
        made = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project with { Films = new List<Film> { made } }), ["useAi"] = false })).Films[0];

        // five scenes are taken out, and the file is written before the engine has answered
        var half = project with { Films = new List<Film> { made with { Tracks = made.Tracks with { Visual = made.Tracks.Visual.Where((_, i) => i is < 2 or > 6).ToList() } } } };
        var path = Path.Combine(Path.GetDirectoryName(second)!, $"halfway{withItsSongs}.muninn.json");
        half.Save(path);
        if (!withItsSongs)
        {
            File.Delete(second);
        }

        var opened = FromReply(await Call("project.open", new JsonObject { ["path"] = path })).Films[0];

        Assert.Equal(9, opened.Tracks.Visual.Count);
        Assert.True(Muninn.Core.Directing.Retimer.Settled(opened));
        var now = Muninn.Core.Timeline.TimelineResolver.ClipStarts(opened);
        var i = opened.Tracks.Visual.FindIndex(c => c.Id == over);
        Assert.InRange(opened.TextItems[0].Start, now[i], now[i + 1]);
        if (withItsSongs)
        {
            var updated = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(half), ["useAi"] = false })).Films[0];
            Assert.Equal(updated.TextItems[0].Start, opened.TextItems[0].Start, 1);
            // nor is it exported as it was left
            var wav = Path.Combine(Path.GetDirectoryName(second)!, "halfway.wav");
            await Call("audio.export", new JsonObject { ["project"] = ProjectNode(half), ["out"] = wav });
            Assert.Equal(Muninn.Core.Timeline.TimelineResolver.TotalDuration(opened), (await Muninn.Core.Media.MediaProbe.ProbeAudioTagsAsync(wav, CancellationToken.None)).Duration, 0);
            Assert.Equal(opened.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Sum(s => s.Duration) - opened.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Crossfade, Muninn.Core.Timeline.TimelineResolver.TotalDuration(opened), 1);
        }
    }

    [Fact]
    public async Task A_film_with_a_fixed_photo_time_made_longer_for_its_songs_keeps_them_when_a_scene_goes()
    {
        var project = Sample(Song("k1.wav", 20), 8);
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var songs = music.Songs.Concat(new[] { 25, 22, 30 }.Select(s => new Song { File = Song($"k{s}.wav", s), Duration = 0, Whole = true })).ToList();
        project = project with { Films = new List<Film> { film with { Timing = film.Timing with { PhotoSeconds = TimeSetting.Fixed(3) }, Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? music with { Songs = songs } : t).ToList() } } } };

        var longer = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["newMusic"] = true, ["fitNow"] = true, ["useAi"] = false })).Films[0];
        Assert.Equal(4, longer.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Count);
        var seconds = Muninn.Core.Timeline.TimelineResolver.TotalDuration(longer);
        Assert.True(seconds > 80);

        var shorter = project with { Films = new List<Film> { longer with { Tracks = longer.Tracks with { Visual = longer.Tracks.Visual.Where((_, i) => i != 3).ToList() } } } };
        var after = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(shorter), ["useAi"] = false })).Films[0];
        Assert.Equal(4, after.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Count);
        Assert.Equal(seconds, Muninn.Core.Timeline.TimelineResolver.TotalDuration(after), 1);

        // and a length typed there is heard: the scene makes room for itself among the others
        var typed = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project with { Films = new List<Film> { after } }), ["durations"] = new JsonObject { [after.Tracks.Visual[1].Id] = 20.0 }, ["useAi"] = false })).Films[0];
        Assert.InRange(Muninn.Core.Directing.ClipTimes.Visible(typed)[1], 19.8, 20.2);
        Assert.Equal(seconds, Muninn.Core.Timeline.TimelineResolver.TotalDuration(typed), 1);
    }

    [Fact]
    public async Task Update_uses_the_whole_song_when_the_length_is_zero()
    {
        var song = Song("z.wav", 30);
        var reply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(Sample(song, 3, true)), ["useAi"] = false });
        var songs = FromReply(reply).Films[0].Tracks.Audio[0].Songs;
        Assert.Equal(30, songs[0].Duration, 0);
    }

    [Fact]
    public async Task Update_shuffles_only_unlocked_transitions_and_survives_one_clip_and_no_clips()
    {
        var song = Song("s.wav", 30);
        var project = Sample(song, 6);
        var film = project.Films[0];
        var visual = film.Tracks.Visual.ToList();
        visual[1] = visual[1] with { Transition = visual[1].Transition! with { Name = "crosswarp", Locked = true } };
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual } } } };
        var result = FromReply(await Call("project.update", new JsonObject { ["project"] = ProjectNode(project), ["shuffleTransitions"] = 7, ["style"] = "energetic", ["useAi"] = false }));
        Assert.Equal("energetic", result.Style);
        Assert.Equal("crosswarp", result.Films[0].Tracks.Visual[1].Transition!.Name);

        var one = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual.Take(1).ToList() } } } };
        var oneReply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(one), ["useAi"] = false });
        Assert.Null(FromReply(oneReply).Films[0].Tracks.Visual[0].Transition);

        var none = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = new List<Clip>() } } } };
        var noneReply = await Call("project.update", new JsonObject { ["project"] = ProjectNode(none) });
        Assert.Equal(-32602, noneReply["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Excluded_describes_the_reasons_in_spanish()
    {
        var project = Sample("/x/song.mp3", 2);
        var film = project.Films[0] with
        {
            Excluded = new List<ExcludedMedia>
            {
                new("/x/dup.jpg", ClipKind.Photo, new List<string> { "excluded: burst of p1.jpg (g1), lower score" }),
                new("/x/blur.jpg", ClipKind.Photo, new List<string> { "excluded: blurry (sharpness 0.10)" }),
                new("/x/shot.jpg", ClipKind.Photo, new List<string> { "excluded: looks like screenshot (0.90)" }),
            },
        };
        project = project with { Films = new List<Film> { film } };
        var items = (await Call("project.excluded", new JsonObject { ["project"] = ProjectNode(project) }))["result"]!["items"]!.AsArray();
        Assert.Equal(3, items.Count);
        Assert.Equal("burst", items[0]!["reasonCodes"]![0]!.GetValue<string>());
        Assert.Equal("/x/p1.jpg", items[0]!["duplicateOf"]!.GetValue<string>());
        Assert.Equal("Está desenfocada", items[1]!["reasons"]![0]!.GetValue<string>());
        Assert.Equal("Es una captura de pantalla", items[2]!["reasons"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task AddMedia_inserts_the_photo_removes_it_from_the_excluded_and_retimes()
    {
        var song = Song("m.wav", 40);
        var a = Photo("a.jpg", "red");
        var b = Photo("b.jpg", "blue");
        File.SetLastWriteTimeUtc(a, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(b, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        var extra = Photo("c.jpg", "green");
        File.SetLastWriteTimeUtc(extra, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        var project = Sample(song, 2);
        var film = project.Films[0];
        var visual = film.Tracks.Visual.Select((c, i) => c with { Source = i == 0 ? a : b, SourceWidth = 640, SourceHeight = 480 }).ToList();
        film = film with { Tracks = film.Tracks with { Visual = visual }, Excluded = new List<ExcludedMedia> { new(extra, ClipKind.Photo, new List<string> { "excluded: blurry (sharpness 0.10)" }) } };
        project = project with { Films = new List<Film> { film } };
        var reply = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(extra, a), ["useAi"] = false });
        var result = FromReply(reply).Films[0];
        Assert.Equal(new[] { a, extra, b }, result.Tracks.Visual.Select(c => c.Source).ToArray());
        Assert.Empty(result.Excluded);
        Assert.Contains("Añadida por ti", result.Tracks.Visual[1].Why);
        Assert.Equal(3, reply["result"]!["plan"]!["clips"]!.AsArray().Count);
    }

    [Fact]
    public async Task AddMedia_does_not_give_a_scene_the_id_of_one_taken_out()
    {
        var song = Song("i.wav", 40);
        var project = Sample(song, 2);
        var film = project.Films[0];
        var visual = film.Tracks.Visual.Select((c, i) => c with { Source = Photo($"i{i}.jpg", "red"), SourceWidth = 640, SourceHeight = 480 }).ToList();
        // the text of a scene that is not there any more
        var text = new TextItem { Id = "t001", Text = "x", Anchor = TextAnchor.Clip, ClipId = "c003", Duration = 2 };
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual }, TextItems = new List<TextItem> { text } } } };

        var reply = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(Photo("i9.jpg", "green")), ["useAi"] = false });

        Assert.Equal(new[] { "c001", "c002", "c004" }, FromReply(reply).Films[0].Tracks.Visual.Select(c => c.Id).Order());
    }

    [Fact]
    public async Task AddMedia_keeps_the_sound_of_an_added_video_and_adds_the_original_track()
    {
        var song = Song("v.wav", 40);
        var a = Photo("va.jpg", "red");
        var b = Photo("vb.jpg", "blue");
        var video = Path.Combine(_dir, "clip.mp4");
        Ffmpeg("-f", "lavfi", "-i", "testsrc=s=320x240:d=3:r=25", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-shortest", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", video);
        var project = Sample(song, 2);
        var film = project.Films[0];
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => c with { Source = i == 0 ? a : b }).ToList() } };
        project = project with { Films = new List<Film> { film } };
        var reply = await Call("project.addMedia", new JsonObject { ["project"] = ProjectNode(project), ["sources"] = new JsonArray(video), ["useAi"] = false });
        var result = FromReply(reply).Films[0];
        var added = result.Tracks.Visual.Single(c => c.Kind == ClipKind.Video);
        Assert.True(added.HasAudio);
        Assert.Equal(1.0, added.Volume);
        Assert.Contains(result.Tracks.Audio, t => t.Kind == AudioTrackKind.Original);
    }

    [Fact]
    public async Task Preview_can_defer_the_audio_mix_and_hand_it_over_when_it_is_ready()
    {
        var song = Song("d.wav", 8);
        var a = Photo("da.jpg", "red");
        var b = Photo("db.jpg", "blue");
        var project = Sample(song, 2);
        var film = project.Films[0];
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => c with { Source = i == 0 ? a : b, Duration = 3 }).ToList(), Audio = film.Tracks.Audio.Select(t => t with { Songs = t.Songs.Select(x => x with { Duration = 5 }).ToList() }).ToList() } };
        project = project with { Films = new List<Film> { film } };

        var first = (await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320, ["deferAudio"] = true }))["result"]!;
        var pending = first["audioPending"]!.GetValue<string>();
        Assert.Null(first["audio"]);
        Assert.NotNull(first["plan"]);
        var waited = (await Call("preview.audio", new JsonObject { ["path"] = pending }))["result"]!;
        Assert.Equal(pending, waited["audio"]!.GetValue<string>());
        Assert.True(File.Exists(pending));

        // Same film again: the mix is cached, so it comes back at once and nothing is pending.
        var second = (await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320, ["deferAudio"] = true }))["result"]!;
        Assert.Equal(pending, second["audio"]!.GetValue<string>());
        Assert.Null(second["audioPending"]);

        // Without deferring, the call waits for the mix as before.
        var plain = (await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320 }))["result"]!;
        Assert.Equal(pending, plain["audio"]!.GetValue<string>());
    }

    [Fact]
    public async Task Preview_shows_a_colourised_photo_once_the_background_job_has_made_it()
    {
        var colorizer = new Muninn.Analysis.Enhance.DdColorizer();
        if (!colorizer.Available)
        {
            return;
        }

        var previous = Muninn.Core.Looks.PhotoColorizers.Default;
        Muninn.Core.Looks.PhotoColorizers.Default = colorizer;
        try
        {
            var song = Song("c.wav", 8);
            var a = Photo("ca.jpg", "gray");
            var b = Photo("cb.jpg", "blue");
            var project = Sample(song, 2);
            var film = project.Films[0];
            film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select((c, i) => c with { Source = i == 0 ? a : b, Duration = 3, Look = i == 0 ? new Look { Colorize = true } : null }).ToList() } };
            project = project with { Films = new List<Film> { film } };

            var first = (await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320, ["deferAudio"] = true }))["result"]!;
            var token = first["photosPending"]!.GetValue<string>();
            Assert.Equal(1, first["photosCount"]!.GetValue<int>());
            var plainPath = first["plan"]!["clips"]![0]!["asset"]!.GetValue<string>();
            var waited = (await Call("preview.photos", new JsonObject { ["token"] = token }))["result"]!;
            Assert.True(waited["done"]!.GetValue<bool>());
            Assert.Equal(0, waited["failed"]!.GetValue<int>());

            // The next preview plays the processed picture and has nothing pending.
            var second = (await Call("preview.prepare", new JsonObject { ["project"] = ProjectNode(project), ["width"] = 320, ["deferAudio"] = true }))["result"]!;
            Assert.Null(second["photosPending"]);
            Assert.NotEqual(plainPath, second["plan"]!["clips"]![0]!["asset"]!.GetValue<string>());
            Assert.Equal(first["plan"]!["clips"]![1]!["asset"]!.GetValue<string>(), second["plan"]!["clips"]![1]!["asset"]!.GetValue<string>());
        }
        finally
        {
            Muninn.Core.Looks.PhotoColorizers.Default = previous;
        }
    }

    [Fact]
    public async Task Colour_info_tells_black_and_white_from_colour()
    {
        var grey = Photo("g.jpg", "gray");
        var colour = Photo("k.jpg", "red");
        var g = (await Call("look.colorInfo", new JsonObject { ["source"] = grey }))["result"]!["info"]!;
        Assert.Equal("gray", g["kind"]!.GetValue<string>());
        Assert.True(g["suggest"]!.GetValue<bool>());
        var k = (await Call("look.colorInfo", new JsonObject { ["source"] = colour }))["result"]!["info"]!;
        Assert.Equal("color", k["kind"]!.GetValue<string>());
        Assert.False(k["suggest"]!.GetValue<bool>());
        var missing = await Call("look.colorInfo", new JsonObject { ["source"] = "/nope.jpg" });
        Assert.Equal(-32602, missing["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Disc_estimate_sizes_the_films_and_picks_the_disc()
    {
        var song = Song("d.wav", 10);
        var project = Sample(song, 3);
        var reply = await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(project) }), ["format"] = "bd" });
        var r = reply["result"]!;
        var seconds = r["films"]![0]!["seconds"]!.GetValue<double>();
        Assert.InRange(r["films"]![0]!["bytes"]!.GetValue<long>(), (long)(seconds * 1_900_000 * 0.95), (long)(seconds * 1_960_000));
        Assert.Equal("bd25", r["media"]!["key"]!.GetValue<string>());
        Assert.True(r["fits"]!.GetValue<bool>());

        var long_ = project with { Films = new List<Film> { project.Films[0] with { Tracks = project.Films[0].Tracks with { Visual = project.Films[0].Tracks.Visual.Select(c => c with { Duration = 6000 }).ToList() } } } };
        var big = (await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(long_) }), ["format"] = "bd" }))["result"]!;
        Assert.Equal("bd50", big["media"]!["key"]!.GetValue<string>());
        Assert.NotEmpty(big["warnings"]!.AsArray());
    }

    [Fact]
    public async Task Disc_estimate_is_an_upper_bound_and_warns_when_the_quality_drops()
    {
        var song = Song("d.wav", 10);
        var project = Sample(song, 3);
        var long_ = project with { Films = new List<Film> { project.Films[0] with { Tracks = project.Films[0].Tracks with { Visual = project.Films[0].Tracks.Visual.Select(c => c with { Duration = 4000 }).ToList() } } } };
        var r = (await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(long_) }), ["format"] = "bd", ["media"] = "bd25" }))["result"]!;
        Assert.Equal("bd25", r["media"]!["key"]!.GetValue<string>());
        Assert.True(r["reduced"]!.GetValue<bool>());
        Assert.True(r["bytes"]!.GetValue<long>() <= r["media"]!["usableBytes"]!.GetValue<long>());
        Assert.Contains(r["warnings"]!.AsArray(), w => w!.GetValue<string>().StartsWith("Para que quepa en un BD-25", StringComparison.Ordinal));
        var bad = await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(long_) }), ["format"] = "bd", ["media"] = "dvd5" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Disc_estimate_offers_to_burn_selectable_subtitles_into_the_picture()
    {
        var project = Sample(Song("d.wav", 10), 3);
        var subtitled = project with { Films = new List<Film> { project.Films[0] with { Subtitles = new SubtitleTrack { Cues = new List<SubtitleCue> { new() { Start = 0, End = 2, Text = "Hola" } } } } } };
        var warning = Muninn.Core.Localization.Loc.T("disc.subtitles.notOnDisc", ("film", subtitled.Films[0].Name));

        var plain = (await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(subtitled) }), ["format"] = "bd" }))["result"]!;
        Assert.True(plain["softSubtitles"]!.GetValue<bool>());
        Assert.Contains(plain["warnings"]!.AsArray(), w => w!.GetValue<string>() == warning);

        var burnt = (await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(subtitled) }), ["format"] = "bd", ["burnSubtitles"] = true }))["result"]!;
        Assert.True(burnt["softSubtitles"]!.GetValue<bool>());
        Assert.DoesNotContain(burnt["warnings"]!.AsArray(), w => w!.GetValue<string>() == warning);

        var none = (await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["project"] = ProjectNode(project) }), ["format"] = "bd" }))["result"]!;
        Assert.False(none["softSubtitles"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Render_estimate_gives_a_size_range_for_the_settings()
    {
        var song = Song("d.wav", 10);
        var project = Sample(song, 3);
        var node = ProjectNode(project);
        var small = (await Call("render.estimate", new JsonObject { ["project"] = node.DeepClone(), ["resolution"] = "720p", ["crf"] = 24, ["format"] = "mp4" }))["result"]!;
        var big = (await Call("render.estimate", new JsonObject { ["project"] = node.DeepClone(), ["resolution"] = "2160p", ["crf"] = 18, ["codec"] = "hevc", ["format"] = "mkv" }))["result"]!;
        Assert.True(small["seconds"]!.GetValue<double>() > 0);
        Assert.True(small["low"]!.GetValue<long>() < small["bytes"]!.GetValue<long>());
        Assert.True(small["bytes"]!.GetValue<long>() < small["high"]!.GetValue<long>());
        Assert.True(big["bytes"]!.GetValue<long>() > small["bytes"]!.GetValue<long>() * 3);
        var bad = await Call("render.estimate", new JsonObject { ["project"] = node.DeepClone(), ["format"] = "vhs" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void A_disc_that_does_not_fit_is_a_catalogue_error_in_spanish()
    {
        var error = ErrorCatalog.Translate(new DiscDoesNotFitException(30_000_000_000, DiscSizing.BluRayMedia[0]));
        Assert.Equal(ErrorCatalog.DiscTooBig, ((ErrorData)error.Data!).Code);
        Assert.Contains("BD-25", error.Message);
        Assert.Contains("30,0 GB", error.Message);
    }

    [Fact]
    public async Task Disc_calls_validate_their_arguments()
    {
        var none = await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray() });
        Assert.Equal(-32602, none["error"]!["code"]!.GetValue<int>());
        var format = await Call("disc.estimate", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["path"] = "/no/such.json" }), ["format"] = "vhs" });
        Assert.Equal(-32602, format["error"]!["code"]!.GetValue<int>());
        var missing = await Call("disc.start", new JsonObject { ["films"] = new JsonArray(new JsonObject { ["path"] = "/no/such.json" }), ["out"] = "/tmp/x.iso" });
        Assert.Equal(-32602, missing["error"]!["code"]!.GetValue<int>());
        var cancel = await Call("disc.cancel", new JsonObject());
        Assert.False(cancel["result"]!["cancelled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Disc_themes_lists_the_eight_templates_with_their_colours()
    {
        var reply = (await Call("disc.themes", new JsonObject()))["result"]!["themes"]!.AsArray();
        Assert.Equal(8, reply.Count);
        Assert.Equal("cine", reply[0]!["id"]!.GetValue<string>());
        Assert.Equal("Cine", reply[0]!["name"]!.GetValue<string>());
        Assert.Matches("^#[0-9A-Fa-f]{6}$", reply[0]!["colors"]!["accent"]!.GetValue<string>());
        Assert.Contains(reply, t => t!["layout"]!.GetValue<string>() == "cards");
    }

    [Fact]
    public async Task Dvd_and_avchd_are_estimated_with_their_own_media_and_without_the_play_all_copies()
    {
        var song = Song("d.wav", 10);
        var project = Sample(song, 3);
        var films = new JsonArray(new JsonObject { ["project"] = ProjectNode(project) }, new JsonObject { ["project"] = ProjectNode(project) });
        var dvd = (await Call("disc.estimate", new JsonObject { ["films"] = films.DeepClone(), ["format"] = "dvd" }))["result"]!;
        Assert.Equal("dvd5", dvd["media"]!["key"]!.GetValue<string>());
        Assert.Equal((dvd["films"]![0]!["bytes"]!.GetValue<long>() * 2) + DiscBudget.MenuReserveBytes(DiscFormat.Dvd), dvd["bytes"]!.GetValue<long>());
        var avchd = (await Call("disc.estimate", new JsonObject { ["films"] = films.DeepClone(), ["format"] = "avchd" }))["result"]!;
        Assert.Contains(avchd["warnings"]!.AsArray(), w => w!.GetValue<string>().Contains("menús"));
    }

    [Fact]
    public async Task Output_extras_validate_their_arguments()
    {
        var kind = await Call("export.extra", new JsonObject { ["kind"] = "hologram", ["out"] = "/tmp/x", ["source"] = "/no/such.mp4" });
        Assert.Equal(-32602, kind["error"]!["code"]!.GetValue<int>());
        var format = await Call("export.extra", new JsonObject { ["kind"] = "audio", ["out"] = "/tmp/x.ogg", ["source"] = "/no/such.mp4", ["format"] = "ogg" });
        Assert.Equal(-32602, format["error"]!["code"]!.GetValue<int>());
        var source = await Call("export.extra", new JsonObject { ["kind"] = "gif", ["out"] = "/tmp/x.gif", ["source"] = "/no/such.mp4" });
        Assert.Equal(-32602, source["error"]!["code"]!.GetValue<int>());
        var template = await Call("disc.artwork", new JsonObject { ["project"] = ProjectNode(Sample(Song("d.wav", 10), 2)), ["outDir"] = "/tmp/x", ["template"] = "neon" });
        Assert.Equal(-32602, template["error"]!["code"]!.GetValue<int>());
    }
}
