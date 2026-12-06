using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>What a motion photo does in the film: the three modes in the timeline and the plan, the fit to the music, the editor, the director and the mixer.</summary>
public sealed class MotionSceneTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-scene-" + Guid.NewGuid().ToString("N"));

    public MotionSceneTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static MotionSpec Spec(double seconds = 3, double key = -1, string? mode = null, bool moving = true)
    {
        return new MotionSpec { Kind = MotionKinds.Google, Video = "/cache/motion/x.mp4", Seconds = seconds, KeyTime = key, Width = 1440, Height = 1080, Fps = 30, HasAudio = true, Moving = moving, Mode = mode };
    }

    private static Clip Photo(string id, double seconds = 5, MotionSpec? motion = null, Transition? transition = null)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = $"/media/{id}.jpg", SourceWidth = 1440, SourceHeight = 1080, Duration = seconds, Fit = FitMode.ContainBlur, Motion = motion, Transition = transition };
    }

    private static Film FilmOf(string? mode, params Clip[] clips)
    {
        return new Film
        {
            Id = "f1",
            Name = "Prueba",
            MotionPhotos = mode,
            Tracks = new FilmTracks { Visual = clips.ToList(), Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = 60 } } } } },
            FadeIn = 0,
            FadeOut = 0.5,
        };
    }

    private static readonly OutputSettings Output = new() { Width = 1280, Height = 720, Fps = new Fps(25, 1) };

    private static RenderPlan Plan(Film film, Func<string, ResolvedAsset?>? extra = null)
    {
        return TimelineResolver.Resolve(film, Output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight), extra);
    }

    // ---- edits that only live on the still frame ----

    public static IEnumerable<object[]> StillOnlyEdits()
    {
        yield return new object[] { MotionScenes.StillReasons.FaceBlur, (Func<Clip, Clip>)(c => c with { FaceBlur = new FaceBlurSpec { Enabled = true } }) };
        yield return new object[] { MotionScenes.StillReasons.Erase, (Func<Clip, Clip>)(c => c with { Look = new Look { Erase = new List<EraseOp> { new() { Id = "e", MaskWidth = 4, MaskHeight = 4, Mask = "1,2" } } } }) };
        yield return new object[] { MotionScenes.StillReasons.Spots, (Func<Clip, Clip>)(c => c with { Look = new Look { Spots = new List<SpotOp> { new() { Id = "s", Kind = "heal", Points = [new CurvePoint(0.5, 0.5)] } } } }) };
        yield return new object[] { MotionScenes.StillReasons.Portrait, (Func<Clip, Clip>)(c => c with { Look = new Look { Portrait = new PortraitRetouch { Enabled = true } } }) };
        yield return new object[] { MotionScenes.StillReasons.BackgroundBlur, (Func<Clip, Clip>)(c => c with { Look = new Look { BackgroundBlur = new BackgroundBlur { Enabled = true } } }) };
        yield return new object[] { MotionScenes.StillReasons.AiMask, (Func<Clip, Clip>)(c => c with { Look = new Look { Masks = new List<LocalMask> { new() { Id = "m", Kind = "subject", Raster = new MaskRaster(2, 2, "AAAA") } } } }) };
    }

    [Theory]
    [MemberData(nameof(StillOnlyEdits))]
    public void APhotoWithAnEditTheClipCannotCarryStaysAStillEverywhere(string reason, Func<Clip, Clip> edit)
    {
        var plain = Photo("a", 5, Spec(3, 2.0, MotionModes.Motion));
        var film = FilmOf(MotionModes.MotionStill, plain);
        Assert.Null(MotionScenes.StillReason(plain));
        Assert.NotNull(MotionScenes.TimingFor(film, plain, 125, 25));

        var edited = edit(plain);
        var editedFilm = FilmOf(MotionModes.MotionStill, edited);
        Assert.Equal(reason, MotionScenes.StillReason(edited));
        Assert.Equal(MotionModes.Still, MotionScenes.ModeOf(editedFilm, edited));
        Assert.Null(MotionScenes.TimingFor(editedFilm, edited, 125, 25));
        Assert.False(MotionScenes.IsRigid(editedFilm, edited));
        Assert.Equal(0, MotionScenes.MinVisible(editedFilm, edited));
        Assert.Null(Plan(editedFilm, _ => new ResolvedAsset("/cache/motion/x.mp4", 1440, 1080)).Clips.Single(c => c.Intro is null).Motion);
    }

    [Fact]
    public void SwitchedOffEditsDoNotKeepTheClipFromPlaying()
    {
        var clip = Photo("a", 5, Spec(3, 2.0, MotionModes.Motion)) with
        {
            FaceBlur = new FaceBlurSpec { Enabled = false },
            Look = new Look { Erase = new List<EraseOp> { new() { Id = "e", Enabled = false, MaskWidth = 4, MaskHeight = 4, Mask = "1,2" } }, Portrait = new PortraitRetouch { Enabled = false } },
        };
        Assert.Null(MotionScenes.StillReason(clip));
        Assert.NotNull(MotionScenes.TimingFor(FilmOf(null, clip), clip, 125, 25));
    }

    // ---- the part of the clip that plays ----

    [Fact]
    public void TheClipEndsOnTheStillFrameWhenTheFileSaysWhereItIs()
    {
        var window = MotionScenes.WindowFor(Spec(3, 2.0), MotionModes.MotionStill);
        Assert.Equal(0, window.Start);
        Assert.Equal(2.0, window.Seconds);
        Assert.Equal(MotionScenes.SeamlessBlendSeconds, window.Blend);

        // a key moment further in than the longest clip: the last three seconds before it
        var late = MotionScenes.WindowFor(Spec(8, 6.0), MotionModes.MotionStill);
        Assert.Equal(3.0, late.Start);
        Assert.Equal(3.0, late.Seconds);
    }

    [Fact]
    public void WithoutAKeyMomentTheClipPlaysFromItsStartAndBlendsLonger()
    {
        foreach (var key in new[] { -1.0, 0.0, 0.4 })
        {
            var window = MotionScenes.WindowFor(Spec(3, key), MotionModes.MotionStill);
            Assert.Equal(0, window.Start);
            Assert.Equal(3.0, window.Seconds);
            Assert.Equal(MotionScenes.BlendSeconds, window.Blend);
        }

        Assert.Equal(1.2, MotionScenes.WindowFor(Spec(1.2), MotionModes.MotionStill).Seconds);
    }

    [Fact]
    public void MotionAloneUsesTheWholeClipOrTheMiddleOfALongOne()
    {
        var whole = MotionScenes.WindowFor(Spec(2.5, 1.0), MotionModes.Motion);
        Assert.Equal(0, whole.Start);
        Assert.Equal(2.5, whole.Seconds);
        Assert.Equal(0, whole.Blend);

        var around = MotionScenes.WindowFor(Spec(7, 4.0), MotionModes.Motion);
        Assert.Equal(3.0, around.Seconds);
        Assert.Equal(2.5, around.Start);
    }

    [Fact]
    public void AKeyMomentBeyondTheClipIsIgnored()
    {
        var window = MotionScenes.WindowFor(Spec(2, 9.0), MotionModes.MotionStill);
        Assert.Equal(0, window.Start);
        Assert.Equal(2.0, window.Seconds);
    }

    // ---- the mode of a scene ----

    [Fact]
    public void ASceneFollowsTheFilmUnlessItChoseItsOwnMode()
    {
        var film = FilmOf(MotionModes.MotionStill, Photo("a", motion: Spec()), Photo("b", motion: Spec(mode: MotionModes.Still)), Photo("c"), Photo("d", motion: Spec(mode: MotionModes.Motion)));
        Assert.Equal(MotionModes.MotionStill, MotionScenes.ModeOf(film, film.Tracks.Visual[0]));
        Assert.Equal(MotionModes.Still, MotionScenes.ModeOf(film, film.Tracks.Visual[1]));
        Assert.Equal(MotionModes.Still, MotionScenes.ModeOf(film, film.Tracks.Visual[2]));
        Assert.Equal(MotionModes.Motion, MotionScenes.ModeOf(film, film.Tracks.Visual[3]));
        Assert.Equal(MotionModes.Still, MotionScenes.ModeOf(film with { MotionPhotos = null }, film.Tracks.Visual[0]));
        Assert.Equal(MotionModes.Still, MotionScenes.ModeOf(film with { MotionPhotos = "nonsense" }, film.Tracks.Visual[0]));
    }

    [Fact]
    public void ProjectsWithoutMotionPhotosAreUnchanged()
    {
        var film = FilmOf(null, Photo("a"), Photo("b"), Photo("c"));
        var plan = Plan(film);
        Assert.All(plan.Clips, c => Assert.Null(c.Motion));
        Assert.DoesNotContain("motion", ProjectJson.Serialize(new Project { Films = new List<Film> { film } }), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AMotionPhotoIsAStillWhenTheFilmSaysNothing()
    {
        var film = FilmOf(null, Photo("a", motion: Spec()));
        Assert.Null(Plan(film, _ => new ResolvedAsset("/x.mp4", 10, 10)).Clips[0].Motion);
        Assert.Equal(0, MotionScenes.MinVisible(film, film.Tracks.Visual[0]));
    }

    // ---- the plan ----

    [Fact]
    public void TheThreeModesInThePlan()
    {
        var clips = new[] { Photo("a", 5, Spec(3, 2.0, MotionModes.MotionStill)), Photo("b", 5, Spec(3, -1, MotionModes.Motion)), Photo("c", 5, Spec(3, -1, MotionModes.Still)), Photo("d") };
        var film = FilmOf(null, clips);
        var plan = Plan(film, key => new ResolvedAsset("/n/" + key + ".mp4", 640, 480));
        Assert.Equal(4, plan.Clips.Count);

        var hybrid = plan.Clips[0].Motion!;
        Assert.Equal(MotionModes.MotionStill, hybrid.Mode);
        Assert.Equal(50, hybrid.Frames);
        Assert.Equal(5, hybrid.Blend);
        Assert.Equal("/n/" + MotionScenes.Key("a") + ".mp4", hybrid.Asset);
        Assert.Equal("/cache/motion/x.mp4", hybrid.Source);
        Assert.Equal(0, hybrid.In);

        var alone = plan.Clips[1].Motion!;
        Assert.Equal(MotionModes.Motion, alone.Mode);
        Assert.Equal(plan.Clips[1].Frames, alone.Frames);
        Assert.Equal(0, alone.Blend);

        Assert.Null(plan.Clips[2].Motion);
        Assert.Null(plan.Clips[3].Motion);
        Assert.Equal(ClipKind.Photo, plan.Clips[0].Kind);
    }

    [Fact]
    public void TheStillOfAMotionAndStillSceneAlwaysHasACameraMove()
    {
        var film = FilmOf(MotionModes.MotionStill, Photo("a", motion: Spec()));
        var plan = Plan(film, _ => new ResolvedAsset("/c.mp4", 10, 10));
        Assert.NotNull(plan.Clips[0].KenBurns);
        Assert.Equal(MotionScenes.GentleKenBurns, plan.Clips[0].KenBurns);

        var own = new KenBurns { From = new Rect(0.1, 0.1, 0.8, 0.8), To = new Rect(0, 0, 1, 1) };
        var kept = Plan(FilmOf(MotionModes.MotionStill, Photo("a", motion: Spec()) with { KenBurns = own }), _ => new ResolvedAsset("/c.mp4", 10, 10));
        Assert.Equal(own, kept.Clips[0].KenBurns);
    }

    [Fact]
    public void ASceneTooShortToPlayItsClipAndHoldTheStillStaysAStill()
    {
        var film = FilmOf(MotionModes.MotionStill, Photo("a", 1.0, Spec()));
        Assert.Null(Plan(film, _ => new ResolvedAsset("/c.mp4", 10, 10)).Clips[0].Motion);

        // a little more room: the clip is cut short to leave the still its 0.8 s
        var roomy = FilmOf(MotionModes.MotionStill, Photo("a", 2.0, Spec()));
        var motion = Plan(roomy, _ => new ResolvedAsset("/c.mp4", 10, 10)).Clips[0].Motion!;
        Assert.Equal(30, motion.Frames);
    }

    [Fact]
    public void TheClipIsMissingFromThePlanWhenItsFileCouldNotBeMade()
    {
        var film = FilmOf(MotionModes.MotionStill, Photo("a", motion: Spec()));
        Assert.Null(Plan(film, _ => null).Clips[0].Motion);
    }

    [Fact]
    public void TheMinimumVisibleTimeFollowsTheMode()
    {
        var a = Photo("a", motion: Spec(3, 2.0));
        var film = FilmOf(MotionModes.Motion, a);
        Assert.Equal(3.0, MotionScenes.MinVisible(film, a));
        Assert.Equal(2.8, MotionScenes.MinVisible(film with { MotionPhotos = MotionModes.MotionStill }, a), 3);
        Assert.Equal(0, MotionScenes.MinVisible(film with { MotionPhotos = MotionModes.Still }, a));
    }

    // ---- the editor ----

    [Fact]
    public void ASceneIsNeverShorterThanItsClipAfterAnEdit()
    {
        var project = new Project
        {
            Films = new List<Film>
            {
                FilmOf(
                    MotionModes.Motion,
                    Photo("a", 1.2, Spec(3), new Transition { Name = "fade", Duration = 0.6 }),
                    Photo("b", 1.5, Spec(3, mode: MotionModes.MotionStill), new Transition { Name = "fade", Duration = 0.6 }),
                    Photo("c", 1.5)),
            },
        };
        var normalised = ProjectEditor.Normalize(project, new Dictionary<string, double?> { ["a"] = 1.0 }, null, null).Films[0];
        var visible = ClipTimes.Visible(normalised);
        Assert.True(visible[0] >= 3.0 - 0.01, $"motion scene is {visible[0]} s");
        Assert.True(visible[1] >= 3.8 - 0.01, $"motion-still scene is {visible[1]} s");
        Assert.Equal(1.5, normalised.Tracks.Visual[2].Duration, 3);
    }

    [Fact]
    public void SoundOnAMotionPhotoGivesTheFilmTheOriginalTrack()
    {
        var project = new Project { Films = new List<Film> { FilmOf(MotionModes.Motion, Photo("a", 4, Spec() with { Sound = true }), Photo("b", 4)) } };
        var normalised = ProjectEditor.Normalize(project, null, null, null).Films[0];
        Assert.Contains(normalised.Tracks.Audio, t => t.Kind == AudioTrackKind.Original);
    }

    [Fact]
    public void ANewPhotoCarriesItsMotion()
    {
        var media = new MediaItem("/media/new.jpg", ClipKind.Photo, 1440, 1080, 0, false, null, DateTimeOffset.UnixEpoch, false, Spec());
        var clip = ProjectEditor.CreateClip(media, "c001", "soft", Output, 1);
        Assert.NotNull(clip.Motion);
        Assert.Null(clip.Motion!.Mode);
    }

    [Fact]
    public void ADamagedProjectFileIsBroughtBackToSaneMotionValues()
    {
        var spec = Spec(3, 9.0, "bogus") with { Volume = 400, Length = -4, Offset = -1 };
        var film = FilmOf("bogus", Photo("a", motion: spec));
        var clean = ProjectSanitizer.Sanitize(new Project { Films = new List<Film> { film } }).Films[0];
        Assert.Null(clean.MotionPhotos);
        var motion = clean.Tracks.Visual[0].Motion!;
        Assert.Null(motion.Mode);
        Assert.Equal(2, motion.Volume);
        Assert.Equal(-1, motion.KeyTime);
        Assert.Equal(0, motion.Length);
        Assert.Equal(0, motion.Offset);

        var fine = Spec(3, 1.0, MotionModes.Motion);
        var same = ProjectSanitizer.Sanitize(new Project { Films = new List<Film> { FilmOf(MotionModes.Motion, Photo("a", motion: fine)) } }).Films[0];
        Assert.Equal(fine, same.Tracks.Visual[0].Motion);
    }

    [Fact]
    public void TheMotionRoundTripsThroughTheProjectFile()
    {
        var film = FilmOf(MotionModes.MotionStill, Photo("a", motion: Spec(3, 1.5, MotionModes.Motion) with { Sound = true, Volume = 0.6, Stabilize = true }));
        var back = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(new Project { Films = new List<Film> { film } })).Films[0];
        Assert.Equal(MotionModes.MotionStill, back.MotionPhotos);
        Assert.Equal(film.Tracks.Visual[0].Motion, back.Tracks.Visual[0].Motion);
    }

    // ---- the director ----

    private static List<MediaItem> MotionMedia(int photos, Func<int, MotionSpec?> motion)
    {
        var start = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        return Enumerable.Range(0, photos).Select(i => new MediaItem($"/media/p{i:D3}.jpg", ClipKind.Photo, 1440, 1080, 0, false, start.AddHours(i), start.AddHours(i), false, motion(i))).ToList();
    }

    private static Project Direct(List<MediaItem> media, string? motionPhotos, double songSeconds = 150)
    {
        var options = new DirectorOptions
        {
            Seed = 3,
            Style = "travel",
            Timing = new Timing(),
            Intro = false,
            MotionPhotos = motionPhotos,
            Output = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) },
        };
        return Director.Generate(media, new[] { new SongInput("/music/a.mp3", songSeconds, BeatAnalysis.Grid("a", songSeconds, 120, 0.1)) }, options);
    }

    [Fact]
    public void TheDirectorGivesTheModeOnlyToClipsThatReallyMove()
    {
        var media = MotionMedia(20, i => i % 4 == 0 ? Spec(3, 1.5, moving: true) : i % 4 == 1 ? Spec(3, 1.5, moving: false) : i % 4 == 2 ? Spec(3, 1.5) with { Moving = null } : null);
        var film = Direct(media, MotionModes.MotionStill).Films[0];
        Assert.Equal(MotionModes.MotionStill, film.MotionPhotos);
        foreach (var clip in film.Tracks.Visual)
        {
            var index = int.Parse(Path.GetFileNameWithoutExtension(clip.Source)[1..]);
            switch (index % 4)
            {
                case 0:
                    Assert.True(clip.Motion!.Mode is MotionModes.MotionStill or MotionModes.Still, clip.Source);
                    break;
                case 1:
                case 2:
                    Assert.Equal(MotionModes.Still, clip.Motion!.Mode);
                    break;
                default:
                    Assert.Null(clip.Motion);
                    break;
            }
        }

        Assert.Contains(film.Tracks.Visual, c => c.Motion?.Mode == MotionModes.MotionStill);
        Assert.All(film.Tracks.Visual.Where(c => c.Motion?.Mode == MotionModes.MotionStill), c => Assert.True(ClipTimes.Visible(film)[film.Tracks.Visual.IndexOf(c)] >= MotionScenes.MinVisible(film, c) - 0.01));
        Assert.Contains(film.Tracks.Visual.Where(c => c.Motion?.Moving == false), c => c.Why.Any(w => w.Contains("kept as a still")));
    }

    [Fact]
    public void WithTheOptionOffTheDirectorLeavesTheModeOpenAndTheFilmAsBefore()
    {
        var media = MotionMedia(12, i => Spec(3, 1.5));
        var film = Direct(media, null).Films[0];
        Assert.Null(film.MotionPhotos);
        Assert.All(film.Tracks.Visual, c => Assert.Null(c.Motion!.Mode));
        Assert.All(Plan(film, _ => new ResolvedAsset("/c.mp4", 1, 1)).Clips, c => Assert.Null(c.Motion));

        var plain = Direct(MotionMedia(12, _ => null), null).Films[0];
        Assert.Equal(plain.Tracks.Visual.Select(c => c.Duration), film.Tracks.Visual.Select(c => c.Duration));
    }

    [Fact]
    public void ASceneTooShortToPlayItsClipStaysAStillInTheDirectorsFilm()
    {
        // a long playlist for few photos is not the case here: many photos in a short song make short scenes
        var film = Direct(MotionMedia(60, _ => Spec(3, 1.5)), MotionModes.MotionStill, 90).Films[0];
        var visible = ClipTimes.Visible(film);
        for (var i = 0; i < film.Tracks.Visual.Count; i++)
        {
            if (film.Tracks.Visual[i].Motion?.Mode == MotionModes.MotionStill)
            {
                Assert.True(visible[i] >= MotionScenes.MinVisible(film, film.Tracks.Visual[i]) - 0.01);
            }
        }

        Assert.Contains(film.Tracks.Visual, c => c.Motion?.Mode == MotionModes.Still);
    }

    // ---- the fit to the music ----

    [Fact]
    public void AMotionAndStillSceneKeepsItsClipWhenTheMusicChanges()
    {
        var weights = new[] { 4.0, 4.0, 4.0 };
        var scalable = new[] { true, true, true };
        var fixedPart = new[] { 0.0, 3.0, 0.0 };
        foreach (var available in new[] { 12.0, 20.0, 45.0, 90.0 })
        {
            var plan = MusicFit.Solve(weights, scalable, Array.Empty<double>().Concat(new[] { 0.0, 0.0 }).ToArray(), 0, available, FitScopes.Photos, fixedPart);
            Assert.Equal(available, plan.Slots.Sum(), 3);
            Assert.True(plan.Slots[1] >= 3.0 + MotionScenes.MinStillSeconds - 1e-9);
            // the part after the clip scales like a photo (the same factor as the others)
            Assert.Equal(plan.Slots[0] / weights[0], (plan.Slots[1] - 3.0) / weights[1], 3);
        }
    }

    [Fact]
    public void WithoutAFixedPartTheSolverIsAsBefore()
    {
        var weights = new[] { 4.0, 6.0, 3.0 };
        var scalable = new[] { true, true, false };
        var transitions = new[] { 1.0, 1.0 };
        foreach (var scope in new[] { FitScopes.Both, FitScopes.Photos, FitScopes.Transitions })
        {
            var a = MusicFit.Solve(weights, scalable, transitions, 0.5, 30, scope);
            var b = MusicFit.Solve(weights, scalable, transitions, 0.5, 30, scope, new double[] { 0, 0, 0 });
            Assert.Equal(a.Slots, b.Slots);
            Assert.Equal(a.Transitions, b.Transitions);
        }
    }

    [Fact]
    public void TheTransitionsScopeAlsoKeepsTheClipOfAMotionAndStillScene()
    {
        var weights = new[] { 5.0, 3.0, 5.0 };
        var scalable = new[] { true, true, true };
        var fixedPart = new[] { 0.0, 2.0, 0.0 };
        var plan = MusicFit.Solve(weights, scalable, new[] { 1.0, 1.0 }, 0, 16, FitScopes.Transitions, fixedPart);
        Assert.True(plan.Slots[1] >= 2.0);
        Assert.True(plan.Slots.Sum() > 0);
    }

    private static Func<string, SongInput> Lookup(SongInput song)
    {
        return _ => song;
    }

    [Theory]
    [InlineData(FitScopes.Both)]
    [InlineData(FitScopes.Photos)]
    public void TheFilmFitsTheMusicWithMotionPhotosInIt(string scope)
    {
        var song = new SongInput("/music/a.mp3", 300, BeatAnalysis.Grid("a", 300, 120, 0.1));
        var project = Direct(MotionMedia(24, i => i % 3 == 0 ? Spec(3, 2.0) : null), MotionModes.MotionStill, 120);
        var film = project.Films[0] with { Timing = new Timing { FitToMusic = true, FitScope = scope } };
        var tracks = film.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = t.Songs.Take(1).Select(s => s with { Duration = 140, In = 0 }).ToList() } : t).ToList();
        project = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Audio = tracks } } } };

        var fitted = Retimer.Retime(project, Lookup(song)).Films[0];
        Assert.Equal(140, TimelineResolver.TotalDuration(fitted), 2);
        var visible = ClipTimes.Visible(fitted);
        for (var i = 0; i < fitted.Tracks.Visual.Count; i++)
        {
            var clip = fitted.Tracks.Visual[i];
            var minimum = MotionScenes.MinVisible(fitted, clip);
            Assert.True(visible[i] >= minimum - 0.01, $"{clip.Id}: {visible[i]} s, needs {minimum} s");
            if (MotionScenes.IsHybrid(fitted, clip))
            {
                // its weight is the still part only
                Assert.Equal(visible[i] - MotionScenes.FixedSeconds(fitted, clip), clip.FitWeight!.Value * fitted.Timing.FitFactor!.Value, 1);
            }
        }

        // fitting again gives the same film
        var again = Retimer.Retime(project with { Films = new List<Film> { fitted } }, Lookup(song)).Films[0];
        Assert.Equal(fitted.Tracks.Visual.Select(c => c.Duration), again.Tracks.Visual.Select(c => c.Duration));
    }

    [Fact]
    public void AMotionSceneIsFixedLikeAVideoInTheFit()
    {
        var song = new SongInput("/music/a.mp3", 300, BeatAnalysis.Grid("a", 300, 120, 0.1));
        var project = Direct(MotionMedia(24, i => i % 4 == 0 ? Spec(3, 2.0) : null), MotionModes.Motion, 120);
        var film = project.Films[0];
        Assert.True(film.Tracks.Visual.Count(c => MotionScenes.IsRigid(film, c)) > 0);
        var fit = film with { Timing = new Timing { FitToMusic = true } };
        var before = ClipTimes.Visible(fit);
        var fitted = Retimer.Retime(project with { Films = new List<Film> { fit with { Tracks = fit.Tracks with { Audio = fit.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = t.Songs.Take(1).Select(s => s with { Duration = 200, In = 0 }).ToList() } : t).ToList() } } } }, Lookup(song)).Films[0];
        var after = ClipTimes.Visible(fitted);
        for (var i = 0; i < fitted.Tracks.Visual.Count; i++)
        {
            if (MotionScenes.IsRigid(fitted, fitted.Tracks.Visual[i]))
            {
                Assert.True(Math.Abs(before[i] - after[i]) < 0.01, $"{fitted.Tracks.Visual[i].Id}: {before[i]} -> {after[i]}");
                Assert.Null(fitted.Tracks.Visual[i].FitWeight);
            }
        }
    }

    [Fact]
    public void TheReportCountsTheClipsAsFixedTime()
    {
        var a = Photo("a", 6, Spec(3, 2.0, MotionModes.MotionStill));
        var b = Photo("b", 6);
        var film = FilmOf(null, a, b) with { Timing = new Timing { FitToMusic = true } };
        var report = MusicFit.Report(film);
        Assert.Equal(2, report.Photos);
        Assert.Equal(2.0, report.VideoSeconds, 3);
        Assert.Equal(2.0 + MotionScenes.MinStillSeconds + MusicFit.MinPhotoSeconds, report.Shortest, 3);
        Assert.Equal(2.0 + (2 * MusicFit.MaxPhotoSeconds), report.Longest, 3);
    }

    [Fact]
    public void TheRetimerNeverLeavesAMotionSceneBelowItsClip()
    {
        var clips = new[] { Photo("a", 3.0), Photo("b", 2.0), Photo("c", 5.0), Photo("d", 5.0) };
        var film = FilmOf(MotionModes.Motion, clips.Select((c, i) => i == 1 ? c with { Motion = Spec(3) } : c).ToArray());
        // the cutter shaved the motion scene to 1 s: the scenes after it give the time back
        var ends = new[] { 3.0, 4.0, 9.0, 14.0 };
        Retimer.EnforceMotionMinimums(film, film.Tracks.Visual, 0, ends);
        Assert.Equal(3.0, ends[1] - ends[0], 3);
        Assert.Equal(14.0, ends[3], 3);
        for (var i = 1; i < ends.Length; i++)
        {
            Assert.True(ends[i] > ends[i - 1]);
        }
    }

    // ---- the sound ----

    private string FakeClip()
    {
        var path = Path.Combine(_dir, "clip.mp4");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        return path;
    }

    [Fact]
    public void TheSoundOfAClipIsHeardAsTheOriginalTrack()
    {
        var clipFile = FakeClip();
        var spec = Spec(3, 1.0, MotionModes.MotionStill) with { Sound = true, Volume = 0.5, Video = clipFile };
        var film = FilmOf(null, Photo("a", 6, spec), Photo("b", 4)) with
        {
            Tracks = new FilmTracks
            {
                Visual = new List<Clip> { Photo("a", 6, spec), Photo("b", 4) },
                Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = 20 } } }, new() { Id = "original", Kind = AudioTrackKind.Original } },
            },
        };
        var plan = Plan(film, _ => new ResolvedAsset("/c.mp4", 10, 10));
        Assert.NotNull(plan.Clips[0].Motion);
        Assert.True(AudioMixer.HasOriginalSound(film));

        var args = string.Join(' ', AudioMixer.BuildArgs(film, plan, "x.wav"));
        Assert.Contains(clipFile, args);
        Assert.Contains("volume=0.5", args);

        // sound off: nothing of the clip is in the mix and the mix is the one of a film without motion
        var silent = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Motion is null ? c : c with { Motion = c.Motion with { Sound = false } }).ToList() } };
        Assert.False(AudioMixer.HasOriginalSound(silent));
        Assert.DoesNotContain(clipFile, string.Join(' ', AudioMixer.BuildArgs(silent, Plan(silent, _ => new ResolvedAsset("/c.mp4", 10, 10)), "x.wav")));
    }

    [Fact]
    public void TheSoundIsOnlyHeardWhileTheClipPlays()
    {
        var clipFile = FakeClip();
        var spec = Spec(3, 1.5, MotionModes.MotionStill) with { Sound = true, Video = clipFile };
        var film = FilmOf(null, Photo("a", 8, spec)) with
        {
            Tracks = new FilmTracks
            {
                Visual = new List<Clip> { Photo("a", 8, spec) },
                Audio = new List<AudioTrack> { new() { Id = "original", Kind = AudioTrackKind.Original } },
            },
        };
        var plan = Plan(film, _ => new ResolvedAsset("/c.mp4", 10, 10));
        var (audioFilm, audioPlan) = MotionScenes.ForAudio(film, plan);
        Assert.Equal(ClipKind.Video, audioFilm.Tracks.Visual[0].Kind);
        Assert.Equal(1.5, audioFilm.Tracks.Visual[0].Duration, 1);
        Assert.Equal(plan.Clips[0].Motion!.Frames, audioPlan.Clips[0].Frames);
        Assert.Equal(ClipKind.Photo, film.Tracks.Visual[0].Kind);
    }
}
