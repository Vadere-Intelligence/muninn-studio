using Muninn.Analysis.Colorize;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Media;
using Xunit;

namespace Muninn.Analysis.Tests;

public class ColorizeTests
{
    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    private static RgbImage Build(int w, int h, Func<int, int, (byte R, byte G, byte B)> pixel)
    {
        var data = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var (r, g, b) = pixel(x, y);
                var i = ((y * w) + x) * 3;
                data[i] = r;
                data[i + 1] = g;
                data[i + 2] = b;
            }
        }

        return new RgbImage(w, h, data);
    }

    private static byte Clamp(double v)
    {
        return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
    }

    // ---- colour space ----

    [Fact]
    public void LabMatchesTheReferenceValuesOfKnownColours()
    {
        var white = ColorSpace.ToLab(255, 255, 255);
        Assert.Equal(100, white.L, 1);
        Assert.Equal(0, white.A, 1);
        Assert.Equal(0, white.B, 1);
        var red = ColorSpace.ToLab(255, 0, 0);
        Assert.Equal(53.24, red.L, 1);
        Assert.Equal(80.09, red.A, 1);
        Assert.Equal(67.20, red.B, 1);
        var black = ColorSpace.ToLab(0, 0, 0);
        Assert.Equal(0, black.L, 3);
    }

    [Fact]
    public void RgbToLabAndBackIsLossless()
    {
        var rng = new Random(7);
        Span<byte> rgb = stackalloc byte[3];
        for (var n = 0; n < 500; n++)
        {
            byte r = (byte)rng.Next(256), g = (byte)rng.Next(256), b = (byte)rng.Next(256);
            var (l, a, bb) = ColorSpace.ToLab(r, g, b);
            ColorSpace.ToRgb(l, a, bb, rgb);
            Assert.InRange(Math.Abs(rgb[0] - r), 0, 1);
            Assert.InRange(Math.Abs(rgb[1] - g), 0, 1);
            Assert.InRange(Math.Abs(rgb[2] - b), 0, 1);
        }
    }

    [Fact]
    public void TheModelInputOfAGreyValueIsThatSameGrey()
    {
        for (var v = 0; v < 256; v += 5)
        {
            var l = ColorSpace.Lightness((byte)v, (byte)v, (byte)v);
            Assert.Equal(v / 255.0, ColorSpace.GrayOfLightness(l), 2);
        }
    }

    [Fact]
    public void AColourOutsideTheGamutLosesSaturationButKeepsItsHue()
    {
        Span<byte> rgb = stackalloc byte[3];
        // Far more chroma than sRGB can show at this lightness.
        ColorSpace.ToRgb(60, 90, 90, rgb);
        var (l, a, b) = ColorSpace.ToLab(rgb[0], rgb[1], rgb[2]);
        Assert.Equal(60, l, 0);
        Assert.True(a > 20 && b > 20);
        Assert.Equal(1.0, a / b, 0);
    }

    // ---- grayscale / sepia detection ----

    [Fact]
    public void AGreyPictureIsBlackAndWhite()
    {
        var img = Build(64, 48, (x, y) => (Clamp((x * 4) + y), Clamp((x * 4) + y), Clamp((x * 4) + y)));
        Assert.Equal(ColorKind.Gray, ColorDetector.Analyze(img).Kind);
    }

    [Fact]
    public void FilmGrainAndASlightCastStillCountAsBlackAndWhite()
    {
        var rng = new Random(3);
        var img = Build(80, 60, (x, y) =>
        {
            var v = (x * 3) + y;
            return (Clamp(v + rng.Next(-2, 3) + 1), Clamp(v + rng.Next(-2, 3)), Clamp(v + rng.Next(-2, 3) - 1));
        });
        Assert.Equal(ColorKind.Gray, ColorDetector.Analyze(img).Kind);
    }

    [Fact]
    public void ASepiaPrintIsTinted()
    {
        var img = Build(80, 60, (x, y) =>
        {
            var v = ((x * 3) + y) / 255.0;
            return (Clamp(255 * Math.Min(1, (v * 1.07) + 0.05)), Clamp(255 * ((v * 0.86) + 0.03)), Clamp(255 * ((v * 0.66) + 0.01)));
        });
        var result = ColorDetector.Analyze(img);
        Assert.Equal(ColorKind.Tinted, result.Kind);
        Assert.True(result.Suggest);
        Assert.True(result.HueConcentration >= ColorDetector.TintedHueConcentration);
    }

    [Fact]
    public void ACyanotypeIsTintedToo()
    {
        var img = Build(80, 60, (x, y) =>
        {
            var v = ((x * 3) + y) / 255.0;
            return (Clamp(255 * ((v * 0.55) + 0.02)), Clamp(255 * ((v * 0.8) + 0.05)), Clamp(255 * Math.Min(1, (v * 1.0) + 0.12)));
        });
        Assert.Equal(ColorKind.Tinted, ColorDetector.Analyze(img).Kind);
    }

    [Fact]
    public void AColourPhotoIsNeverSuggested()
    {
        // Several hues: red sky, green grass, blue water.
        var img = Build(90, 60, (x, y) => y < 20 ? (Clamp(200 + (x / 3.0)), Clamp(90), Clamp(70)) : y < 40 ? (Clamp(60), Clamp(150 + (x / 3.0)), Clamp(70)) : (Clamp(50), Clamp(100), Clamp(170 + (x / 3.0))));
        var result = ColorDetector.Analyze(img);
        Assert.Equal(ColorKind.Color, result.Kind);
        Assert.False(result.Suggest);
    }

    [Fact]
    public void AVividSingleHueSceneIsNotMistakenForSepia()
    {
        // An orange sunset: one hue, but far more chroma than any toned print.
        var img = Build(80, 60, (x, y) => (Clamp(240 - (y * 0.5)), Clamp(120 - (y * 0.6) + (x * 0.1)), Clamp(30 + (y * 0.2))));
        Assert.Equal(ColorKind.Color, ColorDetector.Analyze(img).Kind);
    }

    [Fact]
    public void RealPhotosAreColourAndTheirGreyCopiesAreNot()
    {
        var names = new[] { "Fishmonger_smiling.jpg", "Sunset_on_the_Aresquiers_beach.jpg", "Pizza_12.jpg", "Jan_Hus_Statue_Old_Town_Square.jpg", "Autumn_in_Delamere_Forest_-_geograph.org.uk_-_4719005.jpg", "Path_Donard_forest_-_geograph.org.uk_-_1016617.jpg", "Baby_octopuses_street_food_Bangkok.jpg", "Birthday_cake_-_August_2022_-_Sarah_Stierch.jpg" };
        foreach (var name in names)
        {
            var path = Path.Combine(MediaRoot, "photos", name);
            if (!File.Exists(path))
            {
                continue;
            }

            var colour = ImageLoader.Load(path, 320);
            Assert.True(ColorDetector.Analyze(colour).Kind == ColorKind.Color, name + " was taken for black and white");
            var grey = Build(colour.Width, colour.Height, (x, y) =>
            {
                var i = ((y * colour.Width) + x) * 3;
                var v = Clamp((colour.Data[i] * 0.299) + (colour.Data[i + 1] * 0.587) + (colour.Data[i + 2] * 0.114));
                return (v, v, v);
            });
            Assert.Equal(ColorKind.Gray, ColorDetector.Analyze(grey).Kind);
            var sepia = Build(grey.Width, grey.Height, (x, y) =>
            {
                var v = grey.Data[((y * grey.Width) + x) * 3] / 255.0;
                return (Clamp(255 * Math.Min(1, (v * 1.07) + 0.04)), Clamp(255 * ((v * 0.86) + 0.02)), Clamp(255 * ((v * 0.66) + 0.01)));
            });
            Assert.Equal(ColorKind.Tinted, ColorDetector.Analyze(sepia).Kind);
        }
    }

    // ---- chroma transfer ----

    private static float[] ConstantChroma(int size, float a, float b)
    {
        var ab = new float[2 * size * size];
        Array.Fill(ab, a, 0, size * size);
        Array.Fill(ab, b, size * size, size * size);
        return ab;
    }

    [Fact]
    public void TheTransferKeepsTheLightnessOfTheOriginalAndAddsTheChroma()
    {
        var img = Build(120, 80, (x, y) => (Clamp((x * 2) + 10), Clamp((x * 2) + 10), Clamp((x * 2) + 10)));
        var lightness = ChromaTransfer.Lightness(img);
        var result = ChromaTransfer.Apply(lightness, img.Width, img.Height, ConstantChroma(16, 25f, 30f), 16, 16, 1);
        var mid = ((40 * 120) + 60) * 3;
        var (l, a, b) = ColorSpace.ToLab(result.Data[mid], result.Data[mid + 1], result.Data[mid + 2]);
        Assert.Equal(lightness[(40 * 120) + 60], l, 0);
        Assert.Equal(25, a, 0);
        Assert.Equal(30, b, 0);
        // Detail stays: neighbouring pixels keep the lightness step of the original.
        for (var x = 1; x < 120; x += 7)
        {
            var i = ((40 * 120) + x) * 3;
            Assert.InRange(Math.Abs(lightness[(40 * 120) + x] - ColorSpace.Lightness(result.Data[i], result.Data[i + 1], result.Data[i + 2])), 0, 1.2);
        }
    }

    [Fact]
    public void ZeroStrengthGivesBackTheGreyPictureAndTheChromaScalesLinearly()
    {
        var img = Build(64, 64, (x, y) => (Clamp(40 + x + y), Clamp(40 + x + y), Clamp(40 + x + y)));
        var lightness = ChromaTransfer.Lightness(img);
        var ab = ConstantChroma(8, 20f, -14f);
        var none = ChromaTransfer.Apply(lightness, 64, 64, ab, 8, 8, 0);
        for (var i = 0; i < img.Data.Length; i++)
        {
            Assert.InRange(Math.Abs(none.Data[i] - img.Data[i]), 0, 1);
        }

        var full = ChromaTransfer.Apply(lightness, 64, 64, ab, 8, 8, 1);
        var half = ChromaTransfer.Apply(lightness, 64, 64, ab, 8, 8, 0.5);
        var p = ((32 * 64) + 32) * 3;
        var fullLab = ColorSpace.ToLab(full.Data[p], full.Data[p + 1], full.Data[p + 2]);
        var halfLab = ColorSpace.ToLab(half.Data[p], half.Data[p + 1], half.Data[p + 2]);
        Assert.Equal(fullLab.A / 2, halfLab.A, 0);
        Assert.Equal(fullLab.B / 2, halfLab.B, 0);
    }

    [Fact]
    public void TheColourIsInterpolatedUpSmoothly()
    {
        var img = Build(64, 16, (x, y) => (128, 128, 128));
        var lightness = ChromaTransfer.Lightness(img);
        // a goes from -20 on the left to +20 on the right of an 8 x 2 colour plane.
        var ab = new float[2 * 8 * 2];
        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                ab[(y * 8) + x] = -20 + (40f * x / 7);
            }
        }

        var result = ChromaTransfer.Apply(lightness, 64, 16, ab, 8, 2, 1);
        double previous = double.NegativeInfinity;
        for (var x = 0; x < 64; x += 4)
        {
            var i = ((8 * 64) + x) * 3;
            var a = ColorSpace.ToLab(result.Data[i], result.Data[i + 1], result.Data[i + 2]).A;
            Assert.True(a >= previous - 0.8, $"a not growing at x={x}: {a} after {previous}");
            previous = a;
        }

        Assert.True(previous > 15);
    }

    [Fact]
    public void TheModelInputShrinksTheLightnessAndRepeatsItOnThreeChannels()
    {
        var img = Build(100, 50, (x, y) => (200, 200, 200));
        var input = ChromaTransfer.ModelInput(ChromaTransfer.Lightness(img), 100, 50, 32, 32);
        Assert.Equal(3 * 32 * 32, input.Length);
        Assert.All(input, v => Assert.Equal(200 / 255.0, v, 2));
    }

    // ---- cache keys ----

    [Fact]
    public void CacheKeysDependOnTheFileAndTheStrengthButTheColourOnlyOnTheFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-dd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.png");
            File.WriteAllText(file, "x");
            var asset = new NormalizedAsset(file, 10, 10);
            var full = DdColorizer.CachePath(asset, 1, dir);
            Assert.Equal(full, DdColorizer.CachePath(asset, 1, dir));
            Assert.NotEqual(full, DdColorizer.CachePath(asset, 0.5, dir));
            Assert.Equal(DdColorizer.CachePath(asset, 0.5, dir), DdColorizer.CachePath(asset, 0.52, dir));
            Assert.Equal(DdColorizer.ChromaPath(asset, dir), DdColorizer.ChromaPath(asset, dir));
            Assert.NotEqual(full, DdColorizer.ChromaPath(asset, dir));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(9));
            Assert.NotEqual(full, DdColorizer.CachePath(asset, 1, dir));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    // ---- the adapter, for real ----

    [Fact]
    public async Task ColourisesAGreyPhotoKeepingItsDetailAndReusesTheCaches()
    {
        var colorizer = new DdColorizer();
        var photo = Path.Combine(MediaRoot, "photos", "Fishmonger_smiling.jpg");
        if (!colorizer.Available || !File.Exists(photo))
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "muninn-dd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A small grey copy keeps the run short.
            var colour = await PhotoNormalizer.NormalizeAsync(photo, 480, dir);
            var source = ImageLoader.Load(colour.Path, 480);
            var grey = Build(source.Width, source.Height, (x, y) =>
            {
                var i = ((y * source.Width) + x) * 3;
                var v = Clamp((source.Data[i] * 0.299) + (source.Data[i + 1] * 0.587) + (source.Data[i + 2] * 0.114));
                return (v, v, v);
            });
            var greyPath = Path.Combine(dir, "grey.png");
            FaceRestorer.SavePng(grey, greyPath);
            var asset = PhotoNormalizer.ReadPngSize(greyPath);

            var first = await colorizer.ColorizeAsync(asset, 1, dir, CancellationToken.None);
            Assert.NotEqual(asset.Path, first.Path);
            Assert.Equal(asset.Width, first.Width);
            Assert.Equal(asset.Height, first.Height);

            var result = ImageLoader.Load(first.Path, 4000);
            var analysis = ColorDetector.Analyze(result);
            Assert.Equal(ColorKind.Color, analysis.Kind);
            Assert.True(analysis.MeanChroma > 8, "mean chroma " + analysis.MeanChroma);
            Assert.True(analysis.MeanChroma < 45, "mean chroma " + analysis.MeanChroma);

            // Detail kept: the lightness of the result is the lightness of the grey photo (the PNG round trip and gamut handling allow a small error).
            var wanted = ChromaTransfer.Lightness(grey);
            var got = ChromaTransfer.Lightness(result);
            double worst = 0;
            double total = 0;
            for (var i = 0; i < wanted.Length; i++)
            {
                var d = Math.Abs(wanted[i] - got[i]);
                total += d;
                worst = Math.Max(worst, d);
            }

            Assert.True(total / wanted.Length < 0.8, "mean lightness error " + (total / wanted.Length));
            Assert.True(worst < 6, "worst lightness error " + worst);

            // A second strength reuses the colour the model made; the same strength reuses the picture.
            var chroma = DdColorizer.ChromaPath(asset, dir);
            Assert.True(File.Exists(chroma));
            var chromaStamp = File.GetLastWriteTimeUtc(chroma);
            var soft = await colorizer.ColorizeAsync(asset, 0.4, dir, CancellationToken.None);
            Assert.NotEqual(first.Path, soft.Path);
            Assert.Equal(chromaStamp, File.GetLastWriteTimeUtc(chroma));
            Assert.True(ColorDetector.Analyze(ImageLoader.Load(soft.Path, 4000)).MeanChroma < analysis.MeanChroma);
            var stamp = File.GetLastWriteTimeUtc(first.Path);
            var again = await colorizer.ColorizeAsync(asset, 1, dir, CancellationToken.None);
            Assert.Equal(first.Path, again.Path);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(again.Path));

            // Strength 0 is the photo itself.
            var zero = await colorizer.ColorizeAsync(asset, 0, dir, CancellationToken.None);
            Assert.Equal(asset.Path, zero.Path);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
