using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Audio;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Sound and voice methods of the app server (lot 4), with a fake voice and a fake recogniser.</summary>
public sealed class AudioMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-audio-tests-" + Guid.NewGuid().ToString("N"));

    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public IReadOnlyList<VoiceInfo> Voices()
        {
            return new[] { new VoiceInfo("one", "Uno", "hombre", "x.onnx", null, "CC0", null), new VoiceInfo("two", "Dos", "mujer", "x.onnx", 1, "CC BY 3.0", "crédito de la voz") };
        }

        public Task SynthesizeAsync(string text, VoiceInfo voice, double speed, string outputWav, CancellationToken cancellationToken)
        {
            var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
            foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=500:d=1.5", outputWav })
            {
                psi.ArgumentList.Add(a);
            }

            using var p = Process.Start(psi)!;
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRecognizer : ISpeechRecognizer
    {
        public Task<IReadOnlyList<RecognizedWord>> RecognizeAsync(string wav16k, string language, string model, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<RecognizedWord>>(new[] { new RecognizedWord("Hola", 0.5, 0.9), new RecognizedWord("mundo.", 0.9, 1.4) });
        }
    }

    public AudioMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        var methods = new AppMethods(Path.Combine(_dir, "cache"));
        methods.UseAudioServices(new SpeechService(new FakeSynth(), Path.Combine(_dir, "tts")), new FakeRecognizer());
        methods.Register(_rpc);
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

    private static string Wav(string path, double seconds)
    {
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"sine=f=300:d={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}", path })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    private static JsonNode ProjectNode(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    [Fact]
    public async Task ToolsMethodsAreRegisteredAndReportWhatIsInstalled()
    {
        var reply = await Call("audio.tools", new JsonObject());
        Assert.True(reply["result"]!["speech"]!["available"]!.GetValue<bool>());
        Assert.Equal(2, reply["result"]!["speech"]!["voices"]!.AsArray().Count);
        Assert.Contains("mp3", reply["result"]!["formats"]!.AsArray().Select(n => n!.GetValue<string>()));
        var info = await Call("server.info", null);
        var methods = info["result"]!["methods"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        foreach (var name in new[] { "tts.speak", "subtitles.generate", "library.list", "audio.fromRecording", "audio.export", "audio.credits" })
        {
            Assert.Contains(name, methods);
        }
    }

    [Fact]
    public async Task MusicSuggestIsRegisteredAndNeedsAFolderOrAProject()
    {
        var info = await Call("server.info", null);
        Assert.Contains("music.suggest", info["result"]!["methods"]!.AsArray().Select(n => n!.GetValue<string>()));
        var bad = await Call("music.suggest", new JsonObject());
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
        var missing = await Call("music.suggest", new JsonObject { ["folder"] = Path.Combine(Path.GetTempPath(), "muninn-no-such-folder-" + Guid.NewGuid().ToString("N")) });
        Assert.Equal(-32602, missing["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task SpeakMakesAWavAndAnEmptyTextIsRefused()
    {
        var reply = await Call("tts.speak", new JsonObject { ["text"] = "Hola a todos", ["voice"] = "two" });
        var result = reply["result"]!;
        Assert.True(File.Exists(result["file"]!.GetValue<string>()));
        Assert.InRange(result["duration"]!.GetValue<double>(), 1.4, 1.6);
        Assert.Equal("two", result["voice"]!.GetValue<string>());
        Assert.Equal("crédito de la voz", result["credit"]!.GetValue<string>());

        var bad = await Call("tts.speak", new JsonObject { ["text"] = "   " });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ARecordingBecomesAMonoWavAndMustLiveInTheAppFolder()
    {
        var cache = Path.Combine(_dir, "cache");
        Directory.CreateDirectory(Path.Combine(cache, "recordings"));
        var webm = Path.Combine(cache, "recordings", "rec-1.webm");
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=250:d=2", "-c:a", "libopus", webm })
        {
            psi.ArgumentList.Add(a);
        }

        using (var p = Process.Start(psi)!)
        {
            p.StandardError.ReadToEnd();
            p.WaitForExit();
        }

        var ok = await Call("audio.fromRecording", new JsonObject { ["path"] = webm });
        var file = ok["result"]!["file"]!.GetValue<string>();
        Assert.EndsWith(".wav", file);
        Assert.InRange(ok["result"]!["duration"]!.GetValue<double>(), 1.8, 2.3);
        Assert.False(File.Exists(webm));

        var outside = Wav(Path.Combine(_dir, "outside.wav"), 1);
        var refused = await Call("audio.fromRecording", new JsonObject { ["path"] = outside });
        Assert.Equal(-32602, refused["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task SubtitlesComeFromTheSpeechOfTheFilm()
    {
        var voice = Wav(Path.Combine(_dir, "voice.wav"), 3);
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/x/p.jpg", SourceWidth = 640, SourceHeight = 480, Duration = 8 };
        var film = new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = new List<AudioTrack> { new() { Id = "voice", Kind = AudioTrackKind.Voice, Clips = new List<AudioClip> { new() { Id = "v1", File = voice, Start = 1, Duration = 3 } } } } },
        };
        // A machine without whisper.cpp says so; with it (or the fake) the cues come back in film time.
        var reply = await Call("subtitles.generate", new JsonObject { ["project"] = ProjectNode(new Project { Films = new List<Film> { film } }) });
        if (AudioTools.WhisperExecutable() is null || AudioTools.WhisperModels().Count == 0)
        {
            Assert.Equal(-32000, reply["error"]!["code"]!.GetValue<int>());
            return;
        }

        var cues = reply["result"]!["cues"]!.AsArray();
        Assert.Single(cues);
        Assert.Equal("Hola mundo.", cues[0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task SubtitlesAreSavedAsSrtOrVtt()
    {
        var cues = new JsonArray(new JsonObject { ["id"] = "s1", ["start"] = 1.0, ["end"] = 2.5, ["text"] = "Hola" });
        var srt = Path.Combine(_dir, "out", "a.srt");
        await Call("subtitles.save", new JsonObject { ["cues"] = cues, ["path"] = srt });
        Assert.Contains("00:00:01,000 --> 00:00:02,500", File.ReadAllText(srt));
        var vtt = Path.Combine(_dir, "out", "a.vtt");
        await Call("subtitles.save", new JsonObject { ["cues"] = cues.DeepClone(), ["path"] = vtt, ["format"] = "vtt" });
        Assert.StartsWith("WEBVTT", File.ReadAllText(vtt));
        var bad = await Call("subtitles.save", new JsonObject { ["cues"] = cues.DeepClone(), ["path"] = vtt, ["format"] = "doc" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task TheSoundOfAFilmCanBeExportedAndItsCreditsListed()
    {
        var music = Wav(Path.Combine(_dir, "m.wav"), 6);
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/x/p.jpg", SourceWidth = 640, SourceHeight = 480, Duration = 6 };
        var film = new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = music, Duration = 6, Credit = "\"Tono\" de Alguien, CC BY 4.0" } } } } },
        };
        var project = ProjectNode(new Project { Films = new List<Film> { film } });

        var credits = await Call("audio.credits", new JsonObject { ["project"] = project.DeepClone() });
        Assert.Equal("\"Tono\" de Alguien, CC BY 4.0", credits["result"]!["lines"]![0]!.GetValue<string>());

        var mp3 = Path.Combine(_dir, "out", "mix.mp3");
        var reply = await Call("audio.export", new JsonObject { ["project"] = project.DeepClone(), ["out"] = mp3, ["format"] = "mp3" });
        Assert.True(File.Exists(mp3), reply.ToJsonString());
        Assert.True(new FileInfo(mp3).Length > 10000);

        var bad = await Call("audio.export", new JsonObject { ["project"] = project.DeepClone(), ["out"] = mp3, ["format"] = "ogg" });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ImportedAudioReportsItsLength()
    {
        var file = Wav(Path.Combine(_dir, "mi audio.wav"), 2.5);
        var reply = await Call("audio.import", new JsonObject { ["files"] = new JsonArray(file) });
        var item = reply["result"]!["items"]![0]!;
        Assert.Equal(file, item["file"]!.GetValue<string>());
        Assert.InRange(item["duration"]!.GetValue<double>(), 2.4, 2.6);
    }
}
