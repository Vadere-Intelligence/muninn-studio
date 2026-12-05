using Muninn.Core.Audio;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Leftover rows of the Magix parity list: free equaliser, standalone containers, Whisper on the graphics card and subtitles through the text layer.</summary>
public class LeftoversTests
{
    private static Film SmallFilm(IEnumerable<AudioTrack> tracks, SubtitleTrack? subtitles = null)
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = 8 };
        return new Film { Id = "f1", Name = "Prueba", Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = tracks.ToList() }, FadeIn = 0, FadeOut = 0.5, Subtitles = subtitles };
    }

    private static RenderPlan Plan(Film film, int width = 1280, int height = 720)
    {
        return TimelineResolver.Resolve(film, new OutputSettings { Width = width, Height = height, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
    }

    // ---- free equaliser ----

    [Fact]
    public void AFlatEqualiserAddsNothing()
    {
        Assert.Null(AudioFx.Eq(null));
        Assert.Null(AudioFx.Eq(new AudioEq { Bands = new() { new EqBand(1000, 0) } }));
        Assert.Null(AudioFx.Clean(false, null, new AudioEq()));
    }

    [Fact]
    public void TheEqualiserIsShelvesAndBands()
    {
        var eq = new AudioEq { LowGain = 4, LowFreq = 120, Bands = new() { new EqBand(500, -3, 1.5), new EqBand(2000, 2.5, 0.8) }, HighGain = -5, HighFreq = 9000 };
        Assert.Equal("bass=g=4:f=120:t=s,equalizer=f=500:t=q:w=1.5:g=-3,equalizer=f=2000:t=q:w=0.8:g=2.5,treble=g=-5:f=9000:t=s", AudioFx.Eq(eq));
    }

    [Fact]
    public void TheEqualiserKeepsToSaneLimits()
    {
        var eq = new AudioEq { LowGain = 99, Bands = new() { new EqBand(1, 40, 99), new EqBand(5000, 1), new EqBand(6000, 1), new EqBand(7000, 1) } };
        var filter = AudioFx.Eq(eq)!;
        Assert.Contains("bass=g=18", filter);
        Assert.Contains("equalizer=f=20:t=q:w=10:g=18", filter);
        Assert.Equal(3, filter.Split("equalizer=").Length - 1);
    }

    [Fact]
    public void TheEqualiserComesAfterTheNoiseAndThePreset()
    {
        var chain = AudioFx.Clean(false, AudioFx.VoiceClear, new AudioEq { HighGain = 3 })!;
        Assert.True(chain.IndexOf("highpass", StringComparison.Ordinal) < chain.IndexOf("treble", StringComparison.Ordinal));
    }

    [Fact]
    public void TonePresetsAreAvailableAndFilterTheSound()
    {
        var ids = AudioFx.Presets.Select(p => p.Id).ToList();
        foreach (var id in new[] { "bass-up", "bass-down", "radio", "phone", "bright" })
        {
            Assert.Contains(id, ids);
            Assert.NotNull(AudioFx.Preset(id));
            Assert.NotNull(AudioFx.EqPreset(id));
        }

        Assert.Null(AudioFx.EqPreset(AudioFx.VoiceClear));
        Assert.Contains("bass=g=6", AudioFx.Preset(AudioFx.BassUp));
    }

    [Fact]
    public void AClipOrTrackEqualiserReachesTheMix()
    {
        var eq = new AudioEq { Bands = new() { new EqBand(1000, 3) } };
        var clipFilm = SmallFilm(new[] { new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice, Clips = new() { new AudioClip { Id = "v", File = "/v/a.wav", Start = 0, Duration = 2, Eq = eq } } } });
        Assert.Contains("equalizer=f=1000", Graph(clipFilm));

        // A clip without its own curve takes the track's.
        var trackFilm = SmallFilm(new[] { new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice, Eq = eq, Clips = new() { new AudioClip { Id = "v", File = "/v/a.wav", Start = 0, Duration = 2 } } } });
        Assert.Contains("equalizer=f=1000", Graph(trackFilm));

        var music = SmallFilm(new[] { new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Eq = eq, Songs = new() { new Song { File = "/m/a.mp3", Duration = 8 } } } });
        Assert.Contains("equalizer=f=1000", Graph(music));
    }

    [Fact]
    public void TheEqualiserSurvivesTheProjectFile()
    {
        var track = new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice, Eq = new AudioEq { LowGain = 3, Bands = new() { new EqBand(800, -2, 1.2) } } };
        var back = ProjectJson.Deserialize<AudioTrack>(ProjectJson.Serialize(track));
        Assert.Equal(3, back.Eq!.LowGain);
        Assert.Equal(new EqBand(800, -2, 1.2), back.Eq.Bands[0]);
    }

    private static string Graph(Film film)
    {
        var args = AudioMixer.BuildArgs(film, Plan(film), "/out/a.wav");
        return args[args.IndexOf("-filter_complex") + 1];
    }

    // ---- containers ----

    private static List<string> Mux(string format, bool subtitles = true)
    {
        return RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = "/w/v.mp4", SoftSrt = subtitles ? "/w/f.srt" : null }, "/w/a.wav", "/w/m.txt", "/out/film.x", format);
    }

    [Fact]
    public void Mp4IsTheDefaultAndStaysAsItWas()
    {
        var args = RenderPipeline.BuildMuxArgs(new SubtitleOutput { Video = "/w/v.mp4" }, "/w/a.wav", "/w/m.txt", "/out/film.mp4");
        Assert.Equal(new[] { "-c:v", "copy", "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", "-f", "mp4", "/out/film.mp4" }, args.Skip(args.IndexOf("-c:v")).ToArray());
        Assert.Contains("2", args.Skip(args.IndexOf("-map_chapters") + 1).Take(1));
    }

    [Fact]
    public void EveryFormatHasAnIdAnExtensionAndAMuxer()
    {
        Assert.Equal(new[] { "mp4", "mkv", "mov", "prores", "webm", "webm-av1", "mpeg2", "avi", "avi-mjpeg", "wmv" }, OutputFormats.All.Select(f => f.Id).ToArray());
        foreach (var format in OutputFormats.All)
        {
            var args = Mux(format.Id);
            Assert.Equal(new[] { "-f", format.Muxer, "/out/film.x" }, args.TakeLast(3).ToArray());
            Assert.StartsWith(".", format.Extension);
        }

        Assert.Throws<ArgumentException>(() => OutputFormats.Find("flv"));
    }

    [Fact]
    public void MkvKeepsTheVideoAndTheSubtitlesAsSrt()
    {
        var args = Mux("mkv");
        Assert.Contains("copy", args);
        Assert.Equal("srt", args[args.IndexOf("-c:s") + 1]);
        Assert.DoesNotContain("+faststart", args);
    }

    [Fact]
    public void ProResIsFor422HqEditing()
    {
        var args = Mux("prores");
        Assert.Equal("prores_ks", args[args.IndexOf("-c:v") + 1]);
        Assert.Equal("3", args[args.IndexOf("-profile:v") + 1]);
        Assert.Equal("yuv422p10le", args[args.IndexOf("-pix_fmt") + 1]);
        Assert.Equal("pcm_s16le", args[args.IndexOf("-c:a") + 1]);
    }

    [Fact]
    public void WebmUsesTheOpenCodecsAndWebVttSubtitles()
    {
        var vp9 = Mux("webm");
        Assert.Contains("libvpx-vp9", vp9);
        Assert.Contains("libopus", vp9);
        Assert.Equal("webvtt", vp9[vp9.IndexOf("-c:s") + 1]);
        Assert.Contains("libsvtav1", Mux("webm-av1"));
    }

    [Fact]
    public void OldFormatsHaveNoSubtitleTrackNorChapters()
    {
        foreach (var id in new[] { "mpeg2", "avi", "avi-mjpeg" })
        {
            var args = Mux(id);
            Assert.DoesNotContain("-c:s", args);
            Assert.Equal(3, args.Count(a => a == "-i"));
            Assert.Equal("-1", args[args.IndexOf("-map_chapters") + 1]);
        }

        var mpeg = Mux("mpeg2");
        Assert.Equal("mpeg2video", mpeg[mpeg.IndexOf("-c:v") + 1]);
        Assert.Equal("mpeg", mpeg[mpeg.IndexOf("-f") + 1]);
        Assert.Contains("mjpeg", Mux("avi-mjpeg"));
    }

    [Fact]
    public void AFormatNeedsItsEncoder()
    {
        var previous = OutputFormats.EncoderProbe;
        try
        {
            OutputFormats.EncoderProbe = () => new HashSet<string> { "libvpx-vp9", "mpeg4" };
            ResetProbe();
            Assert.True(OutputFormats.IsAvailable(OutputFormats.Find("mkv")));
            Assert.True(OutputFormats.IsAvailable(OutputFormats.Find("webm")));
            Assert.False(OutputFormats.IsAvailable(OutputFormats.Find("prores")));
            Assert.False(OutputFormats.IsAvailable(OutputFormats.Find("webm-av1")));

            // Xvid falls back to ffmpeg's own MPEG-4 encoder.
            Assert.True(OutputFormats.IsAvailable(OutputFormats.Find("avi")));
            Assert.Contains("mpeg4", Mux("avi"));
        }
        finally
        {
            OutputFormats.EncoderProbe = previous;
            ResetProbe();
        }
    }

    private static void ResetProbe()
    {
        typeof(OutputFormats).GetField("_encoders", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, null);
    }

    // ---- subtitles through the text layer ----

    private static SubtitleCue Cue(string id, double start, double end, string text, params (string Word, double Start, double End)[] words)
    {
        return new SubtitleCue { Id = id, Start = start, End = end, Text = text, Words = words.Select(w => new SubtitleWord(w.Word, w.Start, w.End)).ToList() };
    }

    private static SubtitleTrack Track(string? preset = null, bool burn = true, params SubtitleCue[] cues)
    {
        return new SubtitleTrack { Burn = burn, Style = new SubtitleStyle { Preset = preset, Background = false }, Cues = cues.ToList() };
    }

    [Fact]
    public void OnlyBurntInSubtitlesBecomeText()
    {
        var cue = Cue("s1", 1, 3, "Hola");
        Assert.Empty(SubtitleLayer.Items(null, 1920, 1080));
        Assert.Empty(SubtitleLayer.Items(Track(null, false, cue), 1920, 1080));
        Assert.Empty(SubtitleLayer.Items(Track(null, true, cue) with { Enabled = false }, 1920, 1080));
        Assert.Single(SubtitleLayer.Items(Track(null, true, cue), 1920, 1080));
    }

    [Fact]
    public void OlderFilmsKeepTheirLookThroughTheSwitches()
    {
        Assert.Equal("box", SubtitleLayer.PresetOf(new SubtitleStyle { Background = true }));
        Assert.Equal("classic", SubtitleLayer.PresetOf(new SubtitleStyle { Background = false }));
        Assert.Equal("karaoke", SubtitleLayer.PresetOf(new SubtitleStyle { Highlight = true }));
        Assert.Equal("cine", SubtitleLayer.PresetOf(new SubtitleStyle { Preset = "cine" }));
        Assert.Equal("classic", SubtitleLayer.PresetOf(new SubtitleStyle { Preset = "nope", Background = false }));
    }

    [Fact]
    public void EachLookHasItsOwnStyle()
    {
        var cue = Cue("s1", 1, 3, "Hola amigos");
        TextItem Of(string preset)
        {
            return SubtitleLayer.Items(Track(preset, true, cue), 1920, 1080)[0];
        }

        Assert.True(Of("classic").Outline > 0);
        Assert.Null(Of("classic").BoxColor);
        Assert.NotNull(Of("box").BoxColor);
        Assert.Equal("Cormorant Garamond", Of("cine").Font);
        Assert.True(Of("cine").Italic);
        Assert.Equal("none", Of("karaoke").Animation.In);
        Assert.Equal(TextAnchor.Time, Of("classic").Anchor);
        Assert.Equal(1, Of("classic").Start);
        Assert.Equal(2, Of("classic").Duration, 6);
    }

    [Fact]
    public void ThePositionFollowsTheStyleAndTheTextLayerKeepsItInTheSafeArea()
    {
        var cue = Cue("s1", 0, 2, "Hola");
        var bottom = SubtitleLayer.Items(Track("classic", true, cue), 1080, 1920)[0];
        var top = SubtitleLayer.Items(Track("classic", true, cue) with { Style = new SubtitleStyle { Preset = "classic", Position = "top" } }, 1080, 1920)[0];
        Assert.True(bottom.Y > 2.0 / 3);
        Assert.True(top.Y < 1.0 / 3);
        Assert.Equal(TextAlign.Center, bottom.Align);

        // Vertical pictures get larger letters and a wider block than a 16:9 one.
        var wide = SubtitleLayer.Items(Track("classic", true, cue), 1920, 1080)[0];
        Assert.True(bottom.Size > wide.Size);
        Assert.True(bottom.MaxWidth > wide.MaxWidth);
    }

    [Fact]
    public void KaraokeFollowsTheWordsOnlyWhileTheyStillMatch()
    {
        var cue = Cue("s1", 10, 13, "Hola buenas tardes", ("Hola", 10, 10.5), ("buenas", 11, 11.8), ("tardes", 12, 12.6));
        var lit = SubtitleLayer.Items(Track("karaoke", true, cue), 1920, 1080)[0].Highlight!;
        Assert.Equal(3, lit.Words.Count);
        Assert.Equal(0, lit.Words[0].Start);

        // A word stays lit until the next one starts; the last one until the end of the cue.
        Assert.Equal(1, lit.Words[0].End, 3);
        Assert.Equal(3, lit.Words[2].End, 3);

        var corrected = cue with { Text = "Hola muy buenas tardes" };
        Assert.Null(SubtitleLayer.Items(Track("karaoke", true, corrected), 1920, 1080)[0].Highlight);
        Assert.Null(SubtitleLayer.Items(Track("karaoke", true, Cue("s2", 0, 2, "Sin palabras")), 1920, 1080)[0].Highlight);
        Assert.Null(SubtitleLayer.Items(Track("classic", true, cue), 1920, 1080)[0].Highlight);
    }

    [Fact]
    public void TheRenderPlanCarriesTheSubtitlesAboveTheOtherTexts()
    {
        var film = SmallFilm(Array.Empty<AudioTrack>(), Track("box", true, Cue("s1", 1, 3, "Hola"), Cue("s2", 4, 6, "Adiós")));
        film = film with { TextItems = new List<TextItem> { new() { Id = "t1", Text = "Título", Anchor = TextAnchor.Time, Start = 0, Duration = 2 } } };
        var plan = Plan(film);
        Assert.Equal(new[] { "t1", "sub-s1", "sub-s2" }, plan.Texts.Select(t => t.Id).ToArray());
        Assert.Equal(25, plan.Texts[1].StartFrame);
        Assert.Equal(50, plan.Texts[1].Frames);
        Assert.Empty(Plan(film with { Subtitles = film.Subtitles! with { Burn = false } }).Texts.Where(t => t.Id.StartsWith("sub-", StringComparison.Ordinal)));
    }

    [Fact]
    public void ACueIsNotAnItemInTheProject()
    {
        var film = SmallFilm(Array.Empty<AudioTrack>(), Track("classic", true, Cue("s1", 1, 3, "Hola")));
        _ = Plan(film);
        Assert.Empty(film.TextItems);
    }

    // ---- Whisper on the graphics card ----

    [UnixFact]
    public async Task WhisperFallsBackToTheCpuWhenTheGraphicsCardRunFails()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-whisper-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var previous = Environment.GetEnvironmentVariable("MUNINN_WHISPER");
        try
        {
            Environment.SetEnvironmentVariable("MUNINN_WHISPER", dir);
            File.WriteAllText(Path.Combine(dir, "ggml-small.bin"), "x");
            var wav = Path.Combine(dir, "a.wav");
            File.WriteAllText(wav, "x");
            var json = "{\"transcription\":[{\"text\":\" hola\",\"offsets\":{\"from\":0,\"to\":500}}]}";
            var gpu = Script(dir, "gpu", "exit 3");
            var cpu = Script(dir, "cpu", $"for a in \"$@\"; do case \"$prev\" in -of) echo '{json}' > \"$a.json\";; esac; prev=\"$a\"; done");

            var viaCpu = new WhisperCppRecognizer(cpu, (gpu, new Dictionary<string, string>()));
            var words = await viaCpu.RecognizeAsync(wav, "es", "small", CancellationToken.None);
            Assert.Equal("hola", words.Single().Text);

            // When the graphics card works, the CPU build is never needed.
            var good = Script(dir, "good", $"for a in \"$@\"; do case \"$prev\" in -of) echo '{json}' > \"$a.json\";; esac; prev=\"$a\"; done");
            var onlyGpu = new WhisperCppRecognizer(null, (good, new Dictionary<string, string>()));
            Assert.Single(await onlyGpu.RecognizeAsync(wav, "es", "small", CancellationToken.None));

            // Both broken: the error says so.
            var broken = new WhisperCppRecognizer(gpu, (gpu, new Dictionary<string, string>()));
            await Assert.ThrowsAsync<InvalidOperationException>(() => broken.RecognizeAsync(wav, "es", "small", CancellationToken.None));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_WHISPER", previous);
            TestFiles.DeleteDirectory(dir);
        }
    }

    private static string Script(string dir, string name, string body)
    {
        var path = Path.Combine(dir, name + ".sh");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public void TheGraphicsCardBuildIsOptionalAndCanBeSwitchedOff()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-cuda-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var saved = new[] { "MUNINN_WHISPER_CUDA", "MUNINN_WHISPER_GPU", "MUNINN_CUDA_LIBS" }.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            Environment.SetEnvironmentVariable("MUNINN_WHISPER_CUDA", dir);
            Environment.SetEnvironmentVariable("MUNINN_WHISPER_GPU", null);
            var cudaLibs = Path.Combine(Path.GetTempPath(), "cuda-lib");
            Environment.SetEnvironmentVariable("MUNINN_CUDA_LIBS", cudaLibs);
            Assert.Null(AudioTools.WhisperGpu());

            File.WriteAllText(Path.Combine(dir, "whisper-cli" + Muninn.Core.Platforms.Platform.ExeSuffix), "x");
            var found = AudioTools.WhisperGpu()!.Value;
            Assert.Equal(Path.Combine(dir, "whisper-cli" + Muninn.Core.Platforms.Platform.ExeSuffix), found.Executable);
            Assert.StartsWith($"{dir}{Path.PathSeparator}{cudaLibs}", found.Environment[OperatingSystem.IsWindows() ? "PATH" : "LD_LIBRARY_PATH"], StringComparison.Ordinal);

            Environment.SetEnvironmentVariable("MUNINN_WHISPER_GPU", "0");
            Assert.Null(AudioTools.WhisperGpu());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_WHISPER_CUDA", saved[0]);
            Environment.SetEnvironmentVariable("MUNINN_WHISPER_GPU", saved[1]);
            Environment.SetEnvironmentVariable("MUNINN_CUDA_LIBS", saved[2]);
            TestFiles.DeleteDirectory(dir);
        }
    }
}
