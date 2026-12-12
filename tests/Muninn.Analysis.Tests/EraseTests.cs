using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class EraseTests
{
    /// <summary>An inpainter that paints the hole bright green: any pixel changed outside the mask shows up.</summary>
    private sealed class GreenInpainter : IInpainter
    {
        public int InputSize => 128;

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct)
        {
            var data = (byte[])image.Data.Clone();
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i] != 0)
                {
                    data[i * 3] = 0;
                    data[(i * 3) + 1] = 255;
                    data[(i * 3) + 2] = 0;
                }
            }

            return new RgbImage(image.Width, image.Height, data);
        }
    }

    private static RgbImage Gradient(int w, int h)
    {
        var data = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 3;
                data[i] = (byte)(x * 255 / w);
                data[i + 1] = (byte)(y * 255 / h);
                data[i + 2] = 90;
            }
        }

        return new RgbImage(w, h, data);
    }

    private static byte[] Square(int w, int h, int x0, int y0, int x1, int y1)
    {
        var m = new byte[w * h];
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                m[(y * w) + x] = 1;
            }
        }

        return m;
    }

    [Fact]
    public void MaskRoundTripsThroughRunLengths()
    {
        var mask = Square(40, 30, 5, 5, 20, 12);
        var back = MaskOps.Decode(MaskOps.Encode(mask), 40, 30);
        Assert.Equal(mask, back);
    }

    [Fact]
    public void DilationGrowsTheMaskAndNeverShrinksIt()
    {
        var mask = Square(60, 60, 25, 25, 34, 34);
        var grown = MaskOps.Dilate(mask, 60, 60, 4);
        Assert.True(MaskOps.Count(grown) > MaskOps.Count(mask));
        for (var i = 0; i < mask.Length; i++)
        {
            Assert.True(mask[i] == 0 || grown[i] != 0);
        }

        Assert.NotEqual(0, grown[(30 * 60) + 22]);
        Assert.Equal(0, grown[(30 * 60) + 10]);
    }

    [Fact]
    public void FeatherIsOneInsideAndFadesToZeroAtTheEdge()
    {
        var mask = Square(80, 80, 20, 20, 59, 59);
        var alpha = MaskOps.FeatherAlpha(mask, 80, 80, 6);
        Assert.Equal(1f, alpha[(40 * 80) + 40], 3);
        Assert.Equal(0f, alpha[(5 * 80) + 5], 3);
        Assert.InRange(alpha[(40 * 80) + 20], 0f, 0.9f);
        Assert.All(alpha, a => Assert.InRange(a, 0f, 1f));
    }

    [Fact]
    public void CropWindowIsSquareInsideThePhotoAndCoversTheHole()
    {
        var w = CropWindow.Around(900, 500, 1100, 900, 2000, 1500, 2.5, 512);
        Assert.InRange(w.X, 0, 2000 - w.Side);
        Assert.InRange(w.Y, 0, 1500 - w.Side);
        Assert.True(w.Contains(900, 500) && w.Contains(1100, 900));
        Assert.True(w.Side >= 1000 - 5);

        var corner = CropWindow.Around(0, 0, 30, 30, 2000, 1500, 2.5, 512);
        Assert.Equal(new CropWindow(0, 0, 512), corner);

        var tiny = CropWindow.Around(10, 10, 20, 20, 300, 200, 3, 512);
        Assert.Equal(200, tiny.Side);
    }

    [Fact]
    public void AHoleLongerThanThePhotosShortSideIsFilledWhole()
    {
        // a person close to the camera in a vertical photo: 1000 x 2400 of a 2160 x 3840 picture
        var (w, h) = (2160, 3840);
        var data = new byte[w * h * 3];
        Array.Fill(data, (byte)128);
        var image = new RgbImage(w, h, data);
        var mask = Square(w, h, 580, 720, 1579, 3119);
        var result = EraseEngine.Fill(image, mask, new GreenInpainter(), new EraseSettings { MatchColour = false, MatchGrain = false, TransferTexture = false });
        var untouched = 0;
        for (var p = 0; p < mask.Length; p++)
        {
            if (mask[p] != 0 && result.Data[(p * 3) + 1] == 128)
            {
                untouched++;
            }
        }

        Assert.Equal(0, untouched);
    }

    [Fact]
    public void TilesCoverTheBoxAndFitInAWindow()
    {
        var tiles = EraseEngine.Tiles((10, 100, 2009, 5099), 3000, 1500);
        Assert.True(tiles.Count > 1);
        Assert.All(tiles, t => Assert.True(t.X1 - t.X0 + 1 <= 1500 && t.Y1 - t.Y0 + 1 <= 1500));
        Assert.Equal(2000L * 5000, tiles.Sum(t => (long)(t.X1 - t.X0 + 1) * (t.Y1 - t.Y0 + 1)));
        Assert.Single(EraseEngine.Tiles((0, 0, 99, 99), 3000, 1500));
    }

    [Fact]
    public void PasteBackTouchesOnlyTheMaskedPixels()
    {
        var image = Gradient(400, 300);
        var mask = Square(400, 300, 150, 100, 220, 180);
        var result = EraseEngine.Fill(image, mask, new GreenInpainter(), new EraseSettings { MatchColour = false, MatchGrain = false });
        var changed = 0;
        for (var p = 0; p < mask.Length; p++)
        {
            var same = result.Data[p * 3] == image.Data[p * 3] && result.Data[(p * 3) + 1] == image.Data[(p * 3) + 1] && result.Data[(p * 3) + 2] == image.Data[(p * 3) + 2];
            if (mask[p] == 0)
            {
                Assert.True(same, $"pixel {p} outside the mask changed");
            }
            else if (!same)
            {
                changed++;
            }
        }

        Assert.True(changed > MaskOps.Count(mask) / 2, "the hole should have been filled");
    }

    [Fact]
    public void RemovalsFromAProjectAreBounded()
    {
        var ok = new EraseOp { Id = "a", MaskWidth = 10, MaskHeight = 10, Mask = "5,3,92" };
        Assert.True(ErasePolicy.IsUsable(ok));
        Assert.False(ErasePolicy.IsUsable(ok with { MaskHeight = 0 }));
        Assert.False(ErasePolicy.IsUsable(ok with { MaskWidth = 46000, MaskHeight = 46000 }));
        Assert.Equal(ErasePolicy.MaxGrow, LamaEraser.GrowFor(ok with { Grow = 1e9 }, new byte[100]));
        Assert.Equal(ErasePolicy.DefaultGrow, LamaEraser.GrowFor(ok with { Grow = double.NaN }, new byte[100]));

        // a run of two thousand million pixels does not overflow
        var grid = MaskOps.Decode("5,2147483647,3", 10, 10);
        Assert.Equal(95, MaskOps.Count(grid));
    }

    [Fact]
    public void CacheKeyChangesWithMaskGrowAndOrder()
    {
        var a = new EraseOp { Id = "a", MaskWidth = 10, MaskHeight = 10, Mask = "5,3,92" };
        var b = new EraseOp { Id = "b", MaskWidth = 10, MaskHeight = 10, Mask = "8,3,89", Grow = 9 };
        Assert.Equal("", ErasePolicy.Key(Array.Empty<EraseOp>()));
        Assert.Equal(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { a with { Id = "other", Points = new List<ErasePoint> { new(0.1, 0.1) } } }));
        Assert.NotEqual(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { b }));
        Assert.NotEqual(ErasePolicy.Key(new[] { a, b }), ErasePolicy.Key(new[] { b, a }));
        Assert.NotEqual(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { a with { Grow = 12 } }));
        // «automatic» picks its own growth (3 to 6): the slider at 6 is another picture
        Assert.NotEqual(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { a with { Grow = ErasePolicy.DefaultGrow } }));
    }

    [Fact]
    [Trait("Requires", "Models")]
    public void LamaFillsAHoleWithoutTouchingTheRest()
    {
        if (!LamaInpainter.ModelInstalled)
        {
            return;
        }

        var image = Gradient(640, 480);
        var mask = Square(640, 480, 280, 200, 360, 280);
        var result = EraseEngine.Fill(image, mask, new LamaInpainter(), new EraseSettings());
        for (var p = 0; p < mask.Length; p++)
        {
            if (mask[p] == 0)
            {
                Assert.Equal(image.Data[p * 3], result.Data[p * 3]);
            }
        }

        // The hole of a smooth gradient is filled with something close to the gradient, not left empty or garish.
        var c = ((240 * 640) + 320) * 3;
        Assert.InRange(Math.Abs(result.Data[c] - image.Data[c]), 0, 60);
    }
}
