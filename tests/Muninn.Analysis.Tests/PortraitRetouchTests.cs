using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class PortraitRetouchTests
{
    private const int W = 400;
    private const int H = 520;

    /// <summary>A synthetic face: skin with blotches and pore noise, white eyes with a dark iris, red lips, white teeth in the mouth and dark hair above.</summary>
    private static RgbImage Face(int shiftX = 0, bool blotches = true)
    {
        var data = new byte[W * H * 3];
        var rng = new Random(11);
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var i = ((y * W) + x) * 3;
                var noise = (rng.NextDouble() - 0.5) * 10;
                double r = 205 + noise, g = 150 + noise, b = 120 + noise;
                if (blotches)
                {
                    // blotches at the scale of a blemish patch that the smoothing should even out
                    var blotch = Math.Sin(x * 0.3) * Math.Cos(y * 0.33) * 14;
                    r += blotch;
                    g += blotch * 0.8;
                    b += blotch * 0.6;
                }

                if (y < 130)
                {
                    r = g = b = 22 + (noise * 0.5);
                }

                data[i] = (byte)Math.Clamp(r, 0, 255);
                data[i + 1] = (byte)Math.Clamp(g, 0, 255);
                data[i + 2] = (byte)Math.Clamp(b, 0, 255);
            }
        }

        void Paint(int cx, int cy, int rx, int ry, byte r, byte g, byte b)
        {
            for (var y = cy - ry; y <= cy + ry; y++)
            {
                for (var x = cx - rx; x <= cx + rx; x++)
                {
                    if (((double)(x - cx) * (x - cx) / (rx * rx)) + ((double)(y - cy) * (y - cy) / (ry * ry)) <= 1)
                    {
                        var i = ((y * W) + x) * 3;
                        data[i] = r;
                        data[i + 1] = g;
                        data[i + 2] = b;
                    }
                }
            }
        }

        // eyes (white sclera, iris, pupil), mouth (lips, dark mouth, teeth)
        foreach (var ex in new[] { 150 + shiftX, 250 + shiftX })
        {
            Paint(ex, 200, 30, 13, 205, 195, 175);
            Paint(ex, 200, 12, 12, 90, 70, 50);
            Paint(ex, 200, 5, 5, 8, 8, 8);
        }

        Paint(200 + shiftX, 332, 48, 22, 170, 60, 80);
        Paint(200 + shiftX, 332, 38, 11, 60, 20, 25);
        Paint(200 + shiftX, 328, 34, 6, 215, 200, 150);
        return new RgbImage(W, H, data);
    }

    private static DetectedFace Landmarks(int shiftX = 0, float x = 0.2f)
    {
        float Nx(double v) => (float)((v + shiftX) / W);
        float Ny(double v) => (float)(v / H);
        return new DetectedFace
        {
            X = x,
            Y = 0.25f,
            W = 0.6f,
            H = 0.7f,
            Score = 0.99f,
            Landmarks = [Nx(150), Ny(200), Nx(250), Ny(200), Nx(200), Ny(262), Nx(160), Ny(335), Nx(240), Ny(335)],
        };
    }

    private static double Variance(RgbImage image, int x0, int y0, int x1, int y1, int channel = 1)
    {
        double sum = 0, sq = 0;
        var n = 0;
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                double v = image.Data[(((y * W) + x) * 3) + channel];
                sum += v;
                sq += v * v;
                n++;
            }
        }

        return (sq / n) - ((sum / n) * (sum / n));
    }

    [Fact]
    public void GeometryComesFromTheLandmarks()
    {
        var g = FaceGeometry.From(Landmarks(), W, H)!;
        Assert.Equal(100, g.D, 3);
        Assert.Equal(1, g.U.X, 3);
        Assert.Equal(1, g.V.Y, 3);
        Assert.Equal(200, g.Mouth.X, 3);
        Assert.Equal(80, g.MouthWidth, 3);
        var (fx, fy) = g.ToFace(200, 300);
        Assert.Equal(0, fx, 3);
        Assert.Equal(1.0, fy, 3);
    }

    [Fact]
    public void GeometryFollowsTheRollOfTheHead()
    {
        // A face turned 90 degrees: eyes one above the other, the mouth to the side.
        var face = new DetectedFace { Landmarks = [0.5f, 0.3f, 0.5f, 0.5f, 0.6f, 0.4f, 0.8f, 0.32f, 0.8f, 0.48f] };
        var g = FaceGeometry.From(face, 1000, 1000)!;
        Assert.Equal(200, g.D, 3);
        Assert.True(g.V.X > 0.99, "the face's down points to the mouth");
    }

    [Fact]
    public void BadLandmarksGiveNoGeometry()
    {
        Assert.Null(FaceGeometry.From(new DetectedFace { Landmarks = [0.5f, 0.5f] }, W, H));
        // mouth on the line of the eyes
        Assert.Null(FaceGeometry.From(new DetectedFace { Landmarks = [0.3f, 0.5f, 0.7f, 0.5f, 0.5f, 0.52f, 0.4f, 0.52f, 0.6f, 0.52f] }, W, H));
        // eyes on top of each other
        Assert.Null(FaceGeometry.From(new DetectedFace { Landmarks = [0.5f, 0.5f, 0.5001f, 0.5f, 0.5f, 0.6f, 0.45f, 0.65f, 0.55f, 0.65f] }, W, H));
        // an upside-down face is fine: the frame turns round
        Assert.NotNull(FaceGeometry.From(new DetectedFace { Landmarks = [0.7f, 0.5f, 0.3f, 0.5f, 0.5f, 0.4f, 0.6f, 0.3f, 0.4f, 0.3f] }, W, H));
    }

    [Fact]
    public void SkinMaskCoversTheCheeksButNotEyesLipsOrHair()
    {
        var image = Face();
        var g = FaceGeometry.From(Landmarks(), W, H)!;
        var mask = PortraitMasks.Skin(image, g, 0, 0, W, H);
        float At(int x, int y) => mask[(y * W) + x];
        Assert.True(At(130, 270) > 0.85, "left cheek");
        Assert.True(At(270, 270) > 0.85, "right cheek");
        Assert.True(At(200, 240) > 0.85, "nose");
        Assert.True(At(150, 200) < 0.05, "eye");
        Assert.True(At(250, 200) < 0.05, "eye");
        Assert.True(At(150, 172) < 0.15, "brow");
        Assert.True(At(200, 332) < 0.05, "lips");
        Assert.True(At(200, 80) < 0.02, "hair");
        Assert.True(At(10, 400) < 0.02, "outside the face");
    }

    [Fact]
    public void SkinColourKeepsHairOutEvenInsideTheOval()
    {
        var image = Face();
        var g = FaceGeometry.From(Landmarks(), W, H)!;
        // y 110..130 is hair but inside the face oval above the brows
        var mask = PortraitMasks.Skin(image, g, 0, 0, W, H);
        Assert.True(mask[(125 * W) + 200] < 0.05);
        var geometryOnly = PortraitMasks.Skin(image, g, 0, 0, W, H, useColour: false);
        Assert.True(geometryOnly[(125 * W) + 200] > mask[(125 * W) + 200]);
    }

    [Fact]
    public void SmoothingEvensOutBlotchesButKeepsPoresAndTheEyes()
    {
        var image = Face();
        var face = Landmarks();
        var settings = new PortraitRetouch { Enabled = true, Amount = 1, Eyes = 0, Teeth = 0 };
        var result = PortraitEngine.Apply(image, [face], settings)!;

        // Blotch-level tone differences between two far cheek patches shrink...
        double Spread(RgbImage im)
        {
            var means = new List<double>();
            for (var py = 235; py < 305; py += 10)
            {
                for (var px = 90; px < 190; px += 10)
                {
                    means.Add(Enumerable.Range(0, 100).Select(k => (double)im.Data[((((py + (k / 10)) * W) + px + (k % 10)) * 3) + 1]).Average());
                }
            }

            var avg = means.Average();
            return Math.Sqrt(means.Select(m => (m - avg) * (m - avg)).Average());
        }

        var before = Spread(image);
        var after = Spread(result);
        Assert.True(after < before * 0.6, $"tone blotches {before:F2} -> {after:F2}");

        // ...but the fine texture stays: the variance left is at least most of the pore noise's own (uniform noise of 10 levels: 8.3).
        var vBefore = Variance(image, 100, 255, 120, 275);
        var vAfter = Variance(result, 100, 255, 120, 275);
        Assert.True(vAfter > 6 && vAfter < vBefore, $"pores kept: {vBefore:F1} -> {vAfter:F1}");

        // Eyes, lips and hair are untouched.
        for (var x = 120; x < 180; x++)
        {
            Assert.Equal(image.Data[((200 * W) + x) * 3], result.Data[((200 * W) + x) * 3]);
        }

        Assert.Equal(image.Data[((60 * W) + 200) * 3], result.Data[((60 * W) + 200) * 3]);
        Assert.Equal(image.Data[((332 * W) + 200) * 3], result.Data[((332 * W) + 200) * 3]);
    }

    [Fact]
    public void NothingChangesOutsideTheFace()
    {
        var image = Face();
        var result = PortraitEngine.Apply(image, [Landmarks()], new PortraitRetouch { Enabled = true, Amount = 1 })!;
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < 40; x++)
            {
                var i = ((y * W) + x) * 3;
                Assert.Equal(image.Data[i], result.Data[i]);
                Assert.Equal(image.Data[i + 1], result.Data[i + 1]);
            }
        }
    }

    [Fact]
    public void InputImageIsNeverModified()
    {
        var image = Face();
        var copy = (byte[])image.Data.Clone();
        _ = PortraitEngine.Apply(image, [Landmarks()], new PortraitRetouch { Enabled = true, Amount = 1 });
        Assert.Equal(copy, image.Data);
    }

    [Fact]
    public void EyesGetBrighterAndThePupilStaysDark()
    {
        var image = Face();
        var result = PortraitEngine.Apply(image, [Landmarks()], new PortraitRetouch { Enabled = true, Amount = 1, Skin = 0, Teeth = 0 })!;
        int Luma(RgbImage im, int x, int y) => (im.Data[((y * W) + x) * 3] + im.Data[(((y * W) + x) * 3) + 1] + im.Data[(((y * W) + x) * 3) + 2]) / 3;
        Assert.True(Luma(result, 128, 200) > Luma(image, 128, 200) + 4, "sclera brighter");
        Assert.True(Luma(result, 150, 200) < 25, "pupil still dark");
    }

    [Fact]
    public void TeethGetWhiterButLipsDoNot()
    {
        var image = Face();
        var result = PortraitEngine.Apply(image, [Landmarks()], new PortraitRetouch { Enabled = true, Amount = 1, Skin = 0, Eyes = 0 })!;
        var teeth = ((328 * W) + 200) * 3;
        var lips = ((345 * W) + 200) * 3;
        // yellowish teeth lose blue-less yellow: the blue channel goes up relative to red
        Assert.True((result.Data[teeth + 2] - result.Data[teeth]) > (image.Data[teeth + 2] - image.Data[teeth]) + 6);
        Assert.Equal(image.Data[lips], result.Data[lips]);
        Assert.Equal(image.Data[lips + 1], result.Data[lips + 1]);
    }

    [Fact]
    public void OnlyTheChosenFacesAreRetouched()
    {
        // two faces side by side: build a wide image from two copies
        var left = Face();
        var wide = new byte[W * 2 * H * 3];
        for (var y = 0; y < H; y++)
        {
            Buffer.BlockCopy(left.Data, y * W * 3, wide, y * W * 2 * 3, W * 3);
            Buffer.BlockCopy(left.Data, y * W * 3, wide, ((y * W * 2) + W) * 3, W * 3);
        }

        var image = new RgbImage(W * 2, H, wide);
        DetectedFace OnImage(int offset)
        {
            var f = Landmarks();
            var lm = f.Landmarks.Select((v, i) => i % 2 == 0 ? (float)((v * W) + offset) / (W * 2) : v).ToArray();
            return new DetectedFace { X = (float)((0.2 * W) + offset) / (W * 2), Y = f.Y, W = 0.3f, H = f.H, Landmarks = lm };
        }

        var faces = new[] { OnImage(W), OnImage(0) };
        var ordered = PortraitEngine.OrderFaces(faces, W * 2, H);
        Assert.True(ordered[0].X < ordered[1].X, "ordered from the left");

        var only = PortraitEngine.Apply(image, faces, new PortraitRetouch { Enabled = true, Amount = 1, Faces = [1] })!;
        var changedLeft = Enumerable.Range(100, 40).Any(x => only.Data[(((270 * W * 2) + x) * 3) + 1] != image.Data[(((270 * W * 2) + x) * 3) + 1]);
        var changedRight = Enumerable.Range(W + 100, 40).Any(x => only.Data[(((270 * W * 2) + x) * 3) + 1] != image.Data[(((270 * W * 2) + x) * 3) + 1]);
        Assert.False(changedLeft);
        Assert.True(changedRight);
    }

    [Fact]
    public void ChosenCentersFollowTheFaceNotItsPosition()
    {
        DetectedFace At(float x) => new() { X = x, Y = 0.3f, W = 0.2f, H = 0.3f, Landmarks = new float[10] };
        var left = At(0.1f);
        var middle = At(0.4f);
        var right = At(0.7f);
        var settings = new PortraitRetouch { Enabled = true, Centers = [new CurvePoint(0.5, 0.45)] };

        // all three faces: the middle one
        var three = PortraitEngine.ChooseFaces([left, middle, right], settings, 1000, 800);
        Assert.Single(three);
        Assert.Same(middle, three[0]);

        // the leftmost person is erased: the middle one is now index 0, and the choice still lands on them (index 1 would have picked the right one)
        var two = PortraitEngine.ChooseFaces([middle, right], settings, 1000, 800);
        Assert.Same(middle, Assert.Single(two));

        // the chosen person is gone: nobody is retouched, not the neighbour
        Assert.Empty(PortraitEngine.ChooseFaces([left, right], settings, 1000, 800));

        // old projects: the indices still count, and all faces without a choice
        Assert.Same(right, Assert.Single(PortraitEngine.ChooseFaces([left, middle, right], new PortraitRetouch { Enabled = true, Faces = [2] }, 1000, 800)));
        Assert.Equal(3, PortraitEngine.ChooseFaces([left, middle, right], new PortraitRetouch { Enabled = true }, 1000, 800).Count);
    }

    [Fact]
    public void WithoutFacesOrStrengthNothingChanges()
    {
        var image = Face();
        Assert.Null(PortraitEngine.Apply(image, [], new PortraitRetouch { Enabled = true }));
        Assert.Null(PortraitEngine.Apply(image, [Landmarks()], new PortraitRetouch { Enabled = true, Amount = 0 }));
        Assert.Null(PortraitEngine.Apply(image, [new DetectedFace { X = 0.1f, W = 0.01f, H = 0.01f, Landmarks = Landmarks().Landmarks }], new PortraitRetouch { Enabled = true }));
    }

    [Fact]
    public void GuidedFilterSmoothsFlatAreasAndKeepsAStep()
    {
        const int n = 64;
        var values = new float[n * n];
        var rng = new Random(2);
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                values[(y * n) + x] = (x < 32 ? 50 : 200) + (float)((rng.NextDouble() - 0.5) * 8);
            }
        }

        var guide = new GuidedFilter.Guide(values, n, n, 4, 100f);
        var q = guide.Filter(values);
        Assert.True(q[(10 * n) + 8] > 44 && q[(10 * n) + 8] < 56);
        Assert.True(Math.Abs(q[(10 * n) + 30] - 50) < 12, "no halo before the step");
        Assert.True(Math.Abs(q[(10 * n) + 34] - 200) < 12, "no halo after the step");
        double v1 = 0, v2 = 0;
        for (var x = 4; x < 24; x++)
        {
            v1 += Math.Pow(values[(10 * n) + x] - 50, 2);
            v2 += Math.Pow(q[(10 * n) + x] - 50, 2);
        }

        Assert.True(v2 < v1 * 0.5, "the noise of the flat area is reduced");
    }

    [Fact]
    public void BoxFilterIsTheMeanOfTheWindow()
    {
        var src = new float[25];
        for (var i = 0; i < 25; i++)
        {
            src[i] = i;
        }

        var box = GuidedFilter.Box(src, 5, 5, 1);
        Assert.Equal(12f, box[12], 4);
        Assert.Equal((0f + 1 + 5 + 6) / 4, box[0], 4);
    }

    [Fact]
    public async Task PortraitStepIsKeyedBySettingsAndNeedsTheModels()
    {
        var retoucher = new PhotoRetoucher();
        Assert.Equal(Runtime.ModelLocator.HasModel("yunet.onnx") && Runtime.ModelLocator.HasModel("sface.onnx"), retoucher.PortraitAvailable);
        var asset = new Muninn.Core.Media.NormalizedAsset("none.png", 1, 1);
        var plain = await retoucher.PortraitAsync(asset, new PortraitRetouch { Enabled = true, Amount = 0 }, Path.GetTempPath(), CancellationToken.None);
        Assert.Equal(asset, plain);
        Assert.NotEqual(RetouchPolicy.PortraitKey(new PortraitRetouch { Enabled = true, Amount = 0.5 }), RetouchPolicy.PortraitKey(new PortraitRetouch { Enabled = true, Amount = 0.6 }));
    }
}
