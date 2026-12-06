using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class SpotRetouchTests
{
    /// <summary>A smooth, slightly coloured gradient with deterministic grain: the "clean" photo.</summary>
    private static RgbImage Clean(int w, int h)
    {
        var data = new byte[w * h * 3];
        var rng = new Random(7);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 3;
                var n = (rng.NextDouble() - 0.5) * 14;
                data[i] = (byte)Math.Clamp(60 + (x * 120.0 / w) + n, 0, 255);
                data[i + 1] = (byte)Math.Clamp(90 + (y * 90.0 / h) + n, 0, 255);
                data[i + 2] = (byte)Math.Clamp(120 + n, 0, 255);
            }
        }

        return new RgbImage(w, h, data);
    }

    private static RgbImage WithDot(RgbImage clean, int cx, int cy, int radius, byte value)
    {
        var data = (byte[])clean.Data.Clone();
        for (var y = cy - radius; y <= cy + radius; y++)
        {
            for (var x = cx - radius; x <= cx + radius; x++)
            {
                if (((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) > radius * radius)
                {
                    continue;
                }

                var i = ((y * clean.Width) + x) * 3;
                data[i] = value;
                data[i + 1] = value;
                data[i + 2] = value;
            }
        }

        return new RgbImage(clean.Width, clean.Height, data);
    }

    private static double MeanError(RgbImage a, RgbImage b, int cx, int cy, int radius)
    {
        double sum = 0;
        var n = 0;
        for (var y = cy - radius; y <= cy + radius; y++)
        {
            for (var x = cx - radius; x <= cx + radius; x++)
            {
                var i = ((y * a.Width) + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    sum += Math.Abs(a.Data[i + c] - b.Data[i + c]);
                    n++;
                }
            }
        }

        return sum / n;
    }

    private static SpotOp Spot(string kind, double x, double y, double radius, CurvePoint? source = null, double opacity = 1, double feather = 0.4)
    {
        return new SpotOp { Id = "s", Kind = kind, Points = [new CurvePoint(x, y)], Radius = radius, Source = source, Opacity = opacity, Feather = feather };
    }

    [Fact]
    public void HealRemovesADustSpotAndKeepsTheGrain()
    {
        var clean = Clean(400, 300);
        var dirty = WithDot(clean, 200, 150, 5, 10);
        var healed = SpotEngine.Apply(dirty, [Spot("heal", 200 / 400.0, 150 / 300.0, 9 / 400.0)]);
        var before = MeanError(dirty, clean, 200, 150, 6);
        var after = MeanError(healed, clean, 200, 150, 6);
        Assert.True(before > 40, $"the speck should be obvious ({before})");
        Assert.True(after < 12, $"the heal should leave only the grain ({after})");

        // The texture is kept: the healed area is not a smooth blob (std of the horizontal differences stays near the grain's).
        double sum = 0;
        var n = 0;
        for (var x = 196; x < 204; x++)
        {
            var i = ((150 * 400) + x) * 3;
            var d = healed.Data[i + 1] - healed.Data[i + 4];
            sum += d * d;
            n++;
        }

        Assert.True(Math.Sqrt(sum / n) > 2.5, "pores and grain are kept");
    }

    [Fact]
    public void HealWithoutSourceNeverTouchesPixelsFarFromTheBrush()
    {
        var clean = Clean(300, 200);
        var dirty = WithDot(clean, 150, 100, 4, 250);
        var healed = SpotEngine.Apply(dirty, [Spot("heal", 0.5, 0.5, 7 / 300.0)]);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 300; x++)
            {
                if (Math.Abs(x - 150) <= 9 && Math.Abs(y - 100) <= 9)
                {
                    continue;
                }

                var i = ((y * 300) + x) * 3;
                Assert.Equal(dirty.Data[i], healed.Data[i]);
                Assert.Equal(dirty.Data[i + 1], healed.Data[i + 1]);
                Assert.Equal(dirty.Data[i + 2], healed.Data[i + 2]);
            }
        }
    }

    [Fact]
    public void HealFromAChosenSourceUsesThatPlace()
    {
        var clean = Clean(400, 300);
        var dirty = WithDot(clean, 100, 100, 5, 0);
        var healed = SpotEngine.Apply(dirty, [Spot("heal", 0.25, 100 / 300.0, 8 / 400.0, new CurvePoint(0.45, 100 / 300.0))]);
        Assert.True(MeanError(healed, clean, 100, 100, 6) < 14);
    }

    [Fact]
    public void CloneCopiesFromTheSourceAtFullOpacity()
    {
        var img = Clean(200, 200);
        var marked = WithDot(img, 150, 50, 6, 255);
        var cloned = SpotEngine.Apply(marked, [Spot("clone", 50 / 200.0, 150 / 200.0, 8 / 200.0, new CurvePoint(0.75, 0.25), 1, 0)]);
        var di = ((150 * 200) + 50) * 3;
        var si = ((50 * 200) + 150) * 3;
        Assert.Equal(marked.Data[si], cloned.Data[di]);
        Assert.Equal(255, cloned.Data[di]);
    }

    [Fact]
    public void CloneOpacityMixesWithTheOriginal()
    {
        var img = Clean(200, 200);
        var marked = WithDot(img, 150, 50, 6, 255);
        var half = SpotEngine.Apply(marked, [Spot("clone", 50 / 200.0, 150 / 200.0, 8 / 200.0, new CurvePoint(0.75, 0.25), 0.5, 0)]);
        var di = ((150 * 200) + 50) * 3;
        var expected = (marked.Data[di] + 255) / 2.0;
        Assert.InRange(half.Data[di], expected - 2, expected + 2);
    }

    [Fact]
    public void CloneFeatherFadesTheEdge()
    {
        var img = Clean(200, 200);
        var marked = WithDot(img, 150, 50, 6, 255);
        var cloned = SpotEngine.Apply(marked, [Spot("clone", 50 / 200.0, 150 / 200.0, 12 / 200.0, new CurvePoint(0.75, 0.25), 1, 1)]);
        var centre = cloned.Data[((150 * 200) + 50) * 3];
        var edge = cloned.Data[((150 * 200) + 60) * 3];
        var original = marked.Data[((150 * 200) + 60) * 3];
        Assert.True(Math.Abs(edge - original) < Math.Abs(centre - marked.Data[((150 * 200) + 50) * 3]), "the rim is closer to the original than the centre");
    }

    [Fact]
    public void CloneWithoutASourceDoesNothingAndIsNotActive()
    {
        var img = Clean(100, 100);
        var op = Spot("clone", 0.5, 0.5, 0.05);
        Assert.Equal(img.Data, SpotEngine.Apply(img, [op]).Data);
        Assert.False(RetouchPolicy.IsUsable(op));
    }

    [Fact]
    public void BigHealGoesToTheInpainter()
    {
        var img = Clean(512, 512);
        var inpainter = new CountingInpainter();
        var big = new SpotOp { Id = "b", Kind = "heal", Points = [new CurvePoint(0.3, 0.5), new CurvePoint(0.7, 0.5)], Radius = 0.03, Feather = 0.2 };
        SpotEngine.Apply(img, [big], inpainter);
        Assert.True(inpainter.Calls > 0);

        inpainter.Calls = 0;
        var small = Spot("heal", 0.5, 0.5, 0.01);
        SpotEngine.Apply(img, [small], inpainter);
        Assert.Equal(0, inpainter.Calls);
    }

    [Fact]
    public void LongStrokesAreHealedPieceByPiece()
    {
        var pieces = SpotEngine.Pieces([(0, 0), (50, 0), (100, 0), (150, 0), (200, 0), (250, 0)], 5);
        Assert.True(pieces.Count >= 4);
        Assert.Equal((0.0, 0.0), pieces[0][0]);
        Assert.Equal((250.0, 0.0), pieces[^1][^1]);
        for (var i = 1; i < pieces.Count; i++)
        {
            Assert.Equal(pieces[i - 1][^1], pieces[i][0]);
        }
    }

    [Fact]
    public void HealsAWireAcrossTheFrame()
    {
        var clean = Clean(500, 300);
        var data = (byte[])clean.Data.Clone();
        for (var x = 20; x < 480; x++)
        {
            for (var t = -1; t <= 1; t++)
            {
                var y = 150 + (x / 12) + t;
                var i = ((y * 500) + x) * 3;
                data[i] = 20;
                data[i + 1] = 20;
                data[i + 2] = 20;
            }
        }

        var wire = new RgbImage(500, 300, data);
        var op = new SpotOp { Id = "w", Kind = "heal", Radius = 4 / 500.0, Feather = 0.3, Points = Enumerable.Range(0, 24).Select(k => new CurvePoint((20 + (k * 20)) / 500.0, (150 + ((20 + (k * 20)) / 12)) / 300.0)).ToList() };
        var healed = SpotEngine.Apply(wire, [op]);
        Assert.True(MeanError(healed, clean, 250, 150 + 250 / 12, 3) < 14);
        Assert.True(MeanError(healed, clean, 400, 150 + 400 / 12, 3) < 14);
    }

    [Fact]
    public void MembraneOfAConstantRimIsConstant()
    {
        const int n = 24;
        var hole = new byte[n * n];
        for (var y = 8; y < 16; y++)
        {
            for (var x = 8; x < 16; x++)
            {
                hole[(y * n) + x] = 1;
            }
        }

        var rim = new float[n * n * 3];
        for (var i = 0; i < rim.Length; i += 3)
        {
            rim[i] = 12;
            rim[i + 1] = -5;
            rim[i + 2] = 3;
        }

        var c = Membrane.Solve(hole, rim, n, n);
        var centre = ((12 * n) + 12) * 3;
        Assert.Equal(12.0, c[centre], 1.0);
        Assert.Equal(-5.0, c[centre + 1], 1.0);
        Assert.Equal(0, c[0]);
    }

    [Fact]
    public async Task SpotsAreCachedAndKeyedBySettings()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "retouch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var photo = Path.Combine(dir, "p.png");
            var dirty = WithDot(Clean(200, 150), 100, 75, 4, 5);
            Muninn.Analysis.Enhance.FaceRestorer.SavePng(dirty, photo);
            var asset = new NormalizedAsset(photo, 200, 150);
            var retoucher = new PhotoRetoucher(new CountingInpainter());
            var ops = new List<SpotOp> { Spot("heal", 0.5, 0.5, 8 / 200.0) };
            var first = await retoucher.SpotsAsync(asset, ops, dir, CancellationToken.None);
            Assert.NotEqual(photo, first.Path);
            var stamp = File.GetLastWriteTimeUtc(first.Path);
            var second = await retoucher.SpotsAsync(asset, ops, dir, CancellationToken.None);
            Assert.Equal(first.Path, second.Path);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(second.Path));
            var other = await retoucher.SpotsAsync(asset, [Spot("heal", 0.5, 0.5, 6 / 200.0)], dir, CancellationToken.None);
            Assert.NotEqual(first.Path, other.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task AnotherStrokeStartsFromTheCachedEarlierOnes()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "retouch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var photo = Path.Combine(dir, "p.png");
            var dirty = WithDot(WithDot(Clean(200, 150), 60, 60, 4, 5), 140, 90, 4, 250);
            Muninn.Analysis.Enhance.FaceRestorer.SavePng(dirty, photo);
            var asset = new NormalizedAsset(photo, 200, 150);
            var retoucher = new PhotoRetoucher(new CountingInpainter());
            var one = Spot("heal", 0.3, 0.4, 8 / 200.0);
            var two = Spot("heal", 0.7, 0.6, 8 / 200.0);
            var firstOnly = await retoucher.SpotsAsync(asset, [one], dir, CancellationToken.None);

            // A fingerprint planted in the cached result of the first stroke shows up in the two-stroke result only when that one is the start.
            var planted = Muninn.Analysis.Imaging.ImageLoader.Load(firstOnly.Path, 16384);
            var data = (byte[])planted.Data.Clone();
            data[0] = 3;
            data[1] = 4;
            data[2] = 5;
            Muninn.Analysis.Enhance.FaceRestorer.SavePng(new RgbImage(planted.Width, planted.Height, data), firstOnly.Path);
            var both = await retoucher.SpotsAsync(asset, [one, two], dir, CancellationToken.None);
            var result = Muninn.Analysis.Imaging.ImageLoader.Load(both.Path, 16384);
            Assert.Equal(new byte[] { 3, 4, 5 }, result.Data.Take(3).ToArray());

            // and the second stroke did heal its dot
            var from = ((90 * 200) + 140) * 3;
            Assert.True(Math.Abs(result.Data[from] - 250) > 60, "the second stroke was applied");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class CountingInpainter : IInpainter
    {
        public int Calls;

        public int InputSize => 64;

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct)
        {
            Calls++;
            return image;
        }
    }
}
