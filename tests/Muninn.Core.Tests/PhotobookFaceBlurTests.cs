using Muninn.Core.Model;
using Muninn.Core.Photobook;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>A printed page never shows a face the film hides («Difuminar caras»): the book carries the faces and hides them on the picture.</summary>
public sealed class PhotobookFaceBlurTests
{
    private static FaceBlurSpec Hiding(FaceBlurStyle style, params FaceTrackData[] tracks)
    {
        return new FaceBlurSpec
        {
            Style = style,
            Strength = 0.8,
            Margin = 0,
            Analysis = new FaceAnalysisData { Seconds = 10, Persons = new List<FacePerson> { new() { Id = "p1", Sightings = 3 } }, Tracks = tracks.ToList() },
        };
    }

    private static FaceTrackData Track(string id, params FaceKey[] keys)
    {
        return new FaceTrackData { Id = id, PersonId = "p1", Keys = keys.ToList() };
    }

    private static Film FilmOf(params Clip[] clips)
    {
        return new Film { Id = "f1", Name = "Caras", Tracks = new FilmTracks { Visual = clips.ToList() } };
    }

    [Fact]
    public void APhotoThatHidesAFaceCarriesItIntoTheBook()
    {
        var photo = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/m/child.jpg", SourceWidth = 2000, SourceHeight = 1500, Duration = 4, FaceBlur = Hiding(FaceBlurStyle.Pixelate, Track("t1", new FaceKey(0, 0.4, 0.3, 0.1, 0.2))) };
        var plain = new Clip { Id = "c2", Kind = ClipKind.Photo, Source = "/m/b.jpg", SourceWidth = 2000, SourceHeight = 1500, Duration = 4 };
        var removed = photo with { Id = "c3", FaceBlur = photo.FaceBlur! with { Removed = new List<string> { "t1" } } };
        var film = FilmOf(photo, plain, removed);
        var input = BookInputBuilder.Build(new Project { Films = new List<Film> { film } }, film, new Dictionary<string, PhotoFacts>());

        var hide = input.Photos["c1"].Hide;
        Assert.NotNull(hide);
        Assert.Equal(FaceBlurStyle.Pixelate, hide!.Style);
        var mask = Assert.Single(hide.Masks);
        Assert.Equal(0.4, mask.X, 3);
        Assert.Equal(0.3, mask.Y, 3);
        // the ellipse is roomier than the face box (hair, chin), as in the film
        Assert.True(mask.Rx > 0.05 && mask.Ry > 0.1);
        Assert.Null(input.Photos["c2"].Hide);
        Assert.Null(input.Photos["c3"].Hide);
    }

    [Fact]
    public void AVideoStillHidesTheFacesOfItsOwnMomentOrOfTheWholeStretchWhenTheMomentIsUnknown()
    {
        // one face on screen from 0 to 2 s of the source, another from 6 to 8 s
        var early = Track("t1", new FaceKey(0, 0.2, 0.5, 0.1, 0.1), new FaceKey(2, 0.25, 0.5, 0.1, 0.1));
        var late = Track("t2", new FaceKey(6, 0.8, 0.5, 0.1, 0.1), new FaceKey(8, 0.75, 0.5, 0.1, 0.1));
        var video = new Clip { Id = "v1", Kind = ClipKind.Video, Source = "/m/v.mp4", In = 0, Duration = 8, FaceBlur = Hiding(FaceBlurStyle.Blur, early, late) };
        var film = FilmOf(video);
        var project = new Project { Films = new List<Film> { film } };
        PhotoFacts Still(double? at) => new() { StillPath = "/cache/still.jpg", StillAt = at, Width = 1920, Height = 1080 };

        var atSeven = BookInputBuilder.Build(project, film, new Dictionary<string, PhotoFacts> { [BookInputBuilder.FactsKey(video)] = Still(7) }).Photos["v1"].Hide!;
        var mask = Assert.Single(atSeven.Masks);
        Assert.Equal(0.775, mask.X, 3);

        var unknown = BookInputBuilder.Build(project, film, new Dictionary<string, PhotoFacts> { [BookInputBuilder.FactsKey(video)] = Still(null) }).Photos["v1"].Hide!;
        Assert.Contains(unknown.Masks, m => m.X < 0.3);
        Assert.Contains(unknown.Masks, m => m.X > 0.7);

        // a moment with no face on screen hides nothing
        Assert.Null(BookInputBuilder.Build(project, film, new Dictionary<string, PhotoFacts> { [BookInputBuilder.FactsKey(video)] = Still(4) }).Photos["v1"].Hide);
    }

