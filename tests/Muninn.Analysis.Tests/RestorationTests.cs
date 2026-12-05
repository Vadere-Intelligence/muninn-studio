using Muninn.Analysis.Enhance;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public class RestorationTests
{
    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    [Fact]
    public void SimilarityFitRecoversScaleRotationAndTranslation()
    {
        var src = new double[] { 0, 0, 10, 0, 10, 10, 0, 10, 5, 5 };
        var truth = new Similarity(1.2, 0.5, 30, -7);
        var dst = new double[src.Length];
        for (var i = 0; i < 5; i++)
        {
            (dst[2 * i], dst[(2 * i) + 1]) = truth.Apply(src[2 * i], src[(2 * i) + 1]);
        }

        var fit = Similarity.Fit(src, dst);
        Assert.Equal(truth.A, fit.A, 6);
        Assert.Equal(truth.B, fit.B, 6);
        Assert.Equal(truth.Tx, fit.Tx, 6);
        Assert.Equal(truth.Ty, fit.Ty, 6);
        Assert.Equal(Math.Sqrt((1.2 * 1.2) + 0.25), fit.Scale, 6);
    }

    [Fact]
    public void InverseUndoesTheTransform()
    {
        var t = new Similarity(0.7, -0.3, 12, 40);
        var (x, y) = t.Apply(33, 21);
        var (bx, by) = t.Inverse().Apply(x, y);
        Assert.Equal(33, bx, 6);
        Assert.Equal(21, by, 6);
    }

    [Fact]
    public void ATemplateShapedFaceMapsOntoTheCropWithItsEyesOnTheTemplateEyes()
    {
        // A face half the template size, rotated 10 degrees and moved: its landmarks must land back on the template points.
        var truth = new Similarity(2 * Math.Cos(0.1745), 2 * Math.Sin(0.1745), 400, 300).Inverse();
        var landmarks = new double[10];
        for (var i = 0; i < 5; i++)
        {
            (landmarks[2 * i], landmarks[(2 * i) + 1]) = truth.Apply(FaceAlignment.Ffhq512[2 * i], FaceAlignment.Ffhq512[(2 * i) + 1]);
        }

        var toCrop = FaceAlignment.ToCrop(landmarks);
        for (var i = 0; i < 5; i++)
        {
            var (u, v) = toCrop.Apply(landmarks[2 * i], landmarks[(2 * i) + 1]);
            Assert.Equal(FaceAlignment.Ffhq512[2 * i], u, 3);
            Assert.Equal(FaceAlignment.Ffhq512[(2 * i) + 1], v, 3);
        }

        Assert.Equal(2.0, toCrop.Scale, 3);
    }

    [Fact]
    public void TheMaskIsSolidOnTheFaceAndFadesToZeroAtTheBorder()
    {
        Assert.Equal(1.0, FaceAlignment.MaskWeight(256, 290), 6);
        Assert.Equal(1.0, FaceAlignment.MaskWeight(193, 240), 6);
        Assert.Equal(0.0, FaceAlignment.MaskWeight(0, 0), 6);
        Assert.Equal(0.0, FaceAlignment.MaskWeight(511, 511), 6);
        var edge = FaceAlignment.MaskWeight(256, 60);
        Assert.InRange(edge, 0, 0.5);
        Assert.True(FaceAlignment.MaskWeight(256, 120) > edge);
    }

    [Fact]
    public void CacheKeysDependOnTheFileTheStepAndTheAmount()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-fr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.png");
            File.WriteAllText(file, "x");
            var asset = new NormalizedAsset(file, 10, 10);
            var a = FaceRestorer.CachePath(asset, "faces", FaceRestorer.AmountKey(1), dir);
            Assert.Equal(a, FaceRestorer.CachePath(asset, "faces", FaceRestorer.AmountKey(1), dir));
            Assert.NotEqual(a, FaceRestorer.CachePath(asset, "faces", FaceRestorer.AmountKey(0.5), dir));
            Assert.NotEqual(a, FaceRestorer.CachePath(asset, "clean", string.Empty, dir));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(9));
            Assert.NotEqual(a, FaceRestorer.CachePath(asset, "faces", FaceRestorer.AmountKey(1), dir));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public void RestorePolicyReadsTheClipLook()
    {
        var clip = new Clip { Id = "c1", Duration = 3, Kind = ClipKind.Photo, Source = "a.jpg", Look = new Look { Restore = "old", RestoreAmount = 0.62 } };
        Assert.True(RestorePolicy.Wants(clip));
        Assert.True(RestorePolicy.IsOld(clip));
        Assert.Equal(0.6, RestorePolicy.Amount(clip), 6);
        Assert.False(RestorePolicy.Wants(clip with { Look = new Look { Restore = "off" } }));
        Assert.False(RestorePolicy.Wants(clip with { Kind = ClipKind.Video }));
        Assert.Equal(1.0, RestorePolicy.Amount(clip with { Look = new Look { Restore = "faces" } }), 6);
    }

    [Fact]
    public void RedPixelsAreRecognisedAndSkinIsNot()
    {
        Assert.True(RedEyeDetector.IsRedPixel(200, 40, 35));
        Assert.True(RedEyeDetector.IsRedPixel(120, 40, 30));
        Assert.False(RedEyeDetector.IsRedPixel(210, 150, 130));
        Assert.False(RedEyeDetector.IsRedPixel(40, 10, 10));
        Assert.False(RedEyeDetector.IsRedPixel(180, 120, 100));
    }

    private static RgbImage Flat(int w, int h, byte r, byte g, byte b)
    {
        var data = new byte[w * h * 3];
        for (var i = 0; i < w * h; i++)
        {
            data[i * 3] = r;
            data[(i * 3) + 1] = g;
            data[(i * 3) + 2] = b;
        }

        return new RgbImage(w, h, data);
    }

    private static void Disc(RgbImage img, double cx, double cy, double radius, byte r, byte g, byte b)
    {
        for (var y = 0; y < img.Height; y++)
        {
            for (var x = 0; x < img.Width; x++)
            {
                if (Math.Pow(x - cx, 2) + Math.Pow(y - cy, 2) <= radius * radius)
                {
                    var i = ((y * img.Width) + x) * 3;
                    img.Data[i] = r;
                    img.Data[i + 1] = g;
                    img.Data[i + 2] = b;
                }
            }
        }
    }

    private static DetectedFace FaceWithEyes(RgbImage img, double lx, double ly, double rx, double ry)
    {
        return new DetectedFace { Landmarks = new[] { (float)(lx / img.Width), (float)(ly / img.Height), (float)(rx / img.Width), (float)(ry / img.Height), 0.5f, 0.6f, 0.4f, 0.8f, 0.6f, 0.8f } };
    }

    [Fact]
    public void RedEyeDetectorFindsAPaintedPupilAndNotAPlainEye()
    {
        var img = Flat(400, 300, 205, 160, 140);
        Disc(img, 150, 120, 9, 30, 20, 20);
        Disc(img, 150, 120, 6, 210, 30, 25);
        Disc(img, 260, 120, 9, 30, 20, 20);
        var eyes = RedEyeDetector.Analyze(img, new[] { FaceWithEyes(img, 150, 120, 260, 120) });
        Assert.Equal(2, eyes.Count);
        Assert.True(eyes[0].Red);
        Assert.Equal(150.0 / 400, eyes[0].X, 2);
        Assert.Equal(120.0 / 300, eyes[0].Y, 2);
        Assert.InRange(eyes[0].R * 300, 8, 14);
        Assert.False(eyes[1].Red);
        Assert.Equal(260.0 / 400, eyes[1].X, 3);
    }

    [Fact]
    public void RedEyeDetectorIgnoresReddishSkinAroundTheEye()
    {
        var img = Flat(400, 300, 170, 85, 70);
        var eyes = RedEyeDetector.Analyze(img, new[] { FaceWithEyes(img, 150, 120, 260, 120) });
        Assert.All(eyes, e => Assert.False(e.Red));
    }

    [Fact]
    public void DustCleanerRemovesSpecksAndThinLinesButKeepsEdges()
    {
        var img = Flat(160, 120, 150, 140, 120);
        // an edge the cleaner must keep: right half darker
        for (var y = 0; y < 120; y++)
        {
            for (var x = 80; x < 160; x++)
            {
                var i = ((y * 160) + x) * 3;
                img.Data[i] = 60;
                img.Data[i + 1] = 55;
                img.Data[i + 2] = 50;
            }
        }

        Disc(img, 30, 30, 2.5, 255, 255, 255);
        for (var y = 10; y < 110; y++)
        {
            var i = ((y * 160) + 120) * 3;
            img.Data[i] = 250;
            img.Data[i + 1] = 245;
            img.Data[i + 2] = 240;
        }

        var (clean, replaced) = DustCleaner.Clean(img);
        Assert.True(replaced > 20, "replaced " + replaced);
        Assert.InRange(clean.Data[((30 * 160) + 30) * 3], 140, 160);
        Assert.True(clean.Data[((60 * 160) + 120) * 3] < 70, string.Join(",", Enumerable.Range(115, 11).Select(x => clean.Data[((60 * 160) + x) * 3])));
        Assert.Equal(150, clean.Data[((60 * 160) + 70) * 3]);
        Assert.Equal(60, clean.Data[((60 * 160) + 90) * 3]);
    }

    [Fact]
    public void DustCleanerLeavesAPlainPictureAlone()
    {
        var (_, replaced) = DustCleaner.Clean(Flat(64, 64, 120, 110, 100));
        Assert.Equal(0, replaced);
    }

    [Fact]
    public async Task RestoresAFaceAndReusesTheCache()
    {
        var restorer = new FaceRestorer();
        var photo = Path.Combine(MediaRoot, "photos", "Smiling_woman_The_Gambia_March_2005_.jpg");
        if (!restorer.Available || !File.Exists(photo))
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "muninn-fr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var asset = await PhotoNormalizer.NormalizeAsync(photo, 900, dir);
            var first = await restorer.RestoreFacesAsync(asset, 1, dir, CancellationToken.None);
            Assert.NotEqual(asset.Path, first.Path);
            Assert.Equal(asset.Width, first.Width);
            Assert.Equal(asset.Height, first.Height);
            var stamp = File.GetLastWriteTimeUtc(first.Path);
            var second = await restorer.RestoreFacesAsync(asset, 1, dir, CancellationToken.None);
            Assert.Equal(first.Path, second.Path);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(second.Path));
            // A picture without faces comes back untouched (and the answer is cached too).
            var none = Path.Combine(MediaRoot, "photos", "Bennett_Lake.jpg");
            if (File.Exists(none))
            {
                var lake = await PhotoNormalizer.NormalizeAsync(none, 900, dir);
                var same = await restorer.RestoreFacesAsync(lake, 1, dir, CancellationToken.None);
                Assert.Equal(lake.Path, same.Path);
            }
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
