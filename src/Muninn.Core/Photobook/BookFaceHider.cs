using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>
/// Hides the faces a scene hides in the film («Difuminar caras») on its printed picture, with the same style and strength as the renderer's face
/// shader (renderer/src/faceBlur.ts): a strong blur, big square pixels or a flat block of the face's average colour, inside an ellipse.
/// </summary>
public static class BookFaceHider
{
    /// <summary>Draws the hidden faces over <paramref name="bitmap"/> (the picture as decoded, upright, before the look turns or crops it).</summary>
    public static void Apply(SKBitmap bitmap, BookFaceHide? hide)
    {
        if (hide is null || hide.Masks.Count == 0 || bitmap.Width < 2 || bitmap.Height < 2)
        {
            return;
        }

        var strength = Math.Clamp(hide.Strength, 0.1, 1.0);
        using var original = SKImage.FromBitmap(bitmap.Copy());
        using var canvas = new SKCanvas(bitmap);
        foreach (var mask in hide.Masks)
        {
            var rx = (float)(mask.Rx * bitmap.Width);
            var ry = (float)(mask.Ry * bitmap.Height);
            if (rx < 1 || ry < 1)
            {
                continue;
            }

            var oval = new SKRect((float)(mask.X * bitmap.Width) - rx, (float)(mask.Y * bitmap.Height) - ry, (float)(mask.X * bitmap.Width) + rx, (float)(mask.Y * bitmap.Height) + ry);
            var area = SKRectI.Ceiling(oval);
            area.Intersect(new SKRectI(0, 0, bitmap.Width, bitmap.Height));
            if (area.Width < 1 || area.Height < 1)
            {
                continue;
            }

            using var path = new SKPath();
            path.AddOval(oval);
            canvas.Save();
            canvas.ClipPath(path, SKClipOperation.Intersect, true);
            switch (hide.Style)
            {
                case FaceBlurStyle.Pixelate:
                    Pixelate(canvas, original, area, rx, strength);
                    break;
                case FaceBlurStyle.Block:
                    Block(canvas, original, area);
                    break;
                default:
                    Blur(canvas, original, area, Math.Min(rx, ry), strength);
                    break;
            }

            canvas.Restore();
        }

        canvas.Flush();
    }

    private static void Blur(SKCanvas canvas, SKImage original, SKRectI area, float radius, double strength)
    {
        var sigma = (float)Math.Max(2.0, radius * (0.3 + (0.7 * strength)) * 0.5);
        // the blur reads around the face too, as the shader's wide taps do
        var reach = (int)Math.Ceiling(sigma * 3);
        var source = SKRectI.Inflate(area, reach, reach);
        source.Intersect(new SKRectI(0, 0, original.Width, original.Height));
        using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = filter };
        canvas.DrawImage(original, SKRect.Create(source.Left, source.Top, source.Width, source.Height), SKRect.Create(source.Left, source.Top, source.Width, source.Height), new SKSamplingOptions(SKFilterMode.Linear), paint);
    }

    private static void Pixelate(SKCanvas canvas, SKImage original, SKRectI area, float rx, double strength)
    {
        var cells = 11.0 + ((3.0 - 11.0) * strength);
        var cell = Math.Max(2.0, 2.0 * rx / cells);
        var w = Math.Max(1, (int)Math.Round(area.Width / cell));
        var h = Math.Max(1, (int)Math.Round(area.Height / cell));
        using var small = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        small.Canvas.DrawImage(original, SKRect.Create(area.Left, area.Top, area.Width, area.Height), SKRect.Create(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var cellsImage = small.Snapshot();
        canvas.DrawImage(cellsImage, SKRect.Create(0, 0, w, h), SKRect.Create(area.Left, area.Top, area.Width, area.Height), new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private static void Block(SKCanvas canvas, SKImage original, SKRectI area)
    {
        using var one = SKSurface.Create(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        one.Canvas.DrawImage(original, SKRect.Create(area.Left, area.Top, area.Width, area.Height), SKRect.Create(0, 0, 1, 1), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var pixel = one.Snapshot();
        using var bitmap = SKBitmap.FromImage(pixel);
        canvas.DrawColor(bitmap.GetPixel(0, 0).WithAlpha(255), SKBlendMode.SrcOver);
    }
}
