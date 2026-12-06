using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class RetouchLookTests
{
    private static Look Retouched()
    {
        return new Look
        {
            Spots =
            [
                new SpotOp { Id = "a", Kind = "heal", Radius = 0.01, Feather = 0.4, Opacity = 0.9, Points = [new CurvePoint(0.2, 0.3)] },
                new SpotOp { Id = "b", Kind = "clone", Radius = 0.02, Source = new CurvePoint(0.6, 0.7), Points = [new CurvePoint(0.2, 0.3), new CurvePoint(0.25, 0.32)] },
            ],
            Portrait = new PortraitRetouch { Enabled = true, Amount = 0.7, Skin = 0.8, Eyes = 0.5, Teeth = 0.3, Faces = [0, 2] },
        };
    }

    private static Project ProjectWith(Look look)
    {
        var clip = new Clip { Id = "a", Kind = ClipKind.Photo, Source = "a.jpg", Duration = 4, Look = look };
        return new Project { Films = [new Film { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = [clip] } }] };
    }

    [Fact]
    public void RetouchFieldsSurviveTheProjectJson()
    {
        var json = ProjectJson.Serialize(ProjectWith(Retouched()));
        foreach (var key in new[] { "\"spots\"", "\"portrait\"", "\"source\"", "\"kind\"", "\"teeth\"", "\"faces\"" })
        {
            Assert.Contains(key, json);
        }

        var back = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!;
        Assert.Equal(2, back.Spots!.Count);
        Assert.Equal("clone", back.Spots[1].Kind);
        Assert.Equal(0.7, back.Spots[1].Source!.Y);
        Assert.Equal(0.32, back.Spots[1].Points[1].Y);
        Assert.Equal(0.9, back.Spots[0].Opacity);
        Assert.True(back.Portrait!.Enabled);
        Assert.Equal(0.3, back.Portrait.Teeth);
        Assert.Equal(new[] { 0, 2 }, back.Portrait.Faces);
        Assert.Equal(json, ProjectJson.Serialize(ProjectJson.Deserialize<Project>(json)));
    }

    [Fact]
    public void OldProjectsHaveNoRetouchFieldsAndKeepTheirPreviewKey()
    {
        var json = ProjectJson.Serialize(ProjectWith(new Look { Exposure = 0.2 }));
        Assert.DoesNotContain("\"spots\"", json);
        Assert.DoesNotContain("\"portrait\"", json);
        var clip = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0];
        Assert.False(RetouchPolicy.WantsSpots(clip));
        Assert.False(RetouchPolicy.WantsPortrait(clip));
        Assert.Equal("", RetouchPolicy.SpotKey(clip));
        Assert.Equal("", RetouchPolicy.PortraitKey(clip));
    }

    [Fact]
    public void OnlyUsableOperationsCountAndTheKeyFollowsThem()
    {
        var clip = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(ProjectWith(Retouched()))).Films[0].Tracks.Visual[0];
        Assert.Equal(2, RetouchPolicy.ActiveSpots(clip).Count);
        var key = RetouchPolicy.SpotKey(clip);
        Assert.Equal(16, key.Length);

        var spots = clip.Look!.Spots!;
        var disabled = clip with { Look = clip.Look with { Spots = [spots[0] with { Enabled = false }, spots[1]] } };
        Assert.Single(RetouchPolicy.ActiveSpots(disabled));
        Assert.NotEqual(key, RetouchPolicy.SpotKey(disabled));
        var noSource = clip with { Look = clip.Look with { Spots = [spots[1] with { Source = null }] } };
        Assert.Empty(RetouchPolicy.ActiveSpots(noSource));
        Assert.Empty(RetouchPolicy.ActiveSpots(clip with { Kind = ClipKind.Video }));
    }

    [Fact]
    public void PortraitNeedsTheSwitchAndSomeStrength()
    {
        var clip = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(ProjectWith(Retouched()))).Films[0].Tracks.Visual[0];
        var portrait = clip.Look!.Portrait!;
        Assert.True(RetouchPolicy.WantsPortrait(clip));
        Assert.Equal(0.7 * 0.8, RetouchPolicy.SkinAmount(portrait), 6);
        Assert.Equal(0.7 * 0.5, RetouchPolicy.EyesAmount(portrait), 6);

        var off = clip with { Look = clip.Look with { Portrait = portrait with { Enabled = false } } };
        Assert.False(RetouchPolicy.WantsPortrait(off));
        var zero = clip with { Look = clip.Look with { Portrait = portrait with { Amount = 0 } } };
        Assert.False(RetouchPolicy.WantsPortrait(zero));
        Assert.Equal("", RetouchPolicy.PortraitKey(zero));

        var other = clip with { Look = clip.Look with { Portrait = portrait with { Faces = [1] } } };
        Assert.NotEqual(RetouchPolicy.PortraitKey(clip), RetouchPolicy.PortraitKey(other));
        var centred = clip with { Look = clip.Look with { Portrait = portrait with { Centers = [new CurvePoint(0.4, 0.3)] } } };
        var centredElsewhere = clip with { Look = clip.Look with { Portrait = portrait with { Centers = [new CurvePoint(0.6, 0.3)] } } };
        Assert.NotEqual(RetouchPolicy.PortraitKey(clip), RetouchPolicy.PortraitKey(centred));
        Assert.NotEqual(RetouchPolicy.PortraitKey(centred), RetouchPolicy.PortraitKey(centredElsewhere));
        var round = ProjectJson.Deserialize<Project>(ProjectJson.Serialize(ProjectWith(centred.Look)));
        Assert.Equal([new CurvePoint(0.4, 0.3)], round.Films[0].Tracks.Visual[0].Look!.Portrait!.Centers);
        var plain = new PortraitRetouch { Enabled = true };
        Assert.Equal(RetouchPolicy.DefaultAmount, RetouchPolicy.Master(plain));
    }

    private sealed class FakeRetoucher(string flavour) : IPhotoRetoucher
    {
        public string SpotFlavour => flavour;

        public bool PortraitAvailable => false;

        public Task<NormalizedAsset> SpotsAsync(NormalizedAsset source, IReadOnlyList<SpotOp> ops, string cacheDir, CancellationToken ct) => Task.FromResult(source);

        public Task<NormalizedAsset> PortraitAsync(NormalizedAsset source, PortraitRetouch portrait, string cacheDir, CancellationToken ct) => Task.FromResult(source);
    }

    [Fact]
    public void TheMarkerKeyFollowsWhetherTheInpainterTakesBigHeals()
    {
        var photo = Path.Combine(Path.GetTempPath(), $"muninn-marker-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(photo, [1, 2, 3]);
        var clip = ProjectWith(Retouched()).Films[0].Tracks.Visual[0] with { Source = photo };
        var output = new OutputSettings();
        var previous = PhotoRetouchers.Default;
        try
        {
            PhotoRetouchers.Default = new FakeRetoucher("");
            var without = PhotoPipeline.PreviewMarkerPath(clip, output, "cache");
            PhotoRetouchers.Default = new FakeRetoucher("L");
            var with = PhotoPipeline.PreviewMarkerPath(clip, output, "cache");
            Assert.NotEqual(without, with);
        }
        finally
        {
            PhotoRetouchers.Default = previous;
            File.Delete(photo);
        }
    }
}
