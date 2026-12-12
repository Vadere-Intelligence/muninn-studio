using System.Text.RegularExpressions;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>«Separar sonido»: the levels, the cache of the stems and how the mixer puts them back together.</summary>
[Collection("SoundStems")]
public sealed class SoundSeparationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-sep-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string? _previousRoot = SoundStems.CacheRoot;

    public SoundSeparationTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        SoundStems.CacheRoot = _previousRoot;
        Directory.Delete(_dir, true);
    }

    private string Source(string name = "scene.mp4", int length = 5000)
    {
        var path = Path.Combine(_dir, name);
        var bytes = new byte[length];
        new Random(name.GetHashCode()).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Clip Video(string source, SoundSeparation? separation = null, double @in = 0, double seconds = 4, double? speed = null)
    {
        return new Clip { Id = "v1", Kind = ClipKind.Video, Source = source, SourceWidth = 1920, SourceHeight = 1080, Duration = seconds, In = @in, HasAudio = true, Separation = separation, Video = speed is { } s ? new VideoEdit { Speed = s } : null };
    }

    private static Film FilmOf(params Clip[] clips)
    {
        return new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks { Visual = clips.ToList(), Audio = new List<AudioTrack> { new() { Id = "original", Kind = AudioTrackKind.Original }, new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = 40 } } } } },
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
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav", kind);
        return args[args.IndexOf("-filter_complex") + 1];
    }

    /// <summary>Writes the three stems of a stretch where the cache expects them and returns them.</summary>
    private SoundStemSet MakeStems(string source, double start, double end)
    {
        var dir = SoundStems.RangeDirectory(SoundStems.SourceDirectory(_dir, source), start, end);
        Directory.CreateDirectory(dir);
        foreach (var name in new[] { SoundStems.VoicesFile, SoundStems.MusicFile, SoundStems.NoiseFile })
        {
            File.WriteAllBytes(Path.Combine(dir, name), new byte[] { 1, 2, 3 });
        }

        return new SoundStemSet(Path.Combine(dir, SoundStems.VoicesFile), Path.Combine(dir, SoundStems.MusicFile), Path.Combine(dir, SoundStems.NoiseFile), start, end);
    }

    // ---- levels and presets ----

    [Fact]
    public void ThreeLevelsAtOneAreTheIdentityAndNothingElseIs()
    {
        Assert.True(new SoundSeparation().IsIdentity);
        Assert.True(new SoundSeparation { Voices = 1.0003 }.IsIdentity);
        Assert.False(new SoundSeparation { Music = 0.99 }.IsIdentity);
        Assert.False(new SoundSeparation { Noise = 0 }.IsIdentity);
    }

    [Fact]
    public void LevelsAreKeptBetweenZeroAndOneAndAHalf()
    {
        var clamped = new SoundSeparation { Voices = 9, Music = -2, Noise = double.NaN }.Clamped();
        Assert.Equal(1.5, clamped.Voices);
        Assert.Equal(0, clamped.Music);
        Assert.Equal(1, clamped.Noise);
        Assert.Equal(0.46, SoundSeparationSettings.Clamp(0.456), 5);
    }

    [Fact]
    public void ThePresetsAreTheFourTheOwnerAskedFor()
    {
        var presets = SoundSeparationSettings.Presets.ToDictionary(p => p.Id);
        Assert.Equal(new[] { "voices-only", "no-music", "no-noise", "original" }, SoundSeparationSettings.Presets.Select(p => p.Id));
        Assert.Equal((1d, 0d, 0d), (presets["voices-only"].Voices, presets["voices-only"].Music, presets["voices-only"].Noise));
        Assert.Equal((1d, 0d, 1d), (presets["no-music"].Voices, presets["no-music"].Music, presets["no-music"].Noise));
        Assert.Equal((1d, 1d, 0d), (presets["no-noise"].Voices, presets["no-noise"].Music, presets["no-noise"].Noise));
        Assert.Equal("original", SoundSeparationSettings.PresetOf(new SoundSeparation()));
        Assert.Equal("voices-only", SoundSeparationSettings.PresetOf(new SoundSeparation { Music = 0, Noise = 0 }));
        Assert.Null(SoundSeparationSettings.PresetOf(new SoundSeparation { Music = 0.5 }));
    }

    [Fact]
    public void TheLevelsRoundTripAndAnOldProjectLoadsWithoutThem()
    {
        var film = FilmOf(Video("/m/a.mp4", new SoundSeparation { Voices = 1, Music = 0.2, Noise = 0 }), Video("/m/b.mp4") with { Id = "v2" });
        var json = ProjectJson.Serialize(new Project { Films = new List<Film> { film } });
        Assert.Contains("\"separation\"", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(0.2, back.Films[0].Tracks.Visual[0].Separation!.Music);
        Assert.Null(back.Films[0].Tracks.Visual[1].Separation);
        Assert.DoesNotContain("separation", ProjectJson.Serialize(new Project { Films = new List<Film> { FilmOf(Video("/m/a.mp4")) } }));
    }

    [Fact]
    public void TheSanitizerClampsTheLevelsAndDropsTheIdentity()
    {
        var film = FilmOf(Video("/m/a.mp4", new SoundSeparation { Voices = 7, Music = 1, Noise = 1 }), Video("/m/b.mp4", new SoundSeparation()) with { Id = "v2" });
        var clean = ProjectSanitizer.Sanitize(new Project { Films = new List<Film> { film } }).Films[0].Tracks.Visual;
        Assert.Equal(1.5, clean[0].Separation!.Voices);
        Assert.Null(clean[1].Separation);
    }

    // ---- the cache of the stems ----

    [Fact]
    public void TheKeyFollowsTheContentOfTheFileNotItsPlaceOrDate()
    {
        var a = Source("a.mp4");
        var copy = Path.Combine(_dir, "elsewhere.mp4");
        File.Copy(a, copy);
        File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddDays(-30));
        Assert.Equal(SoundStems.Fingerprint(a), SoundStems.Fingerprint(copy));
        Assert.NotEqual(SoundStems.Fingerprint(a), SoundStems.Fingerprint(Source("b.mp4")));
        Assert.NotEqual(SoundStems.Fingerprint(a), SoundStems.Fingerprint(Source("c.mp4", 5001)));
    }

    [Fact]
    public void TheModelVersionIsPartOfTheFolderSoANewModelNeverServesOldStems()
    {
        var a = Source();
        Assert.EndsWith("-" + SoundSeparationSettings.Version, SoundStems.SourceDirectory(_dir, a));
        Assert.Contains(SoundStems.Fingerprint(a), SoundStems.SourceDirectory(_dir, a));
    }

    [Fact]
    public void TheRangeIsWhatTheSceneConsumesRoundedOutwards()
    {
        Assert.Equal((2.3, 6.4), SoundStems.RequiredRange(Video("/m/a.mp4", @in: 2.34, seconds: 4)));
        Assert.Equal((1d, 3d), SoundStems.RequiredRange(Video("/m/a.mp4", @in: 1, seconds: 4, speed: 0.5)));
        Assert.Equal((0d, 8d), SoundStems.RequiredRange(Video("/m/a.mp4", @in: 0, seconds: 4, speed: 2)));
    }

    [Fact]
    public void StemsThatCoverASmallerStretchAreFoundAndOnesThatDoNotAreNot()
    {
        var a = Source();
        MakeStems(a, 2, 10);
        var inside = Video(a, new SoundSeparation { Music = 0 }, @in: 3, seconds: 4);
        var outside = Video(a, new SoundSeparation { Music = 0 }, @in: 3, seconds: 9);
        Assert.NotNull(SoundStems.Find(inside, _dir));
        Assert.Null(SoundStems.Find(outside, _dir));
    }

    [Fact]
    public void ASceneAtTheIdentityNeverLooksForStems()
    {
        var a = Source();
        MakeStems(a, 0, 4);
        Assert.Null(SoundStems.Find(Video(a, new SoundSeparation()), _dir));
        Assert.Null(SoundStems.Find(Video(a), _dir));
        Assert.False(SoundStems.Wants(Video(a, new SoundSeparation { Voices = 1.2 }) with { HasAudio = false }));
        Assert.False(SoundStems.Wants(Video(a, new SoundSeparation { Voices = 1.2 }) with { Volume = 0 }));
        Assert.False(SoundStems.Wants(Video(a, new SoundSeparation { Voices = 1.2 }) with { Video = new VideoEdit { Freeze = true } }));
    }

    [Fact]
    public void WhatIsMissingIsMergedPerFileSoItIsSeparatedOnce()
    {
        var a = Source();
        var b = Source("other.mp4");
        var levels = new SoundSeparation { Music = 0 };
        var clips = new[]
        {
            Video(a, levels, @in: 0, seconds: 4) with { Id = "1" },
            Video(a, levels, @in: 4.5, seconds: 4) with { Id = "2" },
            Video(a, levels, @in: 40, seconds: 4) with { Id = "3" },
            Video(b, levels, @in: 0, seconds: 3) with { Id = "4" },
            Video(b, new SoundSeparation(), @in: 0, seconds: 3) with { Id = "5" },
        };
        var missing = SoundStems.Missing(clips, _dir);
        Assert.Equal(3, missing.Count);
        Assert.Contains(missing, m => m.Source == Path.GetFullPath(a) && m.Start == 0 && m.End == 8.5);
        Assert.Contains(missing, m => m.Source == Path.GetFullPath(a) && m.Start == 40 && m.End == 44);
        Assert.Contains(missing, m => m.Source == Path.GetFullPath(b) && m.End == 3);

        MakeStems(a, 0, 8.5);
        Assert.Equal(2, SoundStems.Missing(clips, _dir).Count);
    }

    private sealed class FakeSeparator : ISoundSeparator
    {
        public int Runs;

        public bool Available => true;

        public string DeviceDescription => "test";

        public Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct)
        {
            Runs++;
            foreach (var name in new[] { SoundStems.VoicesFile, SoundStems.MusicFile, SoundStems.NoiseFile })
            {
                File.WriteAllBytes(Path.Combine(outputDir, name), new byte[] { 0 });
            }

            progress?.Invoke(1);
            return Task.FromResult(new SoundSeparationOutcome(end - start, 0.1, "test"));
        }
    }

    [Fact]
    public async Task EnsureRunsOncePerStretchAndThenTheCacheAnswers()
    {
        var a = Source();
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }, seconds: 3) };
        var separator = new FakeSeparator();
        Assert.Equal(1, await SoundStems.EnsureAsync(clips, _dir, separator, null, null, CancellationToken.None));
        Assert.Equal(0, await SoundStems.EnsureAsync(clips, _dir, separator, null, null, CancellationToken.None));
        Assert.Equal(1, separator.Runs);
        Assert.NotNull(SoundStems.Find(clips[0], _dir));
        Assert.Empty(Directory.EnumerateDirectories(SoundStems.SourceDirectory(_dir, a), "*.part-*"));
    }

    [Fact]
    public async Task WithoutTheModelNothingIsDoneAndTheSceneKeepsItsSound()
    {
        var a = Source();
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }) };
        Assert.Equal(0, await SoundStems.EnsureAsync(clips, _dir, null, null, null, CancellationToken.None));
        Assert.Null(SoundStems.Find(clips[0], _dir));
    }

    // ---- the mix ----

    [Fact]
    public void AtOneHundredPercentTheMixIsExactlyTheSameAsBefore()
    {
        var a = Source();
        MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var plain = FilmOf(Video(a));
        var identity = FilmOf(Video(a, new SoundSeparation()));
        Assert.Equal(AudioMixer.BuildArgs(plain, Plan(plain), "x.wav"), AudioMixer.BuildArgs(identity, Plan(identity), "x.wav"));
        Assert.Equal(AudioMixer.BuildArgs(plain, Plan(plain), "x.wav", AudioMix.OriginalOnly), AudioMixer.BuildArgs(identity, Plan(identity), "x.wav", AudioMix.OriginalOnly));
    }

    [Fact]
    public void WithoutStemsYetTheSceneStillPlaysItsOwnSound()
    {
        var a = Source();
        SoundStems.CacheRoot = _dir;
        var plain = FilmOf(Video(a));
        var asked = FilmOf(Video(a, new SoundSeparation { Music = 0, Noise = 0 }));
        Assert.Equal(AudioMixer.BuildArgs(plain, Plan(plain), "x.wav"), AudioMixer.BuildArgs(asked, Plan(asked), "x.wav"));
    }

    [Fact]
    public void TheStemsAreMixedAtTheirLevelsAndReplaceTheOriginalSound()
    {
        var a = Source();
        var stems = MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(Video(a, new SoundSeparation { Voices = 1.2, Music = 0.3, Noise = 0.5 }));
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav");
        var graph = args[args.IndexOf("-filter_complex") + 1];

        var inputs = args.Select((v, i) => (v, i)).Where(p => p.v == "-i").Select(p => args[p.i + 1]).ToList();
        Assert.Contains(stems.Voices, inputs);
        Assert.Contains(stems.Music, inputs);
        Assert.Contains(stems.Noise, inputs);
        Assert.DoesNotContain(a, inputs);
        Assert.Contains("volume=1.2", graph);
        Assert.Contains("volume=0.3", graph);
        Assert.Contains("volume=0.5", graph);
        Assert.Contains("amix=inputs=3:normalize=0", graph);
    }

    [Fact]
    public void APartAtZeroIsNotReadAtAll()
    {
        var a = Source();
        var stems = MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(Video(a, new SoundSeparation { Voices = 1, Music = 0, Noise = 0 }));
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav");
        var inputs = args.Select((v, i) => (v, i)).Where(p => p.v == "-i").Select(p => args[p.i + 1]).ToList();
        Assert.Contains(stems.Voices, inputs);
        Assert.DoesNotContain(stems.Music, inputs);
        Assert.DoesNotContain(stems.Noise, inputs);
    }

    [Fact]
    public void AllPartsAtZeroGiveASilentSceneThatKeepsItsLength()
    {
        var a = Source();
        MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(Video(a, new SoundSeparation { Voices = 0, Music = 0, Noise = 0 }));
        var graph = Graph(film);
        Assert.Contains("volume=0[", graph);
        Assert.DoesNotContain("amix=inputs=3", graph);
    }

    [Fact]
    public void TheSceneIsCutFromTheStemsAtItsOwnInPointAndSpeed()
    {
        var a = Source();
        MakeStems(a, 2, 12);
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(Video(a, new SoundSeparation { Music = 0 }, @in: 3, seconds: 4, speed: 2));
        var graph = Graph(film);
        // 3 s in the source is 1 s into stems that start at 2 s; the scene consumes 4 x 2 = 8 s of the source
        Assert.Contains("-ss 0.75 -t 8.75 -i", string.Join(' ', AudioMixer.BuildArgs(film, Plan(film), "x.wav")));
        Assert.Matches(new Regex(@"atrim=start=0.25:duration=8,asetpts=PTS-STARTPTS,volume=1\["), graph);
        Assert.Contains("atempo=2", graph);
    }

    [Fact]
    public void TheFilmMusicIsNotTouchedByTheLevelsOfTheStems()
    {
        var a = Source();
        MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var under = FilmOf(Video(a, new SoundSeparation { Music = 0 })) with { MusicUnderVideo = 0.5 };
        var graph = Graph(under);
        // the film's music still passes the film-level lowering and nothing else about it changed
        Assert.Contains("eval=frame", graph);
        Assert.Contains("/m/a.mp3", string.Join(' ', AudioMixer.BuildArgs(under, Plan(under), "x.wav")));
    }

    [Fact]
    public void TheDiscMixAlsoReadsTheStems()
    {
        var a = Source();
        var stems = MakeStems(a, 0, 4);
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(Video(a, new SoundSeparation { Voices = 1, Music = 0, Noise = 1 }));
        var args = AudioMixer.BuildArgs(film, Plan(film), "x.wav", AudioMix.OriginalOnly, LoudnessSpec.Disc);
        Assert.Contains(stems.Voices, args);
        Assert.Contains(stems.Noise, args);
        Assert.DoesNotContain(stems.Music, args);
    }

    // ---- failures never stop an export ----

    private sealed class FailingSeparator : ISoundSeparator
    {
        public int Runs;
        public int Releases;
        public Exception Failure { get; init; } = new InvalidOperationException("CUDA out of memory");
        public ISoundSeparator? Fallback { get; init; }

        public bool Available => true;

        public string DeviceDescription => "CUDA";

        public ISoundSeparator? CpuFallback => Fallback;

        public void Release()
        {
            Releases++;
        }

        public Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct)
        {
            Runs++;
            throw Failure;
        }
    }

    [Fact]
    public async Task ASeparationThatFailsLeavesTheSceneAsFilmedWithAWarning()
    {
        var a = Source();
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }, seconds: 3) };
        var separator = new FailingSeparator();
        var lines = new List<string>();
        var made = await SoundStems.EnsureAsync(clips, _dir, separator, lines.Add, null, CancellationToken.None);
        Assert.Equal(0, made);
        Assert.Null(SoundStems.Find(clips[0], _dir));
        Assert.Contains(lines, l => l.Contains("scene.mp4") && l.Contains("CUDA out of memory"));
        Assert.Equal(1, separator.Releases);
        Assert.Empty(Directory.EnumerateDirectories(SoundStems.SourceDirectory(_dir, a), "*.part-*"));

        // the mix reads the file as before
        SoundStems.CacheRoot = _dir;
        var film = FilmOf(clips);
        Assert.Contains(a, AudioMixer.BuildArgs(film, Plan(film), "x.wav"));
    }

    [Fact]
    public async Task OneFailedStretchDoesNotStopTheNextOne()
    {
        var a = Source();
        var b = Source("other.mp4");
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }, seconds: 3), Video(b, new SoundSeparation { Music = 0 }, seconds: 3) with { Id = "v2" } };
        var separator = new FirstFailsSeparator();
        var made = await SoundStems.EnsureAsync(clips, _dir, separator, null, null, CancellationToken.None);
        Assert.Equal(1, made);
        Assert.Equal(2, separator.Runs);
    }

    private sealed class FirstFailsSeparator : ISoundSeparator
    {
        public int Runs;

        public bool Available => true;

        public string DeviceDescription => "test";

        public Task<SoundSeparationOutcome> SeparateAsync(string source, double start, double end, string outputDir, Action<double>? progress, CancellationToken ct)
        {
            if (Runs++ == 0)
            {
                throw new IOException("disk full");
            }

            foreach (var name in new[] { SoundStems.VoicesFile, SoundStems.MusicFile, SoundStems.NoiseFile })
            {
                File.WriteAllBytes(Path.Combine(outputDir, name), new byte[] { 0 });
            }

            return Task.FromResult(new SoundSeparationOutcome(end - start, 0.1, "test"));
        }
    }

    [Fact]
    public async Task AFailureOnTheGraphicsCardIsTriedAgainOnTheProcessor()
    {
        var a = Source();
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }, seconds: 3) };
        var cpu = new FakeSeparator();
        var separator = new FailingSeparator { Fallback = cpu };
        var made = await SoundStems.EnsureAsync(clips, _dir, separator, null, null, CancellationToken.None);
        Assert.Equal(1, made);
        Assert.Equal(1, separator.Runs);
        Assert.Equal(1, cpu.Runs);
        Assert.NotNull(SoundStems.Find(clips[0], _dir));
    }

    [Fact]
    public async Task CancellingStillCancelsTheExport()
    {
        var a = Source();
        var clips = new[] { Video(a, new SoundSeparation { Music = 0 }, seconds: 3) };
        var separator = new FailingSeparator { Failure = new OperationCanceledException() };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SoundStems.EnsureAsync(clips, _dir, separator, null, null, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SoundStems.EnsureAsync(clips, _dir, new FailingSeparator { Failure = new OperationCanceledException() }, null, null, CancellationToken.None));
    }

    // ---- housekeeping of the stem cache ----

    [Fact]
    public async Task AWiderRunReplacesTheNarrowerFoldersItCovers()
    {
        var a = Source();
        var narrow = MakeStems(a, 2, 4);
        var other = MakeStems(a, 20, 24);
        var wide = new[] { Video(a, new SoundSeparation { Music = 0 }, @in: 0, seconds: 8) };
        await SoundStems.EnsureAsync(wide, _dir, new FakeSeparator(), null, null, CancellationToken.None);
        Assert.False(File.Exists(narrow.Voices));
        Assert.True(File.Exists(other.Voices));
        Assert.NotNull(SoundStems.Find(wide[0], _dir));
    }

    [Fact]
    public void StaleHalfWrittenFoldersAreSweptButNotRecentOnes()
    {
        var a = Source();
        var sourceDir = SoundStems.SourceDirectory(_dir, a);
        var old = Path.Combine(sourceDir, "0-4000.part-aaaa0000");
        var fresh = Path.Combine(sourceDir, "0-5000.part-bbbb0000");
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(fresh);
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-3));
        SoundStems.SweepStaleParts(_dir, TimeSpan.FromHours(1));
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));
    }
}
