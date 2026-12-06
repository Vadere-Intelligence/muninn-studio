using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class PerspectiveTests
{
    private const double Aspect = 4.0 / 3.0;

    [Fact]
    public void ANeutralFixChangesNothingAndKeepsTheOldStraightenZoom()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix());
        Assert.True(g.IsNeutral);
        Assert.True(PerspectiveMath.Resolve(null).IsNeutral);
        foreach (var angle in new[] { 0.0, 1.5, -7, 12 })
        {
            Assert.Equal(PerspectiveMath.StraightenZoom(angle, 4000, 3000), PerspectiveMath.Zoom(angle, g, 4000, 3000));
        }

        Assert.Equal(1, PerspectiveMath.StraightenZoom(0, 4000, 3000));
    }

    [Fact]
    public void SlidersAreClampedAndScaled()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 5, Horizontal = -0.5, Distortion = 0.5 });
        Assert.Equal(-PerspectiveMath.KvScale, g.Kv, 12);
        Assert.Equal(0.5 * PerspectiveMath.KhScale, g.Kh, 12);
        Assert.Equal(0.5 * PerspectiveMath.KdScale, g.Kd, 12);
        Assert.True(PerspectiveMath.Resolve(new PerspectiveFix { Vertical = double.NaN }).IsNeutral);
    }

    [Fact]
    public void ThePictureCentreStaysPutWhateverTheSliders()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.6, Horizontal = -0.3, Distortion = 0.7 });
        var s = PerspectiveMath.ToSource(0, 0, g, Aspect)!.Value;
        Assert.Equal(0, s.X, 12);
        Assert.Equal(0, s.Y, 12);
    }

    [Fact]
    public void PositiveVerticalStretchesTheTopSoTheTopReadsANarrowerStripOfTheSource()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.5 });
        var top = PerspectiveMath.ToSource(0.5, -0.5, g, Aspect)!.Value;
        var bottom = PerspectiveMath.ToSource(0.5, 0.5, g, Aspect)!.Value;
        Assert.True(top.X < 0.5, $"top reads x={top.X}");
        Assert.True(bottom.X > 0.5, $"bottom reads x={bottom.X}");
    }

    [Fact]
    public void TheHomographyRoundTripsAndKeepsLinesStraight()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.4, Horizontal = 0.2 });
        foreach (var (x, y) in new[] { (-0.4, -0.3), (0.3, 0.45), (0.0, -0.5), (0.5, 0.5) })
        {
            var s = PerspectiveMath.ToSource(x, y, g, Aspect)!.Value;
            var back = PerspectiveMath.ToOutput(s.X, s.Y, g)!.Value;
            Assert.Equal(x, back.X, 9);
            Assert.Equal(y, back.Y, 9);
        }

        // Three points of one straight output line stay collinear in the source.
        var p = new[] { (-0.4, -0.4), (0.0, 0.0), (0.4, 0.4) }.Select(q => PerspectiveMath.ToSource(q.Item1, q.Item2, g, Aspect)!.Value).ToArray();
        var cross = ((p[1].X - p[0].X) * (p[2].Y - p[0].Y)) - ((p[1].Y - p[0].Y) * (p[2].X - p[0].X));
        Assert.Equal(0, cross, 9);
    }

    [Fact]
    public void LensDistortionIsRadialAndSignedLikeTheDocs()
    {
        var barrel = PerspectiveMath.Resolve(new PerspectiveFix { Distortion = 1 });
        var pin = PerspectiveMath.Resolve(new PerspectiveFix { Distortion = -1 });
        var corner = (X: 0.5, Y: 0.5);
        var b = PerspectiveMath.ToSource(corner.X, corner.Y, barrel, Aspect)!.Value;
        var p = PerspectiveMath.ToSource(corner.X, corner.Y, pin, Aspect)!.Value;
        // The same corner of the output reads further out of the source with the barrel look and nearer the middle with the pincushion look.
        Assert.True(b.X > corner.X && b.Y > corner.Y);
        Assert.True(p.X < corner.X && p.Y < corner.Y);
        Assert.Equal(corner.X * (1 + PerspectiveMath.KdScale), b.X, 9);
        Assert.Equal(corner.X * (1 - PerspectiveMath.KdScale), p.X, 9);
        // Points on a ray from the centre stay on it.
        var inner = PerspectiveMath.ToSource(0.2, 0.15, barrel, Aspect)!.Value;
        Assert.Equal(0.2 / 0.15, inner.X / inner.Y, 9);
        // Mirrors: left and right read symmetrically.
        var l = PerspectiveMath.ToSource(-0.3, 0.2, barrel, Aspect)!.Value;
        var r = PerspectiveMath.ToSource(0.3, 0.2, barrel, Aspect)!.Value;
        Assert.Equal(-l.X, r.X, 12);
        Assert.Equal(l.Y, r.Y, 12);
    }

    [Theory]
    [InlineData(0.5, 0, 0, 0)]
    [InlineData(-0.8, 0.3, 0, 2.5)]
    [InlineData(0, 0, 1, 0)]
    [InlineData(0.3, -0.4, -0.5, -4)]
    public void TheZoomLeavesNoEmptyCornerAndIsNoBiggerThanNeeded(double vertical, double horizontal, double distortion, double angle)
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = vertical, Horizontal = horizontal, Distortion = distortion });
        double w = 4000;
        double h = 3000;
        var fit = PerspectiveMath.Fit(angle, g, w, h);
        var zoom = fit.Zoom;
        Assert.InRange(zoom, 1, 4);
        var a = angle * Math.PI / 180;
        double worst = 0;
        for (var i = 0; i <= 40; i++)
        {
            var t = (i / 40.0) - 0.5;
            foreach (var (ox, oy) in new[] { (t, -0.5), (t, 0.5), (-0.5, t), (0.5, t) })
            {
                var px = ox * w / zoom;
                var py = oy * h / zoom;
                var rx = (((Math.Cos(a) * px) + (Math.Sin(a) * py)) / w) + fit.Tx;
                var ry = (((-Math.Sin(a) * px) + (Math.Cos(a) * py)) / h) + fit.Ty;
                var s = PerspectiveMath.ToSource(rx, ry, g, w / h);
                Assert.NotNull(s);
                worst = Math.Max(worst, Math.Max(Math.Abs(s!.Value.X), Math.Abs(s.Value.Y)));
            }
        }

        Assert.True(worst <= 0.5 + 1e-5, $"the frame reads outside the source: {worst}");
        if (zoom > 1.0001)
        {
            Assert.True(worst > 0.5 - 1e-3, $"the zoom is bigger than needed: the frame only reaches {worst}");
        }
    }

    [Fact]
    public void AKeystoneGetsAShiftedWindowThatNeedsLessZoomAndNeutralGeometryGetsNone()
    {
        var fit = PerspectiveMath.Fit(0, PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.5 }), 4000, 3000);
        Assert.True(fit.Zoom < 1.5);
        Assert.True(Math.Abs(fit.Ty) > 0.01);
        Assert.Equal(0, fit.Tx, 6);
        Assert.Equal(new GeometryFit(PerspectiveMath.StraightenZoom(2, 4000, 3000), 0, 0), PerspectiveMath.Fit(2, Geometry.None, 4000, 3000));
    }

    [Fact]
    public void TheZoomGrowsWithTheCorrection()
    {
        var small = PerspectiveMath.Zoom(0, PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.1 }), 4000, 3000);
        var big = PerspectiveMath.Zoom(0, PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.8 }), 4000, 3000);
        Assert.True(big > small && small >= 1);
    }

    /// <summary>Values the renderer's own test (renderer/test/geometry.test.ts) checks too: if one side changes, both tests say so.</summary>
    [Fact]
    public void ParityValuesWithTheRenderer()
    {
        var g = PerspectiveMath.Resolve(new PerspectiveFix { Vertical = 0.4, Horizontal = -0.2, Distortion = 0.5 });
        var s = PerspectiveMath.ToSource(0.3, -0.4, g, 1.5)!.Value;
        Assert.Equal(0.27302944, s.X, 6);
        Assert.Equal(-0.36403926, s.Y, 6);
        var fit = PerspectiveMath.Fit(2, g, 3000, 2000);
        Assert.Equal(1.21277356, fit.Zoom, 5);
        Assert.Equal(0.019, fit.Tx, 6);
        Assert.Equal(-0.1, fit.Ty, 6);
        Assert.Equal(fit.Zoom, PerspectiveMath.Zoom(2, g, 3000, 2000));
    }

    [Fact]
    public void ACorrectedPhotoAsksForABitMoreResolutionBecauseItIsEnlarged()
    {
        var output = new OutputSettings { Width = 1920, Height = 1080 };
        var clip = new Clip { Id = "p", Kind = ClipKind.Photo, Source = "p.jpg", Duration = 4, Fit = FitMode.Cover };
        var plain = UpscalePolicy.NeededScale(clip, output, 1920, 1080);
        Assert.Equal(1, plain);
        var neutral = UpscalePolicy.NeededScale(clip with { Look = new Look { Perspective = new PerspectiveFix() } }, output, 1920, 1080);
        Assert.Equal(plain, neutral);
        var fixedUp = UpscalePolicy.NeededScale(clip with { Look = new Look { Perspective = new PerspectiveFix { Vertical = 0.6 } } }, output, 1920, 1080);
        Assert.True(fixedUp > 1.1, $"needed {fixedUp}");
    }

    [Fact]
    public void TheFieldsSurviveTheProjectJsonAndOldProjectsHaveNone()
    {
        var look = new Look
        {
            Perspective = new PerspectiveFix { Vertical = 0.35, Horizontal = -0.1, Distortion = 0.2 },
            BackgroundBlur = new BackgroundBlur { Enabled = true, Amount = 0.7, Softness = 0.3, Bloom = 0.4, Raster = MaskRaster.Encode([0, 255, 255, 0], 2, 2) },
        };
        var clip = new Clip { Id = "a", Kind = ClipKind.Photo, Source = "a.jpg", Duration = 4, Look = look };
        var project = new Project { Films = [new Film { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = [clip] } }] };
        var json = ProjectJson.Serialize(project);
        foreach (var key in new[] { "\"perspective\"", "\"vertical\"", "\"horizontal\"", "\"distortion\"", "\"backgroundBlur\"", "\"softness\"", "\"bloom\"", "\"raster\"" })
        {
            Assert.Contains(key, json);
        }

        var back = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!;
        Assert.Equal(0.35, back.Perspective!.Vertical);
        Assert.Equal(-0.1, back.Perspective.Horizontal);
        Assert.Equal(0.2, back.Perspective.Distortion);
        Assert.True(back.BackgroundBlur!.Enabled);
        Assert.Equal(0.7, back.BackgroundBlur.Amount);
        Assert.Equal(0.3, back.BackgroundBlur.Softness);
        Assert.Equal(0.4, back.BackgroundBlur.Bloom);
        Assert.Equal(new byte[] { 0, 255, 255, 0 }, back.BackgroundBlur.Raster!.Decode());
        Assert.Equal(json, ProjectJson.Serialize(ProjectJson.Deserialize<Project>(json)));

        var old = ProjectJson.Serialize(new Project { Films = [new Film { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = [clip with { Look = new Look { Exposure = 0.2, Straighten = 2 } }] } }] });
        Assert.DoesNotContain("perspective", old);
        Assert.DoesNotContain("backgroundBlur", old);
    }
}
