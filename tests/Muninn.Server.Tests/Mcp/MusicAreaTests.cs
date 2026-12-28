using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The songs of a film through the agent server: every change puts the film together again on them, and the answer says how.</summary>
[Collection(AgentCollection.Name)]
public sealed class MusicAreaTests : IDisposable
{
    private readonly PictureWorld _film;
    private readonly string? _library = Environment.GetEnvironmentVariable("MUNINN_AUDIO_LIBRARY");

    public MusicAreaTests(RulesBundle bundle)
    {
        _film = new PictureWorld(bundle, songSeconds: 20);
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=500:duration=15", "-metadata", "title=Second", _film.In("second.mp3"));
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=700:duration=12", "-metadata", "title=Third", _film.In("third.mp3"));
        Environment.SetEnvironmentVariable("MUNINN_AUDIO_LIBRARY", SoundLibrary.Make(_film.World));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_AUDIO_LIBRARY", _library);
        _film.Dispose();
    }

    [Fact]
    public async Task WhatMuninnRepeatsToFillTheFilmIsNoSong()
    {
        await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3") }, wait_seconds = 45 });
        var filled = await _film.Edit("settings.set", new { photo_seconds = 12.0 });
        var songs = filled["film"]!["sections"]![0]!["songs"]!.AsArray();
        Assert.Contains(songs, s => s!["repeated_by_muninn"] is not null && s["position"] is null);
        var view = await _film.Read("music.view", new { });
        Assert.Equal(new int?[] { 1, 2 }, view["songs"]!.AsArray().Select(s => s!["position"]?.GetValue<int>()).OfType<int>().Cast<int?>());
        Assert.Equal("song-repeats", await _film.Refused("music.remove", new { songs = new[] { 3 } }));
        Assert.Equal("song-repeats", await _film.Refused("music.set", new { song = 3, volume = 0.5 }));
        var turned = await _film.Edit("music.reorder", new { order = new[] { 2, 1 } });
        Assert.Equal(2, turned["film"]!["sections"]![0]!["songs"]!.AsArray().Count(s => s!["position"] is not null));
    }

    [Fact]
    public async Task WhatNobodyWouldExpectOfNewSongsIsTold()
    {
        var added = await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3") }, wait_seconds = 45 });
        Assert.Contains("scene.length", Assert.Single(added["notes"]!.AsArray())!.GetValue<string>());
        // it is heard to the end of its file
        Assert.Null(added["result"]!["last_song_cut_at"]);

        var voices = await _film.Edit("voice.add", new { files = new[] { _film.In("third.mp3"), _film.In("third.mp3") }, at = 1.0 });
        Assert.Null(voices["notes"]);
        // with one song the film is shorter than what is said in it
        var shorter = await _film.Edit("music.remove", new { songs = new[] { 1 } });
        Assert.Contains("audio.view", Assert.Single(shorter["notes"]!.AsArray())!.GetValue<string>());
        // each thing is said once
        Assert.Null((await _film.Edit("music.set", new { song = 1, seconds = 14.0 }))["notes"]);
        Assert.Equal("placed-follow-scenes", await _film.Refused("scene.remove", new { scenes = new[] { "c001" }, keep_the_rest_in_place = true }));
    }

    [Fact]
    public async Task ChangingTheSongsPutsTheFilmTogetherAgainAndSaysHow()
    {
        var added = await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3"), _film.In("third.mp3") }, wait_seconds = 45 });
        var music = added["result"]!;
        Assert.True(music["end_together"]!.GetValue<bool>(), added.ToJsonString());
        // songs added to a film that is made are heard whole (one over the end of the other): the pictures take their time
        Assert.InRange(music["film_seconds"]!.GetValue<double>(), 38, 48);
        Assert.Null(music["songs_left_out"]);
        Assert.Equal(new[] { "Song 1", "Second", "Third" }, await Titles());

        await _film.UndoneInOneStep("music.reorder", new { order = new[] { 3, 1, 2 } });
        Assert.Equal(new[] { "Third", "Song 1", "Second" }, await Titles());
        Assert.False((await _film.Edit("music.reorder", new { order = new[] { 1, 2, 3 } }))["changed"]!.GetValue<bool>());

        await _film.UndoneInOneStep("music.remove", new { songs = new[] { 1, 3 } });
        Assert.Equal(new[] { "Song 1" }, await Titles());
        Assert.InRange((await _film.Read("music.view", new { }))["music"]!["film_seconds"]!.GetValue<double>(), 18, 21);

        Assert.Equal("needs-a-song", await _film.Refused("music.remove", new { songs = new[] { 1 } }));
        Assert.Equal("no-song", await _film.Refused("music.remove", new { songs = new[] { 4 } }));
        Assert.Equal("bad-order", await _film.Refused("music.reorder", new { order = new[] { 1, 1 } }));
        Assert.Equal("one-of", await _film.Refused("music.add", new { }));
        Assert.Equal("no-song", await _film.Refused("music.add", new { files = new[] { _film.In("second.mp3") }, before = 9 }));
        Assert.Equal("unreadable-song", await _film.Refused("music.add", new { files = new[] { _film.World.File(_film.World.In, "broken.mp3", "not a song") } }));
        Assert.Equal("path-not-allowed", await _film.Refused("music.add", new { files = new[] { Path.Combine(_film.World.Private, "x.mp3") } }));
    }

