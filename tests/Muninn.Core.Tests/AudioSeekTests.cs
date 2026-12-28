using System.Diagnostics;
using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

[CollectionDefinition("AudioMixerInputs", DisableParallelization = true)]
public sealed class AudioMixerInputsCollection
{
}

/// <summary>
/// The mix seeks every piece of sound on its input instead of decoding its file from the start (review 02, I-10), and a film with hundreds
/// of pieces still fits the Windows command line (I-11): the files are then opened inside the graph, with the same timing.
/// </summary>
[Collection("AudioMixerInputs")]
public sealed class AudioSeekTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-seek-" + Guid.NewGuid().ToString("N"));
    private readonly int _maxInputChars = AudioMixer.MaxInputChars;

    public AudioSeekTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        AudioMixer.MaxInputChars = _maxInputChars;
        LocalInputs.IsOn = false;
        TestFiles.DeleteDirectory(_dir);
    }

    private static Film FilmWith(IEnumerable<AudioClip> pieces, double seconds)
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = seconds };
        return new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = new List<AudioTrack> { new() { Id = "voice", Kind = AudioTrackKind.Voice, Clips = pieces.ToList() } } },
            FadeIn = 0,
            FadeOut = 0,
        };
    }

    private static RenderPlan Plan(Film film)
    {
        return TimelineResolver.Resolve(film, new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
    }

    /// <summary>A 30 s file, silent except for a tone from 20.0 to 20.5 s; as an AVCHD-like M2TS (AC-3) it starts at 1.4 s, which <c>amovie</c> timestamps carry.</summary>
    private async Task<string> MarkedFileAsync(string extension)
    {
        var path = Path.Combine(_dir, "marked" + extension);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[]
        {
            "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=1000:d=30:sample_rate=48000,volume='between(t,20,20.5)':eval=frame",
            "-f", "lavfi", "-i", "color=c=gray:s=160x90:r=25:d=30", "-shortest", "-c:v", "libx264", "-c:a", extension == ".m2ts" ? "ac3" : "aac", path,
        });
        return path;
    }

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

    [Theory]
    [InlineData(".mp4", false)]
    [InlineData(".mp4", true)]
    [InlineData(".m2ts", false)]
    [InlineData(".m2ts", true)]
    public async Task APieceFromLateInAFileLandsWhereItShouldWithEitherKindOfInput(string extension, bool inGraph)
    {
        var source = await MarkedFileAsync(extension);
        // 19.8 s into the file for 1 s, placed at 0.5 s: the tone is heard from 0.7 to 1.2 s of the film.
        var film = FilmWith(new[] { new AudioClip { Id = "v1", File = source, Start = 0.5, In = 19.8, Duration = 1 } }, 3);
        AudioMixer.MaxInputChars = inGraph ? 0 : _maxInputChars;
        var args = AudioMixer.BuildArgs(film, Plan(film), Path.Combine(_dir, "mix.wav"));
        if (inGraph)
        {
            Assert.DoesNotContain("-i", args);
            Assert.Contains("amovie=", args[args.IndexOf("-filter_complex") + 1], StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("19.55", args[args.IndexOf("-ss") + 1]);
        }

        await ProcessRunner.RunCheckedAsync("ffmpeg", args);
        var wav = Path.Combine(_dir, "mix.wav");
        Assert.True(Rms(wav, 0.8, 1.1) > -40, "the tone is where the piece puts it");
        Assert.True(Rms(wav, 0.0, 0.6) < -60, "nothing before it");
        Assert.True(Rms(wav, 1.35, 2.5) < -60, "nothing after it");
    }

    /// <summary>For the agent server: a song that is a list of other files is not followed either when the files are opened inside the graph.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASongThatNamesAnotherFileDoesNotBringItInWithEitherKindOfInput(bool inGraph)
    {
        var tone = await MarkedFileAsync(".mp4");
        var trap = Path.Combine(_dir, "song's, [1].m4a");
        await File.WriteAllTextAsync(trap, $"""
            <?xml version="1.0"?><MPD xmlns="urn:mpeg:dash:schema:mpd:2011" profiles="urn:mpeg:dash:profile:isoff-on-demand:2011" type="static" mediaPresentationDuration="PT30S"><Period><AdaptationSet mimeType="audio/mp4">
            <Representation id="1" bandwidth="64000"><BaseURL>file://{tone}</BaseURL></Representation></AdaptationSet></Period></MPD>
            """);
        AudioMixer.MaxInputChars = inGraph ? 0 : _maxInputChars;
        List<string> Mix(string file)
        {
            var film = FilmWith(new[] { new AudioClip { Id = "v1", File = file, Start = 0.5, In = 19.8, Duration = 1 } }, 3);
            return AudioMixer.BuildArgs(film, Plan(film), Path.Combine(_dir, "mix.wav"));
        }

        LocalInputs.IsOn = true;
        await ProcessRunner.RunCheckedAsync("ffmpeg", Mix(tone));
        Assert.True(Rms(Path.Combine(_dir, "mix.wav"), 0.8, 1.1) > -40, "a real file is heard");

        await Assert.ThrowsAnyAsync<Exception>(() => ProcessRunner.RunCheckedAsync("ffmpeg", Mix(trap)));
    }

    /// <summary>ffmpeg takes <c>x%d.tif</c> for the pictures x1.tif, x2.tif... and opens those.</summary>
    [Fact]
    public async Task APictureNamedLikeASeriesDoesNotBringTheOthersIn()
    {
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=64x64", "-frames:v", "1", Path.Combine(_dir, "x1.tif") });
        // Windows takes no asterisk in a name
        var series = OperatingSystem.IsWindows() ? new[] { "x%d.tif" } : new[] { "x%d.tif", "x%*.tif" };
        foreach (var name in series.Append("50%.tif"))
        {
            File.Copy(Path.Combine(_dir, "x1.tif"), Path.Combine(_dir, name));
        }

        LocalInputs.IsOn = true;
        async Task<bool> Opens(string name)
        {
            var file = Path.Combine(_dir, name);
            var decoded = await ProcessRunner.RunAsync("ffmpeg", new[] { "-v", "error", "-i", file, "-frames:v", "1", "-f", "null", "-" });
            var probed = await ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", file });
            Assert.Equal(decoded.ExitCode == 0, probed.ExitCode == 0);
            return decoded.ExitCode == 0;
        }

        Assert.True(await Opens("x1.tif"));
        Assert.True(await Opens("50%.tif"));
        foreach (var name in series)
        {
            Assert.False(await Opens(name), name);
        }
    }

    [Fact]
    public void ThreeHundredPiecesWithLongPathsStayUnderTheWindowsCommandLineLimit()
    {
        var folder = "/home/somebody-with-a-long-name/Pictures/Holidays in the north of Portugal 2026/Day 04 - Porto and the Douro valley/";
        var pieces = Enumerable.Range(0, 300).Select(i => new AudioClip { Id = $"v{i}", File = $"{folder}VID_20260704_{i:D6}_recorded_with_the_main_camera.mp4", Start = i * 2, In = 5, Duration = 2 });
        var film = FilmWith(pieces, 600);
        var previous = AudioMixer.StartTimeOf;
        AudioMixer.StartTimeOf = _ => 0;
        try
        {
            var args = AudioMixer.BuildArgs(film, Plan(film), "/out/a.wav");
            // The graph goes to a file (FfmpegFilterScripts); what stays on the command line is everything else.
            var graphAt = args.IndexOf("-filter_complex") + 1;
            var commandLine = args.Where((_, i) => i != graphAt).Sum(a => a.Length + 3);
            Assert.True(commandLine < 24000, $"{commandLine} characters on the command line");
            // Every piece is read: the first ones as inputs, the rest inside the graph.
            Assert.Equal(300, args.Count(a => a == "-i") + args[graphAt].Split("amovie=").Length - 1);
            Assert.Contains("amovie=", args[graphAt], StringComparison.Ordinal);
        }
        finally
        {
            AudioMixer.StartTimeOf = previous;
        }
    }

    [Fact]
    public async Task ALoopedSongFillsTheFilmFromOneInput()
    {
        var song = Path.Combine(_dir, "song.wav");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=330:d=6:sample_rate=48000", "-af", "volume=0.5", song });
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = 20 };
        var film = new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip }, Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = song, Duration = 20, Loop = new LoopRange(1, 1.5) } } } } },
            FadeIn = 0,
            FadeOut = 0,
        };
        var args = AudioMixer.BuildArgs(film, Plan(film), Path.Combine(_dir, "loop.wav"));
        Assert.Equal(2, args.Count(a => a == "-i"));
        await ProcessRunner.RunCheckedAsync("ffmpeg", args);
        var wav = Path.Combine(_dir, "loop.wav");
        var probe = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", wav });
        Assert.Equal(20, double.Parse(probe.StdOut.Trim(), CultureInfo.InvariantCulture), 1);
        Assert.True(Rms(wav, 14, 16) > -40, "the loop still plays near the end");
    }
}
