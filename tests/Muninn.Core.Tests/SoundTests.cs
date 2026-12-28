using System.Diagnostics;
using System.Globalization;
using Muninn.Core.Audio;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 4: parallel audio tracks, envelopes, ducking, effects, subtitles, speech adapters and the library.</summary>
[Collection("RnnoiseModel")]
public class SoundTests
{
    private static Film SmallFilm(IEnumerable<AudioTrack> tracks, Ducking? ducking = null, double seconds = 8)
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = seconds };
        return new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = tracks.ToList() },
            Ducking = ducking ?? new Ducking(),
            FadeIn = 0,
            FadeOut = 0.5,
        };
    }

    private static RenderPlan Plan(Film film)
    {
        return TimelineResolver.Resolve(film, new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
    }

    private static string Graph(Film film, AudioMix kind = AudioMix.Full)
    {
        var args = AudioMixer.BuildArgs(film, Plan(film), "/out/a.wav", kind);
        return args[args.IndexOf("-filter_complex") + 1];
    }

    private static AudioTrack Music(params Song[] songs)
    {
        return new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Songs = songs.ToList() };
    }

    private static AudioTrack Voice(params AudioClip[] clips)
    {
        return new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice, Clips = clips.ToList() };
    }

    private static Song Song(string file = "/m/a.mp3", double duration = 8)
    {
        return new Song { File = file, Duration = duration };
    }

    // ---- mixing graph ----

    [Fact]
    public void VoiceAndEffectsAreSeparateStreamsPlacedOnTheTimeline()
    {
        var film = SmallFilm(new[]
        {
            Music(Song()),
            Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 2.5, Duration = 3 }),
            new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { new() { Id = "e1", File = "/fx/clap.mp3", Start = 5, Duration = 1.2 } } },
        });
        var graph = Graph(film);
        Assert.Contains("adelay=2500|2500", graph);
        Assert.Contains("adelay=5000|5000", graph);
        Assert.Contains("[voice0c0]", graph);
        Assert.Contains("[fx0c0]", graph);
        Assert.Contains("sidechaincompress", graph);
    }

    [Fact]
    public void AClipIsTrimmedAndFaded()
    {
        var clip = new AudioClip { Id = "v1", File = "/v/a.wav", Start = 1, In = 0.5, Duration = 3, FadeIn = 0.2, FadeOut = 0.4, Volume = 0.8 };
        var film = SmallFilm(new[] { Voice(clip) });
        var graph = Graph(film);
        Assert.Contains("-ss 0.25 -t 3.75 -i /v/a.wav", string.Join(' ', AudioMixer.BuildArgs(film, Plan(film), "/out/a.wav")));
        Assert.Contains("atrim=start=0.25:duration=3", graph);
        Assert.Contains("afade=t=in:d=0.2", graph);
        Assert.Contains("afade=t=out:st=2.6:d=0.4", graph);
        Assert.Contains("volume=0.8", graph);
    }

    [Fact]
    public void EffectsAreLeftOutOfTheOriginalOnlyMix()
    {
        var film = SmallFilm(new[]
        {
            Music(Song()),
            Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 0, Duration = 2 }),
            new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { new() { File = "/fx/a.mp3", Start = 1, Duration = 1 } } },
        });
        var graph = Graph(film, AudioMix.OriginalOnly);
        Assert.DoesNotContain("/fx/a.mp3", string.Join(' ', AudioMixer.BuildArgs(film, Plan(film), "x.wav", AudioMix.OriginalOnly)));
        Assert.DoesNotContain("acrossfade", graph);
        Assert.DoesNotContain("sidechaincompress", graph);
    }

    [Fact]
    public void MutedTracksAreSilentAndSoloKeepsOnlyItself()
    {
        var voice = Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 0, Duration = 2 });
        var muted = SmallFilm(new[] { Music(Song()), voice with { Muted = true } });
        var args = string.Join(' ', AudioMixer.BuildArgs(muted, Plan(muted), "x.wav"));
        Assert.DoesNotContain("/v/a.wav", args);
        Assert.Contains("/m/a.mp3", args);

        var solo = SmallFilm(new[] { Music(Song()), voice with { Solo = true } });
        var soloArgs = string.Join(' ', AudioMixer.BuildArgs(solo, Plan(solo), "x.wav"));
        Assert.Contains("/v/a.wav", soloArgs);
        Assert.DoesNotContain("/m/a.mp3", soloArgs);
        Assert.DoesNotContain("sidechaincompress", soloArgs);
    }

    [Fact]
    public void DuckingFollowsItsSources()
    {
        var tracks = new[]
        {
            Music(Song()),
            Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 1, Duration = 2 }),
            new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { new() { File = "/fx/a.mp3", Start = 4, Duration = 1 } } },
        };
        var voiceOnly = Graph(SmallFilm(tracks));
        Assert.Contains("[voice0c0]asplit=2[voice0c0key][voice0c0mix]", voiceOnly);
        Assert.DoesNotContain("[fx0c0]asplit", voiceOnly);

        var both = Graph(SmallFilm(tracks, new Ducking { Effects = true }));
        Assert.Contains("[voice0c0key][fx0c0key]amix=inputs=2", both);

        var none = Graph(SmallFilm(tracks, new Ducking { Voice = false }));
        Assert.DoesNotContain("sidechaincompress", none);

        var off = Graph(SmallFilm(tracks, new Ducking { Enabled = false }));
        Assert.DoesNotContain("sidechaincompress", off);
    }

    [Fact]
    public void SongVolumeFadesAndEnvelopeAreInTheGraph()
    {
        var song = Song() with { Volume = 0.5, FadeIn = 1, FadeOut = 2, Envelope = new List<VolumePoint> { new(0, 1), new(4, 0.3) } };
        var graph = Graph(SmallFilm(new[] { Music(song) }));
        Assert.Contains("volume=0.5", graph);
        Assert.Contains("afade=t=in:d=1", graph);
        Assert.Contains("afade=t=out:st=6:d=2", graph);
        Assert.Contains("volume=volume='", graph);
        Assert.Contains("eval=frame", graph);
    }

    [Fact]
    public void ALoopedSongRepeatsItsSectionUntilTheLengthIsFilled()
    {
        var song = new Song { File = "/m/a.mp3", In = 2, Duration = 20, Loop = new LoopRange(4, 8) };
        var film = SmallFilm(new[] { Music(song) }, seconds: 20);
        var graph = Graph(film);
        var args = string.Join(' ', AudioMixer.BuildArgs(film, Plan(film), "/out/a.wav"));
        // 6 s to the end of the loop, then 14 s more in 4 s loops: 4 plays of the section, read once and repeated in memory.
        Assert.Contains("-ss 1.75 -t 6.75 -i /m/a.mp3", args);
        Assert.Contains("-ss 3.75 -t 4.75 -i /m/a.mp3", args);
        Assert.Equal(2, args.Split("-i /m/a.mp3").Length - 1);
        Assert.Contains("aloop=loop=3:size=192000", graph);
        Assert.Contains("concat=n=2:v=0:a=1,atrim=end=20", graph);
    }

    [Fact]
    public void ALoopThatFitsInsideTheSongIsIgnored()
    {
        var song = new Song { File = "/m/a.mp3", Duration = 5, Loop = new LoopRange(1, 8) };
        var graph = Graph(SmallFilm(new[] { Music(song) }));
        Assert.DoesNotContain("concat=n=", graph);
    }

    [Fact]
    public void DenoiseAndVoicePresetsAreFilters()
    {
        var previous = AudioFx.RnnoiseModel;
        try
        {
            AudioFx.RnnoiseModel = () => "/models/rnnoise:bd.rnnn";
            var clip = new AudioClip { Id = "v1", File = "/v/a.wav", Start = 0, Duration = 2, Denoise = true, Enhance = AudioFx.VoiceClear };
            var graph = Graph(SmallFilm(new[] { Voice(clip) }));
            Assert.Contains("arnndn=m=/models/rnnoise\\\\:bd.rnnn", graph);
            Assert.Contains("highpass=f=90", graph);
            Assert.Contains("acompressor", graph);

            AudioFx.RnnoiseModel = () => null;
            Assert.StartsWith("afftdn", AudioFx.Denoise());
            Assert.Null(AudioFx.Clean(false, null));
            Assert.Null(AudioFx.Preset("unknown"));
        }
        finally
        {
            AudioFx.RnnoiseModel = previous;
        }
    }

    [Fact]
    public void TheOriginalSoundCanBeCleanedAsATrack()
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Video, Source = "/v/clip.mp4", SourceWidth = 1920, SourceHeight = 1080, Duration = 6, HasAudio = true };
        var film = SmallFilm(new[] { new AudioTrack { Id = "original", Kind = AudioTrackKind.Original, Denoise = true, Enhance = AudioFx.Warm } }) with
        {
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = new List<AudioTrack> { new() { Id = "original", Kind = AudioTrackKind.Original, Denoise = true, Enhance = AudioFx.Warm } } },
        };
        var graph = Graph(film);
        Assert.Contains("equalizer=f=160", graph);
        Assert.True(graph.Contains("arnndn", StringComparison.Ordinal) || graph.Contains("afftdn", StringComparison.Ordinal));
    }

    [Fact]
    public void TheGraphIsStableForTheSameFilmSoThePreviewCacheKeyHolds()
    {
        var film = SmallFilm(new[] { Music(Song()), Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 2, Duration = 2, Envelope = new List<VolumePoint> { new(0, 0), new(1, 1) } }) });
        Assert.Equal(Graph(film), Graph(film with { }));
        var moved = film with { Tracks = film.Tracks with { Audio = new List<AudioTrack> { film.Tracks.Audio[0], Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 2.5, Duration = 2 }) } } };
        Assert.NotEqual(Graph(film), Graph(moved));
    }

    // ---- envelopes ----

    [Fact]
    public void EnvelopeIsALineThroughThePointsAndNeedsTwo()
    {
        Assert.Null(AudioFx.Envelope(null));
        Assert.Null(AudioFx.Envelope(new[] { new VolumePoint(0, 1) }));
        var points = new[] { new VolumePoint(4, 0.2), new VolumePoint(0, 1), new VolumePoint(2, 1) };
        var filter = AudioFx.Envelope(points)!;
        Assert.StartsWith("volume=volume='if(lt(t,2)", filter);
        Assert.Contains("(t-2)/2", filter);
        Assert.EndsWith(":eval=frame", filter);
        Assert.Equal(1, AudioFx.GainAt(points, 1), 3);
        Assert.Equal(0.6, AudioFx.GainAt(points, 3), 3);
        Assert.Equal(0.2, AudioFx.GainAt(points, 9), 3);
        Assert.Equal(1, AudioFx.GainAt(Array.Empty<VolumePoint>(), 5), 3);
    }

    [Fact]
    public void EnvelopeGainsAreClamped()
    {
        var filter = AudioFx.Envelope(new[] { new VolumePoint(0, -3), new VolumePoint(1, 99) })!;
        Assert.DoesNotContain("99", filter);
        Assert.Contains("4", filter);
    }

    // ---- credits and serialisation ----

    [Fact]
    public void CreditsAreCollectedOnceInOrder()
    {
        var film = SmallFilm(new[]
        {
            Music(Song() with { Credit = "\"Carefree\" by Kevin MacLeod, CC BY 4.0" }, Song("/m/b.mp3") with { Credit = "\"Carefree\" by Kevin MacLeod, CC BY 4.0" }),
            new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { new() { File = "/a", Start = 5, Credit = "Clap by Ana, CC BY" }, new() { File = "/b", Start = 1, Credit = "Door by Bob, CC BY" }, new() { File = "/c", Start = 2 } } },
        });
        Assert.Equal(new[] { "\"Carefree\" by Kevin MacLeod, CC BY 4.0", "Door by Bob, CC BY", "Clap by Ana, CC BY" }, AudioFx.Credits(film));
    }

    [Fact]
    public void TheEndCreditsNameCcByMusicAndSounds()
    {
        var film = SmallFilm(new[]
        {
            Music(Song() with { Title = "Carefree", Artist = "Kevin MacLeod", Credit = "\"Carefree\" by Kevin MacLeod, CC BY 4.0" }),
            new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { new() { File = "/a", Start = 5, Credit = "Door by Bob, CC BY" } } },
        });
        var text = Muninn.Core.Directing.AutoText.CreditsText(film);
        Assert.Contains("# Música y sonidos con licencia\n\"Carefree\" by Kevin MacLeod, CC BY 4.0\nDoor by Bob, CC BY", text);
        Assert.DoesNotContain("licencia", Muninn.Core.Directing.AutoText.CreditsText(SmallFilm(new[] { Music(Song()) })));
    }

    [Fact]
    public void AudioModelRoundTripsThroughJson()
    {
        var film = SmallFilm(new[]
        {
            Music(Song() with { Loop = new LoopRange(1, 3), Envelope = new List<VolumePoint> { new(0, 1), new(2, 0.5) }, LibraryId = "carefree" }) with { Muted = false, Solo = true },
            Voice(new AudioClip { Id = "v1", File = "/v/a.wav", Start = 2, Duration = 2, Origin = AudioOrigin.Speech, Text = "Hola", Voice = "davefx", Enhance = AudioFx.VoiceClear, Denoise = true }),
        }) with
        {
            Subtitles = new SubtitleTrack { Burn = true, Style = new SubtitleStyle { Highlight = true }, Cues = new List<SubtitleCue> { new() { Id = "s1", Start = 1, End = 2, Text = "Hola", Words = new List<SubtitleWord> { new("Hola", 1, 2) } } } },
        };
        var project = new Project { Films = new List<Film> { film } };
        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"origin\": \"speech\"", json);
        Assert.Contains("\"kind\": \"voice\"", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(AudioOrigin.Speech, back.Films[0].Tracks.Audio[1].Clips[0].Origin);
        Assert.Equal("Hola", back.Films[0].Tracks.Audio[1].Clips[0].Text);
        Assert.Equal(new LoopRange(1, 3), back.Films[0].Tracks.Audio[0].Songs[0].Loop);
        Assert.True(back.Films[0].Tracks.Audio[0].Solo);
        Assert.True(back.Films[0].Subtitles!.Burn);
        Assert.Equal("Hola", back.Films[0].Subtitles!.Cues[0].Words[0].Text);
    }

    [Fact]
    public void AnOldProjectWithoutTheNewFieldsStillLoads()
    {
        const string json = """{ "version": 1, "films": [ { "id": "f", "name": "n", "tracks": { "visual": [], "audio": [ { "id": "voice", "kind": "voice", "volume": 1, "clips": [ { "file": "/a.wav", "start": 3 } ] } ] } } ] }""";
        var project = ProjectJson.Deserialize<Project>(json);
        var clip = project.Films[0].Tracks.Audio[0].Clips[0];
        Assert.Equal(1, clip.Volume);
        Assert.Equal(AudioOrigin.Import, clip.Origin);
        Assert.False(project.Films[0].Tracks.Audio[0].Muted);
        Assert.Null(project.Films[0].Subtitles);
        Assert.True(project.Films[0].Ducking.Voice);
    }

    // ---- subtitles ----

    private static RecognizedWord W(string text, double start, double end)
    {
        return new RecognizedWord(text, start, end);
    }

    [Fact]
    public void WordsBecomeReadableSubtitles()
    {
        var words = new[]
        {
            W("Hola,", 0.2, 0.6), W("esto", 0.7, 0.9), W("es", 0.9, 1.0), W("una", 1.0, 1.2), W("prueba.", 1.2, 1.8),
            W("Nos", 2.0, 2.2), W("fuimos", 2.2, 2.6), W("a", 2.6, 2.7), W("la", 2.7, 2.8), W("playa", 2.8, 3.3),
            W("después", 6.0, 6.5), W("de", 6.5, 6.6), W("una", 6.6, 6.8), W("larga", 6.8, 7.2), W("pausa", 7.2, 7.8),
        };
        var cues = SubtitleBuilder.Build(words);
        Assert.Equal(3, cues.Count);
        Assert.Equal("Hola, esto es una prueba.", cues[0].Text);
        Assert.Equal(0.2, cues[0].Start, 3);
        Assert.Equal(5, cues[0].Words.Count);
        Assert.True(cues[1].End <= cues[2].Start);
        // Offset moves everything (the voice-over was placed at 10 s).
        Assert.Equal(10.2, SubtitleBuilder.Build(words, 10)[0].Start, 3);
    }

    [Fact]
    public void LongSubtitlesBreakIntoTwoLines()
    {
        var text = "Esta es una frase bastante larga que no cabe en una sola línea de pantalla";
        var wrapped = SubtitleBuilder.Wrap(text, 38);
        Assert.Contains('\n', wrapped);
        Assert.All(wrapped.Split('\n'), line => Assert.True(line.Length <= 44));
        Assert.Equal("corta", SubtitleBuilder.Wrap("corta", 38));
    }

    [Fact]
    public void WhisperJsonBecomesWordsWithoutNoiseLabels()
    {
        const string json = """
        { "transcription": [
          { "offsets": { "from": 0, "to": 40 }, "text": "" },
          { "offsets": { "from": 40, "to": 540 }, "text": " Hola" },
          { "offsets": { "from": 540, "to": 560 }, "text": "," },
          { "offsets": { "from": 600, "to": 900 }, "text": " [Música]" },
          { "offsets": { "from": 900, "to": 1300 }, "text": " mundo." },
          { "offsets": { "from": 1400, "to": 1800 }, "text": " Subtítulos por la comunidad de Amara.org" }
        ] }
        """;
        var words = WhisperJson.Parse(json);
        Assert.Equal(new[] { "Hola,", "mundo." }, words.Select(w => w.Text));
        Assert.Equal(0.04, words[0].Start, 3);
        Assert.Equal(1.3, words[1].End, 3);
    }

    [Fact]
    public void AStretchThatOnlyCreditsASubtitlingCommunityIsDropped()
    {
        const string json = """{ "transcription": [ { "offsets": { "from": 0, "to": 500 }, "text": " Subtítulos" }, { "offsets": { "from": 500, "to": 900 }, "text": " por" }, { "offsets": { "from": 900, "to": 1100 }, "text": " la" }, { "offsets": { "from": 1100, "to": 1800 }, "text": " comunidad" }, { "offsets": { "from": 1800, "to": 2000 }, "text": " de" } ] }""";
        Assert.Empty(WhisperJson.Parse(json));
        Assert.Single(WhisperJson.Parse("""{ "transcription": [ { "offsets": { "from": 0, "to": 500 }, "text": " Hola" } ] }"""));
    }

    [Fact]
    public void SubtitleFilesAreWellFormed()
    {
        var cues = new List<SubtitleCue>
        {
            new() { Id = "s1", Start = 1.5, End = 3.25, Text = "Hola\nmundo", Words = new List<SubtitleWord> { new("Hola", 1.5, 2.2), new("mundo", 2.4, 3.25) } },
            new() { Id = "s2", Start = 3661.007, End = 3662, Text = "Final" },
        };
        var srt = SubtitleWriter.ToSrt(cues);
        Assert.StartsWith("1\n00:00:01,500 --> 00:00:03,250\nHola\nmundo\n\n2\n01:01:01,007 --> 01:01:02,000\nFinal", srt);
        Assert.StartsWith("WEBVTT\n\n00:00:01.500 --> 00:00:03.250", SubtitleWriter.ToVtt(cues));

        var plain = SubtitleWriter.ToAss(cues, new SubtitleStyle(), 1920, 1080);
        Assert.Contains("PlayResY: 1080", plain);
        Assert.Contains("Dialogue: 0,0:00:01.50,0:00:03.25,Sub,,0,0,0,,Hola\\Nmundo", plain);
        Assert.Contains(",3,", plain);

        var karaoke = SubtitleWriter.ToAss(cues, new SubtitleStyle { Highlight = true, Background = false, Position = "top" }, 1920, 1080);
        Assert.Contains("{\\kf70}Hola", karaoke);
        Assert.Contains("{\\k20}", karaoke);
        Assert.Contains("\\N", karaoke);
        Assert.Contains(",8,", karaoke);
    }

    [Fact]
    public void SubtitlesGoIntoTheMp4AsATrackOrArePaintedOn()
    {
        var video = "/work/f.video.mp4";
        var args = RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = video, SoftSrt = "/work/f.srt" }, "/work/a.wav", "/work/m.txt", "/out/film.mp4");
        Assert.Contains("mov_text", args);
        Assert.Contains("language=spa", args);
        Assert.Equal(video, args[args.IndexOf("-i") + 1]);
        Assert.Equal(4, args.Count(a => a == "-i"));

        var plain = RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = video }, "/work/a.wav", "/work/m.txt", "/out/film.mp4");
        Assert.DoesNotContain("mov_text", plain);
        Assert.Equal(3, plain.Count(a => a == "-i"));
    }

    private sealed class FakeRecognizer : ISpeechRecognizer
    {
        public string? Wav { get; private set; }

        /// <summary>The language of each stretch, when it tells it.</summary>
        public Queue<string> Languages { get; } = new();

        public Task<IReadOnlyList<RecognizedWord>> RecognizeAsync(string wav16k, string language, string model, CancellationToken cancellationToken)
        {
            var said = Languages.TryDequeue(out var next) ? next : null;
            Wav = $"{language}/{model}/{Path.GetExtension(wav16k)}";
            return Task.FromResult<IReadOnlyList<RecognizedWord>>(new[] { W("Hola", 1, 1.5), W("mundo.", 1.5, 2) }.Select(w => w with { Language = said }).ToList());
        }
    }

    [Fact]
    public async Task SubtitlesAreGeneratedFromTheSpeechMixWithAFakeRecognizer()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var voice = Path.Combine(dir.Path, "voice.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=300:d=3", voice);
        var film = SmallFilm(new[] { Voice(new AudioClip { Id = "v1", File = voice, Start = 1, Duration = 3 }) });
        var fake = new FakeRecognizer();
        var cues = await SubtitleService.GenerateAsync(film, Plan(film), fake, dir.Path, "es", "small", CancellationToken.None);
        Assert.Equal("es/small/.wav", fake.Wav);
        Assert.Single(cues);
        Assert.Equal("Hola mundo.", cues[0].Text);
        Assert.Empty(Directory.GetFiles(dir.Path, "speech-*"));

        var silent = SmallFilm(new[] { Music(Song()) });
        Assert.Empty(await SubtitleService.GenerateAsync(silent, Plan(silent), fake, dir.Path, "es", "small", CancellationToken.None));
    }

    [Fact]
    public async Task TheLanguageThatWasHeardIsTold()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        Assert.Equal("en", Assert.Single(WhisperJson.Parse("""{ "result": { "language": "en" }, "transcription": [ { "offsets": { "from": 0, "to": 500 }, "text": " Hello" } ] }""")).Language);

        using var dir = new TempDir();
        var voice = Path.Combine(dir.Path, "voice.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=300:d=2", voice);
        // three stretches with a silence between them, and one is taken for another language
        var film = SmallFilm(new[] { Voice(new AudioClip { Id = "v1", File = voice, Start = 0, Duration = 2 }, new AudioClip { Id = "v2", File = voice, Start = 4, Duration = 2 }, new AudioClip { Id = "v3", File = voice, Start = 8, Duration = 2 }) }, seconds: 12);
        async Task<string?> Heard(params string[] languages)
        {
            string? heard = null;
            var fake = new FakeRecognizer();
            languages.ToList().ForEach(fake.Languages.Enqueue);
            await SubtitleService.GenerateAsync(film, Plan(film), fake, dir.Path, "auto", "small", CancellationToken.None, heardIn: l => heard = l);
            Assert.Empty(fake.Languages);
            return heard;
        }

        Assert.Equal("en", await Heard("gl", "en", "en"));
        // a recognizer that does not say it
        Assert.Null(await Heard());
    }

    [Fact]
    public void SpeechStretchesComeFromTheSilenceLog()
    {
        const string log = """
        [silencedetect @ 0x1] silence_start: 0
        [silencedetect @ 0x1] silence_end: 8.02 | silence_duration: 8.02
        [silencedetect @ 0x1] silence_start: 12.5
        [silencedetect @ 0x1] silence_end: 13.2 | silence_duration: 0.7
        [silencedetect @ 0x1] silence_start: 16
        [silencedetect @ 0x1] silence_end: 30 | silence_duration: 14
        [silencedetect @ 0x1] silence_start: 31.5
        """;
        var regions = SpeechRegions.FromSilenceLog(log, 40);
        // 8.02-12.5 and 13.2-16 are one stretch (gap 0.7 s), 30-31.5 another, 31.5-40 is silence.
        Assert.Equal(2, regions.Count);
        Assert.Equal(7.72, regions[0].Start, 2);
        Assert.Equal(16.3, regions[0].End, 2);
        Assert.Equal(29.7, regions[1].Start, 2);
        Assert.Empty(SpeechRegions.FromSilenceLog("[silencedetect @ 0x1] silence_start: 0", 10));
        Assert.Single(SpeechRegions.FromSilenceLog(string.Empty, 10));
    }

    // ---- speech ----

    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public int Calls { get; private set; }

        public string? LastVoice { get; private set; }

        public IReadOnlyList<VoiceInfo> Voices()
        {
            return new[] { new VoiceInfo("one", "Uno", "hombre", "x.onnx", null, "CC0", null), new VoiceInfo("two", "Dos", "mujer", "x.onnx", 1, "CC BY 3.0", "credit") };
        }

        public Task SynthesizeAsync(string text, VoiceInfo voice, double speed, string outputWav, CancellationToken cancellationToken)
        {
            Calls++;
            LastVoice = voice.Id;
            File.WriteAllText(outputWav, text);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SpeechIsCachedByTextVoiceAndSpeed()
    {
        using var dir = new TempDir();
        var synth = new FakeSynth();
        var service = new SpeechService(synth, dir.Path, (_, _) => Task.FromResult(2.5));
        var first = await service.SpeakAsync("Hola  a todos.\n\n", "two", 1, CancellationToken.None);
        var again = await service.SpeakAsync("Hola a todos.", "two", 1, CancellationToken.None);
        Assert.Equal(first.File, again.File);
        Assert.Equal(1, synth.Calls);
        Assert.Equal(2.5, first.Duration);
        Assert.Equal("two", synth.LastVoice);

        await service.SpeakAsync("Hola a todos.", "two", 1.2, CancellationToken.None);
        await service.SpeakAsync("Hola a todos.", "one", 1, CancellationToken.None);
        Assert.Equal(3, synth.Calls);

        // An unknown voice falls back to the first one; nothing is left half-written.
        var fallback = await service.SpeakAsync("Otra cosa", "nope", 1, CancellationToken.None);
        Assert.Equal("one", fallback.Voice);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.part.wav"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SpeakAsync("  ", "one", 1, CancellationToken.None));
    }

    [Fact]
    public void PiperTextIsOneLinePerParagraph()
    {
        Assert.Equal("Hola a todos.\nSegunda línea.\n", SpeechText.ForPiper("  Hola   a todos.\r\n\r\n Segunda   línea.  "));
        var voices = new PiperSynthesizer(null, "/nowhere").Voices();
        Assert.Empty(voices);
        Assert.Contains(PiperSynthesizer.Catalogue, v => v.Id == "sharvard-1" && v.Speaker == 1 && v.Credit is not null);
    }

    // ---- library ----

    [Fact]
    public void LibrarySearchIgnoresAccentsAndFindsTags()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "effects"));
        File.WriteAllText(Path.Combine(dir.Path, "effects", "clap.mp3"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "effects", "waves.mp3"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "effects", "missing-from-disk.mp3"), "x");
        File.Delete(Path.Combine(dir.Path, "effects", "missing-from-disk.mp3"));
        var manifest = new LibraryManifest
        {
            Items = new List<LibraryItem>
            {
                new() { Id = "clap", Kind = "effect", Title = "Applause", TitleEs = "Aplausos", Category = "crowd", CategoryEs = "Gente", Tags = new List<string> { "palmas", "celebración" }, File = "effects/clap.mp3", Duration = 4 },
                new() { Id = "waves", Kind = "ambience", Title = "Sea", TitleEs = "Olas del mar", Category = "nature", CategoryEs = "Naturaleza", Tags = new List<string> { "playa", "agua" }, File = "effects/waves.mp3", Duration = 30 },
                new() { Id = "ghost", Kind = "effect", Title = "Ghost", TitleEs = "Fantasma", File = "effects/missing-from-disk.mp3" },
                new() { Id = "escape", Kind = "effect", Title = "Escape", TitleEs = "Fuera", File = "../outside.mp3" },
            },
        };
        File.WriteAllText(Path.Combine(dir.Path, "manifest.json"), ProjectJson.Serialize(manifest));
        var library = new AudioLibrary(dir.Path);
        Assert.True(library.Installed);
        Assert.Equal(2, library.Items().Count);
        Assert.Equal("clap", library.Search("CELEBRACION").Single().Id);
        Assert.Equal("waves", library.Search("playa agua").Single().Id);
        Assert.Empty(library.Search("playa aplausos"));
        Assert.Equal(2, library.Search(null, "sound").Count);
        Assert.Single(library.Search(null, "ambience"));
        Assert.Single(library.Search(null, null, "crowd"));

        var clip = AudioLibrary.ToClip(library.Find("waves")!, "/lib/waves.mp3", 3, "e1");
        Assert.Equal(AudioOrigin.Library, clip.Origin);
        Assert.Equal(30, clip.Duration);
        Assert.True(clip.FadeOut > 1);
        Assert.Null(clip.Credit);
        // an effect is a description: in the language of the interface
        Assert.Equal("Olas del mar", AudioLibrary.ToClip(library.Find("waves")!, "/lib/waves.mp3", 3, "e1", "es").Label);
        Assert.Equal("Sea", AudioLibrary.ToClip(library.Find("waves")!, "/lib/waves.mp3", 3, "e1", "en").Label);
        Assert.Empty(new AudioLibrary(Path.Combine(dir.Path, "none")).Items());
    }

    // ---- export ----

    [Fact]
    public void AudioExportFormats()
    {
        Assert.Equal(".mp3", AudioExport.Extension("MP3"));
        Assert.Throws<ArgumentException>(() => AudioExport.Extension("ogg"));
        var film = SmallFilm(new[] { Music(Song()) });
        var mp3 = AudioExport.ConvertArgs("/w/mix.wav", "/o/a.mp3", "mp3", film);
        Assert.Contains("libmp3lame", mp3);
        Assert.Contains("title=Prueba", mp3);
        Assert.Contains("flac", AudioExport.ConvertArgs("/w/mix.wav", "/o/a.flac", "flac", film));
        Assert.Contains("pcm_s16le", AudioExport.ConvertArgs("/w/mix.wav", "/o/a.wav", "wav", film));
    }

    // ---- numbers: real ffmpeg ----

    private static double Rms(string wav, double from, double to)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-hide_banner", "-v", "info", "-ss", from.ToString(CultureInfo.InvariantCulture), "-to", to.ToString(CultureInfo.InvariantCulture), "-i", wav, "-af", "astats=measure_overall=RMS_level:measure_perchannel=none", "-f", "null", "-" })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var text = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var line = text.Split('\n').Last(l => l.Contains("RMS level dB", StringComparison.Ordinal));
        var value = line[(line.LastIndexOf(':') + 1)..].Trim();
        return value.Contains("inf", StringComparison.Ordinal) ? -200 : double.Parse(value, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task TheMusicGoesDownUnderTheVoiceAndComesBack()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var music = Path.Combine(dir.Path, "music.wav");
        var voice = Path.Combine(dir.Path, "voice.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=220:d=12", "-af", "volume=0.5", music);
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=1000:d=3", "-af", "volume=0.5", voice);
        var tracks = new[]
        {
            Music(new Song { File = music, Duration = 12 }),
            Voice(new AudioClip { Id = "v1", File = voice, Start = 4, Duration = 3 }),
        };
        var film = SmallFilm(tracks, seconds: 12) with { FadeOut = 0.5 };
        var plan = Plan(film);

        var ducked = Path.Combine(dir.Path, "ducked.wav");
        await AudioMixer.MixAsync(film, plan, ducked, CancellationToken.None);
        var plainFilm = film with { Ducking = new Ducking { Enabled = false } };
        var plain = Path.Combine(dir.Path, "plain.wav");
        await AudioMixer.MixAsync(plainFilm, plan, plain, CancellationToken.None);

        // Compare the 220 Hz music alone: a band-limited read of the same stretch.
        var before = Rms(ducked, 1, 3);
        var under = BandRms(ducked, 220, 5, 6.5);
        var plainUnder = BandRms(plain, 220, 5, 6.5);
        var after = BandRms(ducked, 220, 9.5, 11);
        Assert.True(under < plainUnder - 6, $"ducked {under:F1} dB vs {plainUnder:F1} dB without ducking");
        Assert.True(after > under + 6, $"the music must come back ({after:F1} dB after, {under:F1} dB under the voice)");
        Assert.True(before > -40);
    }

    [Fact]
    public async Task ThePreviewSoundsLikeTheExportedFile()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var music = Path.Combine(dir.Path, "music.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=220:d=20", "-af", "volume='if(lt(t,10),0.5,0.2)':eval=frame", music);
        var film = SmallFilm(new[] { Music(new Song { File = music, Duration = 20 }) }, seconds: 20) with { FadeOut = 0.5 };
        var plan = Plan(film);
        var preview = Path.Combine(dir.Path, "preview.wav");
        await AudioMixer.MixPreviewAsync(film, plan, preview, CancellationToken.None);
        var export = Path.Combine(dir.Path, "export.wav");
        await AudioMixer.MixTwoPassAsync(film, plan, export, LoudnessSpec.File);
        Assert.InRange(Rms(preview, 2, 8) - Rms(export, 2, 8), -0.5, 0.5);
        Assert.InRange(Rms(preview, 12, 16) - Rms(export, 12, 16), -0.5, 0.5);

        // a film with no sound at all still gets its (silent) track
        var mute = SmallFilm(Array.Empty<AudioTrack>(), seconds: 3);
        var silence = Path.Combine(dir.Path, "silence.wav");
        await AudioMixer.MixPreviewAsync(mute, Plan(mute), silence, CancellationToken.None);
        Assert.True(File.Exists(silence));
    }

    private static double BandRms(string wav, double hz, double from, double to)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-hide_banner", "-v", "info", "-ss", from.ToString(CultureInfo.InvariantCulture), "-to", to.ToString(CultureInfo.InvariantCulture), "-i", wav, "-af", $"bandpass=f={hz.ToString(CultureInfo.InvariantCulture)}:width_type=h:w=60,astats=measure_overall=RMS_level:measure_perchannel=none", "-f", "null", "-" })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var text = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var line = text.Split('\n').Last(l => l.Contains("RMS level dB", StringComparison.Ordinal));
        var value = line[(line.LastIndexOf(':') + 1)..].Trim();
        return value.Contains("inf", StringComparison.Ordinal) ? -200 : double.Parse(value, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task AnEnvelopeFadesTheClipAsDrawn()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var tone = Path.Combine(dir.Path, "tone.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=440:d=8", "-af", "volume=0.5", tone);
        var clip = new AudioClip { Id = "e1", File = tone, Start = 0, Duration = 8, Envelope = new List<VolumePoint> { new(0, 1), new(3, 1), new(5, 0.1), new(8, 0.1) } };
        var film = SmallFilm(new[] { new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = new List<AudioClip> { clip } } }, new Ducking(), 8) with { FadeOut = 0.5 };
        var output = Path.Combine(dir.Path, "env.wav");
        await AudioMixer.MixAsync(film, Plan(film), output, CancellationToken.None);
        var loud = BandRms(output, 440, 1, 2.5);
        var quiet = BandRms(output, 440, 5.5, 7);
        // 0.1 is -20 dB.
        Assert.InRange(loud - quiet, 17, 23);
    }

    [Fact]
    public async Task AMixWithHundredsOfClipsPassesItsGraphThroughAFile()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var tone = Path.Combine(dir.Path, "tone.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=440:d=1", tone);
        var clips = Enumerable.Range(0, 160).Select(i => new AudioClip { Id = $"e{i}", File = tone, Start = i * 0.5, Duration = 0.5 }).ToList();
        var film = SmallFilm(new[] { new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = clips } }, new Ducking(), 81);
        Assert.True(Graph(film).Length > 4 * Processing.FfmpegFilterScripts.Threshold, "the graph must be long enough to need a file");
        var output = Path.Combine(dir.Path, "many.wav");
        await AudioMixer.MixAsync(film, Plan(film), output, CancellationToken.None);
        Assert.InRange(await Ffmpeg.DurationAsync(output), 80.9, 81.1);
        Assert.DoesNotContain(Directory.GetFiles(Path.GetTempPath(), "muninn-graph-*.txt"), f => File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void LongGraphsAreMovedToAFileAndShortOnesStay()
    {
        var args = new List<string> { "-i", "a.wav", "-filter_complex", new string('x', 50), "-af", "volume=1", "-map", "[out]", "o.wav" };
        var files = Processing.FfmpegFilterScripts.Externalise(args, "ffmpeg-not-installed", threshold: 10);
        try
        {
            var file = Assert.Single(files);
            Assert.Equal("-/filter_complex", args[2]);
            Assert.Equal(file, args[3]);
            Assert.Equal(new string('x', 50), File.ReadAllText(file));
            Assert.Equal("-af", args[4]);
            Assert.Equal("volume=1", args[5]);
        }
        finally
        {
            files.ForEach(File.Delete);
        }

        Assert.Equal(9, Processing.FfmpegFilterScripts.MajorVersion("ffmpeg version n9.0.1 Copyright (c) 2000-2026 the FFmpeg developers"));
        Assert.Equal(6, Processing.FfmpegFilterScripts.MajorVersion("ffmpeg version 6.1.1-3ubuntu5 Copyright (c) 2000-2023 the FFmpeg developers"));
        Assert.Null(Processing.FfmpegFilterScripts.MajorVersion("ffmpeg version N-118000-g1234abcd Copyright (c) 2000-2025"));
    }

    [Fact]
    public async Task AToolThatCannotStartIsNotReportedAsMissingUnlessItIsMissing()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => Processing.ProcessRunner.RunAsync(Path.Combine(Path.GetTempPath(), "no-such-tool-" + Guid.NewGuid().ToString("N")), Array.Empty<string>()));
        Assert.True(Processing.ProcessRunner.IsNotFound(new System.ComponentModel.Win32Exception(2)));
        Assert.False(Processing.ProcessRunner.IsNotFound(new System.ComponentModel.Win32Exception(206))); // ERROR_FILENAME_EXCED_RANGE: command line too long
        Assert.False(Processing.ProcessRunner.IsNotFound(new System.ComponentModel.Win32Exception(7))); // E2BIG
    }

    [Fact]
    public async Task ALoopedSongFillsItsLengthWithoutGaps()
    {
        if (!Ffmpeg.Available)
        {
            return;
        }

        using var dir = new TempDir();
        var song = Path.Combine(dir.Path, "song.wav");
        await Ffmpeg.RunAsync("-f", "lavfi", "-i", "sine=f=330:d=6", "-af", "volume=0.5", song);
        var looped = new Song { File = song, Duration = 14, Loop = new LoopRange(2, 5) };
        var film = SmallFilm(new[] { Music(looped) }, seconds: 14) with { FadeOut = 0.5 };
        var output = Path.Combine(dir.Path, "loop.wav");
        await AudioMixer.MixAsync(film, Plan(film), output, CancellationToken.None);
        Assert.InRange(await Ffmpeg.DurationAsync(output), 13.9, 14.1);
        Assert.True(BandRms(output, 330, 9, 12) > -30, "the looped part must keep playing");
    }
}

internal static class Ffmpeg
{
    private static readonly Lazy<bool> Present = new(() =>
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, UseShellExecute = false });
            p!.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    });

    public static bool Available => Present.Value;

    public static async Task RunAsync(params string[] args)
    {
        var all = new List<string> { "-v", "error", "-y" };
        // inputs first, output last: "-f lavfi -i x [-af y] out"
        all.AddRange(args);
        var result = await Muninn.Core.Processing.ProcessRunner.RunAsync("ffmpeg", all).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.StdErr);
        }
    }

    public static async Task<double> DurationAsync(string file)
    {
        var result = await Muninn.Core.Processing.ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file }).ConfigureAwait(false);
        return double.Parse(result.StdOut.Trim(), CultureInfo.InvariantCulture);
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "muninn-tests", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            TestFiles.DeleteDirectory(Path);
        }
        catch (IOException)
        {
        }
    }
}
