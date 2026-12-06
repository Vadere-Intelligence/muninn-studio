using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>Writes a <see cref="BookLayout"/> as a PDF with Skia: fonts embedded, pictures as JPEG at the density asked, sizes in millimetres converted to points. The same layout always gives the same bytes.</summary>
public static class BookPdf
{
    public const double MarkLengthMm = 5;
    private const double Pt = 72.0 / 25.4;

    /// <summary>The size in millimetres of each page of the PDF: the trim plus the bleed on every side, plus room for the crop marks.</summary>
    public static (double Width, double Height) PageSizeMm(BookLayout layout, bool imposed = false)
    {
        var margin = layout.BleedMm + (layout.CropMarks ? MarkLengthMm : 0);
        var w = imposed ? 2 * layout.WidthMm : layout.WidthMm;
        return (w + (2 * margin), layout.HeightMm + (2 * margin));
    }

    /// <summary>How many pages the PDF has.</summary>
    public static int PdfPageCount(BookLayout layout)
    {
        return layout.Imposed && layout.Family == BookFamily.Booklet ? layout.Pages.Count / 2 : layout.Pages.Count;
    }

    public static void Write(BookLayout layout, IBookImages images, Stream output, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var renderer = new BookRenderer(layout, images);
        var metadata = new SKDocumentPdfMetadata
        {
            Title = layout.Title,
            Creator = "Muninn",
            Producer = "Muninn (Skia)",
            Creation = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Modified = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            RasterDpi = layout.Dpi,
            EncodingQuality = 92,
        };
        using var stream = new SKManagedWStream(output, false);
        using var document = SKDocument.CreatePdf(stream, metadata);
        var imposed = layout.Imposed && layout.Family == BookFamily.Booklet;
        var total = PdfPageCount(layout);
        var margin = layout.BleedMm + (layout.CropMarks ? MarkLengthMm : 0);
        var (pageW, pageH) = PageSizeMm(layout, imposed);
        var count = 0;
        if (!imposed)
        {
            foreach (var page in layout.Pages)
            {
                ct.ThrowIfCancellationRequested();
                var canvas = document.BeginPage((float)(pageW * Pt), (float)(pageH * Pt));
                canvas.Scale((float)Pt);
                canvas.Translate((float)margin, (float)margin);
                var bleed = (float)layout.BleedMm;
                renderer.DrawPage(canvas, page, new SKRect(-bleed, -bleed, (float)layout.WidthMm + bleed, (float)layout.HeightMm + bleed), layout.Dpi, true);
                if (layout.CropMarks)
                {
                    DrawMarks(canvas, layout, layout.WidthMm, false);
                }

                document.EndPage();
                progress?.Invoke(++count, total);
            }
        }
        else
        {
            foreach (var (left, right) in BookLayoutEngine.Imposition(layout.Pages.Count))
            {
                ct.ThrowIfCancellationRequested();
                var canvas = document.BeginPage((float)(pageW * Pt), (float)(pageH * Pt));
                canvas.Scale((float)Pt);
                canvas.Translate((float)margin, (float)margin);
                var bleed = (float)layout.BleedMm;
                var w = (float)layout.WidthMm;
                var h = (float)layout.HeightMm;
                // the left page: bleed outwards, the fold at its right edge
                canvas.Save();
                renderer.DrawPage(canvas, layout.Pages[left - 1], new SKRect(-bleed, -bleed, w, h + bleed), layout.Dpi, true);
                canvas.Restore();
                canvas.Save();
                canvas.Translate(w, 0);
                renderer.DrawPage(canvas, layout.Pages[right - 1], new SKRect(0, -bleed, w + bleed, h + bleed), layout.Dpi, true);
                canvas.Restore();
                if (layout.CropMarks)
                {
                    DrawMarks(canvas, layout, 2 * layout.WidthMm, true);
                }

                document.EndPage();
                progress?.Invoke(++count, total);
            }
        }

        document.Close();
        output.Flush();
    }

    /// <summary>Crop marks outside the bleed at the four corners (and, on a sheet of two pages, at the fold), in registration black.</summary>
    private static void DrawMarks(SKCanvas canvas, BookLayout layout, double width, bool fold)
    {
        using var paint = new SKPaint { Color = SKColors.Black, StrokeWidth = 0.1f, IsAntialias = false, Style = SKPaintStyle.Stroke };
        var b = (float)layout.BleedMm;
        var l = (float)MarkLengthMm;
        var w = (float)width;
        var h = (float)layout.HeightMm;
        void Corner(float x, float y, int dx, int dy)
        {
            canvas.DrawLine(x + (dx * b), y, x + (dx * (b + l)), y, paint);
            canvas.DrawLine(x, y + (dy * b), x, y + (dy * (b + l)), paint);
        }

        Corner(0, 0, -1, -1);
        Corner(w, 0, 1, -1);
        Corner(0, h, -1, 1);
        Corner(w, h, 1, 1);
        if (fold)
        {
            canvas.DrawLine(w / 2, -b, w / 2, -(b + l), paint);
            canvas.DrawLine(w / 2, h + b, w / 2, h + b + l, paint);
        }
    }

    public static byte[] ToBytes(BookLayout layout, IBookImages images)
    {
        using var ms = new MemoryStream();
        Write(layout, images, ms);
        return ms.ToArray();
    }

    // ---------- previews ----------

    /// <summary>The spreads as shown on screen: the cover alone, then the pages two by two, then the back cover alone (page numbers, 1-based).</summary>
    public static List<int[]> Spreads(BookLayout layout)
    {
        var list = new List<int[]>();
        var n = layout.Pages.Count;
        if (n == 0)
        {
            return list;
        }

        list.Add(new[] { 1 });
        for (var i = 2; i + 1 < n; i += 2)
        {
            list.Add(new[] { i, i + 1 });
        }

        if (n > 1)
        {
            list.Add(new[] { n });
        }

        return list;
    }

    /// <summary>A PNG of one spread (trim only, no bleed), <paramref name="pxPerMm"/> pixels per millimetre.</summary>
    public static byte[] PreviewPng(BookLayout layout, IBookImages images, int[] pages, double pxPerMm)
    {
        var renderer = new BookRenderer(layout, images);
        var wmm = layout.WidthMm * pages.Length;
        var info = new SKImageInfo((int)Math.Ceiling(wmm * pxPerMm), (int)Math.Ceiling(layout.HeightMm * pxPerMm), SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)pxPerMm);
        for (var i = 0; i < pages.Length; i++)
        {
            canvas.Save();
            canvas.Translate((float)(i * layout.WidthMm), 0);
            renderer.DrawPage(canvas, layout.Pages[pages[i] - 1], new SKRect(0, 0, (float)layout.WidthMm, (float)layout.HeightMm), Math.Max(40, pxPerMm * 25.4), false);
            canvas.Restore();
        }

        if (pages.Length == 2)
        {
            // the fold: a soft shade on both sides
            var x = (float)layout.WidthMm;
            using var shader = SKShader.CreateLinearGradient(new SKPoint(x - 6, 0), new SKPoint(x + 6, 0), new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(46), SKColors.Black.WithAlpha(0) }, new float[] { 0, 0.5f, 1 }, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(new SKRect(x - 6, 0, x + 6, (float)layout.HeightMm), paint);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
