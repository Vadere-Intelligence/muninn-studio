using Muninn.Core.Looks;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>The pixels of a photo a scene gets: what its frames can show, at the closest moment too.</summary>
public sealed class PhotoFramingTests : IDisposable
{
    private const int W = 16320;
    private const int H = 12240;

    private static readonly OutputSettings Hd = new() { Width = 1920, Height = 1080 };
    private static readonly OutputSettings Uhd = new() { Width = 3840, Height = 2160 };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-framing-" + Guid.NewGuid().ToString("N"));

    public PhotoFramingTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestFiles.DeleteDirectory(_dir);

    private static Clip Photo(KenBurns? camera = null, Look? look = null, FitMode fit = FitMode.Cover, string source = "a.jpg", int w = W, int h = H) =>
        new() { Id = "c", Kind = ClipKind.Photo, Source = source, SourceWidth = w, SourceHeight = h, Duration = 4, Fit = fit, KenBurns = camera, Look = look };

    private static KenBurns To(double x, double y, double size) => new() { From = new Rect(0, 0, 1, 1), To = new Rect(x, y, size, size), Easing = Easing.Linear };

    [Fact]
    public void AStillSceneShowsAFramesWorthOfPixels()
    {
        var cover = PhotoFraming.Of(Photo(), Hd, W, H, 100, 25);
        Assert.Equal(1920.0 / W, cover.Scale, 6);
        Assert.Equal((0, 0.125, 1, 0.75), (cover.Region.X, cover.Region.Y, cover.Region.W, cover.Region.H));

        var contain = PhotoFraming.Of(Photo(fit: FitMode.ContainBlur), Hd, W, H, 100, 25);
        Assert.Equal(1080.0 / H, contain.Scale, 6);
        Assert.Equal((0, 0, 1, 1), (contain.Region.X, contain.Region.Y, contain.Region.W, contain.Region.H));
    }

    [Fact]
    public void TheCropTheTurnAndTheCameraCount()
    {
        var cropped = PhotoFraming.Of(Photo(look: new Look { Crop = new Rect(0.5, 0.5, 0.25, 0.25) }), Hd, W, H, 100, 25);
        Assert.Equal(4 * 1920.0 / W, cropped.Scale, 6);
        Assert.InRange(cropped.Region.X, 0.499, 0.501);
        Assert.InRange(cropped.Region.W, 0.249, 0.251);

        // a quarter turn to the right: the left of what is seen is the bottom of the photo
        var turned = PhotoFraming.Of(Photo(look: new Look { Rotate = 90, Crop = new Rect(0, 0, 0.25, 1) }), Hd, W, H, 100, 25);
        Assert.InRange(turned.Region.Y, 0.749, 0.751);

        var close = PhotoFraming.Of(Photo(To(0.4, 0.4, 0.2)), Hd, W, H, 100, 25);
        Assert.Equal(5 * 1920.0 / W, close.Scale, 5);
        Assert.InRange(close.Region.W, 0.999, 1);
        var end = PhotoFraming.Of(Photo(To(0.4, 0.4, 0.2)), Hd, W, H, 100, 25, 99);
        Assert.Equal((0.4, 0.2), (Math.Round(end.Region.X, 4), Math.Round(end.Region.W, 4)));
    }

