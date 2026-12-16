using Muninn.Analysis.Enhance;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Photos bigger than the size the steps work at: what they do must come out at the photo's own resolution.</summary>
[Collection("PhotoDefaults")]
public sealed class FullPhotoTests : IDisposable
{
    // three times the size the steps work at
    private const int W = 11520;
    private const int H = 2400;

    private static readonly OutputSettings Output = new();

    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "full-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly (IPhotoEraser?, IPhotoRetoucher?, IPhotoDetailer?, IPhotoColorizer?, IPhotoStylizer?) _saved = (PhotoErasers.Default, PhotoRetouchers.Default, PhotoDetailers.Default, PhotoColorizers.Default, PhotoStylizers.Default);

    public FullPhotoTests()
    {
        Directory.CreateDirectory(_dir);
        PhotoErasers.Default = new LamaEraser(new Around());
        PhotoRetouchers.Default = new PhotoRetoucher(new Around());
        PhotoDetailers.Default = new PhotoDetailer();
        PhotoColorizers.Default = null;
        PhotoStylizers.Default = null;
    }

    public void Dispose()
    {
        (PhotoErasers.Default, PhotoRetouchers.Default, PhotoDetailers.Default, PhotoColorizers.Default, PhotoStylizers.Default) = _saved;
        Directory.Delete(_dir, true);
    }

