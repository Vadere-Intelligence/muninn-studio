using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Style;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class StyleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-style-" + Guid.NewGuid().ToString("N")[..8]);

    public StyleTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    // ---- a tiny ONNX written by hand: output1 = input1 * 0.5, any height and width ----

    private static void Varint(List<byte> o, long v)
    {
        var u = (ulong)v;
        while (u >= 0x80)
        {
            o.Add((byte)(u | 0x80));
            u >>= 7;
        }

        o.Add((byte)u);
    }

    private static void Field(List<byte> o, int number, long value)
    {
        Varint(o, number << 3);
        Varint(o, value);
    }

    private static void Field(List<byte> o, int number, IReadOnlyCollection<byte> bytes)
    {
        Varint(o, (number << 3) | 2);
        Varint(o, bytes.Count);
        o.AddRange(bytes);
    }

    private static void Field(List<byte> o, int number, string text)
    {
        Field(o, number, System.Text.Encoding.UTF8.GetBytes(text));
    }

    private static List<byte> Dim(long? value, string? param)
    {
        var d = new List<byte>();
        if (value is { } v)
        {
            Field(d, 1, v);
        }
        else
        {
            Field(d, 2, param!);
        }

        return d;
    }

    private static List<byte> ValueInfo(string name)
    {
        var shape = new List<byte>();
        Field(shape, 1, Dim(1, null));
        Field(shape, 1, Dim(3, null));
        Field(shape, 1, Dim(null, "height"));
        Field(shape, 1, Dim(null, "width"));
        var tensor = new List<byte>();
        Field(tensor, 1, 1);
        Field(tensor, 2, shape);
        var type = new List<byte>();
        Field(type, 1, tensor);
        var info = new List<byte>();
        Field(info, 1, name);
        Field(info, 2, type);
        return info;
    }

    /// <summary>A valid ONNX file with one Mul node (the style model contract: input1 and output1, float, 1x3xHxW).</summary>
    private static byte[] TinyModel(float factor)
    {
        var half = new List<byte>();
        Field(half, 2, 1);
        Field(half, 4, BitConverter.GetBytes(factor));
        Field(half, 8, "factor");
        var node = new List<byte>();
        Field(node, 1, "input1");
        Field(node, 1, "factor");
        Field(node, 2, "output1");
        Field(node, 4, "Mul");
        var graph = new List<byte>();
        Field(graph, 1, node);
        Field(graph, 2, "tiny");
        Field(graph, 5, half);
        Field(graph, 11, ValueInfo("input1"));
        Field(graph, 12, ValueInfo("output1"));
        var opset = new List<byte>();
        Field(opset, 2, 13);
        var model = new List<byte>();
        Field(model, 1, 8);
        Field(model, 8, opset);
        Field(model, 7, graph);
        return model.ToArray();
    }

    private string ModelsWithTinyStyle(params string[] styles)
    {
        var models = Path.Combine(_dir, "models");
        Directory.CreateDirectory(models);
        foreach (var id in styles)
        {
            File.WriteAllBytes(Path.Combine(models, ArtStyles.Find(id)!.ModelFile), TinyModel(0.5f));
        }

        return models;
    }

    private static RgbImage Gradient(int w, int h)
    {
        var data = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 3;
                data[i] = (byte)(x * 255 / Math.Max(1, w - 1));
                data[i + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                data[i + 2] = (byte)(((x / 8) + (y / 8)) % 2 == 0 ? 200 : 60);
            }
        }

        return new RgbImage(w, h, data);
    }

    private NormalizedAsset Photo(string name, int w, int h, bool jpeg = false)
    {
        var path = Path.Combine(_dir, name);
        if (jpeg)
        {
            FaceRestorer.SaveJpeg(Gradient(w, h), path, 95);
        }
        else
        {
            FaceRestorer.SavePng(Gradient(w, h), path);
        }

        return new NormalizedAsset(path, w, h);
    }

    // ---- blend maths ----

    [Theory]
    [InlineData(4000, 3000, 768, 576)]
    [InlineData(3000, 4000, 576, 768)]
    [InlineData(400, 300, 400, 300)]
    [InlineData(1, 1, 4, 4)]
    public void WorkingSizeKeepsTheAspectNeverEnlargesAndUsesMultiplesOfFour(int w, int h, int expectedW, int expectedH)
    {
        var (ww, hh) = StyleBlend.WorkingSize(w, h);
        Assert.Equal((expectedW, expectedH), (ww, hh));
        Assert.Equal(0, ww % 4);
        Assert.Equal(0, hh % 4);
    }

    [Fact]
    public void ReflectPaddingMirrorsTheBorderAndCroppingGivesTheOriginalBack()
    {
        var image = Gradient(20, 12);
        var planar = StyleBlend.ToPlanar(image);
        var padded = StyleBlend.PadReflect(planar, 20, 12, 5);
        Assert.Equal(3 * 30 * 22, padded.Length);

        // pixel 1 to the left of the picture is pixel 1 of the picture (mirror without repeating the edge)
        Assert.Equal(planar[1], padded[(5 * 30) + 4]);
        Assert.Equal(planar[0], padded[(5 * 30) + 5]);
        Assert.Equal(planar, StyleBlend.CropPadding(padded, 30, 22, 5));
    }

    [Fact]
    public void PaddingLargerThanThePictureStillWorks()
    {
        var planar = StyleBlend.ToPlanar(Gradient(4, 4));
        var padded = StyleBlend.PadReflect(planar, 4, 4, 24);
        Assert.Equal(3 * 52 * 52, padded.Length);
        Assert.Equal(planar, StyleBlend.CropPadding(padded, 52, 52, 24));
    }

    [Fact]
    public void ComposeAtZeroIsTheOriginalAndAtOneIsThePaintingPlusDetail()
    {
        var full = Gradient(64, 48);
        var reduced = full.ResizeArea(32, 24);
        var painted = new RgbImage(32, 24, Enumerable.Repeat((byte)100, 32 * 24 * 3).ToArray());

        var none = StyleBlend.Compose(full, StyleBlend.ToPlanar(reduced), StyleBlend.ToPlanar(painted), 32, 24, 0);
        Assert.Equal(full.Data, none.Data);

        // without the detail term the result is exactly the painting, enlarged
        var flat = StyleBlend.Compose(full, StyleBlend.ToPlanar(reduced), StyleBlend.ToPlanar(painted), 32, 24, 1, detailKeep: 0);
        Assert.All(flat.Data, b => Assert.Equal(100, b));

        // half way is the middle of the photo and the painting
        var half = StyleBlend.Compose(full, StyleBlend.ToPlanar(reduced), StyleBlend.ToPlanar(painted), 32, 24, 0.5, detailKeep: 0);
        for (var i = 0; i < half.Data.Length; i++)
        {
            Assert.InRange(half.Data[i], ((full.Data[i] + 100) / 2) - 1, ((full.Data[i] + 100) / 2) + 1);
        }
    }

    [Fact]
    public void ComposeAddsBackTheFineDetailOfThePhoto()
    {
        // a photo with a fine checker: the painting (flat grey) alone would lose it
        var w = 64;
        var h = 64;
        var data = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                Array.Fill(data, (byte)(((x + y) % 2) == 0 ? 200 : 40), ((y * w) + x) * 3, 3);
            }
        }

        var full = new RgbImage(w, h, data);
        var reduced = full.ResizeArea(32, 32);
        var painted = new RgbImage(32, 32, Enumerable.Repeat((byte)120, 32 * 32 * 3).ToArray());
        var result = StyleBlend.Compose(full, StyleBlend.ToPlanar(reduced), StyleBlend.ToPlanar(painted), 32, 32, 1);
        var min = result.Data.Min();
        var max = result.Data.Max();
        Assert.True(max - min > 40, $"the detail is kept: {min}..{max}");
    }

    // ---- policy and keys ----

    [Fact]
    public void TheCatalogueHasFiveStylesWithDistinctIdsAndFiles()
    {
        Assert.Equal(5, ArtStyles.All.Count);
        Assert.Equal(5, ArtStyles.All.Select(s => s.Id).Distinct().Count());
        Assert.Equal(5, ArtStyles.All.Select(s => s.ModelFile).Distinct().Count());
        Assert.All(ArtStyles.All, s => Assert.StartsWith("style_", s.ModelFile));
        Assert.Null(ArtStyles.Find("nope"));
        Assert.Null(ArtStyles.Find(null));
    }

    [Fact]
    public void AmountsAreQuantisedToFiveHundredths()
    {
        Assert.Equal(0.8, StylePolicy.Quantise(0.81), 6);
        Assert.Equal(0.85, StylePolicy.Quantise(0.849), 6);
        Assert.Equal(1, StylePolicy.Quantise(7), 6);
        Assert.Equal(0, StylePolicy.Quantise(-1), 6);
    }

    [Fact]
    public void CacheKeysSeparateStyleAndStrengthButNotTheNoiseOfTheSlider()
    {
        var asset = Photo("a.png", 40, 30);
        var cache = Path.Combine(_dir, "cache");
        Assert.Equal(OnnxStylizer.FinalPath(asset, "mosaic", 0.8, cache), OnnxStylizer.FinalPath(asset, "mosaic", 0.81, cache));
        Assert.NotEqual(OnnxStylizer.FinalPath(asset, "mosaic", 0.8, cache), OnnxStylizer.FinalPath(asset, "mosaic", 0.85, cache));
        Assert.NotEqual(OnnxStylizer.FinalPath(asset, "mosaic", 0.8, cache), OnnxStylizer.FinalPath(asset, "candy", 0.8, cache));

        // the painting at the working size does not depend on the strength
        Assert.Equal(OnnxStylizer.PaintedPath(asset, "mosaic", cache), OnnxStylizer.PaintedPath(asset, "mosaic", cache));
        Assert.NotEqual(OnnxStylizer.PaintedPath(asset, "mosaic", cache), OnnxStylizer.PaintedPath(asset, "udnie", cache));
        Assert.NotEqual(OnnxStylizer.PreviewPath(asset, "mosaic", 256, cache), OnnxStylizer.PreviewPath(asset, "mosaic", 128, cache));

        // another version of the file is another key
        var before = OnnxStylizer.PaintedPath(asset, "mosaic", cache);
        Photo("a.png", 41, 30);
        Assert.NotEqual(before, OnnxStylizer.PaintedPath(asset, "mosaic", cache));
    }

    // ---- the model runner, on the tiny generated model ----

    [Fact]
    public void AStyleThatFailedToLoadIsLoadedAgainAndIsFreedWhenIdle()
    {
        var models = ModelsWithTinyStyle();
        var file = Path.Combine(models, ArtStyles.Find("candy")!.ModelFile);
        File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), models);
        var style = ArtStyles.Find("candy")!;
        Assert.ThrowsAny<Exception>(() => stylizer.Paint(style, Gradient(16, 12)));

        // the file is repaired (a download finished): the next paint loads it instead of repeating the first error
        File.WriteAllBytes(file, TinyModel(0.5f));
        var painted = stylizer.Paint(style, Gradient(16, 12));
        Assert.Equal((16, 12), (painted.Width, painted.Height));
        Assert.True(stylizer.IsLoaded("candy"));
        Muninn.Analysis.Runtime.IdleModels.ReleaseIdle(TimeSpan.Zero);
        Assert.False(stylizer.IsLoaded("candy"));
        stylizer.Dispose();
    }

    [Fact]
    public void ThePaintRunHalvesEveryPixelAndKeepsTheSizeOfAnyPicture()
    {
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), ModelsWithTinyStyle("mosaic"));
        var picture = Gradient(37, 23);
        var painted = stylizer.Paint(ArtStyles.Find("mosaic")!, picture);
        Assert.Equal((37, 23), (painted.Width, painted.Height));
        for (var i = 0; i < picture.Data.Length; i++)
        {
            Assert.InRange(painted.Data[i], (picture.Data[i] / 2) - 1, (picture.Data[i] / 2) + 1);
        }

        stylizer.Dispose();
    }

    [Fact]
    public void AStyleWithoutItsModelIsNotAvailable()
    {
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), ModelsWithTinyStyle("candy"));
        Assert.True(stylizer.IsAvailable("candy"));
        Assert.False(stylizer.IsAvailable("mosaic"));
        Assert.False(stylizer.IsAvailable("unknown"));
        Assert.False(stylizer.IsAvailable(""));
    }

    [Fact]
    public async Task StylingWritesTheFinishedPictureOnceAndReusesItAndTheStrengthZeroIsTheSource()
    {
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), ModelsWithTinyStyle("mosaic"));
        var asset = Photo("photo.png", 200, 120);
        var cache = Path.Combine(_dir, "cache");

        Assert.Equal(asset, await stylizer.StyleAsync(asset, "mosaic", 0, cache, CancellationToken.None));

        var first = await stylizer.StyleAsync(asset, "mosaic", 1, cache, CancellationToken.None);
        Assert.Equal((200, 120), (first.Width, first.Height));
        Assert.Equal(OnnxStylizer.FinalPath(asset, "mosaic", 1, cache), first.Path);
        var stamp = File.GetLastWriteTimeUtc(first.Path);

        var again = await stylizer.StyleAsync(asset, "mosaic", 1, cache, CancellationToken.None);
        Assert.Equal(first.Path, again.Path);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(again.Path));

        // another strength reuses the painting and makes another picture; half the strength is closer to the photo
        var soft = await stylizer.StyleAsync(asset, "mosaic", 0.5, cache, CancellationToken.None);
        Assert.NotEqual(first.Path, soft.Path);
        Assert.True(File.Exists(OnnxStylizer.PaintedPath(asset, "mosaic", cache)));
        var original = ImageLoader.Load(asset.Path, 4096);
        var full = ImageLoader.Load(first.Path, 4096);
        var half = ImageLoader.Load(soft.Path, 4096);
        Assert.True(Distance(original, half) < Distance(original, full));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(cache, "photos-style"), "*.part*"));
        stylizer.Dispose();
    }

    [Fact]
    public async Task APhotoWithoutTheModelComesBackUntouched()
    {
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), ModelsWithTinyStyle());
        var asset = Photo("photo.png", 40, 40);
        Assert.Equal(asset, await stylizer.StyleAsync(asset, "mosaic", 1, Path.Combine(_dir, "cache"), CancellationToken.None));
    }

    [Fact]
    public async Task APreviewIsASmallJpegMadeFromTheSharedPaintingAndCached()
    {
        var stylizer = new OnnxStylizer(new OnnxRuntimeFactory(ComputeMode.Cpu), ModelsWithTinyStyle("mosaic"));
        var asset = Photo("big.jpg", 1600, 900, jpeg: true);
        var cache = Path.Combine(_dir, "cache");

        var path = await stylizer.PreviewAsync(asset.Path, "mosaic", 256, cache, CancellationToken.None);
        var size = PhotoNormalizer.ReadJpegSize(path);
        Assert.Equal(256, Math.Max(size.Width, size.Height));
        Assert.InRange((double)size.Width / size.Height, 1.7, 1.85);
        var stamp = File.GetLastWriteTimeUtc(path);
        Assert.Equal(path, await stylizer.PreviewAsync(asset.Path, "mosaic", 256, cache, CancellationToken.None));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        await Assert.ThrowsAsync<Muninn.Analysis.Runtime.ModelMissingException>(() => stylizer.PreviewAsync(asset.Path, "candy", 256, cache, CancellationToken.None));
        stylizer.Dispose();
    }

    private static double Distance(RgbImage a, RgbImage b)
    {
        double sum = 0;
        for (var i = 0; i < a.Data.Length; i++)
        {
            sum += Math.Abs(a.Data[i] - b.Data[i]);
        }

        return sum / a.Data.Length;
    }

    // ---- the real models (skipped when they are not installed) ----

    [Fact]
    public async Task TheRealModelsPaintAPhotoAtItsOwnSizeWithoutBorderArtefacts()
    {
        var stylizer = new OnnxStylizer();
        var photos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media", "photos");
        var sample = Directory.Exists(photos) ? Directory.EnumerateFiles(photos, "*.jpg").FirstOrDefault() : null;
        var installed = ArtStyles.All.Where(s => stylizer.IsAvailable(s.Id)).ToList();
        if (sample is null || installed.Count == 0)
        {
            return;
        }

        var cache = Path.Combine(_dir, "cache");
        var asset = await PhotoNormalizer.NormalizeAsync(sample, 1600, cache, CancellationToken.None);
        foreach (var style in installed)
        {
            var result = await stylizer.StyleAsync(asset, style.Id, 1, cache, CancellationToken.None);
            Assert.Equal((asset.Width, asset.Height), (result.Width, result.Height));
            var original = ImageLoader.Load(asset.Path, 4096);
            var painted = ImageLoader.Load(result.Path, 4096);
            Assert.True(Distance(original, painted) > 8, $"{style.Id} changes the photo");
            Assert.True(Distance(original, painted) < 120, $"{style.Id} is a picture of the photo, not noise");
            if (Environment.GetEnvironmentVariable("MUNINN_STYLE_DUMP") is { Length: > 0 } dump)
            {
                // for the human review of the quality: MUNINN_STYLE_DUMP=<folder> dotnet test --filter StyleTests
                Directory.CreateDirectory(dump);
                File.Copy(result.Path, Path.Combine(dump, $"{Path.GetFileNameWithoutExtension(sample)}-{style.Id}.png"), overwrite: true);
            }
        }

        stylizer.Dispose();
    }
}
