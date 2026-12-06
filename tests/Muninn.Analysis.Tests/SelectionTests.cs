using Muninn.Analysis.Imaging;
using Muninn.Analysis.Select;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class SelectionTests
{
    private static RgbImage Landscape(int w, int h, int horizon, bool sky = true)
    {
        var data = new byte[w * h * 3];
        var rng = new Random(5);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 3;
                var n = rng.Next(-2, 3);
                if (y < horizon && sky)
                {
                    var t = y / (double)horizon;
                    data[i] = (byte)(70 + (60 * t) + n);
                    data[i + 1] = (byte)(130 + (60 * t) + n);
                    data[i + 2] = (byte)(220 - (10 * t) + n);
                }
                else
                {
                    var tex = rng.Next(-30, 30);
                    data[i] = (byte)(60 + tex);
                    data[i + 1] = (byte)(90 + tex);
                    data[i + 2] = (byte)(40 + tex);
                }
            }
        }

        return new RgbImage(w, h, data);
    }

    [Fact]
    public void SkyIsFoundAboveTheHorizonOnly()
    {
        var plane = SkySegmenter.Segment(Landscape(240, 160, 70));
        Assert.True(plane[(20 * 240) + 100] > 240);
        Assert.True(plane[(60 * 240) + 200] > 220);
        Assert.True(plane[(110 * 240) + 100] < 15);
        var cover = MaskRaster.Coverage(plane);
        Assert.InRange(cover, 0.38, 0.5);
    }

    [Fact]
    public void ThereIsNoSkyInAGroundOnlyPicture()
    {
        var plane = SkySegmenter.Segment(Landscape(160, 100, 40, sky: false));
        Assert.All(plane, v => Assert.Equal(0, v));
    }

    [Fact]
    public void ABirdInTheSkyDoesNotMakeAHole()
    {
        var img = Landscape(240, 160, 70);
        for (var y = 25; y < 30; y++)
        {
            for (var x = 100; x < 106; x++)
            {
                var i = ((y * 240) + x) * 3;
                img.Data[i] = img.Data[i + 1] = img.Data[i + 2] = 20;
            }
        }

        Assert.True(SkySegmenter.Segment(img)[(27 * 240) + 102] > 200);
    }

    [Fact]
    public void RefineSnapsASoftEdgeToThePicture()
    {
        var img = Landscape(120, 80, 40);
        var soft = new float[120 * 80];
        for (var y = 0; y < 80; y++)
        {
            for (var x = 0; x < 120; x++)
            {
                soft[(y * 120) + x] = Math.Clamp(((40 - y) / 12f) + 0.5f, 0f, 1f);
            }
        }

        var snapped = SelectionTools.Refine(soft, img, 3, 150f);
        Assert.True(snapped[(36 * 120) + 60] > 200);
        Assert.True(snapped[(44 * 120) + 60] < 55);
    }

    [Fact]
    public void ResizeKeepsAPlaneAndSubjectModelIsOptional()
    {
        var plane = new float[] { 0, 1, 0, 1 };
        var big = SelectionTools.Resize(plane, 2, 2, 4, 4);
        Assert.Equal(16, big.Length);
        Assert.Equal(0f, big[0], 3);
        Assert.Equal(1f, big[3], 3);
        Assert.Equal(Runtime.ModelLocator.HasModel(SubjectSegmenter.ModelFile), SubjectSegmenter.ModelInstalled);
    }

    [Fact]
    public void TheSubjectModelPicksTheObjectInTheMiddle()
    {
        if (!SubjectSegmenter.ModelInstalled)
        {
            return;
        }

        var dir = Path.Combine(AppContext.BaseDirectory, "subj-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var data = new byte[400 * 300 * 3];
            for (var y = 0; y < 300; y++)
            {
                for (var x = 0; x < 400; x++)
                {
                    var i = ((y * 400) + x) * 3;
                    var inside = ((x - 200) * (x - 200) / 6400.0) + ((y - 150) * (y - 150) / 6400.0) < 1;
                    data[i] = inside ? (byte)200 : (byte)90;
                    data[i + 1] = inside ? (byte)40 : (byte)110;
                    data[i + 2] = inside ? (byte)40 : (byte)90;
                }
            }

            var path = Path.Combine(dir, "s.png");
            Muninn.Analysis.Enhance.FaceRestorer.SavePng(new RgbImage(400, 300, data), path);
            using var segmenter = new SubjectSegmenter();
            var (plane, w, h) = segmenter.Segment(path);
            Assert.True(plane[((h / 2) * w) + (w / 2)] > 200);
            Assert.True(plane[(5 * w) + 5] < 60);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
