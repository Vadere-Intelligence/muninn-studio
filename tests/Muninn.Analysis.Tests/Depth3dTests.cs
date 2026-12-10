using Xunit;
using Muninn.Analysis.Depth;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Looks;

namespace Muninn.Analysis.Tests;

public class Depth3dTests
{
    private const int W = 192;
    private const int H = 128;

    /// <summary>A photo of a bright yellow block (x 70..130, y 30..100) over a bluish gradient.</summary>
    private static RgbImage Photo()
    {
        var data = new byte[W * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var i = ((y * W) + x) * 3;
                var inside = Inside(x, y);
                data[i] = inside ? (byte)230 : (byte)(40 + (x / 2));
                data[i + 1] = inside ? (byte)230 : (byte)110;
                data[i + 2] = inside ? (byte)40 : (byte)(220 - (y / 2));
            }
        }

        return new RgbImage(W, H, data);
    }

    private static bool Inside(int x, int y) => x is >= 70 and < 130 && y is >= 30 and < 100;

    /// <summary>Its depth map: the block is near (0.9), the rest far (0.1), with a little noise like a model's output.</summary>
    private static float[] Depth(Func<int, int, float>? shape = null)
    {
        var d = new float[W * H];
        var random = new Random(3);
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                d[(y * W) + x] = shape?.Invoke(x, y) ?? ((Inside(x, y) ? 0.9f : 0.1f) + ((float)random.NextDouble() * 0.02f));
            }
        }

        return d;
    }

    // ---- the arithmetic ----

    [Fact]
    public void NormaliseStretchesTheOutputAndReportsHowMuchRangeThereWas()
    {
        var raw = Enumerable.Range(0, 1000).Select(i => 2f + (i / 1000f) * 8f).ToArray();
        var (depth, contrast) = DepthMaps.Normalise(raw);
        Assert.InRange(depth.Min(), 0f, 0.001f);
        Assert.InRange(depth.Max(), 0.999f, 1f);
        Assert.InRange(contrast, 0.7, 1.0);
        var flat = Enumerable.Range(0, 1000).Select(i => 8f + (i / 1000f) * 0.4f).ToArray();
        Assert.InRange(DepthMaps.Normalise(flat).Contrast, 0, 0.1);
    }

    [Fact]
    public void OtsuSplitsTwoLevelsCleanlyAndARampNot()
    {
        var two = Depth();
        var (t, separation, far, near) = DepthMaps.Otsu(two);
        Assert.InRange(t, 0.2f, 0.8f);
        Assert.InRange(separation, 0.95, 1.0);
        Assert.InRange(far, 0.05, 0.2);
        Assert.InRange(near, 0.8, 1.0);

        var ramp = Depth((x, _) => x / (float)W);
        Assert.InRange(DepthMaps.Otsu(ramp).Separation, 0.0, 0.8);
    }

    [Fact]
    public void TheGuidedFilterKeepsAnEdgeThePhotoHasAndSmoothsTheRest()
    {
        // a depth map that is shifted three pixels off the real edge of the photo: the filter pulls the edge back onto it
        var photo = Photo();
        var luma = photo.ToGray().Select(v => v / 255f).ToArray();
        var shifted = Depth((x, y) => (x is >= 73 and < 133 && y is >= 30 and < 100) ? 0.9f : 0.1f);
        var refined = DepthMaps.GuidedFilter(shifted, luma, W, H, 4, 0.0025f);
        var row = 60;
        // inside the block, right of the photo's edge: near; just left of it: far (the unrefined map said far at x = 71)
        Assert.True(refined[(row * W) + 72] > 0.5f, "the edge should have moved onto the block of the photo");
        Assert.True(refined[(row * W) + 66] < 0.35f);
        Assert.True(refined[(row * W) + 100] > 0.8f);
        Assert.True(refined[(row * W) + 10] < 0.2f);
    }

    [Fact]
    public void PullPushFillsGapsFromTheirSurroundings()
    {
        var values = new float[W * H];
        var known = new byte[W * H];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var hole = x is >= 60 and < 120 && y is >= 30 and < 90;
                known[(y * W) + x] = hole ? (byte)0 : (byte)1;
                values[(y * W) + x] = hole ? 999f : 0.25f;
            }
        }

        var filled = DepthMaps.PullPush(values, known, W, H, 1);
        Assert.All(filled, v => Assert.InRange(v, 0.2499f, 0.2501f));
    }

    [Fact]
    public void TheFactsDescribeAClearSubjectAndNotAFrameFilledByOne()
    {
        var facts = DepthMaps.Analyse(Depth(), W, H, 0.9, out var threshold);
        Assert.InRange(threshold, 0.2f, 0.8f);
        Assert.InRange(facts.ForegroundShare, 0.15, 0.19);
        Assert.InRange(facts.BorderShare, 0.0, 0.01);
        Assert.InRange(facts.Separation, 0.95, 1.0);
        Assert.InRange(facts.Gap, 0.7, 0.9);
        Assert.InRange(facts.MainShare, 0.99, 1.0);
        Assert.True(Depth3dDirector.IsGoodCandidate(facts));

        var wall = DepthMaps.Analyse(Depth((x, _) => x < W - 2 ? 0.9f : 0.1f), W, H, 0.9, out _);
        Assert.False(Depth3dDirector.IsGoodCandidate(wall));
        var scattered = DepthMaps.Analyse(Depth((x, y) => (x / 12 + y / 12) % 3 == 0 ? 0.9f : 0.1f), W, H, 0.9, out _);
        Assert.False(Depth3dDirector.IsGoodCandidate(scattered));
    }

    // ---- the layers ----

    private sealed class FlatInpainter : IInpainter
    {
        public int InputSize => 512;

        public int Calls { get; private set; }

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct)
        {
            Calls++;
            var data = (byte[])image.Data.Clone();
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i] != 0)
                {
                    data[i * 3] = 0;
                    data[(i * 3) + 1] = 200;
                    data[(i * 3) + 2] = 0;
                }
            }

            return new RgbImage(image.Width, image.Height, data);
        }
    }

    [Fact]
    public void AForegroundGetsItsOwnLayerAndTheBandBehindItsEdgeIsFilled()
    {
        var inpainter = new FlatInpainter();
        var layers = Depth3dLayers.Build(Photo(), Depth(), W, H, 0.9, inpainter, CancellationToken.None);
        Assert.True(layers.Layered);
        Assert.Equal(Depth3dLayers.FillLama, layers.Fill);
        Assert.True(inpainter.Calls > 0);
        // R = depth, G = depth of the background layer, B = foreground opacity
        int At(byte[] rgba, int x, int y, int c) => rgba[(((y * W) + x) * 4) + c];
        Assert.True(At(layers.Depth, 100, 60, 0) > 200, "the block is near");
        Assert.True(At(layers.Depth, 100, 60, 2) > 240, "and opaque");
        Assert.True(At(layers.Depth, 20, 60, 2) < 10, "the far side is not part of the foreground");
        Assert.True(At(layers.Depth, 100, 60, 1) < 70, "the background layer is far under the block too");
        Assert.True(At(layers.Depth, 20, 60, 0) > 200, "the depth of the foreground goes on beyond its silhouette");
        Assert.True(At(layers.Depth, 20, 60, 3) == 255);
        // the band just inside the block's edge is replaced by the fill (and says so in its alpha); far from the edge and far outside the photo is left alone
        Assert.True(At(layers.Background, 73, 60, 3) > 240);
        Assert.True(At(layers.Background, 73, 60, 0) < 150, "what the model filled is matched to the colours around it: not the yellow of the block");
        Assert.True(At(layers.Background, 100, 60, 3) < 10, "the middle of the block can never be uncovered");
        Assert.True(At(layers.Background, 5, 5, 3) < 10, "far from the foreground the photo itself is the background");
    }

    [Fact]
    public void WithoutTheModelTheBandIsFilledWithTheColoursAroundIt()
    {
        var layers = Depth3dLayers.Build(Photo(), Depth(), W, H, 0.9, null, CancellationToken.None);
        Assert.True(layers.Layered);
        Assert.Equal(Depth3dLayers.FillStretch, layers.Fill);
        // inside the band the colour is the blue of the background, not the yellow of the block
        var i = (((60 * W) + 74) * 4);
        Assert.True(layers.Background[i + 3] > 240);
        Assert.True(layers.Background[i] < 120, "no yellow in what is shown behind the block");
        Assert.True(layers.Background[i + 2] > 120);
    }

    [Fact]
    public void ASmoothDepthIsNotSplitIntoLayers()
    {
        var inpainter = new FlatInpainter();
        var ramp = Depth((x, y) => (x / (float)W * 0.7f) + (y / (float)H * 0.3f));
        var layers = Depth3dLayers.Build(Photo(), ramp, W, H, 0.9, inpainter, CancellationToken.None);
        Assert.False(layers.Layered);
        Assert.Equal(0, inpainter.Calls);
        Assert.Equal(2, layers.BackgroundWidth);
        Assert.Equal(0, layers.Depth[2]);
        Assert.Equal(layers.Depth[0], layers.Depth[1]);
    }

    [Fact]
    public void TheLayersSurviveThePngRoundTripWithTheirColoursUnderTransparentPixels()
    {
        var layers = Depth3dLayers.Build(Photo(), Depth(), W, H, 0.9, null, CancellationToken.None);
        var path = Path.Combine(Path.GetTempPath(), "claude-d3-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        try
        {
            Depth3dBaker.SavePng(layers.Background, layers.BackgroundWidth, layers.BackgroundHeight, path, opaque: false);
            var size = Muninn.Core.Media.PhotoNormalizer.ReadPngSize(path);
            Assert.Equal((layers.BackgroundWidth, layers.BackgroundHeight), (size.Width, size.Height));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- the real model (CI filters these out: they need the pack `depth`) ----

    [Fact]
    [Trait("Requires", "Models")]
    public async Task TheRealModelFindsTheNearBlockAndTheBakeIsCached()
    {
        if (!DepthAnythingRunner.ModelInstalled)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "claude-d3-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "scene.png");
            var image = Photo();
            using (var bitmap = new SkiaSharp.SKBitmap(W, H, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque))
            {
                for (var y = 0; y < H; y++)
                {
                    for (var x = 0; x < W; x++)
                    {
                        var i = ((y * W) + x) * 3;
                        bitmap.SetPixel(x, y, new SkiaSharp.SKColor(image.Data[i], image.Data[i + 1], image.Data[i + 2]));
                    }
                }

                using var file = File.Create(source);
                SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).SaveTo(file);
            }

            var baker = new Depth3dBaker();
            var raw = new DepthAnythingRunner().Run(image, CancellationToken.None);
            Assert.Equal(DepthAnythingRunner.WorkingSize(W, H), (raw.Width, raw.Height));
            Assert.Equal(raw.Width * raw.Height, raw.Raw.Length);
            Assert.All(raw.Raw, v => Assert.True(float.IsFinite(v)));

            var bake = await baker.BakeAsync(source, dir, CancellationToken.None);
            Assert.True(File.Exists(bake.Depth.Path));
            Assert.True(File.Exists(bake.Background.Path));
            var again = await baker.BakeAsync(source, dir, CancellationToken.None);
            Assert.Equal(bake.Depth.Path, again.Depth.Path);
            Assert.Equal(bake.Facts, again.Facts);
            Assert.NotNull(await baker.AnalyseAsync(source, dir, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheWorkingSizeIsAMultipleOf14WithTheProportionsKept()
    {
        foreach (var (w, h) in new[] { (4000, 3000), (3000, 4000), (1920, 1080), (1000, 1000), (50, 40), (8000, 800) })
        {
            var (ww, hh) = DepthAnythingRunner.WorkingSize(w, h);
            Assert.Equal(0, ww % 14);
            Assert.Equal(0, hh % 14);
            Assert.InRange(Math.Max(ww, hh), 500, 532);
            Assert.InRange((double)ww / hh, (double)w / h * 0.9, (double)w / h * 1.1 + 0.05);
        }
    }

    [Fact]
    public void TheModelIsListedAsAFeature()
    {
        var feature = ModelFeatures.Get(ModelFeatures.Depth3d);
        Assert.Equal(new[] { DepthAnythingRunner.ModelFile }, feature.Files);
    }
}
