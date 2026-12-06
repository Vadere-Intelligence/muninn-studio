using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>The music drops while a video scene of the main track is on screen.</summary>
public class MusicUnderVideoTests
{
    private static Clip Photo(string id, double seconds = 4, Transition? transition = null)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = $"/media/{id}.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = seconds, Transition = transition };
    }

    private static Clip Video(string id, double seconds = 4, double? under = null, double? speed = null, Transition? transition = null)
    {
        return new Clip { Id = id, Kind = ClipKind.Video, Source = $"/media/{id}.mp4", SourceWidth = 1920, SourceHeight = 1080, Duration = seconds, HasAudio = true, MusicUnderVideo = under, Video = speed is { } s ? new VideoEdit { Speed = s } : null, Transition = transition };
    }

    private static Film FilmOf(double level, params Clip[] clips)
    {
        return new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = clips.ToList(), Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = 40 } } } } },
            FadeIn = 0,
            FadeOut = 0.5,
            MusicUnderVideo = level,
        };
    }

    private static RenderPlan Plan(Film film)
    {
        return TimelineResolver.Resolve(film, new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25, 1) }, c => new ResolvedAsset(c.Source, 1920, 1080));
    }

    private static double GainAt(Film film, double time)
    {
        var curve = MusicUnderVideo.Curve(film, Plan(film));
        return curve is null ? 1 : AudioFx.GainAt(curve, time);
    }

    [Fact]
    public void TheDefaultLeavesTheMixExactlyAsBefore()
    {
        var clips = new[] { Photo("a"), Video("b"), Photo("c") };
        var plain = FilmOf(1, clips);
        Assert.Null(MusicUnderVideo.Curve(plain, Plan(plain)));
        var args = string.Join(' ', AudioMixer.BuildArgs(plain, Plan(plain), "x.wav"));

        // Same arguments as a film that never heard of the setting.
        var untouched = plain with { MusicUnderVideo = 1 };
        Assert.Equal(AudioMixer.BuildArgs(untouched, Plan(untouched), "x.wav"), AudioMixer.BuildArgs(plain, Plan(plain), "x.wav"));
        Assert.DoesNotContain("eval=frame", args);
    }

    [Fact]
    public void ASingleVideoDropsTheMusicForItsScreenTime()
    {
        var film = FilmOf(0.2, Photo("a"), Video("b"), Photo("c"));
        Assert.Equal(1, GainAt(film, 3), 3);
        Assert.Equal(0.2, GainAt(film, 4.2), 3);
        Assert.Equal(0.2, GainAt(film, 7.5), 3);
        Assert.Equal(1, GainAt(film, 9), 3);
        // Ramps of half a second: halfway down in the middle of the ramp, already down when the picture is fully in (a hard cut at 4 s).
        Assert.Equal(0.6, GainAt(film, 3.75), 3);
        Assert.Equal(0.2, GainAt(film, 4.0), 3);
    }

    [Fact]
    public void ATransitionIntoTheVideoCentresTheRampOnIt()
    {
        var film = FilmOf(0, Photo("a", transition: new Transition { Name = "fade", Duration = 1 }), Video("b"), Photo("c"));
        var plan = Plan(film);
        var start = plan.Clips[1].StartFrame / 25.0;
        Assert.Equal(3, start, 3);
        Assert.Equal(1, GainAt(film, start), 3);
        Assert.Equal(0.5, GainAt(film, start + 0.5), 3);
        Assert.Equal(0, GainAt(film, start + 1), 3);
    }

    [Fact]
    public void BackToBackVideosDoNotLetTheMusicBounce()
    {
        var film = FilmOf(0.3, Photo("a"), Video("b"), Video("c"), Photo("d"));
        for (var t = 4.0; t <= 12; t += 0.04)
        {
            Assert.True(GainAt(film, t) <= 0.3 + 1e-6, $"music came back up at {t}");
        }

        Assert.Equal(1, GainAt(film, 13), 3);
    }

    [Fact]
    public void ScenesWithADifferentLevelGoStraightFromOneToTheOther()
    {
        var film = FilmOf(0.5, Photo("a"), Video("b"), Video("c", under: 0), Photo("d"));
        Assert.Equal(0.5, GainAt(film, 6), 3);
        Assert.Equal(0, GainAt(film, 10), 3);
    }

    [Fact]
    public void AVideoAtTheStartOrTheEndOfTheFilm()
    {
        var film = FilmOf(0, Video("a"), Photo("b"), Video("c"));
        Assert.Equal(0, GainAt(film, 0), 3);
        Assert.Equal(0, GainAt(film, 3.9), 3);
        Assert.Equal(1, GainAt(film, 6), 3);
        Assert.Equal(0, GainAt(film, 11), 3);
        Assert.Equal(0, GainAt(film, 12), 3);
    }

    [Fact]
    public void ASpeedChangedVideoFollowsItsScreenTime()
    {
        // 8 s of source at 2x occupies 4 s of the film.
        var film = FilmOf(0, Photo("a"), Video("b", seconds: 4, speed: 2), Photo("c", 6));
        Assert.Equal(0, GainAt(film, 7.9), 3);
        Assert.Equal(1, GainAt(film, 9), 3);
    }

    [Fact]
    public void TheOverrideWinsOverTheFilmLevel()
    {
        var zero = FilmOf(1, Photo("a"), Video("b", under: 0), Photo("c"));
        Assert.Equal(0, GainAt(zero, 6), 3);
        var full = FilmOf(0, Photo("a"), Video("b", under: 1), Photo("c"));
        Assert.Null(MusicUnderVideo.Curve(full, Plan(full)));
        var mixed = FilmOf(0, Photo("a"), Video("b", under: 1), Video("c"), Photo("d"));
        Assert.Equal(1, GainAt(mixed, 5), 3);
        Assert.Equal(0, GainAt(mixed, 10), 3);
    }

    [Fact]
    public void PhotosAndOverlaysNeverTriggerIt()
    {
        var film = FilmOf(0, Photo("a"), Photo("b")) with
        {
            Overlays = new List<OverlayItem> { new() { Id = "o1", Kind = OverlayKind.Video, Source = "/media/o.mp4", HasAudio = true } },
        };
        Assert.Null(MusicUnderVideo.Curve(film, Plan(film)));
    }

    [Fact]
    public void TheCurveIsMergedIntoTheMixAndNotIntoTheUsersEnvelope()
    {
        var film = FilmOf(0, Photo("a"), Video("b"), Photo("c"));
        var music = film.Tracks.Audio[0] with { Envelope = new List<VolumePoint> { new(0, 1), new(5, 0.5) } };
        film = film with { Tracks = film.Tracks with { Audio = new List<AudioTrack> { music } } };
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav");
        var graph = args[args.IndexOf("-filter_complex") + 1];
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(graph, "eval=frame").Count);
        Assert.Equal(new List<VolumePoint> { new(0, 1), new(5, 0.5) }, music.Envelope);
    }

    [Fact]
    public void TheOriginalOnlyMixHasNoMusicToLower()
    {
        var film = FilmOf(0, Photo("a"), Video("b"));
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav", AudioMix.OriginalOnly);
        Assert.DoesNotContain("eval=frame", string.Join(' ', args));
    }

    [Fact]
    public void TheSettingsRoundTripAndOldProjectsLoadUnchanged()
    {
        var film = FilmOf(0.4, Photo("a"), Video("b", under: 0));
        var json = ProjectJson.Serialize(new Project { Films = new List<Film> { film } });
        Assert.Contains("\"musicUnderVideo\": 0.4", json);
        Assert.Contains("\"musicUnderVideo\": 0", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(0.4, back.Films[0].MusicUnderVideo);
        Assert.Equal(0, back.Films[0].Tracks.Visual[1].MusicUnderVideo);
        Assert.Null(back.Films[0].Tracks.Visual[0].MusicUnderVideo);

        const string old = """{ "version": 1, "films": [ { "id": "f", "name": "n", "tracks": { "visual": [ { "id": "c", "kind": "video", "source": "/a.mp4", "duration": 3 } ], "audio": [] } } ] }""";
        var loaded = ProjectJson.Deserialize<Project>(old);
        Assert.Equal(1, loaded.Films[0].MusicUnderVideo);
        Assert.Null(loaded.Films[0].Tracks.Visual[0].MusicUnderVideo);
        Assert.DoesNotContain("musicUnderVideo", ProjectJson.Serialize(loaded.Films[0].Tracks.Visual[0]));
    }

    [Fact]
    public void TheSanitizerKeepsTheLevelsInRange()
    {
        var film = FilmOf(3, Photo("a"), Video("b", under: -2));
        var clean = ProjectSanitizer.Sanitize(new Project { Films = new List<Film> { film } }).Films[0];
        Assert.Equal(1, clean.MusicUnderVideo);
        Assert.Equal(0, clean.Tracks.Visual[1].MusicUnderVideo);
    }

    [Fact]
    public void TheFilterIsFlatAndShortForHundredsOfVideos()
    {
        var film = BigFilm();
        var filter = MusicUnderVideo.Filter(film, Plan(film))!;
        Assert.DoesNotContain("if(", filter);
        Assert.True(filter.Length < 40000, $"filter is {filter.Length} characters");
        var depth = 0;
        var max = 0;
        foreach (var c in filter)
        {
            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            max = Math.Max(max, depth);
        }

        Assert.True(max <= 8, $"bracket depth {max}");
    }

    [Fact]
    public void FourHundredVideosMatchTheCurveInRealFfmpeg()
    {
        if (!FfmpegAvailable())
        {
            return;
        }

        var film = BigFilm();
        var plan = Plan(film);
        var curve = MusicUnderVideo.Curve(film, plan)!;
        var filter = MusicUnderVideo.Filter(film, plan)!;
        var seconds = plan.TotalFrames / 25.0;
        const int rate = 8000;
        var pcm = RunFfmpeg($"-v error -f lavfi -i sine=f=440:r={rate}:samples_per_frame=80:d={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} -af \"{filter}\" -f s16le -ac 1 -");
        var samples = new short[pcm.Length / 2];
        Buffer.BlockCopy(pcm, 0, samples, 0, samples.Length * 2);
        Assert.True(samples.Length >= (int)(seconds * rate) - 10, "ffmpeg produced the whole length");

        double Rms(double centre)
        {
            var from = Math.Max(0, (int)((centre - 0.025) * rate));
            var to = Math.Min(samples.Length, (int)((centre + 0.025) * rate));
            double sum = 0;
            for (var k = from; k < to; k++)
            {
                sum += (double)samples[k] * samples[k];
            }

            return Math.Sqrt(sum / Math.Max(1, to - from));
        }

        var unity = Enumerable.Range(0, (int)seconds).Select(t => t + 0.5).First(t => AudioFx.GainAt(curve, t) > 0.9999);
        var full = Rms(unity);
        Assert.True(full > 100, "the tone is audible");
        var random = new Random(7);
        var checkedLowered = 0;
        for (var n = 0; n < 400; n++)
        {
            var t = 0.05 + random.NextDouble() * (seconds - 0.1);
            var expected = AudioFx.GainAt(curve, t);
            if (expected < 0.999)
            {
                checkedLowered++;
            }

            Assert.True(Math.Abs(expected - Rms(t) / full) < 0.03, $"at {t:F2}s expected {expected:F3}, got {Rms(t) / full:F3}");
        }

        Assert.True(checkedLowered > 40, "the sample covers lowered stretches");
    }

    /// <summary>400 scenes: photos, single videos and runs of back-to-back videos, with a few own levels, some after a transition.</summary>
    private static Film BigFilm()
    {
        var random = new Random(11);
        var clips = new List<Clip>();
        var videos = 0;
        while (videos < 400)
        {
            var transition = random.Next(4) == 0 ? new Transition { Name = "fade", Duration = 0.8 } : null;
            if (random.Next(3) == 0)
            {
                clips.Add(Photo($"p{clips.Count}", 2 + random.Next(3), transition));
                continue;
            }

            var run = 1 + random.Next(4);
            for (var k = 0; k < run && videos < 400; k++, videos++)
            {
                double? own = random.Next(5) == 0 ? new[] { 0.0, 0.25, 1.0 }[random.Next(3)] : null;
                clips.Add(Video($"v{clips.Count}", 2 + random.Next(5), own, transition: k == run - 1 ? transition : null));
            }
        }

        clips.Add(Photo("end", 3));
        return FilmOf(0.4, clips.ToArray());
    }

    private static bool FfmpegAvailable()
    {
        try
        {
            RunFfmpeg("-version");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static byte[] RunFfmpeg(string arguments)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg", arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        var error = process.StandardError.ReadToEndAsync();
        using var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(error.Result);
        }

        return output.ToArray();
    }
}