    /// <summary>Fills a hole with the mean of what is around it: as smooth as a fill can be.</summary>
    private sealed class Around : IInpainter
    {
        public int InputSize => 256;

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct)
        {
            var sum = new long[3];
            var n = 0;
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i] == 0)
                {
                    n++;
                    for (var c = 0; c < 3; c++)
                    {
                        sum[c] += image.Data[(i * 3) + c];
                    }
                }
            }

            var data = (byte[])image.Data.Clone();
            for (var i = 0; i < mask.Length * 3; i++)
            {
                if (mask[i / 3] != 0)
                {
                    data[i] = (byte)(sum[i % 3] / Math.Max(1, n));
                }
            }

            return new RgbImage(image.Width, image.Height, data);
        }
    }

    /// <summary>Soft colours with grain of one pixel, which a reduced copy loses, and a red disc.</summary>
    private static byte Value(int x, int y, int c)
    {
        var (dx, dy) = (x - 5000, y - 1200);
        if ((dx * dx) + (dy * dy) < 150 * 150)
        {
            return c == 0 ? (byte)230 : (byte)10;
        }

        var soft = 110 + (30 * Math.Sin(x / 900.0)) + (10 * c);
        var h = (uint)((x * 374761393) + (y * 668265263));
        h = (h ^ (h >> 13)) * 1274126177;
        return (byte)(soft + (int)((h >> 16) % 61) - 30);
    }

    private string Photo()
    {
        var rgba = new byte[W * H * 4];
        Parallel.For(0, H, y =>
        {
            for (var x = 0; x < W; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    rgba[(((y * W) + x) * 4) + c] = Value(x, y, c);
                }
            }
        });
        var path = Path.Combine(_dir, "photo.png");
        PhotoStream.SavePng(new PhotoPixels(W, H, rgba), path);
        return path;
    }

    private static Clip With(string photo, Look look) => new() { Id = "c", Kind = ClipKind.Photo, Source = photo, SourceWidth = W, SourceHeight = H, Duration = 3, Look = look };

    private Task<FullRegion> Part(Clip clip, PixelRect area, int shrink = 1)
    {
        return PhotoPipeline.FullRegionAsync(clip, Output, new Rect((double)area.X / W, (double)area.Y / H, (double)area.W / W, (double)area.H / H), area.W / shrink, area.H / shrink, _dir, null, CancellationToken.None);
    }

    private static EraseOp Removal()
    {
        const int mw = 960;
        const int mh = 200;
        var mask = new byte[mw * mh];
        for (var y = 0; y < mh; y++)
        {
            for (var x = 0; x < mw; x++)
            {
                var (dx, dy) = (((x + 0.5) * 12) - 5000, ((y + 0.5) * 12) - 1200);
                mask[(y * mw) + x] = (dx * dx) + (dy * dy) < 160 * 160 ? (byte)1 : (byte)0;
            }
        }

        return new EraseOp { Id = "e", Mask = MaskOps.Encode(mask), MaskWidth = mw, MaskHeight = mh };
    }

    /// <summary>Mean and grain (how much each pixel differs from the next) of the red channel.</summary>
    private static (double Mean, double Grain) Measure(FullRegion r, PixelRect at)
    {
        double sum = 0, rough = 0;
        for (var y = at.Y; y < at.Bottom; y++)
        {
            for (var x = at.X; x < at.Right; x++)
            {
                var i = (((y - r.Area.Y) * r.Pixels.Width) + x - r.Area.X) * 4;
                sum += r.Pixels.Rgba[i];
                rough += Math.Abs(r.Pixels.Rgba[i] - r.Pixels.Rgba[i + 4]);
            }
        }

        return (sum / (at.W * at.H), rough / (at.W * at.H));
    }

    private static int Changed(FullRegion r, Func<int, int, bool> outside)
    {
        var n = 0;
        for (var y = 0; y < r.Area.H; y++)
        {
            for (var x = 0; x < r.Area.W; x++)
            {
                var i = ((y * r.Area.W) + x) * 4;
                if (outside(x + r.Area.X, y + r.Area.Y) && Enumerable.Range(0, 3).Any(c => r.Pixels.Rgba[i + c] != Value(x + r.Area.X, y + r.Area.Y, c)))
                {
                    n++;
                }
            }
        }

        return n;
    }

    [Fact]
    public async Task ARemovalKeepsThePhotosPixelsAndItsGrain()
    {
        var clip = With(Photo(), new Look { Erase = [Removal()] });
        var part = await Part(clip, new PixelRect(4600, 800, 800, 800));
        Assert.Equal((800, 800), (part.Pixels.Width, part.Pixels.Height));
        Assert.Equal(0, Changed(part, (x, y) => Math.Pow(x - 5000, 2) + Math.Pow(y - 1200, 2) > 290 * 290));

        var hole = Measure(part, new PixelRect(4910, 1110, 180, 180));
        var beside = Measure(part, new PixelRect(4620, 1110, 80, 180));
        Assert.InRange(hole.Mean, beside.Mean - 15, beside.Mean + 15);
        Assert.InRange(hole.Grain / beside.Grain, 0.6, 1.3);

        // what the person accepted is what comes out: reduced again, it is the preview
        var stages = new PhotoStages();
        var plain = await PhotoPipeline.WorkPhotoAsync(clip.Source, _dir, default);
        var accepted = await PhotoPipeline.EnhanceAsync(clip, plain, Output, null, null, null, "t", _dir, _ => { }, default, stages);
        Assert.True(stages.Erased != plain);
        var seen = PhotoStream.Read(accepted.Path, new PixelRect(1600, 336, 128, 128), 128, 128);
        var again = await Part(clip, new PixelRect(4800, 1008, 384, 384), 3);
        Assert.InRange(LargestStep(seen, again.Pixels, 16), 0, 4);
    }

    /// <summary>The biggest difference between the two pictures once each square of <paramref name="side"/> pixels is one colour (the grain is not the same grain, the picture is).</summary>
    private static double LargestStep(PhotoPixels a, PhotoPixels b, int side)
    {
        double worst = 0;
        for (var y = 0; y + side <= a.Height; y += side)
        {
            for (var x = 0; x + side <= a.Width; x += side)
            {
                for (var c = 0; c < 3; c++)
                {
                    double d = 0;
                    for (var j = 0; j < side * side; j++)
                    {
                        var i = ((((y + (j / side)) * a.Width) + x + (j % side)) * 4) + c;
                        d += a.Rgba[i] - b.Rgba[i];
                    }

                    worst = Math.Max(worst, Math.Abs(d / (side * side)));
                }
            }
        }

        return worst;
    }

    [Fact]
    public async Task PartsAskedForOneByOneMeet()
    {
        var clip = With(Photo(), new Look { Erase = [Removal()] });
        var whole = await Part(clip, new PixelRect(4800, 1000, 400, 400), 2);
        var right = await Part(clip, new PixelRect(5000, 1000, 200, 400), 2);
        for (var y = 0; y < 200; y++)
        {
            Assert.True(whole.Pixels.Rgba.AsSpan(((y * 200) + 100) * 4, 400).SequenceEqual(right.Pixels.Rgba.AsSpan(y * 400, 400)), $"row {y}");
        }
    }

    [Fact]
    public async Task HealAndCloneWorkAtThePhotosOwnSize()
    {
        var photo = Photo();
        // the disc is bigger than the brush: the clone copies plain grain over a place of plain grain
        var clone = new SpotOp { Kind = "clone", Points = [new CurvePoint(2000.5 / W, 600.5 / H)], Source = new CurvePoint(2600.5 / W, 900.5 / H), Radius = 60.0 / W, Feather = 0 };
        var copied = await Part(With(photo, new Look { Spots = [clone] }), new PixelRect(1900, 500, 200, 200));
        for (var y = 570; y < 630; y += 7)
        {
            for (var x = 1970; x < 2030; x += 7)
            {
                var i = (((y - 500) * 200) + x - 1900) * 4;
                Assert.Equal(Value(x + 600, y + 300, 1), copied.Pixels.Rgba[i + 1]);
            }
        }

        Assert.Equal(0, Changed(copied, (x, y) => Math.Pow(x - 2000, 2) + Math.Pow(y - 600, 2) > 70 * 70));

        var heal = new SpotOp { Kind = "heal", Points = [new CurvePoint(3000.5 / W, 600.5 / H)], Radius = 60.0 / W };
        var healed = await Part(With(photo, new Look { Spots = [heal] }), new PixelRect(2900, 500, 200, 200));
        var inside = Measure(healed, new PixelRect(2975, 575, 50, 50));
        var beside = Measure(healed, new PixelRect(2905, 505, 190, 20));
        Assert.InRange(inside.Grain / beside.Grain, 0.8, 1.2);
        Assert.InRange(inside.Mean, beside.Mean - 10, beside.Mean + 10);
    }

    /// <summary>Puts one colour over the light of the picture, as the colouriser does.</summary>
    private sealed class Tint : IPhotoColorizer
    {
        public bool Available => true;

        public Task<NormalizedAsset> ColorizeAsync(NormalizedAsset source, double amount, string cacheDir, CancellationToken ct)
        {
            var image = ImageLoader.Load(source.Path, 8192);
            var data = new byte[image.Data.Length];
            for (var i = 0; i < data.Length; i += 3)
            {
                var light = image.Luma((i / 3) % image.Width, i / 3 / image.Width);
                (data[i], data[i + 1], data[i + 2]) = ((byte)Math.Min(255, light + 30), (byte)light, (byte)Math.Max(0, light - 40));
            }

            var path = Path.Combine(cacheDir, "tint.png");
            FaceRestorer.SavePng(new RgbImage(image.Width, image.Height, data), path);
            return Task.FromResult(source with { Path = path });
        }
    }

    [Fact]
    public async Task ColourIsPutOverTheFineDetailOfThePhoto()
    {
        var photo = Photo();
        var plain = await Part(With(photo, new Look()), new PixelRect(7000, 300, 300, 300));
        PhotoColorizers.Default = new Tint();
        var part = await Part(With(photo, new Look { Colorize = true }), new PixelRect(7000, 300, 300, 300));
        var at = new PixelRect(7010, 310, 250, 250);
        Assert.InRange(Measure(part, at).Grain / Measure(plain, at).Grain, 0.4, 1.1);
        double red = 0, blue = 0;
        for (var i = 0; i < part.Pixels.Rgba.Length; i += 4)
        {
            red += part.Pixels.Rgba[i];
            blue += part.Pixels.Rgba[i + 2];
        }

        Assert.True((red - blue) / (300 * 300) is > 60 and < 80, $"{red / 90000} {blue / 90000} {Measure(plain, at)}");
    }

    /// <summary>The most managed memory alive while something runs.</summary>
    private static async Task<long> MostAlive(Func<Task> work)
    {
        var start = GC.GetTotalMemory(true);
        long most = 0;
        var task = Task.Run(work);
        while (!task.IsCompleted)
        {
            most = Math.Max(most, GC.GetTotalMemory(true) - start);
            await Task.WhenAny(task, Task.Delay(15));
        }

        await task;
        return most;
    }

    [Fact]
    public async Task TheMemoryDoesNotGrowWithEachStepNorHoldTheWholePhoto()
    {
        var photo = Photo();
        var erase = Removal();
        SpotOp Heal(int x, int y) => new() { Kind = "heal", Points = [new CurvePoint((double)x / W, (double)y / H)], Radius = 60.0 / W };
        var area = new PixelRect(4900, 1100, 200, 200);
        var one = With(photo, new Look { Erase = [erase] });
        PhotoColorizers.Default = new Tint();
        var many = With(photo, new Look { Erase = [erase], Colorize = true, Spots = [Heal(5400, 1300), Heal(5450, 1500), Heal(5600, 1400), Heal(5700, 1600)] });

        // the steps on the reduced photo first: what is measured is the photo at its own size
        foreach (var clip in new[] { one, many })
        {
            await PhotoPipeline.BuildPreviewAsync(clip, Output, _dir, _ => { }, default);
        }

        var first = await MostAlive(() => Part(one, area));
        var all = await MostAlive(() => Part(many, area));
        const long whole = (long)W * H * 4;
        Assert.True(first < whole && all < whole, $"{first / 1e6:F0} and {all / 1e6:F0} MB of {whole / 1e6:F0}");
        // the colour holds the reduced photo before and after it; each spot, nothing that stays
        Assert.True(all < first + (60 << 20), $"{first / 1e6:F0} MB with one step, {all / 1e6:F0} with six");
    }

    [Fact]
    public async Task APhotoWithoutChangesIsTheFileItself()
    {
        var part = await Part(With(Photo(), new Look { Contrast = 0.3 }), new PixelRect(4900, 1100, 300, 200));
        Assert.Equal(0, Changed(part, (_, _) => true));
    }
}
