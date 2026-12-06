using Muninn.Core.Looks;

namespace Muninn.Core.Tests;

public class LineDetectionTests
{
    private const int W = 640;
    private const int H = 480;

    /// <summary>A "building" in the corrected picture: a grid of window-like bars, in normalised centred coordinates (y down).</summary>
    private static double Truth(double u, double v)
    {
        // Vertical bars every 0.1 and a few horizontal ones every 0.34 (so the verticals run long, like the edges of a facade), each about 3 px wide in a 640 x 480 picture.
        var dx = Math.Abs(((u + 0.5) % 0.1) - 0.05);
        var dy = Math.Abs(((v + 0.5) % 0.34) - 0.17);
        var bar = Math.Min(0.05 - dx, 0.17 - dy);
        return bar <= 0.0 ? 60 : bar < 0.0025 ? 60 + (bar / 0.0025 * 150) : 210;
    }

    /// <summary>The photo a camera would take: every source pixel shows the truth where the homography (and a roll) sends it.</summary>
    private static float[] Photo(double kv, double kh, double rollDeg)
    {
        var g = new Geometry(kv, kh, 0);
        var gray = new float[W * H];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var sx = ((x + 0.5) / W) - 0.5;
                var sy = ((y + 0.5) / H) - 0.5;
                // What the output picture would show at this source point, after the straighten that undoes the roll.
                if (PerspectiveMath.SourceToOutput(sx, sy, g, rollDeg, 1, W, H) is not { } o || Math.Abs(o.X) > 0.5 || Math.Abs(o.Y) > 0.5)
                {
                    gray[(y * W) + x] = 120;
                    continue;
                }

                gray[(y * W) + x] = (float)Truth(o.X, o.Y);
            }
        }

        return gray;
    }

    [Fact]
    public void FindsTheStraightLinesOfAPlainGridAtTheRightAngles()
    {
        var lines = LineDetector.Detect(Photo(0, 0, 0), W, H);
        Assert.True(lines.Count >= 8, $"found {lines.Count} lines");
        var vertical = lines.Where(l => Math.Abs(l.AngleFromVertical) < 5).ToList();
        var horizontal = lines.Where(l => Math.Abs(l.AngleFromVertical) > 85).ToList();
        Assert.True(vertical.Count >= 5, $"{vertical.Count} vertical lines");
        Assert.True(horizontal.Count >= 1, $"{horizontal.Count} horizontal lines");
        Assert.All(vertical, l => Assert.InRange(l.AngleFromVertical, -0.8, 0.8));
        Assert.All(horizontal, l => Assert.InRange(Math.Abs(l.AngleFromVertical), 89.2, 90));
    }

    [Fact]
    public void ANoisyFlatPictureHasNoLines()
    {
        var rng = new Random(7);
        var gray = new float[W * H];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = 128 + (float)((rng.NextDouble() - 0.5) * 6);
        }

        Assert.Empty(LineDetector.Detect(gray, W, H));
        Assert.Equal("noLines", PerspectiveDetector.Analyze(gray, W, H).Reason);
    }

    [Fact]
    public void ALevelStraightPictureNeedsNothing()
    {
        var e = PerspectiveDetector.Analyze(Photo(0, 0, 0), W, H);
        Assert.False(e.Applicable);
        Assert.Equal("alreadyStraight", e.Reason);
    }

    [Theory]
    [InlineData(-0.35)]
    [InlineData(0.25)]
    [InlineData(-0.15)]
    public void LevelsConvergingVerticals(double kvTrue)
    {
        var e = PerspectiveDetector.Analyze(Photo(kvTrue, 0, 0), W, H);
        Assert.True(e.Applicable, e.Reason);
        // The slider that undoes a camera keystone kv is -kv / scale.
        var expected = -kvTrue / PerspectiveMath.KvScale;
        Assert.InRange(e.Vertical, expected - 0.12, expected + 0.12);
        Assert.InRange(Math.Abs(e.Straighten), 0, 0.8);
        Assert.True(e.Confidence > 0.6, $"confidence {e.Confidence}");
    }

    [Fact]
    public void TurnsAGreyPictureClockwise()
    {
        // 3 x 2: top row 1 2 3, bottom row 4 5 6
        float[] g = [1, 2, 3, 4, 5, 6];
        Assert.Equal(new float[] { 4, 1, 5, 2, 6, 3 }, PerspectiveDetector.Turn(g, 3, 2, 90).Gray);
        Assert.Equal(new float[] { 6, 5, 4, 3, 2, 1 }, PerspectiveDetector.Turn(g, 3, 2, 180).Gray);
        Assert.Equal(new float[] { 3, 6, 2, 5, 1, 4 }, PerspectiveDetector.Turn(g, 3, 2, 270).Gray);
        var (_, w, h) = PerspectiveDetector.Turn(g, 3, 2, 90);
        Assert.Equal((2, 3), (w, h));
        Assert.Same(g, PerspectiveDetector.Turn(g, 3, 2, 0).Gray);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void LevelsTheVerticalsOfTheTurnedPicture(int rotate)
    {
        const double kvTrue = -0.35;
        var upright = PerspectiveDetector.Analyze(Photo(kvTrue, 0, 0), W, H);
        // The file as shot is the upright picture turned back, so the look's turn brings it up again.
        var asShot = PerspectiveDetector.Turn(Photo(kvTrue, 0, 0), W, H, 360 - rotate);
        var e = PerspectiveDetector.Analyze(asShot.Gray, asShot.Width, asShot.Height, rotate);
        Assert.True(e.Applicable, e.Reason);
        Assert.InRange(e.Vertical, upright.Vertical - 0.12, upright.Vertical + 0.12);
        // without the turn the sign (180) or the whole meaning (90, 270) is wrong
        var naive = PerspectiveDetector.Analyze(asShot.Gray, asShot.Width, asShot.Height);
        Assert.False(naive.Applicable && Math.Abs(naive.Vertical - upright.Vertical) < 0.12);
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(-4.5)]
    public void LevelsARoll(double rollDeg)
    {
        var e = PerspectiveDetector.Analyze(Photo(0, 0, rollDeg), W, H);
        Assert.True(e.Applicable, e.Reason);
        Assert.InRange(e.Straighten, rollDeg - 0.6, rollDeg + 0.6);
        Assert.InRange(Math.Abs(e.Vertical), 0, 0.12);
    }

    [Fact]
    public void AfterTheEstimateTheDetectedVerticalsReallyAreVertical()
    {
        // Keystone and roll together: apply what «Automático» returns through the same maths the renderer uses and measure the lines again.
        var gray = Photo(-0.3, 0, 2.5);
        var e = PerspectiveDetector.Analyze(gray, W, H);
        Assert.True(e.Applicable, e.Reason);
        var g = PerspectiveMath.Resolve(new Muninn.Core.Model.PerspectiveFix { Vertical = e.Vertical });
        var lines = LineDetector.Detect(gray, W, H).Where(l => Math.Abs(l.AngleFromVertical) < 25 && l.Length > 60);
        var count = 0;
        foreach (var l in lines)
        {
            var a = PerspectiveMath.SourceToOutput((l.X1 / W) - 0.5, (l.Y1 / H) - 0.5, g, e.Straighten, 1, W, H)!.Value;
            var b = PerspectiveMath.SourceToOutput((l.X2 / W) - 0.5, (l.Y2 / H) - 0.5, g, e.Straighten, 1, W, H)!.Value;
            var deg = Math.Atan2((b.X - a.X) * W, (b.Y - a.Y) * H) * 180 / Math.PI;
            if (deg > 90)
            {
                deg -= 180;
            }

            if (deg < -90)
            {
                deg += 180;
            }

            Assert.InRange(deg, -1.3, 1.3);
            count++;
        }

        Assert.True(count >= 4, $"{count} lines checked");
    }

    [Fact]
    public void AFanOfLinesInANarrowStripIsNotABuilding()
    {
        // A waterfall or a pole: a few lines close together say nothing about the keystone of the picture, so nothing is proposed.
        var gray = Photo(-0.35, 0, 0);
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                if (Math.Abs(x - (W / 2)) > 45)
                {
                    gray[(y * W) + x] = 120;
                }
            }
        }

        var e = PerspectiveDetector.Analyze(gray, W, H);
        Assert.False(e.Applicable);
        Assert.Equal(0, e.Vertical);
    }

    [Fact]
    public void AClearHorizonLevelsThePictureWhenThereAreNoVerticals()
    {
        // A sea horizon 3 degrees off level: a dark lower half and a light upper half.
        var gray = new float[W * H];
        var tilt = Math.Tan(3 * Math.PI / 180);
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var edge = (H * 0.45) + ((x - (W / 2.0)) * tilt);
                gray[(y * W) + x] = y > edge ? 70 : 190;
            }
        }

        var e = PerspectiveDetector.Analyze(gray, W, H);
        Assert.True(e.Applicable, e.Reason);
        Assert.True(e.HorizonFound);
        Assert.Equal(0, e.Vertical);
        // The horizon runs down to the right, so the straighten value is negative (anticlockwise).
        Assert.InRange(e.Straighten, -3.5, -2.5);
    }
}