    [Fact]
    public async Task SongsThatDoNotFitAreToldAndTheFilmCanBeMadeLongerForThem()
    {
        // with a fixed time for the photos the film cannot follow the music
        await _film.Edit("settings.set", new { photo_seconds = 2.0 });
        var added = await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3"), _film.In("third.mp3") }, wait_seconds = 45 });
        var music = added["result"]!;
        Assert.NotEmpty(music["what_to_do"]!.AsArray());
        var left = music["songs_left_out"]!.AsArray();
        Assert.Equal("Third", left.Last()!["title"]!.GetValue<string>());
        Assert.Equal(_film.In("third.mp3"), left.Last()!["file"]!.GetValue<string>());

        await _film.Edit("settings.set", new { photo_seconds_automatic = true });
        // before the songs there are, and nothing left out
        var all = await _film.Edit("music.add", new { files = left.Select(s => s!["file"]!.GetValue<string>()).ToArray(), before = 1, lengthen_film = true, wait_seconds = 45 });
        Assert.Null(all["result"]!["songs_left_out"]);
        Assert.Equal("Second", (await Titles())[0]);
        Assert.True(all["result"]!["end_together"]!.GetValue<bool>(), all.ToJsonString());
    }

    [Fact]
    public async Task OneSongIsHeardAsAsked()
    {
        await _film.Edit("music.add", new { files = new[] { _film.In("second.mp3") }, wait_seconds = 45 });
        var seconds = (await _film.Read("music.view", new { }))["music"]!["film_seconds"]!.GetValue<double>();

        // how loud it is moves nothing
        await _film.UndoneInOneStep("music.set", new { song = 1, volume = 0.6, fade_in = 2.0, fade_out = 3.0 });
        var view = await _film.Read("music.view", new { });
        Assert.Equal(seconds, view["music"]!["film_seconds"]!.GetValue<double>());
        Assert.Equal((0.6, 2.0), (view["songs"]![0]!["volume"]!.GetValue<double>(), view["songs"]![0]!["fade_in"]!.GetValue<double>()));

        // the part that is heard does
        await _film.UndoneInOneStep("music.set", new { song = 2, from = 4.0, seconds = 8.0 });
        view = await _film.Read("music.view", new { });
        Assert.Equal((4.0, 8.0), (view["songs"]![1]!["from"]!.GetValue<double>(), view["songs"]![1]!["seconds"]!.GetValue<double>()));
        Assert.True(view["music"]!["film_seconds"]!.GetValue<double>() < seconds - 5);

        await _film.Edit("music.set", new { song = 2, repeat = new { start = 5.0, end = 9.0 }, seconds = 25.0 });
        view = await _film.Read("music.view", new { });
        Assert.Equal(9.0, view["songs"]![1]!["repeats"]!["end"]!.GetValue<double>());
        Assert.Equal(25.0, view["songs"]![1]!["seconds"]!.GetValue<double>());
        await _film.Edit("music.set", new { song = 2, repeat = new { off = true } });
        Assert.Null((await _film.Read("music.view", new { }))["songs"]![1]!["repeats"]);

        Assert.Equal("song-too-short", await _film.Refused("music.set", new { song = 1, seconds = 90.0 }));
        Assert.Equal("song-too-short", await _film.Refused("music.set", new { song = 1, from = 90.0 }));
        Assert.Equal("wrong-repeat", await _film.Refused("music.set", new { song = 1, repeat = new { start = 5.0, end = 5.5 } }));
        Assert.Equal("out-of-range", await _film.Refused("music.set", new { song = 1, volume = 3.0 }));
        Assert.Equal("no-song", await _film.Refused("music.set", new { song = 7, volume = 1.0 }));
        Assert.Equal("one-of", await _film.Refused("music.set", new { song = 1 }));
    }