    [Fact]
    public void ATurnedVideoTurnsItsFacesWithTheStill()
    {
        // the still is taken out turned like the film shows it, so the face moves with it: (x, y) -> (1 - y, x) for 90 degrees
        var video = new Clip { Id = "v1", Kind = ClipKind.Video, Source = "/m/v.mp4", Duration = 4, Video = new VideoEdit { Rotate = 90 }, FaceBlur = Hiding(FaceBlurStyle.Block, Track("t1", new FaceKey(1, 0.2, 0.3, 0.1, 0.2))) };
        var film = FilmOf(video);
        var hide = BookInputBuilder.Build(new Project { Films = new List<Film> { film } }, film, new Dictionary<string, PhotoFacts> { [BookInputBuilder.FactsKey(video)] = new() { StillPath = "/s.jpg", StillAt = 1, Width = 1080, Height = 1920 } }).Photos["v1"].Hide!;
        var mask = Assert.Single(hide.Masks);
        Assert.Equal(0.7, mask.X, 3);
        Assert.Equal(0.2, mask.Y, 3);
        Assert.True(mask.Rx > mask.Ry);
    }

    private static SKBitmap Checkerboard(int w, int h)
    {
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                bitmap.SetPixel(x, y, ((x / 4) + (y / 4)) % 2 == 0 ? SKColors.White : SKColors.Black);
            }
        }

        return bitmap;
    }

    private static double Spread(SKBitmap b, int x0, int y0, int size)
    {
        var values = new List<double>();
        for (var y = y0; y < y0 + size; y++)
        {
            for (var x = x0; x < x0 + size; x++)
            {
                values.Add(b.GetPixel(x, y).Red);
            }
        }

        var mean = values.Average();
        return Math.Sqrt(values.Average(v => (v - mean) * (v - mean)));
    }

    [Theory]
    [InlineData(FaceBlurStyle.Blur)]
    [InlineData(FaceBlurStyle.Pixelate)]
    [InlineData(FaceBlurStyle.Block)]
    public void TheFaceIsHiddenOnThePictureAndTheRestIsUntouched(FaceBlurStyle style)
    {
        using var bitmap = Checkerboard(400, 300);
        var before = Spread(bitmap, 190, 140, 20);
        BookFaceHider.Apply(bitmap, new BookFaceHide { Style = style, Strength = 0.8, Masks = new List<BookFaceMask> { new(0.5, 0.5, 0.15, 0.2) } });

        // the 4-pixel checks of the face are gone (blurred flat, cells larger than the checks, or one colour)
        Assert.True(Spread(bitmap, 190, 140, 20) < before * 0.35, $"{style}: {Spread(bitmap, 190, 140, 20):F1} vs {before:F1}");
        // outside the ellipse the picture is exactly as it was
        using var untouched = Checkerboard(400, 300);
        for (var y = 0; y < 300; y += 7)
        {
            for (var x = 0; x < 40; x += 3)
            {
                Assert.Equal(untouched.GetPixel(x, y), bitmap.GetPixel(x, y));
            }
        }
    }

    [Fact]
    public void NothingToHideLeavesThePictureAsItIs()
    {
        using var bitmap = Checkerboard(64, 64);
        using var copy = Checkerboard(64, 64);
        BookFaceHider.Apply(bitmap, null);
        BookFaceHider.Apply(bitmap, new BookFaceHide());
        Assert.Equal(copy.Bytes, bitmap.Bytes);
    }
}
