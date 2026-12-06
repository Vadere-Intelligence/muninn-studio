using Muninn.Core.Localization;
using SkiaSharp;

namespace Muninn.Core.Covers;

public sealed record ExportOutcome(string Path, IReadOnlyList<string> Warnings, long Bytes);

/// <summary>Writes covers to files: a print PDF at true size (3 mm bleed, crop marks and fold guides on request), a PNG, the thumbnail as JPG or PNG.</summary>
public static class CoverExporter
{
    private const float Pt = 72f / 25.4f;

    /// <summary>Margin outside the bleed that holds the crop marks.</summary>
    public const double MarkMarginMm = 6;
    private static readonly DateTime FixedDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static ExportOutcome Pdf(CoverDesign design, CoverFormat format, CoverOptions? options, string path, bool marks, CoverGeo? geo = null, int imageDpi = 300)
    {
        var spec = CoverFormats.Get(format, options);
        if (spec.IsScreen)
        {
            throw new ArgumentException("The thumbnail is a picture, not a print.", nameof(format));
        }

        var isSheet = format == CoverFormat.DiscLabelSheet;
        var withMarks = marks && !isSheet && format != CoverFormat.DiscPrint;
        var bleed = isSheet ? 0 : spec.BleedMm;
        var margin = withMarks ? MarkMarginMm : 0;
        var pageW = spec.TrimW + (2 * (bleed + margin));
        var pageH = spec.TrimH + (2 * (bleed + margin));
        var settings = new RenderSettings { PixelsPerUnit = imageDpi / 25.4, Print = true, TargetDpi = 300, Geo = geo };
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var part = PartOf(path);
        try
        {
            using (var images = new CoverImageCache())
            using (var stream = File.Create(part))
            {
                var meta = new SKDocumentPdfMetadata { Title = design.Title, Creator = "Muninn", Producer = "Muninn", Creation = FixedDate, Modified = FixedDate, RasterDpi = imageDpi, EncodingQuality = 92 };
                using var pdf = SKDocument.CreatePdf(stream, meta);
                using var canvas = pdf.BeginPage((float)pageW * Pt, (float)pageH * Pt);
                canvas.Scale(Pt);
                canvas.Translate((float)(bleed + margin), (float)(bleed + margin));
                CoverRenderer.DrawArt(canvas, design, spec, images, settings, bleed: true);
                if (withMarks)
                {
                    DrawMarks(canvas, spec);
                }
                else if (isSheet)
                {
                    DrawCutGuides(canvas, spec);
                }

                pdf.EndPage();
                pdf.Close();
            }

            File.Move(part, path, true);
        }
        finally
        {
            DeleteQuietly(part);
        }

        return new ExportOutcome(path, settings.Warnings, new FileInfo(path).Length);
    }

    /// <summary>A temporary name next to the export: a failure halfway never truncates an earlier export of the same name.</summary>
    private static string PartOf(string path)
    {
        return path + ".part";
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var part = PartOf(path);
        try
        {
            File.WriteAllBytes(part, bytes);
            File.Move(part, path, true);
        }
        finally
        {
            DeleteQuietly(part);
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // left behind; the next export of the same name overwrites it
        }
    }

    public static ExportOutcome Png(CoverDesign design, CoverFormat format, CoverOptions? options, string path, int dpi = 300, bool bleed = true, bool guides = false, CoverGeo? geo = null)
    {
        var spec = CoverFormats.Get(format, options);
        var settings = new RenderSettings { PixelsPerUnit = spec.IsScreen ? 1 : dpi / 25.4, MaxImagePx = spec.IsScreen ? 3000 : 6000, Print = !spec.IsScreen, TargetDpi = 300, Geo = geo };
        using var bitmap = Render(design, spec, settings, spec.IsScreen ? 1f : dpi / 25.4f, bleed, guides);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        WriteAtomically(path, data.ToArray());
        return new ExportOutcome(path, settings.Warnings, new FileInfo(path).Length);
    }

    /// <summary>The thumbnail as JPG (quality lowered until it is under 2 MB) or PNG. A PNG over 2 MB is kept and reported.</summary>
    public static ExportOutcome Thumbnail(CoverDesign design, string path, bool jpeg = true, CoverGeo? geo = null)
    {
        var spec = CoverFormats.Get(CoverFormat.YouTube);
        var settings = new RenderSettings { PixelsPerUnit = 1, MaxImagePx = 3000, Print = false, Geo = geo };
        using var bitmap = Render(design, spec, settings, 1f, false, false);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        using var image = SKImage.FromBitmap(bitmap);
        var warnings = new List<string>();
        byte[] bytes;
        if (jpeg)
        {
            var quality = 94;
            do
            {
                using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
                bytes = data.ToArray();
                quality -= 6;
            }
            while (bytes.Length > CoverFormats.YouTubeMaxBytes && quality > 40);
        }
        else
        {
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            bytes = data.ToArray();
            if (bytes.Length > CoverFormats.YouTubeMaxBytes)
            {
                warnings.Add(Loc.For(design.Lang, "covers.warn.pngTooBig", ("mb", (bytes.Length / 1_000_000.0).ToString("0.0", Loc.CultureFor(design.Lang)))));
            }
        }

        WriteAtomically(path, bytes);
        return new ExportOutcome(path, warnings, bytes.Length);
    }

