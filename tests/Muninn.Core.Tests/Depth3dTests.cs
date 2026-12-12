using Muninn.Core.Directing;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class Depth3dTests
{
    /// <summary>A foreground that is about a third of the frame, in one piece, clear of the border, on a clearly farther background.</summary>
    private static readonly Depth3dFacts Subject = new(0.30, 0.05, 0.92, 0.65, 0.95, 0.90);

    private static Clip Photo(int n, double seconds = 4)
    {
        return new Clip { Id = $"c{n:D3}", Kind = ClipKind.Photo, Source = $"/photos/p{n}.jpg", SourceWidth = 4000, SourceHeight = 3000, Duration = seconds };
    }

    private static Project ProjectOf(params Clip[] clips)
    {
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = clips.ToList() } };
        return new Project { Name = "p", Films = new List<Film> { film } };
    }

    private static Func<string, Depth3dFacts?> Everything(Depth3dFacts facts) => _ => facts;

    // ---- which depth maps are worth it ----

    [Fact]
    public void AClearSubjectOnAFarBackgroundIsACandidate()
    {
        Assert.True(Depth3dDirector.IsGoodCandidate(Subject));
    }

    [Theory]
    [InlineData(0.05, 0.05, 0.92, 0.65, 0.95, 0.9)] // a speck of foreground
    [InlineData(0.75, 0.05, 0.92, 0.65, 0.95, 0.9)] // the foreground fills the frame
    [InlineData(0.30, 0.55, 0.92, 0.65, 0.95, 0.9)] // a wall or a floor along the border
    [InlineData(0.30, 0.05, 0.60, 0.65, 0.95, 0.9)] // a smooth ramp, no clear split
    [InlineData(0.30, 0.05, 0.92, 0.20, 0.95, 0.9)] // near and far hardly differ
    [InlineData(0.30, 0.05, 0.92, 0.65, 0.40, 0.9)] // scattered pieces, not a subject
    [InlineData(0.30, 0.05, 0.92, 0.65, 0.95, 0.1)] // a flat scene: a wall, a document, a screenshot
    public void FlatScatteredOrFilledFramesAreNot(double share, double border, double separation, double gap, double main, double contrast)
    {
        Assert.False(Depth3dDirector.IsGoodCandidate(new Depth3dFacts(share, border, separation, gap, main, contrast)));
    }

    // ---- which scenes ----

    [Fact]
    public void NeverTwoInARowAndNeverCloserThanTheSpacing()
    {
        var clips = Enumerable.Range(1, 20).Select(i => Photo(i)).ToList();
        var project = ProjectOf(clips.ToArray());
        var chosen = Depth3dDirector.Choose(project.Films[0], clips, Everything(Subject));
        Assert.NotEmpty(chosen);
        for (var i = 1; i < chosen.Count; i++)
        {
            Assert.True(chosen[i] - chosen[i - 1] >= Depth3dDirector.MinSpacing);
        }

        Assert.True(chosen.Count <= 20 / Depth3dDirector.MinSpacing + 1);
    }

    [Fact]
    public void TheBestCandidateOfNeighboursWins()
    {
        var clips = Enumerable.Range(1, 3).Select(i => Photo(i)).ToList();
        var better = Subject with { Separation = 0.99, Gap = 0.9 };
        var chosen = Depth3dDirector.Choose(ProjectOf(clips.ToArray()).Films[0], clips, source => source.EndsWith("p2.jpg", StringComparison.Ordinal) ? better : Subject);
        Assert.Equal(new[] { 1 }, chosen);
    }

    [Fact]
    public void OnlyPlainLongPhotosOnTheirOwnAreProposed()
    {
        var plain = Photo(1);
        var pair = Photo(2) with { Pair = new PairSpec { Source = "/photos/q.jpg" } };
        var video = Photo(3) with { Kind = ClipKind.Video };
        var pinned = Photo(4) with { Locked = true };
        var short1 = Photo(5, seconds: 1.5);
        var strip = Photo(6) with { SourceWidth = 12000, SourceHeight = 2000 };
        var panorama = Photo(7) with { Panorama = PanoramaModes.Pan };
        var manual = Photo(8) with { Depth3d = new Depth3dSpec { Enabled = false } };
        var film = ProjectOf(plain).Films[0];
        Assert.True(Depth3dDirector.CanBe3d(film, plain));
        foreach (var clip in new[] { pair, video, pinned, short1, strip, panorama, manual })
        {
            Assert.False(Depth3dDirector.CanBe3d(film, clip), clip.Id);
        }

        Assert.False(Depth3dDirector.CanBe3d(film, Photo(9) with { Why = new List<string> { "screenshot" } }));
    }

    [Fact]
    public void ApplyingMarksTheSceneAndTheFilmAndTurningItOffOnlyTakesBackTheAutomaticOnes()
    {
        var clips = Enumerable.Range(1, 12).Select(i => Photo(i)).ToList();
        clips[10] = clips[10] with { Depth3d = new Depth3dSpec { Enabled = true, Amount = 0.8, Motion = Depth3dMotions.Dolly } };
        var project = ProjectOf(clips.ToArray());
        var on = Depth3dDirector.Apply(project, true, Everything(Subject));
        var scenes = on.Films[0].Tracks.Visual;
        Assert.True(on.Films[0].Depth3dAuto);
        var auto = scenes.Where(c => c.Depth3d is { Auto: true }).ToList();
        Assert.NotEmpty(auto);
        Assert.All(auto, c => Assert.Contains(Depth3dDirector.AutoWhy, c.Why));
        // the scene the person set by hand is left as it was
        Assert.Equal(0.8, scenes[10].Depth3d!.Amount);
        Assert.Null(scenes[10].Depth3d!.Auto);
        // lengths and order are untouched
        Assert.Equal(clips.Select(c => (c.Id, c.Duration)), scenes.Select(c => (c.Id, c.Duration)));

        var off = Depth3dDirector.Apply(on, false, Everything(Subject));
        Assert.Null(off.Films[0].Depth3dAuto);
        Assert.DoesNotContain(off.Films[0].Tracks.Visual, c => c.Depth3d is { Auto: true });
        Assert.Equal(0.8, off.Films[0].Tracks.Visual[10].Depth3d!.Amount);
        Assert.DoesNotContain(Depth3dDirector.AutoWhy, off.Films[0].Tracks.Visual.SelectMany(c => c.Why));
    }

    [Fact]
    public void ApplyingAgainFlattensAutomaticScenesThatAreNowTooCloseOrTooShort()
    {
        // After a removal two automatic 3D scenes were neighbours, and after a re-time to 1 s per photo they stayed 3D at 1.5 s; applying again changed nothing.
        var clips = Enumerable.Range(1, 12).Select(i => Photo(i)).ToList();
        var on = Depth3dDirector.Apply(ProjectOf(clips.ToArray()), true, Everything(Subject));
        var scenes = on.Films[0].Tracks.Visual;
        var auto = Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Depth3d is { Auto: true }).ToList();
        Assert.True(auto.Count >= 2);

        // take out the scenes between the first two 3D scenes
        var between = scenes.Where((c, i) => i > auto[0] && i < auto[1]).Select(c => c.Id).ToHashSet();
        var closer = on with { Films = new List<Film> { on.Films[0] with { Tracks = on.Films[0].Tracks with { Visual = scenes.Where(c => !between.Contains(c.Id)).ToList() } } } };
        var again = Depth3dDirector.Apply(closer, true, Everything(Subject)).Films[0].Tracks.Visual;
        var nowAuto = Enumerable.Range(0, again.Count).Where(i => again[i].Depth3d is { Enabled: true }).ToList();
        Assert.True(nowAuto.Zip(nowAuto.Skip(1)).All(p => p.Second - p.First >= Depth3dDirector.MinSpacing), string.Join(",", nowAuto));
        Assert.DoesNotContain(again.Where(c => c.Depth3d is null), c => c.Why.Contains(Depth3dDirector.AutoWhy));

        // every scene now 1.5 s long
        var shorter = on with { Films = new List<Film> { on.Films[0] with { Tracks = on.Films[0].Tracks with { Visual = scenes.Select(c => c with { Duration = 1.5 }).ToList() } } } };
        Assert.DoesNotContain(Depth3dDirector.Apply(shorter, true, Everything(Subject)).Films[0].Tracks.Visual, c => c.Depth3d is { Auto: true });
    }

    [Fact]
    public void ASceneIsLongEnoughFor3dByWhatIsSeenOfIt()
    {
        // 2.8 s with a second of transition at each end is 1.8 s on its own: too short for a camera move.
        var clips = new[] { Photo(1, 2.8) with { Transition = new Transition { Name = "fade", Duration = 1 } }, Photo(2, 2.8) with { Transition = new Transition { Name = "fade", Duration = 1 } }, Photo(3, 2.8) };
        var film = ProjectOf(clips).Films[0];

        Assert.Empty(Depth3dDirector.Choose(film, film.Tracks.Visual, Everything(Subject)));
    }

    [Fact]
    public void WithoutTheSettingTheFilmIsExactlyWhatItWas()
    {
        var project = TestData.Project(42);
        var same = Director.ProposeDepth3d(project, false, Everything(Subject));
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(same));
        Assert.DoesNotContain("depth3d", ProjectJson.Serialize(same), StringComparison.OrdinalIgnoreCase);
        // and a director run that never heard of 3D has no trace of it in its output
        Assert.All(project.Films[0].Tracks.Visual, c => Assert.Null(c.Depth3d));
        Assert.Null(project.Films[0].Depth3dAuto);
    }

    [Fact]
    public void WithTheSettingOnTheRealDirectorOutputGetsSomeAndKeepsEverythingElse()
    {
        var project = TestData.Project(42);
        var on = Director.ProposeDepth3d(project, true, Everything(Subject));
        var before = project.Films[0].Tracks.Visual;
        var after = on.Films[0].Tracks.Visual;
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before.Select(c => (c.Id, c.Source, c.Duration, c.Transition?.Name)), after.Select(c => (c.Id, c.Source, c.Duration, c.Transition?.Name)));
        var indices = after.Select((c, i) => (c, i)).Where(x => x.c.Depth3d is not null).Select(x => x.i).ToList();
        for (var i = 1; i < indices.Count; i++)
        {
            Assert.True(indices[i] - indices[i - 1] >= Depth3dDirector.MinSpacing);
        }
    }

    [Fact]
    public async Task WithoutTheModelNothingIsProposed()
    {
        var saved = PhotoDepth3ds.Default;
        PhotoDepth3ds.Default = null;
        try
        {
            var project = ProjectOf(Enumerable.Range(1, 8).Select(i => Photo(i)).ToArray());
            var result = await Depth3dDirector.ApplyAsync(project, true, "cache", null, CancellationToken.None);
            Assert.True(result.Films[0].Depth3dAuto);
            Assert.DoesNotContain(result.Films[0].Tracks.Visual, c => c.Depth3d is not null);
        }
        finally
        {
            PhotoDepth3ds.Default = saved;
        }
    }

    // ---- not with pairs, collages, videos ----

    [Fact]
    public void ASceneWith3DIsNeverJoinedIntoADiptych()
    {
        var landscape = new OutputSettings { Width = 1920, Height = 1080 };
        var a = Photo(1) with { SourceWidth = 3000, SourceHeight = 4000 };
        var b = Photo(2) with { SourceWidth = 3000, SourceHeight = 4000 };
        var film = ProjectOf(a, b).Films[0];
        Assert.True(PortraitPairs.CanJoin(film, a, b, landscape));
        Assert.False(PortraitPairs.CanJoin(film, a with { Depth3d = new Depth3dSpec() }, b, landscape));
        Assert.False(PortraitPairs.CanJoin(film, a, b with { Depth3d = new Depth3dSpec() }, landscape));
        Assert.True(PortraitPairs.CanJoin(film, a with { Depth3d = new Depth3dSpec { Enabled = false } }, b, landscape));
    }

    [Fact]
    public void OnlyPhotosOnTheirOwnAskForTheEffect()
    {
        Assert.True(Depth3dPolicy.Wants(Photo(1) with { Depth3d = new Depth3dSpec() }));
        Assert.False(Depth3dPolicy.Wants(Photo(1)));
        Assert.False(Depth3dPolicy.Wants(Photo(1) with { Depth3d = new Depth3dSpec { Enabled = false } }));
        Assert.False(Depth3dPolicy.Wants(Photo(1) with { Kind = ClipKind.Video, Depth3d = new Depth3dSpec() }));
        Assert.False(Depth3dPolicy.Wants(Photo(1) with { Kind = ClipKind.Collage, Depth3d = new Depth3dSpec() }));
        Assert.False(Depth3dPolicy.Wants(Photo(1) with { Pair = new PairSpec { Source = "/q.jpg" }, Depth3d = new Depth3dSpec() }));
    }

    [Fact]
    public void AmountAndMotionAreClampedAndNormalised()
    {
        Assert.Equal(Depth3dPolicy.DefaultAmount, Depth3dPolicy.Amount(Photo(1) with { Depth3d = new Depth3dSpec() }));
        Assert.Equal(1.0, Depth3dPolicy.Amount(Photo(1) with { Depth3d = new Depth3dSpec { Amount = 7 } }));
        Assert.Equal(0.0, Depth3dPolicy.Amount(Photo(1) with { Depth3d = new Depth3dSpec { Amount = -1 } }));
        Assert.Equal("orbit", Depth3dPolicy.Motion(Photo(1) with { Depth3d = new Depth3dSpec { Motion = "nonsense" } }));
        Assert.Equal("dolly", Depth3dPolicy.Motion(Photo(1) with { Depth3d = new Depth3dSpec { Motion = "Dolly" } }));
    }

    // ---- the plan ----

    [Fact]
    public void ThePlanCarriesTheLayersOfAScene3D()
    {
        var clip = Photo(1) with { Depth3d = new Depth3dSpec { Amount = 0.7, Motion = Depth3dMotions.Slide } };
        var film = ProjectOf(clip, Photo(2)).Films[0];
        ResolvedAsset? Extra(string key) => key switch
        {
            "c001#bg3d" => new ResolvedAsset("/cache/bg.png", 1024, 768),
            "c001#depth3d" => new ResolvedAsset("/cache/depth.png", 1024, 768),
            _ => null,
        };

        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight), Extra);
        var d = plan.Clips[0].Depth3d!;
        Assert.Equal("/cache/depth.png", d.Depth);
        Assert.Equal("/cache/bg.png", d.Background);
        Assert.Equal((1024, 768), (d.DepthWidth, d.DepthHeight));
        Assert.Equal(0.7, d.Amount);
        Assert.Equal("slide", d.Motion);
        Assert.Null(plan.Clips[1].Depth3d);
        var json = ProjectJson.Serialize(plan);
        Assert.Contains("\"depth3d\"", json);
        Assert.Contains("\"background\"", json);
    }

    [Fact]
    public void WithoutBakedLayersTheScenePlaysFlat()
    {
        var film = ProjectOf(Photo(1) with { Depth3d = new Depth3dSpec() }).Films[0];
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight), _ => null);
        Assert.Null(plan.Clips[0].Depth3d);
        var noLookup = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        Assert.Null(noLookup.Clips[0].Depth3d);
        Assert.DoesNotContain("depth3d", ProjectJson.Serialize(noLookup), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheSettingsRoundTripThroughTheProjectFile()
    {
        var project = ProjectOf(Photo(1) with { Depth3d = new Depth3dSpec { Amount = 0.25, Motion = "dolly", Auto = true } });
        project = project with { Films = new List<Film> { project.Films[0] with { Depth3dAuto = true } } };
        var back = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(project));
        Assert.Equal(0.25, back.Films[0].Tracks.Visual[0].Depth3d!.Amount);
        Assert.Equal("dolly", back.Films[0].Tracks.Visual[0].Depth3d!.Motion);
        Assert.True(back.Films[0].Tracks.Visual[0].Depth3d!.Auto);
        Assert.True(back.Films[0].Depth3dAuto);
        Assert.Contains("\"depth3dAuto\": true", ProjectJson.Serialize(project));
    }

    [Fact]
    public async Task OnlyTheClipsThatAskAreBaked()
    {
        var baker = new CountingBaker();
        var saved = PhotoDepth3ds.Default;
        PhotoDepth3ds.Default = baker;
        var dir = Path.Combine(Path.GetTempPath(), "claude-d3-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.jpg");
            var b = Path.Combine(dir, "b.jpg");
            File.WriteAllText(a, "x");
            File.WriteAllText(b, "x");
            var film = ProjectOf(Photo(1) with { Source = a, Depth3d = new Depth3dSpec() }, Photo(2) with { Source = b }).Films[0];
            var layers = await Depth3dPolicy.BakeAsync(film, dir, _ => { }, CancellationToken.None);
            Assert.Equal(new[] { a }, baker.Baked);
            Assert.Equal(new[] { "c001#bg3d", "c001#depth3d" }, layers.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }
        finally
        {
            PhotoDepth3ds.Default = saved;
            Directory.Delete(dir, true);
        }
    }

    private sealed class CountingBaker : IPhotoDepth3d
    {
        public List<string> Baked { get; } = new();

        public bool Available => true;

        public bool FillAvailable => false;

        public Task<Depth3dBake> BakeAsync(string sourcePath, string cacheDir, CancellationToken ct)
        {
            Baked.Add(sourcePath);
            return Task.FromResult(new Depth3dBake(new Muninn.Core.Media.NormalizedAsset("bg.png", 4, 4), new Muninn.Core.Media.NormalizedAsset("depth.png", 4, 4), "stretch", Subject));
        }

        public Task<Depth3dFacts?> AnalyseAsync(string sourcePath, string cacheDir, CancellationToken ct) => Task.FromResult<Depth3dFacts?>(Subject);
    }
}
