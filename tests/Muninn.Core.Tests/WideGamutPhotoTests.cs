using Muninn.Core.Media;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>
/// A Display P3 photo (every recent phone) keeps its saturation: the normaliser converts it to sRGB, the space the renderer reads its files in
/// (review 04, I7). The editor proxy (JPEG) and the export file (PNG) come out of the same conversion, so the preview and the export agree.
/// </summary>
public sealed class WideGamutPhotoTests : IDisposable
{
    private static readonly SKColor P3Colour = new(200, 90, 80);
    private readonly string _dir = Directory.CreateTempSubdirectory("muninn-p3-").FullName;

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private static SKColorSpace DisplayP3 => SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);

    /// <summary>A flat picture whose numbers are <see cref="P3Colour"/> in Display P3, with the P3 profile embedded as a phone writes it.</summary>
    private string P3Photo(string name, SKEncodedImageFormat format)
    {
        var info = new SKImageInfo(320, 240, SKColorType.Rgba8888, SKAlphaType.Opaque, DisplayP3);
        using var bitmap = new SKBitmap(info);
        Fill(bitmap, P3Colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 95);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>Writes the numbers as they are (Erase would take the colour as sRGB and convert it into the bitmap's space).</summary>
    private static void Fill(SKBitmap bitmap, SKColor raw)
    {
        var pixels = bitmap.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = raw.Red;
            pixels[i + 1] = raw.Green;
            pixels[i + 2] = raw.Blue;
            pixels[i + 3] = 255;
        }
    }

    /// <summary>The same colour as Skia converts it to sRGB: what any colour-managed viewer shows.</summary>
    private static SKColor InSrgb(SKColor p3)
    {
        using var source = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Opaque, DisplayP3));
        Fill(source, p3);
        using var target = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()));
        using (var canvas = new SKCanvas(target))
        {
            canvas.DrawBitmap(source, 0, 0);
        }

        return target.GetPixel(0, 0);
    }

    /// <summary>The numbers stored in the file, read without any colour conversion (what the renderer does with <c>colorSpaceConversion: 'none'</c>).</summary>
    private static SKColor RawCentre(string path)
    {
        using var codec = SKCodec.Create(path);
        using var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
    }

    private static void Near(SKColor expected, SKColor actual, int tolerance)
    {
        Assert.True(Math.Abs(expected.Red - actual.Red) <= tolerance && Math.Abs(expected.Green - actual.Green) <= tolerance && Math.Abs(expected.Blue - actual.Blue) <= tolerance, $"expected {expected}, got {actual}");
    }

    [Theory]
    [InlineData("p3.png", SKEncodedImageFormat.Png)]
    [InlineData("p3.jpg", SKEncodedImageFormat.Jpeg)]
    public void ADisplayP3PhotoIsWrittenInSrgbWithItsSaturation(string name, SKEncodedImageFormat format)
    {
        var source = P3Photo(name, format);
        var expected = InSrgb(P3Colour);
        // the test colour is one whose sRGB numbers differ clearly from its P3 numbers (more red, less green)
        Assert.True(expected.Red - P3Colour.Red >= 8 && P3Colour.Green - expected.Green >= 8, $"{expected}");

        var png = Path.Combine(_dir, name + ".out.png");
        var jpg = Path.Combine(_dir, name + ".out.jpg");
        Assert.True(SkiaPhotoResizer.TryWrite(source, new[] { (4000, png) }, jpeg: false));
        Assert.True(SkiaPhotoResizer.TryWrite(source, new[] { (160, jpg) }, jpeg: true));

        var tolerance = format == SKEncodedImageFormat.Jpeg ? 4 : 1;
        // the export file and the editor proxy carry the converted numbers, so the renderer shows the same colour in both
        Near(expected, RawCentre(png), tolerance);
        Near(expected, RawCentre(jpg), tolerance + 3);
    }

    [Fact]
    public void AnUntaggedPhotoIsTakenAsSrgbAndKeepsItsNumbers()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(64, 48, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(P3Colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var source = Path.Combine(_dir, "plain.png");
        File.WriteAllBytes(source, data.ToArray());
        var output = Path.Combine(_dir, "plain.out.png");
        Assert.True(SkiaPhotoResizer.TryWrite(source, new[] { (4000, output) }, jpeg: false));
        Near(P3Colour, RawCentre(output), 0);
    }
}