    /// <summary>A PNG of the finished (trimmed) piece for the screen, <paramref name="maxSide"/> pixels on its long side.</summary>
    public static (byte[] Png, IReadOnlyList<string> Warnings) Preview(CoverDesign design, CoverFormat format, CoverOptions? options, int maxSide, CoverGeo? geo = null, bool guides = false)
    {
        var spec = CoverFormats.Get(format, options);
        var scale = maxSide / (float)Math.Max(spec.TrimW, spec.TrimH);
        var settings = new RenderSettings { PixelsPerUnit = spec.IsScreen ? scale : scale, MaxImagePx = Math.Max(512, maxSide * 2), Print = !spec.IsScreen, TargetDpi = 300, Geo = geo };
        using var bitmap = Render(design, spec, settings, scale, false, guides);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return (data.ToArray(), settings.Warnings);
    }

    private static SKBitmap Render(CoverDesign design, FormatSpec spec, RenderSettings settings, float pixelsPerUnit, bool bleed, bool guides)
    {
        var b = bleed ? (float)spec.BleedMm : 0f;
        var w = (int)Math.Round(((float)spec.TrimW + (2 * b)) * pixelsPerUnit);
        var h = (int)Math.Round(((float)spec.TrimH + (2 * b)) * pixelsPerUnit);
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var images = new CoverImageCache();
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(spec.Format == CoverFormat.DiscLabelSheet ? SKColors.White : SKColors.Transparent);
        canvas.Scale(pixelsPerUnit);
        canvas.Translate(b, b);
        CoverRenderer.DrawArt(canvas, design, spec, images, settings, bleed);
        if (guides)
        {
            DrawFolds(canvas, spec, b);
        }

        return bitmap;
    }

    /// <summary>Crop marks in the margin around the bleed and a tick at each fold, both at top and bottom.</summary>
    public static void DrawMarks(SKCanvas canvas, FormatSpec spec)
    {
        using var paint = new SKPaint { Color = SKColors.Black, StrokeWidth = 0.1f, IsAntialias = true, Style = SKPaintStyle.Stroke };
        var b = (float)spec.BleedMm;
        var gap = b + 1f;
        var len = (float)MarkMarginMm - 1.5f;
        var w = (float)spec.TrimW;
        var h = (float)spec.TrimH;
        foreach (var x in new[] { 0f, w })
        {
            foreach (var (y0, dir) in new[] { (0f, -1f), (h, 1f) })
            {
                canvas.DrawLine(x, y0 + (dir * gap), x, y0 + (dir * (gap + len)), paint);
            }
        }

        foreach (var y in new[] { 0f, h })
        {
            foreach (var (x0, dir) in new[] { (0f, -1f), (w, 1f) })
            {
                canvas.DrawLine(x0 + (dir * gap), y, x0 + (dir * (gap + len)), y, paint);
            }
        }

        // Folds: a shorter, dashed tick so it cannot be taken for a cut.
        using var fold = new SKPaint { Color = new SKColor(60, 60, 60), StrokeWidth = 0.1f, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = SKPathEffect.CreateDash(new[] { 0.8f, 0.6f }, 0) };
        foreach (var x in spec.FoldsX)
        {
            canvas.DrawLine((float)x, -gap, (float)x, -(gap + len), fold);
            canvas.DrawLine((float)x, h + gap, (float)x, h + gap + len, fold);
        }
    }

    /// <summary>For the A4 label sheet: the outline of each label and of its hole, hairline grey, to cut or to check the alignment.</summary>
    public static void DrawCutGuides(SKCanvas canvas, FormatSpec spec)
    {
        using var paint = new SKPaint { Color = new SKColor(150, 150, 150), StrokeWidth = 0.12f, IsAntialias = true, Style = SKPaintStyle.Stroke };
        foreach (var (cx, cy) in spec.Circles)
        {
            canvas.DrawCircle((float)cx, (float)cy, (float)spec.OuterDiameter / 2, paint);
            canvas.DrawCircle((float)cx, (float)cy, (float)spec.InnerDiameter / 2, paint);
        }
    }

    /// <summary>A preview overlay: the trim line and the folds in two tones, so they show on any picture.</summary>
    public static void DrawFolds(SKCanvas canvas, FormatSpec spec, float bleed)
    {
        foreach (var (color, width, dash) in new[] { (SKColors.Black.WithAlpha(190), 0.45f, 0f), (SKColors.White.WithAlpha(230), 0.45f, 1f) })
        {
            using var paint = new SKPaint { Color = color, StrokeWidth = width, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = SKPathEffect.CreateDash(new[] { 1.6f, 1.6f }, dash * 1.6f) };
            foreach (var x in spec.FoldsX)
            {
                canvas.DrawLine((float)x, -bleed, (float)x, (float)spec.TrimH + bleed, paint);
            }

            if (spec.Circles.Count > 0)
            {
                foreach (var (cx, cy) in spec.Circles)
                {
                    canvas.DrawCircle((float)cx, (float)cy, (float)spec.OuterDiameter / 2, paint);
                    canvas.DrawCircle((float)cx, (float)cy, (float)spec.InnerDiameter / 2, paint);
                }
            }
            else
            {
                canvas.DrawRect(0, 0, (float)spec.TrimW, (float)spec.TrimH, paint);
            }
        }
    }
}
