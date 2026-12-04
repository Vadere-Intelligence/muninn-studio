using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class EraseQualityTests
{
    /// <summary>Vertical stripes (period 4 px) over a gentle gradient: texture that a soft fill cannot invent.</summary>
    private static float[] Stripes(int side)
    {
        var data = new float[side * side * 3];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var v = 120f + (y * 0.1f) + ((x % 4) < 2 ? 30f : -30f);
                var i = ((y * side) + x) * 3;
                data[i] = v;
                data[i + 1] = v * 0.9f;
                data[i + 2] = v * 0.8f;
            }
        }

        return data;
    }

    private static byte[] Block(int side, int x0, int y0, int x1, int y1)
    {
        var hole = new byte[side * side];
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                hole[(y * side) + x] = 1;
            }
        }

        return hole;
    }

    private static double Roughness(float[] data, byte[] mask, int side)
    {
        double sum = 0;
        var count = 0;
        for (var y = 0; y < side; y++)
        {
            for (var x = 1; x < side; x++)
            {
                var i = (y * side) + x;
                if (mask[i] != 0 && mask[i - 1] != 0)
                {
                    sum += Math.Abs(data[i * 3] - data[(i - 1) * 3]);
                    count++;
                }
            }
        }

        return count == 0 ? 0 : sum / count;
    }

    [Fact]
    public void TextureTransferGivesASmoothFillTheTextureAroundItAndLeavesTheRestAlone()
    {
        const int side = 160;
        var original = Stripes(side);
        var hole = Block(side, 60, 50, 100, 110);

        // A soft fill: the stripes blurred away, as an inpainting network at low resolution paints them.
        var fill = EraseEngine.Blur(original, side, side, 3, 4f);
        var before = (float[])fill.Clone();
        Assert.True(TextureTransfer.Apply(original, fill, hole, side, side, 1));
        Assert.True(Roughness(fill, hole, side) > Roughness(before, hole, side) * 3, "the fill should have gained texture");
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0)
            {
                Assert.Equal(before[i * 3], fill[i * 3]);
            }
        }
    }

    [Fact]
    public void TextureTransferIsDeterministic()
    {
        const int side = 128;
        var original = Stripes(side);
        var hole = Block(side, 40, 40, 80, 90);
        var a = EraseEngine.Blur(original, side, side, 3, 4f);
        var b = (float[])a.Clone();
        TextureTransfer.Apply(original, a, hole, side, side, 7);
        TextureTransfer.Apply(original, b, hole, side, side, 7);
        Assert.Equal(a, b);
    }

    [Fact]
    public void TextureTransferGivesUpWithoutSourcesAndKeepsAnAlreadyDetailedFill()
    {
        const int side = 64;
        var original = Stripes(side);
        var all = Enumerable.Repeat((byte)1, side * side).ToArray();
        var fill = (float[])original.Clone();
        Assert.False(TextureTransfer.Apply(original, fill, all, side, side, 1));
        Assert.Equal(original, fill);

        var hole = Block(side, 20, 20, 40, 40);

        // A fill that is already as detailed as the surroundings (the real picture) is left as it is.
        var detailed = (float[])original.Clone();
        TextureTransfer.Apply(original, detailed, hole, side, side, 1);
        var drift = 0.0;
        for (var i = 0; i < hole.Length; i++)
        {
            if (hole[i] != 0)
            {
                drift += Math.Abs(detailed[i * 3] - original[i * 3]);
            }
        }

        Assert.True(drift / MaskOps.Count(hole) < 6, $"a detailed fill drifted by {drift / MaskOps.Count(hole):F1}");
    }

    [Fact]
    public void SourceCellsStayClearOfTheHoleAndTheBorder()
    {
        const int g = 40;
        var hole = new byte[g * g];
        hole[(20 * g) + 20] = 1;
        var valid = TextureTransfer.ValidSources(hole, g);
        Assert.False(valid[(20 * g) + 20]);
        Assert.False(valid[(20 * g) + 22]);
        Assert.True(valid[(20 * g) + 30]);
        Assert.False(valid[(1 * g) + 1]);
        Assert.False(valid[(20 * g) + 39]);
    }

    [Fact]
    public void DetailBlurGrowsWithTheShrinkingOfTheWindow()
    {
        Assert.Equal(TextureTransfer.DetailSigma(1.0), TextureTransfer.DetailSigma(0.5));
        Assert.True(TextureTransfer.DetailSigma(4.0) > TextureTransfer.DetailSigma(1.0) * 2);
    }

    [Fact]
    public void BigHolesGetAWindowLargerThanTheModelAndSmallOnesTheModelsOwnSize()
    {
        var big = CropWindow.Around(500, 500, 1300, 1100, 4000, 3000, 2.5, 512);
        Assert.True(big.Side > 512 * 3);
        var small = CropWindow.Around(500, 500, 560, 580, 4000, 3000, 2.5, 512);
        Assert.Equal(512, small.Side);
    }

    private sealed class Flat : IInpainter
    {
        public int InputSize => 128;

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct) => image;
    }

    [Fact]
    public void WindowsAreReportedInOrder()
    {
        var image = new RgbImage(400, 300, Enumerable.Repeat((byte)100, 400 * 300 * 3).ToArray());
        var mask = new byte[400 * 300];
        foreach (var (x0, y0) in new[] { (30, 30), (300, 200) })
        {
            for (var y = y0; y < y0 + 30; y++)
            {
                for (var x = x0; x < x0 + 30; x++)
                {
                    mask[(y * 400) + x] = 1;
                }
            }
        }

        var seen = new List<(int, int)>();
        EraseEngine.Fill(image, mask, new Flat(), new EraseSettings { TransferTexture = false }, default, (i, n) => seen.Add((i, n)));
        Assert.Equal(new[] { (0, 2), (1, 2) }, seen);
    }

    [Fact]
    public void HighQualityChangesTheCacheKeyAndEachVariantHasItsOwn()
    {
        var a = new EraseOp { Id = "a", MaskWidth = 10, MaskHeight = 10, Mask = "5,3,92" };
        var high = a with { Quality = "high" };
        Assert.True(ErasePolicy.IsHigh(high));
        Assert.False(ErasePolicy.IsHigh(a));
        Assert.NotEqual(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { high }));
        Assert.NotEqual(ErasePolicy.Key(new[] { high }), ErasePolicy.Key(new[] { high with { Seed = 1 } }));
        Assert.Equal(ErasePolicy.Key(new[] { high }), ErasePolicy.Key(new[] { high with { Seed = 0 } }));
        Assert.Equal(ErasePolicy.Key(new[] { a }), ErasePolicy.Key(new[] { a with { Quality = "standard", Seed = 2 } }));
    }

    [Fact]
    public void DiffusionScheduleMatchesStableDiffusion()
    {
        var alphas = SdInpainter.AlphaCumulativeProducts();
        Assert.Equal(1000, alphas.Length);
        Assert.Equal(0.99915f, alphas[0], 4);
        Assert.Equal(0.0047f, alphas[999], 3);
        for (var i = 1; i < alphas.Length; i++)
        {
            Assert.True(alphas[i] < alphas[i - 1]);
        }

        var steps = SdInpainter.Timesteps(25);
        Assert.Equal(25, steps.Length);
        Assert.Equal(961, steps[0]);
        Assert.Equal(1, steps[^1]);
        Assert.All(steps.Zip(steps.Skip(1)), pair => Assert.Equal(40, pair.First - pair.Second));
    }

    [Fact]
    [Trait("Requires", "Models")]
    public void StableDiffusionFillsAHoleWithoutTouchingTheRestAndReportsProgress()
    {
        if (!SdInpainter.ModelsInstalled)
        {
            return;
        }

        var image = new RgbImage(512, 512, new byte[512 * 512 * 3]);
        for (var i = 0; i < 512 * 512; i++)
        {
            image.Data[i * 3] = (byte)(60 + ((i % 512) / 4));
            image.Data[(i * 3) + 1] = 120;
            image.Data[(i * 3) + 2] = (byte)(200 - ((i / 512) / 4));
        }

        var mask = Block(512, 180, 200, 330, 320);
        var last = 0.0;
        var sd = new SdInpainter(steps: 12);
        var result = EraseEngine.Fill(image, mask, sd.Variant(3, f => last = f), new EraseSettings { TransferTexture = false });
        Assert.Equal(1.0, last, 3);
        for (var p = 0; p < mask.Length; p++)
        {
            if (mask[p] == 0)
            {
                Assert.Equal(image.Data[p * 3], result.Data[p * 3]);
            }
        }
    }
}
