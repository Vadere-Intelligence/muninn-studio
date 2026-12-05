using Muninn.Core.Directing;
using Muninn.Core.Faces;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Face blur with tracking and the smart reframe: identity tracking, smoothing, interpolation, baking and the crop path limits.</summary>
public class FaceTrackingTests
{
    private const double Aspect = 16.0 / 9;

    private static float[] Embedding(int axis)
    {
        var e = new float[128];
        e[axis] = 1;
        e[(axis + 1) % 128] = 0.1f;
        return e;
    }

    private static FaceDetection Face(double x, double y, int person, double size = 0.1)
    {
        return new FaceDetection(x, y, size, size * Aspect, 0.95, Embedding(person));
    }

    private static List<FaceFrame> Frames(int count, Func<int, FaceDetection[]> faces, double fps = 5)
    {
        return Enumerable.Range(0, count).Select(i => new FaceFrame(i / fps, faces(i))).ToList();
    }

    // ---- identity tracking ----

    [Fact]
    public void TwoPeopleWhoCrossKeepTheirOwnTracks()
    {
        // A walks right, B walks left; they pass through the same place at frame 10.
        var frames = Frames(21, i => new[] { Face(0.2 + (0.03 * i), 0.5, 1), Face(0.8 - (0.03 * i), 0.5, 2) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 4);
        Assert.Equal(2, analysis.Tracks.Count);
        Assert.Equal(2, analysis.Persons.Count);
        foreach (var track in analysis.Tracks)
        {
            var first = track.Keys[0].X;
            var last = track.Keys[^1].X;
            Assert.True(Math.Abs(last - first) > 0.4, "a track must not jump to the other person");
            Assert.True(track.Keys.Zip(track.Keys.Skip(1), (a, b) => Math.Abs(b.X - a.X)).Max() < 0.06, "no jump between samples");
        }
    }

    [Fact]
    public void ABriefOcclusionKeepsTheTrackAndHoldsTheBox()
    {
        // Seen for 6 samples, hidden for 3 (0.6 s), seen again where it was heading.
        var frames = Frames(14, i => i is >= 6 and <= 8 ? Array.Empty<FaceDetection>() : new[] { Face(0.2 + (0.02 * i), 0.5, 1) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 3);
        var track = Assert.Single(analysis.Tracks);
        var held = track.Keys.Where(k => k.Held).ToList();
        Assert.Equal(3, held.Count);
        Assert.Equal(14, track.Keys.Count);
        // The box carried on moving the same way meanwhile.
        Assert.True(held[1].X > track.Keys[5].X);
        Assert.True(Math.Abs(held[2].X - track.Keys[9].X) < 0.06);
    }

    [Fact]
    public void ATrackThatNeverComesBackKeepsOnlyAShortTail()
    {
        var frames = Frames(16, i => i < 5 ? new[] { Face(0.4, 0.4, 1) } : Array.Empty<FaceDetection>());
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 3);
        var track = Assert.Single(analysis.Tracks);
        var lastSeen = track.Keys.Last(k => !k.Held).T;
        Assert.True(track.Keys[^1].T <= lastSeen + 0.36);
        Assert.True(track.Keys[^1].T > lastSeen, "the blur fades out, it does not vanish at once");
    }

    [Fact]
    public void ASingleFalseAlarmIsNotATrack()
    {
        var frames = Frames(10, i => i == 4 ? new[] { Face(0.6, 0.6, 3) } : Array.Empty<FaceDetection>());
        Assert.Empty(FaceIdentityTracker.Run(frames, Aspect, 0, 2).Tracks);
        Assert.Single(FaceIdentityTracker.Run(frames, Aspect, 0, 2, new FaceTrackerOptions { MinSightings = 1 }).Tracks);
    }

    [Fact]
    public void SamePersonComingBackAfterALongGapIsOnePerson()
    {
        // 2 s without the face (longer than the gap the tracker bridges): two tracks, one person.
        var frames = Frames(40, i => i is >= 8 and < 22 ? Array.Empty<FaceDetection>() : new[] { Face(0.5, 0.5, 7) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 8);
        Assert.Equal(2, analysis.Tracks.Count);
        var person = Assert.Single(analysis.Persons);
        Assert.All(analysis.Tracks, t => Assert.Equal(person.Id, t.PersonId));
    }

    [Fact]
    public void DifferentPeopleAtTheSameTimeAreNeverMerged()
    {
        var frames = Frames(10, i => new[] { Face(0.3, 0.5, 1), Face(0.7, 0.5, 1) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 2);
        Assert.Equal(2, analysis.Tracks.Count);
        Assert.Equal(2, analysis.Persons.Count);
    }

    [Fact]
    public void ADifferentFaceTakingTheSameSpotStartsANewTrack()
    {
        // Person 1 leaves; person 2 appears in the very same spot a moment later: the embedding keeps them apart.
        var frames = Frames(14, i => i < 6 ? new[] { Face(0.5, 0.5, 1) } : i < 8 ? Array.Empty<FaceDetection>() : new[] { Face(0.5, 0.5, 9) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 3);
        Assert.Equal(2, analysis.Tracks.Count);
        Assert.NotEqual(analysis.Tracks[0].PersonId, analysis.Tracks[1].PersonId);
    }

    [Fact]
    public void ThePersonsAreSortedByHowOftenTheyShow()
    {
        var frames = Frames(20, i => i < 5 ? new[] { Face(0.2, 0.5, 1), Face(0.7, 0.5, 2) } : new[] { Face(0.7, 0.5, 2) });
        var analysis = FaceIdentityTracker.Run(frames, Aspect, 0, 4);
        Assert.Equal("p1", analysis.Persons[0].Id);
        Assert.True(analysis.Persons[0].Sightings > analysis.Persons[1].Sightings);
        Assert.NotNull(analysis.Persons[0].Best);
    }

    // ---- masks ----

    private static FaceTrackData Track(string id, string person, params FaceKey[] keys)
    {
        return new FaceTrackData { Id = id, PersonId = person, Keys = keys.ToList() };
    }

    private static Clip VideoClip(FaceBlurSpec? blur, double duration = 4, Action<VideoEdit>? _ = null, VideoEdit? edit = null, FitMode fit = FitMode.ContainBlur, int w = 1920, int h = 1080)
    {
        return new Clip { Id = "c001", Kind = ClipKind.Video, Source = "/media/v.mp4", SourceWidth = w, SourceHeight = h, In = 2, Duration = duration, Fit = fit, FaceBlur = blur, Video = edit };
    }

    private static FaceBlurSpec Spec(params FaceTrackData[] tracks)
    {
        return new FaceBlurSpec { Analysis = new FaceAnalysisData { Tracks = tracks.ToList(), Persons = tracks.Select(t => t.PersonId).Distinct().Select(p => new FacePerson { Id = p }).ToList() } };
    }

    [Fact]
    public void ScopeChoosesWhichPeopleAreHidden()
    {
        var spec = Spec(Track("t1", "p1", new FaceKey(2, 0.3, 0.5, 0.1, 0.1)), Track("t2", "p2", new FaceKey(2, 0.6, 0.5, 0.1, 0.1)));
        Assert.Equal(2, FaceMaskBaker.SelectedTracks(spec).Count);
        Assert.Equal(new[] { "t1" }, FaceMaskBaker.SelectedTracks(spec with { Scope = FaceBlurScope.Only, People = new List<string> { "p1" } }).Select(t => t.Id));
        Assert.Equal(new[] { "t2" }, FaceMaskBaker.SelectedTracks(spec with { Scope = FaceBlurScope.Except, People = new List<string> { "p1" } }).Select(t => t.Id));
        Assert.Equal(new[] { "t2" }, FaceMaskBaker.SelectedTracks(spec with { Removed = new List<string> { "t1" } }).Select(t => t.Id));
    }

    [Fact]
    public void ManualRegionsAreAlwaysHiddenUnlessRemoved()
    {
        var manual = Track("m1", "m1", new FaceKey(2, 0.5, 0.5, 0.1, 0.1)) with { Manual = true };
        var spec = Spec(Track("t1", "p1", new FaceKey(2, 0.3, 0.5, 0.1, 0.1))) with { Scope = FaceBlurScope.Only, People = new List<string> { "p9" }, Manual = new List<FaceTrackData> { manual } };
        Assert.Equal(new[] { "m1" }, FaceMaskBaker.SelectedTracks(spec).Select(t => t.Id));
        Assert.Empty(FaceMaskBaker.SelectedTracks(spec with { Removed = new List<string> { "m1" } }));
    }

    [Fact]
    public void TheBakedMaskFollowsTheFaceAcrossTheScene()
    {
        // The face goes from x = 0.2 to 0.8 in the 4 s of source after the in point (2 s).
        var keys = Enumerable.Range(0, 21).Select(i => new FaceKey(2 + (i * 0.2), 0.2 + (0.03 * i), 0.5, 0.1, 0.18)).ToArray();
        var clip = VideoClip(Spec(Track("t1", "p1", keys)));
        var baked = FaceMaskBaker.Bake(clip, new OutputSettings(), 100, 25);
        var mask = Assert.Single(baked!.Masks);
        Assert.Equal(0, mask.Keys[0][0], 3);
        Assert.Equal(0.2, mask.Keys[0][1], 1);
        Assert.Equal(0.8, mask.Keys[^1][1], 1);
        Assert.True(mask.Keys.Zip(mask.Keys.Skip(1), (a, b) => b[1] - a[1]).All(d => d >= -1e-9), "moves one way only");
        Assert.All(mask.Keys, k => Assert.True(k[3] > 0.05 && k[4] > 0.09));
    }

    [Fact]
    public void ReverseAndSpeedMapTheSourceToTheTimeline()
    {
        // Source seconds 2..6 shown backwards at double speed in 2 s: the face at source 6 shows first.
        var keys = new[] { new FaceKey(2, 0.2, 0.5, 0.1, 0.1), new FaceKey(6, 0.8, 0.5, 0.1, 0.1) };
        var clip = VideoClip(Spec(Track("t1", "p1", keys)), duration: 2, edit: new VideoEdit { Speed = 2, Reverse = true });
        var mask = FaceMaskBaker.Bake(clip, new OutputSettings(), 50, 25)!.Masks[0];
        Assert.Equal(0.8, mask.Keys[0][1], 1);
        Assert.Equal(0.2, mask.Keys[^1][1], 1);
    }

    [Fact]
    public void AMaskExistsOnlyWhereTheFaceDoes()
    {
        var keys = new[] { new FaceKey(3, 0.5, 0.5, 0.1, 0.1), new FaceKey(4, 0.5, 0.5, 0.1, 0.1) };
        var clip = VideoClip(Spec(Track("t1", "p1", keys)));
        var mask = FaceMaskBaker.Bake(clip, new OutputSettings(), 100, 25)!.Masks[0];
        Assert.InRange(mask.Keys[0][0], 0.8, 1.0);
        Assert.InRange(mask.Keys[^1][0], 2.0, 2.2);
    }

    [Fact]
    public void DisabledOrEmptyBlurBakesNothing()
    {
        var keys = new[] { new FaceKey(2, 0.5, 0.5, 0.1, 0.1), new FaceKey(3, 0.5, 0.5, 0.1, 0.1) };
        Assert.Null(FaceMaskBaker.Bake(VideoClip(Spec(Track("t1", "p1", keys)) with { Enabled = false }), new OutputSettings(), 100, 25));
        Assert.Null(FaceMaskBaker.Bake(VideoClip(null), new OutputSettings(), 100, 25));
        Assert.Null(FaceMaskBaker.Bake(VideoClip(new FaceBlurSpec()), new OutputSettings(), 100, 25));
    }

    [Fact]
    public void MarginMakesTheEllipseBigger()
    {
        var (rx0, ry0) = FaceMaskBaker.Radii(0.1, 0.2, 0);
        var (rx1, ry1) = FaceMaskBaker.Radii(0.1, 0.2, 0.5);
        Assert.True(rx0 > 0.05 && ry0 > 0.1, "wider than the tight face box");
        Assert.Equal(1.5, rx1 / rx0, 3);
        Assert.Equal(1.5, ry1 / ry0, 3);
    }

    [Fact]
    public void ACoverCropOfAWideVideoIntoAVerticalFrameMovesTheFaceInTheAsset()
    {
        // 1920x1080 cropped to 1080x1920: only the middle 31.6 % of the width is in the asset.
        var vertical = new OutputSettings { Width = 1080, Height = 1920 };
        var clip = VideoClip(null, fit: FitMode.Cover);
        var (x, y, w, h) = FaceMaskBaker.ToAsset(clip, vertical, 0.5, 0.5, 0.05, 0.09);
        Assert.Equal(0.5, x, 4);
        Assert.Equal(0.5, y, 4);
        Assert.Equal(0.05 * 3.1604938, w, 3);
        Assert.Equal(0.09, h, 3);
        var (offX, _, _, _) = FaceMaskBaker.ToAsset(clip, vertical, 0.6, 0.5, 0.05, 0.09);
        Assert.Equal(0.5 + (0.1 * 3.1604938), offX, 3);
    }

    [Fact]
    public void WithASmartCropTheAssetKeepsTheWholePictureSoCoordinatesAreTheSources()
    {
        var vertical = new OutputSettings { Width = 1080, Height = 1920 };
        var clip = VideoClip(null, fit: FitMode.Cover) with { Reframe = new ReframeSpec { Keys = new List<ReframeKey> { new(0, 0.5, 0.5) } } };
        Assert.True(FaceMaskBaker.UncroppedAsset(clip));
        var (x, y, w, h) = FaceMaskBaker.ToAsset(clip, vertical, 0.3, 0.4, 0.05, 0.09);
        Assert.Equal((0.3, 0.4, 0.05, 0.09), (x, y, w, h));
    }

    [Fact]
    public void TheScenesOwnTurnMovesTheFaces()
    {
        var clip = VideoClip(null, edit: new VideoEdit { Rotate = 90 });
        var (x, y) = FaceMaskBaker.Orient(clip, 0.2, 0.3);
        Assert.Equal(0.7, x, 6);
        Assert.Equal(0.2, y, 6);
        var flipped = VideoClip(null, edit: new VideoEdit { FlipHorizontal = true });
        Assert.Equal(0.8, FaceMaskBaker.Orient(flipped, 0.2, 0.3).X, 6);
    }

    [Fact]
    public void TheRenderPlanCarriesTheMasksAndTheCropPath()
    {
        var keys = Enumerable.Range(0, 11).Select(i => new FaceKey(2 + (i * 0.4), 0.3 + (0.04 * i), 0.5, 0.1, 0.18)).ToArray();
        var clip = VideoClip(Spec(Track("t1", "p1", keys))) with { Fit = FitMode.Cover, Reframe = new ReframeSpec { Keys = new List<ReframeKey> { new(2, 0.3, 0.5), new(6, 0.7, 0.5) } } };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { clip } }, Chapters = new List<Chapter> { new("Uno", 0) } };
        var output = new OutputSettings { Width = 1080, Height = 1920, Fps = new Fps(25, 1) };
        var plan = TimelineResolver.Resolve(film, output, c => new ResolvedAsset(c.Source, 3413, 1920));
        var planned = plan.Clips[0];
        Assert.NotNull(planned.FaceBlur);
        Assert.Equal("blur", planned.FaceBlur!.Style);
        Assert.NotNull(planned.Reframe);
        Assert.Equal(0.3, planned.Reframe!.Keys[0][1], 3);
        Assert.Equal(0.7, planned.Reframe.Keys[^1][1], 3);
        var json = System.Text.Json.JsonSerializer.Serialize(plan, ProjectJson.Options);
        Assert.Contains("\"faceBlur\"", json);
        Assert.Contains("\"reframe\"", json);
    }

    [Fact]
    public void APhotoGetsAStaticMask()
    {
        var photo = new Clip { Id = "p1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 4000, SourceHeight = 3000, Duration = 4, Fit = FitMode.Cover, FaceBlur = Spec(Track("t1", "p1", new FaceKey(0, 0.4, 0.3, 0.1, 0.13))) };
        var baked = FaceMaskBaker.Bake(photo, new OutputSettings(), 100, 25)!;
        Assert.All(baked.Masks[0].Keys, k => Assert.Equal(0.4, k[1], 4));
    }

    // ---- crop path ----

    private static List<SubjectSample> Subject(Func<double, double> position, double seconds, double fps = 4)
    {
        return Enumerable.Range(0, (int)(seconds * fps) + 1).Select(i => new SubjectSample(i / fps, position(i / fps), 1)).ToList();
    }

    [Fact]
    public void ACropOfAStillSubjectDoesNotMove()
    {
        var path = ReframePath.Build(Subject(_ => 0.62, 6), 0.316, 0, 6);
        Assert.True(path.Max(p => p.P) - path.Min(p => p.P) < 0.01);
        Assert.Equal(0.62, path[^1].P, 2);
    }

    [Fact]
    public void TheCropNeverMovesFasterThanTheLimitAndEasesInAndOut()
    {
        var limits = new ReframeLimits();
        // The subject jumps from the left to the right at second 2.
        var path = ReframePath.Build(Subject(t => t < 2 ? 0.25 : 0.75, 8), 0.316, 0, 8, limits);
        var step = 1.0 / limits.SampleHz;
        var speeds = path.Zip(path.Skip(1), (a, b) => (b.P - a.P) / step).ToList();
        Assert.True(speeds.Max(Math.Abs) <= limits.MaxSpeed + 1e-6, $"fastest {speeds.Max(Math.Abs)}");
        var accel = speeds.Zip(speeds.Skip(1), (a, b) => (b - a) / step).ToList();
        Assert.True(accel.Max(Math.Abs) <= limits.MaxAcceleration + 1e-6);
        Assert.True(path[^1].P > 0.55, "it gets there");
        Assert.True(path[0].P < 0.35);
    }

    [Fact]
    public void TheCropWindowNeverLeavesThePicture()
    {
        var crop = 0.316;
        var path = ReframePath.Build(Subject(t => t < 3 ? 0.02 : 0.99, 8), crop, 0, 8);
        Assert.All(path, p => Assert.InRange(p.P, crop / 2 - 1e-9, 1 - (crop / 2) + 1e-9));
    }

    [Fact]
    public void ASubjectThatWobblesInsideTheDeadZoneDoesNotMoveTheCrop()
    {
        var path = ReframePath.Build(Subject(t => 0.5 + (0.02 * Math.Sin(t * 5)), 8), 0.316, 0, 8);
        Assert.True(path.Max(p => p.P) - path.Min(p => p.P) < 0.02);
    }

    [Fact]
    public void WithoutAnySubjectTheCropSitsInTheMiddle()
    {
        var path = ReframePath.Build(new List<SubjectSample>(), 0.316, 0, 4);
        Assert.All(path, p => Assert.Equal(0.5, p.P, 3));
    }

    [Fact]
    public void ALostSubjectIsHeldThenTheCropDriftsBackToTheMiddle()
    {
        var samples = Subject(_ => 0.8, 2).ToList();
        var path = ReframePath.Build(samples, 0.316, 0, 14);
        Assert.Equal(0.8, path.First(p => p.T >= 3).P, 1);
        Assert.True(path[^1].P < 0.65, "after a long absence the window heads for the middle");
    }

    [Fact]
    public void KeysInterpolateLinearlyAndAreHeldAtTheEnds()
    {
        var keys = new List<ReframeKey> { new(1, 0.3, 0.5), new(3, 0.7, 0.5) };
        Assert.Equal(0.3, ReframePath.Sample(keys, 0).X);
        Assert.Equal(0.5, ReframePath.Sample(keys, 2).X, 6);
        Assert.Equal(0.7, ReframePath.Sample(keys, 9).X);
        Assert.Equal((0.5, 0.5), ReframePath.Sample(new List<ReframeKey>(), 1));
    }

    // ---- reframing the project ----

    private static Project Wide()
    {
        var video = new Clip { Id = "v1", Kind = ClipKind.Video, Source = "/media/v.mp4", SourceWidth = 1920, SourceHeight = 1080, Duration = 4, Fit = FitMode.ContainBlur };
        var photo = new Clip { Id = "p1", Kind = ClipKind.Photo, Source = "/media/p.jpg", SourceWidth = 4000, SourceHeight = 3000, Duration = 3, Fit = FitMode.ContainBlur };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { video, photo } }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return new Project { Style = "soft", Films = new List<Film> { film } };
    }

    private static readonly OutputSettings Vertical = new() { Width = 1080, Height = 1920 };

    [Fact]
    public void BandsKeepTheWholePictureOverABlurredBackdrop()
    {
        var clips = OutputReframer.Reframe(Wide(), Vertical, null, ReframeModes.Bands).Films[0].Tracks.Visual;
        Assert.All(clips, c => Assert.Equal(FitMode.ContainBlur, c.Fit));
        Assert.All(clips, c => Assert.Null(c.Reframe));
    }

    [Fact]
    public void CentreCropsEverythingAroundTheMiddle()
    {
        var clips = OutputReframer.Reframe(Wide(), Vertical, null, ReframeModes.Centre).Films[0].Tracks.Visual;
        Assert.All(clips, c => Assert.Equal(FitMode.Cover, c.Fit));
        Assert.All(clips, c => Assert.Null(c.Reframe));
    }

    [Fact]
    public void SmartCropsAndFollowsTheSubjectWithAVideoPathAndAPhotoWindow()
    {
        var path = new ReframeSpec { Keys = new List<ReframeKey> { new(0, 0.3, 0.5), new(4, 0.6, 0.5) } };
        var face = new FocusBox(0.7, 0.2, 0.1, 0.13, FocusBox.SourceFaces);
        var insight = new PhotoInsight("/media/p.jpg", 0.8, true, Array.Empty<string>(), Array.Empty<string>(), 1, face, FaceBoxes: new List<FocusBox> { face });
        var project = OutputReframer.Reframe(Wide(), Vertical, new Dictionary<string, PhotoInsight> { ["/media/p.jpg"] = insight }, ReframeModes.Smart, new Dictionary<string, ReframeSpec> { ["v1"] = path });
        var clips = project.Films[0].Tracks.Visual;
        Assert.Equal(ReframeModes.Smart, project.Reframe);
        Assert.All(clips, c => Assert.Equal(FitMode.Cover, c.Fit));
        Assert.Equal(path, clips[0].Reframe);
        var window = Assert.IsType<ReframeSpec>(clips[1].Reframe);
        Assert.True(window.Keys[0].X > 0.5, "the crop moved toward the face on the right");
        Assert.Equal("faces", window.Source);
    }

    [Fact]
    public void WhenTheShapeAlreadyMatchesNothingIsCroppedOrFollowed()
    {
        var wide = new OutputSettings { Width = 1920, Height = 1080 };
        var project = OutputReframer.Reframe(Wide(), wide, null, ReframeModes.Smart, new Dictionary<string, ReframeSpec> { ["v1"] = new ReframeSpec { Keys = new List<ReframeKey> { new(0, 0.3, 0.5) } } });
        Assert.Null(project.Films[0].Tracks.Visual[0].Reframe);
        Assert.Equal(FitMode.Cover, project.Films[0].Tracks.Visual[0].Fit);
    }

    [Fact]
    public void ATheUserSKenBurnsOnAVideoSurvivesASmartReframe()
    {
        var kb = new KenBurns { From = new Rect(0, 0, 1, 1), To = new Rect(0.2, 0.2, 0.6, 0.6) };
        var project = Wide();
        var clips = project.Films[0].Tracks.Visual.ToList();
        clips[0] = clips[0] with { KenBurns = kb };
        project = project with { Films = new List<Film> { project.Films[0] with { Tracks = project.Films[0].Tracks with { Visual = clips } } } };
        var result = OutputReframer.Reframe(project, Vertical, null, ReframeModes.Smart);
        Assert.Equal(kb, result.Films[0].Tracks.Visual[0].KenBurns);
    }

    [Fact]
    public void ThePhotoCentreGoesOnTheFacesWhenTheyFitAndOnTheBiggestWhenTheyDoNot()
    {
        var left = new FocusBox(0.1, 0.3, 0.08, 0.1, FocusBox.SourceFaces);
        var right = new FocusBox(0.85, 0.3, 0.08, 0.1, FocusBox.SourceFaces);
        var near = new FocusBox(0.2, 0.3, 0.08, 0.1, FocusBox.SourceFaces);
        PhotoInsight Insight(params FocusBox[] boxes)
        {
            return new PhotoInsight("/p.jpg", 1, true, Array.Empty<string>(), Array.Empty<string>(), boxes.Length, boxes[0], FaceBoxes: boxes);
        }

        var aspect = 16.0 / 9;
        var output = 9.0 / 16;
        var together = SubjectFraming.PhotoCenter(Insight(left, near), aspect, output);
        Assert.InRange(together.X, 0.14, 0.2);
        var apart = SubjectFraming.PhotoCenter(Insight(left, right), aspect, output);
        Assert.True(apart.X < 0.2 || apart.X > 0.8, "too far apart for one window: it picks one face");
        var none = SubjectFraming.PhotoCenter(null, aspect, output);
        Assert.Equal((0.5, 0.5, "centre"), none);
    }

    [Fact]
    public void ASmartAssetKeepsTheWholePictureBigEnoughToFillTheFrame()
    {
        var clip = VideoClip(null, fit: FitMode.Cover) with { Reframe = new ReframeSpec { Keys = new List<ReframeKey> { new(0, 0.5, 0.5) } } };
        var (w, h) = VideoFx.UncroppedSize(clip, new OutputSettings { Width = 1080, Height = 1920 });
        Assert.Equal(1920, h);
        Assert.InRange(w, 3400, 3420);
        Assert.Equal(0, w % 2);
        var (bw, bh) = VideoFx.UncroppedSize(clip, new OutputSettings { Width = 2160, Height = 3840 });
        Assert.True(Math.Max(bw, bh) <= VideoFx.MaxUncroppedSide);
        var filter = VideoNormalizer.BuildFilter(clip, new OutputSettings { Width = 1080, Height = 1920 });
        Assert.DoesNotContain("crop=", filter);
        Assert.Contains($"scale={w}:{h}", filter);
    }

    [Fact]
    public void ProjectsWithFaceBlurAndReframeSurviveSaveAndLoad()
    {
        var keys = new[] { new FaceKey(2, 0.5, 0.5, 0.1, 0.1), new FaceKey(3, 0.5, 0.5, 0.1, 0.1, true) };
        var clip = VideoClip(Spec(Track("t1", "p1", keys)) with { Style = FaceBlurStyle.Pixelate, Scope = FaceBlurScope.Except, People = new List<string> { "p1" } }) with { Reframe = new ReframeSpec { Keys = new List<ReframeKey> { new(1, 0.4, 0.5) }, Source = "motion" } };
        var project = new Project { Reframe = "smart", Films = new List<Film> { new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } } } };
        var json = System.Text.Json.JsonSerializer.Serialize(project, ProjectJson.Options);
        Assert.Contains("\"style\": \"pixelate\"", json);
        Assert.Contains("\"scope\": \"except\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<Project>(json, ProjectJson.Options)!;
        Assert.Equal(clip.FaceBlur!.Analysis!.Tracks[0].Keys, back.Films[0].Tracks.Visual[0].FaceBlur!.Analysis!.Tracks[0].Keys);
        Assert.Equal("smart", back.Reframe);
        Assert.Equal("motion", back.Films[0].Tracks.Visual[0].Reframe!.Source);
    }
}