    [Fact]
    public async Task TheFilmIsFittedToItsMusicOnceOrFromNowOn()
    {
        await _film.Edit("settings.set", new { photo_seconds = 3.0 });
        await _film.UndoneInOneStep("music.fit", new { how = "once", gives_way = "photos" });
        var view = (await _film.Read("music.view", new { }))["music"]!;
        Assert.True(view["end_together"]!.GetValue<bool>());
        Assert.Equal("photos", view["gives_way"]!.GetValue<string>());

        await _film.Edit("music.fit", new { how = "keep" });
        await _film.Edit("scene.remove", new { scenes = new[] { "c002" } });
        view = (await _film.Read("music.view", new { }))["music"]!;
        Assert.True(view["kept_fitted"]!.GetValue<bool>());
        Assert.True(view["end_together"]!.GetValue<bool>());
        await _film.Edit("music.fit", new { how = "stop-keeping" });
        Assert.False((await _film.Read("music.view", new { }))["music"]!["kept_fitted"]!.GetValue<bool>());

        Assert.Equal("nothing-to-fit", await _film.Refused("music.fit", new { how = "leave-photos-out" }));
        Assert.Equal("one-of", await _film.Refused("music.fit", new { }));
        Assert.Equal("invalid-arguments", await _film.Refused("music.fit", new { how = "as-you-like" }));
    }

    [Fact]
    public async Task MuninnsOwnMusicBringsItsCredit()
    {
        var added = await _film.Edit("music.add", new { muninn_music = new[] { "calm-one" }, wait_seconds = 45 });
        Assert.Equal(2, added["film"]!["sections"]![0]!["songs"]!.AsArray().Count);
        var view = await _film.Read("music.view", new { });
        Assert.Equal("calm-one", view["songs"]![1]!["muninn_music"]!.GetValue<string>());
        Assert.Equal("Calm One, by Somebody (CC BY 4.0)", view["credits"]![0]!.GetValue<string>());
        Assert.Equal("unknown-song", await _film.Refused("music.add", new { muninn_music = new[] { "door" } }));
    }

    [Fact]
    public async Task SongsAreListenedToBeforeUsingThem()
    {
        var heard = await _film.World.Run("music.listen", new { files = new[] { _film.In("second.mp3") }, muninn_music = new[] { "calm-one" }, wait_seconds = 45 });
        Assert.True(heard["status"]!.GetValue<string>() == "done", heard.ToJsonString());
        var songs = heard["result"]!["songs"]!.AsArray();
        Assert.Equal("Second", songs[0]!["title"]!.GetValue<string>());
        Assert.InRange(songs[0]!["seconds"]!.GetValue<double>(), 14.9, 15.2);
        Assert.Equal(2, songs[0]!["moods"]!.AsArray().Count);
        Assert.Contains("calm", songs[1]!["moods"]!.AsArray().Select(m => m!.GetValue<string>()));
        // without the model there are no beats, and it is said
        Assert.Null(songs[0]!["beats_per_minute"]);
        Assert.NotNull(heard["result"]!["needs_extras"]);
        Assert.Equal("one-of", (await _film.World.Refused("music.listen", new { })).Code);
    }

    private async Task<List<string>> Titles()
    {
        return (await _film.Read("music.view", new { }))["songs"]!.AsArray().Select(s => s!["title"]!.GetValue<string>()).ToList();
    }
}

/// <summary>The extra «sounds», as small as it can be.</summary>
internal static class SoundLibrary
{
    public static string Make(AgentWorld world)
    {
        var folder = Directory.CreateDirectory(Path.Combine(world.Root, "sounds")).FullName;
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=220:duration=14", Path.Combine(folder, "calm.mp3"));
        PictureWorld.Ffmpeg("-f", "lavfi", "-i", "sine=frequency=900:duration=1", Path.Combine(folder, "door.wav"));
        world.File(folder, "manifest.json", """
            {"version":1,"items":[
              {"id":"calm-one","kind":"music","title":"Calm One","titleEs":"La calma","category":"music-calm","categoryEs":"Tranquila","tags":["calm","soft"],"file":"calm.mp3","duration":14,"author":"Somebody","license":"CC BY 4.0","credit":"Calm One, by Somebody (CC BY 4.0)"},
              {"id":"door","kind":"effect","title":"Door closes","titleEs":"Se cierra una puerta","category":"home","categoryEs":"Casa","tags":["door"],"file":"door.wav","duration":1,"license":"CC0"},
              {"id":"click","kind":"effect","title":"Click","titleEs":"Clic","category":"ui","categoryEs":"Interfaz","tags":[],"file":"door.wav","duration":1,"license":"CC0"}
            ]}
            """);
        return folder;
    }
}