    [Fact]
    public void ACameraThatClosesInGetsPartsThatLoseNothing()
    {
        foreach (var (output, size) in new[] { (Hd, 0.2), (Uhd, 0.2), (Uhd, 0.5), (Hd, 0.1) })
        {
            var clip = Photo(To(0.45, 0.4, size));
            var stretches = PhotoScenes.Stretches(clip, output, W, H, 3840, 100, 25);
            Assert.All(stretches, s => Assert.Equal(1, s.Lost, 3));
            Assert.All(stretches.Where(s => !s.Enough), s => Assert.InRange(Math.Max(s.Width, s.Height), 1, PhotoScenes.MaxPartSide));
            Assert.Equal(0, stretches[0].From);
            for (var frame = 0; frame < 100; frame++)
            {
                // every frame finds a photo pixel for each of its own, or the photo's own pixels when it has no more
                var now = PhotoFraming.Of(clip, output, W, H, 100, 25, frame, frame);
                var s = stretches.Last(x => x.From <= frame);
                var density = s.Enough ? 3840.0 / W : (double)s.Width / s.Area.W;
                Assert.True(density >= Math.Min(1, now.Scale) * 0.95, $"frame {frame}: {density:F3} for {now.Scale:F3}");
                if (!s.Enough)
                {
                    Assert.True(s.Area.X <= (now.Region.X * W) + 1 && s.Area.Right >= ((now.Region.X + now.Region.W) * W) - 1, $"frame {frame} is inside its part");
                    Assert.True(s.Area.Y <= (now.Region.Y * H) + 1 && s.Area.Bottom >= ((now.Region.Y + now.Region.H) * H) - 1, $"frame {frame} is inside its part");
                }
            }
        }
    }

    [Fact]
    public void AnOrdinaryPhotoNeedsNoPart()
    {
        Assert.All(PhotoScenes.Stretches(Photo(To(0.05, 0.05, 0.9), w: 4000, h: 3000), Hd, 4000, 3000, 2176, 100, 25), s => Assert.True(s.Enough));
    }

    [Fact]
    public void APictureIsWrittenAlsoToANameWithoutAFolder()
    {
        var name = $"muninn-{Guid.NewGuid():N}.png";
        try
        {
            PhotoStream.SavePng(new PhotoPixels(2, 1, [255, 0, 0, 255, 0, 255, 0, 255]), name);
            Assert.Equal((2, 1), PhotoStream.UprightSize(Path.GetFullPath(name)));
        }
        finally
        {
            File.Delete(name);
        }
    }

    [Fact]
    public async Task TheSceneCarriesItsPartsToThePlan()
    {
        // fine stripes: only a part at the photo's own size can hold them
        const int w = 6000;
        const int h = 4000;
        var rgba = new byte[w * h * 4];
        var stripes = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(rgba.AsSpan());
        for (var i = 0; i < stripes.Length; i++)
        {
            stripes[i] = (i % w & 1) == 0 ? 0xFF202020 : 0xFFE0E0E0;
        }

        var source = Path.Combine(_dir, "stripes.png");
        PhotoStream.SavePng(new PhotoPixels(w, h, rgba), source);

        var clip = Photo(To(0.35, 0.35, 0.3), source: source, w: w, h: h);
        var made = await PhotoScenes.PrepareAsync(clip, Hd, 100, 25, new RenderOptions { OutputPath = "x.mp4", PhotoEnhancer = null }, "f", _dir, _ => { }, default);
        Assert.Equal(3840, made.Asset.Width);
        var last = made.Detail;
        while (last?.Next is { } next)
        {
            last = next;
        }

        Assert.NotNull(last);
        Assert.True(last.Width >= last.Region.W * w * 0.99, "the closest part has the photo's own pixels");
        Assert.True(new FileInfo(last.Asset).Length < last.Width * last.Height * 3L / 2, "the part is packed: a 4K film has one for each scene");
        var part = PhotoStream.Read(last.Asset, new(0, 0, last.Width, last.Height), last.Width, last.Height);
        var row = part.Height / 2 * part.Width * 4;
        Assert.InRange(Enumerable.Range(0, 200).Average(i => Math.Abs(part.Rgba[row + (i * 4)] - part.Rgba[row + (i * 4) + 4])), 150, 255);

        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = [clip] } };
        var plan = TimelineResolver.Resolve(film, Hd, _ => new ResolvedAsset(made.Asset.Path, made.Asset.Width, made.Asset.Height) { Detail = made.Detail });
        Assert.Contains("\"photoWidth\": 6000", ProjectJson.Serialize(plan));
        var again = await PhotoScenes.PrepareAsync(clip, Hd, 100, 25, new RenderOptions { OutputPath = "x.mp4", PhotoEnhancer = null }, "f", _dir, l => Assert.Fail(l), default);
        Assert.Equal(made.Detail, again.Detail);
    }
}
