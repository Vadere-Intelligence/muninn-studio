using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Muninn.Core.Covers;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>A folder of synthetic pictures for the cover tests (gradients with a few shapes, so they have detail and colour).</summary>
public sealed class CoverPictures : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "muninn-covers-" + Guid.NewGuid().ToString("N"));

    public CoverPictures()
    {
        Directory.CreateDirectory(Dir);
    }

    public string Make(string name, int w, int h, SKColor top, SKColor bottom, int shapes = 12)
    {
        var path = Path.Combine(Dir, name);
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), new[] { top, bottom }, SKShaderTileMode.Clamp) };
            canvas.DrawRect(0, 0, w, h, paint);
            var rng = new Random(name.GetHashCode());
            using var shape = new SKPaint { IsAntialias = true };
            for (var i = 0; i < shapes; i++)
            {
                shape.Color = new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 160);
                canvas.DrawCircle(rng.Next(w), rng.Next(h), rng.Next(h / 14, h / 5), shape);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(Dir);
    }
}

[Collection("Language")]
public sealed class CoverFormatTests
{
    [Fact]
    public void BluRayCaseIsAWrapOf148mmWithTheSpineBetweenTwoPanels()
    {
        var spec = CoverFormats.Get(CoverFormat.BluRayCase);
        Assert.Equal(148, spec.TrimH);
        Assert.Equal((2 * 129) + 11, spec.TrimW, 6);
        var back = spec.Panel(PanelRole.Back)!.Rect;
        var spine = spec.Panel(PanelRole.Spine)!.Rect;
        var front = spec.Panel(PanelRole.Front)!.Rect;
        Assert.Equal(0, back.X);
        Assert.Equal(back.Right, spine.X, 6);
        Assert.Equal(11, spine.W, 6);
        Assert.Equal(spine.Right, front.X, 6);
        Assert.Equal(spec.TrimW, front.Right, 6);
        Assert.Equal(new[] { back.Right, spine.Right }, spec.FoldsX);
        Assert.Equal(3, spec.BleedMm);
        Assert.Equal(spec.TrimW + 6, spec.SheetW, 6);
    }

    [Theory]
    [InlineData(5, 11)]
    [InlineData(11, 11)]
    [InlineData(12.5, 12.5)]
    [InlineData(14, 14)]
    [InlineData(20, 14)]
    public void TheBluRaySpineStaysBetween11And14mm(double asked, double expected)
    {
        var spec = CoverFormats.Get(CoverFormat.BluRayCase, new CoverOptions { BluRaySpineMm = asked });
        Assert.Equal(expected, spec.Panel(PanelRole.Spine)!.Rect.W, 6);
        Assert.Equal((2 * 129) + expected, spec.TrimW, 6);
    }

    [Fact]
    public void DvdCaseIs273By183WithA14mmSpine()
    {
        var spec = CoverFormats.Get(CoverFormat.DvdCase);
        Assert.Equal(273, spec.TrimW, 6);
        Assert.Equal(183, spec.TrimH);
        Assert.Equal(14, spec.Panel(PanelRole.Spine)!.Rect.W);
        Assert.Equal(129.5, spec.FoldsX[0], 6);
        Assert.Equal(143.5, spec.FoldsX[1], 6);
    }

    [Fact]
    public void CdFrontIsASquareOf120mmAndTheTrayCardIs150By118WithTwoSpines()
    {
        var front = CoverFormats.Get(CoverFormat.CdFront);
        Assert.Equal((120, 120), (front.TrimW, front.TrimH));
        var tray = CoverFormats.Get(CoverFormat.CdBack);
        Assert.Equal(150, tray.TrimW, 6);
        Assert.Equal(118, tray.TrimH);
        var spines = tray.Panels.Where(p => p.Role == PanelRole.Spine).ToList();
        Assert.Equal(2, spines.Count);
        Assert.All(spines, s => Assert.Equal(6.5, s.Rect.W));
        Assert.Equal(137, tray.Panel(PanelRole.Back)!.Rect.W);
        Assert.Equal(new[] { 6.5, 143.5 }, tray.FoldsX);
    }

    [Fact]
    public void DiscGeometryIsConfigurable()
    {
        var print = CoverFormats.Get(CoverFormat.DiscPrint);
        Assert.Equal(118, print.OuterDiameter);
        Assert.Equal(24, print.InnerDiameter);
        Assert.Equal(1, print.BleedMm);
        Assert.Equal(41, CoverFormats.Get(CoverFormat.DiscPrint, new CoverOptions { DiscInnerMm = 41 }).InnerDiameter);
        var sheet = CoverFormats.Get(CoverFormat.DiscLabelSheet);
        Assert.Equal((210, 297), (sheet.TrimW, sheet.TrimH));
        Assert.Equal(2, sheet.Circles.Count);
        Assert.Equal(116, sheet.OuterDiameter);
        Assert.Equal(41, sheet.InnerDiameter);
        Assert.All(sheet.Panels, p => Assert.InRange(p.Rect.Bottom, 0, 297));
        Assert.True(sheet.Panels[1].Rect.Y >= sheet.Panels[0].Bottom());
    }

    [Fact]
    public void TheThumbnailIs1280By720Pixels()
    {
        var spec = CoverFormats.Get(CoverFormat.YouTube);
        Assert.True(spec.IsScreen);
        Assert.Equal((1280, 720), (spec.TrimW, spec.TrimH));
        Assert.Equal(2_000_000, CoverFormats.YouTubeMaxBytes);
    }

    [Fact]
    public void EveryFormatHasAnIdThatParsesBack()
    {
        foreach (var f in CoverFormats.All)
        {
            Assert.True(CoverFormats.TryParse(CoverFormats.IdOf(f), out var back));
            Assert.Equal(f, back);
        }

        Assert.False(CoverFormats.TryParse("nope", out _));
    }

    [Fact]
    public void EveryEmbeddedFontLoads()
    {
        foreach (var family in CoverFonts.All)
        {
            Assert.NotNull(CoverFonts.Regular(family.Id));
            Assert.NotNull(CoverFonts.Bold(family.Id));
            Assert.NotNull(CoverFonts.Italic(family.Id));
        }

        // Spanish letters are there.
        using var font = CoverText.Font(CoverFonts.Bold("jakarta"), 10);
        Assert.True(font.ContainsGlyph('ñ'));
        Assert.True(font.ContainsGlyph('·'));
    }

    [Fact]
    public void TheCatalogueHasTheCoverTextsInBothLanguages()
    {
        foreach (var lang in new[] { Loc.English, Loc.Spanish })
        {
            foreach (var key in new[] { "covers.back.chapters", "covers.back.music", "covers.warn.lowRes", "covers.format.bluray-case", "covers.style.poster" })
            {
                Assert.NotEqual(key, Loc.For(lang, key, ("file", "a"), ("dpi", 1), ("target", 2)));
            }
        }
    }
}

internal static class PanelExtensions
{
    public static double Bottom(this CoverPanel p) => p.Rect.Bottom;
}

public sealed class CoverAnalysisTests : IDisposable
{
    private readonly CoverPictures _pictures = new();

    public void Dispose() => _pictures.Dispose();

    private static CoverImage Info(string path, int w, int h, params NRect[] faces) => new() { Path = path, Width = w, Height = h, Faces = faces.ToList() };

    [Theory]
    [InlineData(0.05, 0.65)]
    [InlineData(0.55, 0.05)]
    public void TheTitleStaysAwayFromFaces(double faceY, double faceH)
    {
        var path = _pictures.Make("a.jpg", 1200, 1800, new SKColor(40, 60, 90), new SKColor(120, 90, 60));
        var face = new NRect(0.3, faceY, 0.4, faceH * 0.5);
        var image = Info(path, 1200, 1800, face);
        using var bitmap = CoverImageCache.Decode(path, 300)!;
        var importance = CoverAnalysis.Importance(bitmap, image);
        var zones = new[] { new TitleZone("bottom", 0.08, 0.66, 0.84, 0.27), new TitleZone("top", 0.08, 0.05, 0.84, 0.27) };
        var zone = CoverAnalysis.ChooseZone(zones, importance, image, 0.7).Zone;
        var visible = CoverAnalysis.Visible(image, 0.7);
        var inImage = new NRect(visible.X + (zone.X * visible.W), visible.Y + (zone.Y * visible.H), zone.W * visible.W, zone.H * visible.H);
        Assert.Equal(0, face.Overlap(inImage));
    }

    [Fact]
    public void TheTitleAvoidsTheSubjectMaskToo()
    {
        var path = _pictures.Make("b.jpg", 1600, 1000, new SKColor(200, 200, 210), new SKColor(90, 120, 90), 3);
        // A subject in the lower middle, given as a coarse mask.
        var rows = Enumerable.Range(0, 24).Select(y => y >= 12 ? new string('0', 6) + new string('9', 12) + new string('0', 6) : new string('0', 24)).ToList();
        var image = Info(path, 1600, 1000) with { SubjectMask = rows, Subject = new NRect(0.25, 0.5, 0.5, 0.5) };
        using var bitmap = CoverImageCache.Decode(path, 300)!;
        var importance = CoverAnalysis.Importance(bitmap, image);
        var zones = new[] { new TitleZone("bottom", 0.08, 0.66, 0.84, 0.27), new TitleZone("top", 0.08, 0.05, 0.84, 0.27) };
        Assert.Equal("top", CoverAnalysis.ChooseZone(zones, importance, image, 1.4).Zone.Id);
    }

    [Fact]
    public void TheFirstZoneWinsOnAQuietPicture()
    {
        var path = _pictures.Make("c.jpg", 800, 800, new SKColor(30, 30, 30), new SKColor(30, 30, 30), 0);
        var image = Info(path, 800, 800);
        using var bitmap = CoverImageCache.Decode(path, 200)!;
        var zones = new[] { new TitleZone("bottom", 0.08, 0.66, 0.84, 0.27), new TitleZone("top", 0.08, 0.05, 0.84, 0.27) };
        Assert.Equal("bottom", CoverAnalysis.ChooseZone(zones, CoverAnalysis.Importance(bitmap, image), image, 1).Zone.Id);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(127, 127, 127)]
    [InlineData(140, 90, 60)]
    [InlineData(200, 40, 40)]
    [InlineData(60, 120, 200)]
    [InlineData(250, 230, 120)]
    public void TheTextColourAlwaysReachesTheContrastRule(int r, int g, int b)
    {
        var background = new SKColor((byte)r, (byte)g, (byte)b);
        var (text, veil, alpha) = CoverAnalysis.ReadableOn(background, SKColors.White);
        var seen = alpha > 0 ? CoverAnalysis.Mix(background, veil, alpha) : background;
        Assert.True(CoverAnalysis.Contrast(text, seen) >= CoverAnalysis.MinContrast, $"{text} on {seen}: {CoverAnalysis.Contrast(text, seen):0.00}");
    }

    [Fact]
    public void ContrastMatchesWcagForBlackOnWhite()
    {
        Assert.Equal(21, CoverAnalysis.Contrast(SKColors.Black, SKColors.White), 3);
        Assert.Equal(1, CoverAnalysis.Contrast(SKColors.Gray, SKColors.Gray), 6);
    }

    [Fact]
    public void ThePaletteComesFromThePictureAndHasContrast()
    {
        var path = _pictures.Make("d.jpg", 600, 400, new SKColor(20, 60, 140), new SKColor(220, 120, 30));
        using var bitmap = CoverImageCache.Decode(path, 300)!;
        var palettes = CoverAnalysis.PaletteVariants(bitmap);
        Assert.Equal(5, palettes.Count);
        foreach (var p in palettes)
        {
            Assert.True(CoverAnalysis.Contrast(CoverAnalysis.Parse(p.Ink), CoverAnalysis.Parse(p.Bg)) >= CoverAnalysis.MinContrast);
            Assert.True(CoverAnalysis.Contrast(CoverAnalysis.Parse(p.PaperInk), CoverAnalysis.Parse(p.Paper)) >= CoverAnalysis.MinContrast);
            Assert.True(CoverAnalysis.Contrast(CoverAnalysis.Parse(p.Accent), CoverAnalysis.Parse(p.Bg)) >= 3);
        }

        Assert.Equal(palettes.Select(p => p.Bg), CoverAnalysis.PaletteVariants(bitmap).Select(p => p.Bg));
    }

    [Fact]
    public void TheThumbnailCropFillsAboutHalfTheHeightWithTheFaceAndKeepsItAwayFromTheTitle()
    {
        var face = new NRect(0.62, 0.3, 0.1, 0.16);
        var hero = Info("x.jpg", 4000, 3000, face);
        var crop = CoverRenderer.ThumbnailCrop(hero, 16.0 / 9, titleOnLeft: true);
        Assert.True(crop.Zoom > 1);
        var view = CoverAnalysis.Visible(hero with { Crop = crop }, 16.0 / 9);
        Assert.True(face.Overlap(view) >= face.W * face.H * 0.99, "the face is inside the crop");
        Assert.InRange(face.H / view.H, 0.4, 0.62);
        Assert.True((face.CenterX - view.X) / view.W > 0.5, "the face sits on the right when the title is on the left");
    }
}

[Collection("Language")]
public sealed class CoverRenderTests : IDisposable
{
    private readonly CoverPictures _pictures = new();
    private readonly string _out = Path.Combine(Path.GetTempPath(), "muninn-covers-out-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _pictures.Dispose();
        TestFiles.DeleteDirectory(_out);
    }

    private CoverDesign Design(string style = "poster", int pictures = 5, int width = 3000, int height = 2000)
    {
        var colours = new[] { (new SKColor(30, 70, 120), new SKColor(220, 160, 90)), (new SKColor(80, 30, 60), new SKColor(240, 200, 120)), (new SKColor(20, 90, 60), new SKColor(200, 230, 180)), (new SKColor(120, 120, 140), new SKColor(30, 30, 50)), (new SKColor(200, 80, 40), new SKColor(250, 230, 200)), (new SKColor(10, 40, 80), new SKColor(90, 160, 200))};
        var images = Enumerable.Range(0, pictures).Select(i =>
        {
            var (a, b) = colours[i % colours.Length];
            return new CoverImage { Path = _pictures.Make($"p{i}.jpg", width, height, a, b), Width = width, Height = height, Aesthetic = 6 - (i * 0.2), Sharpness = 0.6 };
        }).ToList();
        return new CoverDesign
        {
            Style = style,
            Title = "Otoño en los bosques del norte",
            Subtitle = "Asturias · 12–15 de octubre de 2026",
            Synopsis = "Una película de 18 minutos. Rodada en Somiedo y Gijón.",
            Tech = "Blu-ray · Full HD",
            Duration = "18 min",
            Hero = images[0],
            Images = images.Skip(1).ToList(),
            Chapters = Enumerable.Range(1, 6).Select(i => new CoverChapter($"Capítulo {i}", $"{i}:00")).ToList(),
            Credits = new() { "«Song» by Someone · CC BY 4.0" },
            Route = new() { new(43.1, -6.2, "Somiedo"), new(43.5, -5.66, "Gijón") },
        };
    }

    private static (double W, double H) PdfPageMm(string path)
    {
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var m = Regex.Match(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
        Assert.True(m.Success, "no MediaBox");
        return (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) / 72 * 25.4, double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) / 72 * 25.4);
    }

    [Fact]
    public void ACoverWithLettersNoFontHasOrThatNeedShapingWarns()
    {
        var plain = CoverExporter.Preview(Design(), CoverFormat.DvdCase, null, 400);
        Assert.DoesNotContain(Muninn.Core.Localization.Loc.For("es", "covers.warn.glyphs"), plain.Warnings);
        Assert.DoesNotContain(Muninn.Core.Localization.Loc.For("es", "covers.warn.shaping"), plain.Warnings);

        // U+0378 is not assigned to any character: no font draws it. The Arabic place name is drawn unjoined
        var design = Design() with { Title = "Isla \u0378", Route = new() { new(31.63, -8.0, "مراكش"), new(43.5, -5.66, "Gijón") } };
        var (_, warnings) = CoverExporter.Preview(design, CoverFormat.DvdCase, null, 400);
        Assert.Contains(Muninn.Core.Localization.Loc.For("es", "covers.warn.glyphs"), warnings);
        Assert.Contains(Muninn.Core.Localization.Loc.For("es", "covers.warn.shaping"), warnings);
        Assert.Equal(warnings.Count, warnings.Distinct().Count());
    }

    [Fact]
    public void ACoverInAnyScriptIsDrawnWithFallbackFaces()
    {
        var design = Design() with { Title = "Łódź · İstanbul · Ελλάδα · 東京", Subtitle = "Москва · Plzeň · Šibenik", Route = new() { new(51.76, 19.46, "Łódź"), new(41.0, 28.97, "İstanbul") } };
        var path = Path.Combine(Environment.GetEnvironmentVariable("MUNINN_FALLBACK_OUT") is { Length: > 0 } dir ? dir : _out, "fallback-cover-bluray.png");
        var result = CoverExporter.Png(design, CoverFormat.BluRayCase, null, path, 72, bleed: false);
        Assert.True(result.Bytes > 1000);
    }

    [Fact]
    public void TheLeftSpineOfTheTrayCardIsTheHingeSpineTurnedHalfRound()
    {
        // the right spine is the hinge spine and reads like the DVD/Blu-ray spines; the left one is declared mirrored and is
        // drawn as the right one turned 180°, so both read top to bottom on the case lying face up
        var spec = CoverFormats.Get(CoverFormat.CdBack);
        var spines = spec.Panels.Where(p => p.Role == PanelRole.Spine).OrderBy(p => p.Rect.X).ToList();
        Assert.True(spines[0].Mirrored);
        Assert.False(spines[1].Mirrored);
        var path = Path.Combine(_out, "tray.png");
        CoverExporter.Png(Design(), CoverFormat.CdBack, null, path, 300, bleed: false);
        using var sheet = SKBitmap.Decode(path);
        var pxPerMm = sheet.Width / CoverFormats.Get(CoverFormat.CdBack).TrimW;
        var spineW = (int)Math.Floor(CoverFormats.CdTraySpine * pxPerMm) - 2;
        var left = Crop(sheet, 1, spineW);
        var right = Crop(sheet, sheet.Width - 1 - spineW, spineW);
        var turned = Turn(right);
        Assert.True(Difference(left, turned) < Difference(left, right) * 0.5, $"turned {Difference(left, turned):0.0} vs as is {Difference(left, right):0.0}");

        static SKBitmap Crop(SKBitmap source, int x, int w)
        {
            var b = new SKBitmap(w, source.Height);
            source.ExtractSubset(b, new SKRectI(x, 0, x + w, source.Height));
            return b.Copy();
        }

        static SKBitmap Turn(SKBitmap source)
        {
            var b = new SKBitmap(source.Width, source.Height);
            using var c = new SKCanvas(b);
            c.RotateDegrees(180, source.Width / 2f, source.Height / 2f);
            c.DrawBitmap(source, 0, 0);
            return b;
        }

        static double Difference(SKBitmap a, SKBitmap b)
        {
            double sum = 0;
            for (var y = 0; y < a.Height; y++)
            {
                for (var x = 0; x < a.Width; x++)
                {
                    var p = a.GetPixel(x, y);
                    var q = b.GetPixel(x, y);
                    sum += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
                }
            }

            return sum / (a.Width * a.Height);
        }
    }

    [Theory]
    [InlineData(CoverFormat.BluRayCase, 269 + 6, 148 + 6)]
    [InlineData(CoverFormat.DvdCase, 273 + 6, 183 + 6)]
    [InlineData(CoverFormat.CdFront, 126, 126)]
    [InlineData(CoverFormat.CdBack, 150 + 6, 118 + 6)]
    [InlineData(CoverFormat.DiscPrint, 120, 120)]
    [InlineData(CoverFormat.DiscLabelSheet, 210, 297)]
    public void ThePdfHasTheTrueSizeOfTheSheetWithItsBleed(CoverFormat format, double w, double h)
    {
        var path = Path.Combine(_out, $"{format}.pdf");
        var result = CoverExporter.Pdf(Design(), format, null, path, marks: false);
        var (pw, ph) = PdfPageMm(path);
        Assert.Equal(w, pw, 0);
        Assert.Equal(h, ph, 0);
        Assert.True(result.Bytes > 1000);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path).AsSpan(0, 4).ToArray()).Replace("\0", string.Empty));
    }

    [Fact]
    public void CropMarksAddMarginAroundTheBleed()
    {
        var path = Path.Combine(_out, "marks.pdf");
        CoverExporter.Pdf(Design(), CoverFormat.BluRayCase, null, path, marks: true);
        var (pw, ph) = PdfPageMm(path);
        Assert.Equal(269 + 6 + (2 * CoverExporter.MarkMarginMm), pw, 0);
        Assert.Equal(148 + 6 + (2 * CoverExporter.MarkMarginMm), ph, 0);
    }

    [Fact]
    public void ThePdfIsTheSameEveryTime()
    {
        var design = Design("editorial");
        var a = Path.Combine(_out, "a.pdf");
        var b = Path.Combine(_out, "b.pdf");
        CoverExporter.Pdf(design, CoverFormat.DvdCase, null, a, marks: true);
        CoverExporter.Pdf(design, CoverFormat.DvdCase, null, b, marks: true);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a))), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(b))));
    }

    [Fact]
    public void ThePngHasThePixelsOfTheSheetAt300Dpi()
    {
        var path = Path.Combine(_out, "cd.png");
        CoverExporter.Png(Design(), CoverFormat.CdFront, null, path, 300, bleed: true);
        using var codec = SKCodec.Create(path)!;
        Assert.Equal((int)Math.Round(126 / 25.4 * 300), codec.Info.Width);
        Assert.Equal(codec.Info.Width, codec.Info.Height);
        var trimmed = Path.Combine(_out, "cd-trim.png");
        CoverExporter.Png(Design(), CoverFormat.CdFront, null, trimmed, 300, bleed: false);
        using var codec2 = SKCodec.Create(trimmed)!;
        Assert.Equal((int)Math.Round(120 / 25.4 * 300), codec2.Info.Width);
    }

    [Fact]
    public void ThumbnailIsAJpegOf1280By720UnderTwoMegabytes()
    {
        var path = Path.Combine(_out, "t.jpg");
        var result = CoverExporter.Thumbnail(Design(), path, jpeg: true);
        using var codec = SKCodec.Create(path)!;
        Assert.Equal((1280, 720), (codec.Info.Width, codec.Info.Height));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.True(result.Bytes < CoverFormats.YouTubeMaxBytes);
        var png = CoverExporter.Thumbnail(Design(), Path.Combine(_out, "t.png"), jpeg: false);
        using var codec2 = SKCodec.Create(png.Path)!;
        Assert.Equal((1280, 720), (codec2.Info.Width, codec2.Info.Height));
    }

    [Fact]
    public void ALongTitleIsShortenedForTheThumbnail()
    {
        Assert.Equal("Otoño en los bosques", CoverRenderer.ShortTitle("Otoño en los bosques del norte"));
        Assert.Equal("Gijón", CoverRenderer.ShortTitle("Gijón"));
        Assert.Equal("Una dos tres cuatro", CoverRenderer.ShortTitle("Una dos tres cuatro cinco seis"));
    }

    [Fact]
    public void ASmallPictureWarnsThatItPrintsSoft()
    {
        var design = Design(width: 500, height: 330);
        var path = Path.Combine(_out, "soft.pdf");
        var result = CoverExporter.Pdf(design, CoverFormat.BluRayCase, null, path, marks: false);
        Assert.Contains(result.Warnings, w => w.Contains("ppp", StringComparison.Ordinal) || w.Contains("dpi", StringComparison.Ordinal));
        var sharp = CoverExporter.Pdf(Design(width: 4800, height: 3200), CoverFormat.BluRayCase, null, Path.Combine(_out, "sharp.pdf"), marks: false);
        Assert.Empty(sharp.Warnings);
    }

    [Theory]
    [InlineData("poster")]
    [InlineData("editorial")]
    [InlineData("minimal")]
    [InlineData("mosaic")]
    [InlineData("polaroid")]
    public void EveryStyleDrawsEveryFormat(string style)
    {
        var design = Design(style);
        foreach (var format in CoverFormats.All)
        {
            var (png, _) = CoverExporter.Preview(design, format, null, 360);
            using var bitmap = SKBitmap.Decode(png);
            Assert.NotNull(bitmap);
            Assert.True(bitmap.Width >= 100);
        }
    }

    [Fact]
    public void TheMapStyleDrawsWhenTheOfflineDataIsThere()
    {
        var geo = CoverGeo.Load(null);
        Assert.NotNull(geo);
        using var land = geo!.Land(-8, 42, -4, 45);
        Assert.False(land.IsEmpty);
        var design = Design("map");
        Assert.True(CoverStyles.Find("map").Available(design, geo));
        Assert.False(CoverStyles.Find("map").Available(design with { Route = new() }, geo));
        var (png, _) = CoverExporter.Preview(design, CoverFormat.BluRayCase, null, 500, geo);
        Assert.NotEmpty(png);
    }

    [Fact]
    public void TheDesignSurvivesAJsonRoundTripAndGivesTheIdentity()
    {
        var design = Design("mosaic");
        var back = ProjectJson.Deserialize<CoverDesign>(ProjectJson.Serialize(design));
        Assert.Equal(design.Title, back.Title);
        Assert.Equal(design.Hero!.Path, back.Hero!.Path);
        Assert.Equal(design.Images.Count, back.Images.Count);
        var id = back.Identity();
        Assert.Equal((design.Title, design.Subtitle, "mosaic"), (id.Title, id.Subtitle, id.Style));
        Assert.Equal(design.Palette, id.Palette);
    }

    [Fact]
    public void ProposalsAreFiveToSixInDistinctStylesAndEachRenders()
    {
        var images = Design(pictures: 8).Images.Prepend(Design(pictures: 8).Hero!).ToList();
        var basics = new CoverBasics { Title = "Viaje", Subtitle = "Asturias", Synopsis = "Texto", Tech = "Blu-ray · Full HD", Chapters = Enumerable.Range(1, 3).Select(i => new CoverChapter($"C{i}", "1:00")).ToList() };
        var without = CoverProposals.Build(basics, images, null);
        Assert.InRange(without.Count, 5, 6);
        Assert.Equal(without.Count, without.Select(p => p.Design.Style).Distinct().Count());
        Assert.DoesNotContain(without, p => p.Design.Style == "map");
        Assert.True(without.Select(p => p.Design.Hero!.Path).Distinct().Count() >= 3, "the heroes are not all the same picture");

        var geo = CoverGeo.Load(null);
        var withRoute = CoverProposals.Build(basics with { Route = new() { new(43.1, -6.2, "A"), new(43.5, -5.6, "B") } }, images, geo);
        Assert.Equal(6, withRoute.Count);
        Assert.Contains(withRoute, p => p.Design.Style == "map");
        Assert.Equal(withRoute.Select(p => p.Id).Distinct().Count(), withRoute.Count);

        foreach (var p in withRoute)
        {
            var (png, _) = CoverExporter.Preview(p.Design, CoverFormat.DvdCase, null, 320, geo);
            Assert.NotEmpty(png);
        }

        Assert.Equal(withRoute.Select(p => p.Design.Palette.Bg), CoverProposals.Build(basics with { Route = new() { new(43.1, -6.2, "A"), new(43.5, -5.6, "B") } }, images, geo).Select(p => p.Design.Palette.Bg));
    }

    [Fact]
    public void ProposalsPreferTheBetterPictures()
    {
        var good = new CoverImage { Path = _pictures.Make("g.jpg", 4000, 3000, SKColors.Navy, SKColors.Orange), Width = 4000, Height = 3000, Aesthetic = 7.2, Sharpness = 0.9 };
        var poor = new CoverImage { Path = _pictures.Make("q.jpg", 640, 480, SKColors.Gray, SKColors.DarkGray), Width = 640, Height = 480, Aesthetic = 3.8, Sharpness = 0.2 };
        Assert.True(CoverProposals.Score(good) > CoverProposals.Score(poor));
        var proposals = CoverProposals.Build(new CoverBasics { Title = "T" }, new[] { poor, good }, null);
        Assert.Equal(good.Path, proposals[0].Design.Hero!.Path);
    }

    [Fact]
    public void WithoutPicturesThereAreNoProposals()
    {
        Assert.Empty(CoverProposals.Build(new CoverBasics { Title = "T" }, Array.Empty<CoverImage>(), null));
    }

    [Fact]
    public void ADesignWithoutAHeroIsRefused()
    {
        Assert.Throws<ArgumentException>(() => CoverExporter.Pdf(new CoverDesign { Title = "x" }, CoverFormat.CdFront, null, Path.Combine(_out, "x.pdf"), false));
    }
}

[Collection("Language")]
public sealed class CoverContentTests
{
    [Fact]
    public void TheFactsOfTheFilmFillTheCover()
    {
        var clips = new List<Clip>();
        var taken = new DateTimeOffset(2026, 10, 12, 10, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 6; i++)
        {
            clips.Add(new Clip
            {
                Id = "c" + i,
                Kind = ClipKind.Photo,
                Source = $"/x/{i}.jpg",
                Duration = 5,
                TakenAt = taken.AddDays(i % 3),
                Place = i < 4 ? new ClipPlace("Gijón", "Asturias", "ES", 43.54, -5.66) : new ClipPlace("Somiedo", "Asturias", "ES", 43.1, -6.2),
            });
        }

        var song = new Song { File = "/m/a.mp3", Duration = 120, Title = "Sunrise", Artist = "Kevin", Credit = "«Sunrise» by Kevin MacLeod · CC BY 4.0" };
        var film = new Film
        {
            Id = "f1",
            Name = "Otoño",
            Tracks = new FilmTracks { Visual = clips, Audio = new List<AudioTrack> { new() { Id = "m1", Kind = AudioTrackKind.Music, Songs = new List<Song> { song } } } },
            Chapters = new List<Chapter> { new("Gijón", 0), new("Somiedo", 15) },
        };
        var project = new Project { Name = "Otoño", Style = "travel", Films = new List<Film> { film } };
        var basics = CoverContent.From(project, "es");
        Assert.Equal("Otoño", basics.Title);
        Assert.Contains("Gijón", basics.Subtitle);
        Assert.Contains("octubre", basics.Subtitle);
        Assert.Contains("Gijón", basics.Synopsis);
        Assert.Contains(basics.Credits, c => c.Contains("CC BY 4.0", StringComparison.Ordinal));
        Assert.Equal(2, basics.Chapters.Count);
        Assert.Equal("0:15", basics.Chapters[1].Time);
        Assert.Equal(2, basics.Route.Count);
        Assert.Contains("Blu-ray", basics.Tech);
        Assert.Equal("DVD", basics.TechDvd);
        Assert.Equal(basics, CoverContent.From(project, "es") with { }, new BasicsComparer());
        Assert.Contains("Gijón", CoverContent.From(project, "en").Synopsis);
        Assert.Contains("shot in", CoverContent.From(project, "en").Synopsis);
    }

    [Theory]
    [InlineData(65 * 60, "1 h 5 min")]
    [InlineData(18 * 60, "18 min")]
    [InlineData(10, "1 min")]
    public void DurationReadsInHoursAndMinutes(double seconds, string expected)
    {
        Assert.Equal(expected, CoverContent.DurationText(seconds, "es"));
    }

    [Fact]
    public void ListsReadNaturallyInBothLanguages()
    {
        Assert.Equal("A, B y C", CoverContent.JoinList(new[] { "A", "B", "C" }, "es"));
        Assert.Equal("A, B and C", CoverContent.JoinList(new[] { "A", "B", "C" }, "en"));
        Assert.Equal("A", CoverContent.JoinList(new[] { "A" }, "en"));
    }

    private sealed class BasicsComparer : IEqualityComparer<CoverBasics>
    {
        public bool Equals(CoverBasics? x, CoverBasics? y) => x?.Title == y?.Title && x?.Synopsis == y?.Synopsis && x?.Subtitle == y?.Subtitle;

        public int GetHashCode(CoverBasics obj) => obj.Title.GetHashCode();
    }
}


/// <summary>Layout rules of the covers: where things go, not how they look. They run on the plans the styles draw from, so no picture needs decoding.</summary>
[Collection("Language")]
public sealed class CoverLayoutTests : IDisposable
{
    private readonly CoverPictures _pictures = new();

    public void Dispose() => _pictures.Dispose();

    private static CoverImage Pic(string path, params NRect[] faces) => new() { Path = path, Width = 4000, Height = 3000, Faces = faces.ToList() };

    private static CoverDesign DesignWith(NRect[] heroFaces, string style = "poster", int chapters = 4, int others = 5)
    {
        var hero = Pic("/x/hero.jpg", heroFaces);
        return new CoverDesign
        {
            Style = style,
            Title = "Otoño en Asturias",
            Subtitle = "Asturias · 12–14 de octubre de 2026",
            Synopsis = "Una película de 1 minuto, rodada en Somiedo, Teverga y Gijón. Se cuenta en 4 capítulos y suena con 1 canción.",
            Tech = "Blu-ray · Full HD",
            Duration = "1 min",
            Hero = hero,
            Images = Enumerable.Range(0, others).Select(i => Pic($"/x/o{i}.jpg", i % 2 == 0 ? new[] { new NRect(0.4, 0.2, 0.2, 0.35) } : Array.Empty<NRect>())).ToList(),
            Chapters = Enumerable.Range(1, chapters).Select(i => new CoverChapter($"Capítulo número {i}", $"{i}:00")).ToList(),
            Credits = new() { "«Sunrise Walk» de Kevin MacLeod (incompetech.com) · CC BY 4.0" },
            Route = new() { new(43.1, -6.2, "Somiedo"), new(43.2, -6.1, "Teverga"), new(43.53, -5.66, "Gijón"), new(43.36, -5.84, "Oviedo") },
        };
    }

    public static IEnumerable<object[]> StylesAndFaces()
    {
        var faces = new[]
        {
            new[] { new NRect(0.15, 0.3, 0.16, 0.26) },
            new[] { new NRect(0.66, 0.25, 0.16, 0.28) },
            new[] { new NRect(0.4, 0.2, 0.2, 0.4) },
            new[] { new NRect(0.2, 0.3, 0.12, 0.2), new NRect(0.62, 0.28, 0.14, 0.22) },
            new[] { new NRect(0.3, 0.1, 0.4, 0.7) },
        };
        foreach (var style in new[] { "poster", "editorial", "minimal", "mosaic", "polaroid", "map" })
        {
            for (var i = 0; i < faces.Length; i++)
            {
                yield return new object[] { style, i };
            }
        }
    }

    private static readonly NRect[][] FaceSets =
    {
        new[] { new NRect(0.15, 0.3, 0.16, 0.26) },
        new[] { new NRect(0.66, 0.25, 0.16, 0.28) },
        new[] { new NRect(0.4, 0.2, 0.2, 0.4) },
        new[] { new NRect(0.2, 0.3, 0.12, 0.2), new NRect(0.62, 0.28, 0.14, 0.22) },
        new[] { new NRect(0.3, 0.1, 0.4, 0.7) },
    };

    private static bool Meets(SKRect a, SKRect b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    [Theory]
    [MemberData(nameof(StylesAndFaces))]
    public void TheThumbnailTitleNeverSitsOnAFace(string style, int set)
    {
        var plan = CoverThumbnails.Plan(DesignWith(FaceSets[set], style), style);
        Assert.NotEmpty(plan.Faces);
        foreach (var face in plan.Faces)
        {
            Assert.False(Meets(plan.Title, face), $"{style}: the title area {plan.Title} meets the face {face}");
        }

        Assert.True(plan.Title.Width >= 0.25f * CoverThumbnails.Width, $"{style}: the title area is {plan.Title.Width}px wide");
    }

    [Fact]
    public void ThePosterFallsBackToABandWhenNoSideIsFree()
    {
        // Two faces that stand far apart leave no side wide enough: the title goes on a band under the picture.
        var plan = CoverThumbnails.Plan(DesignWith(new[] { new NRect(0.02, 0.2, 0.2, 0.4), new NRect(0.78, 0.2, 0.2, 0.4) }), "poster");
        Assert.True(plan.Band);
        foreach (var face in plan.Faces)
        {
            Assert.False(Meets(plan.Title, face));
        }
    }

    [Fact]
    public void TheChipShowsTheDatesWhenThePlaceIsInTheTitleAndNothingWhenThereIsNothingToAdd()
    {
        Assert.Equal("12–14 de octubre de 2026", CoverThumbnails.Chip("Otoño en Asturias", "OTOÑO EN ASTURIAS", "Asturias · 12–14 de octubre de 2026"));
        Assert.Equal("Asturias · 12–14 de octubre de 2026", CoverThumbnails.Chip("Otoño", "OTOÑO", "Asturias · 12–14 de octubre de 2026"));
        Assert.Null(CoverThumbnails.Chip("Asturias", "ASTURIAS", "Asturias"));
        Assert.Null(CoverThumbnails.Chip("Asturias", "ASTURIAS", string.Empty));
    }

    [Fact]
    public void TheSixStylesGiveSixDifferentThumbnails()
    {
        var geo = CoverGeo.Load(null);
        var colours = new[] { (new SKColor(30, 70, 120), new SKColor(220, 160, 90)), (new SKColor(80, 30, 60), new SKColor(240, 200, 120)), (new SKColor(20, 90, 60), new SKColor(200, 230, 180)), (new SKColor(120, 120, 140), new SKColor(30, 30, 50)) };
        var images = Enumerable.Range(0, 4).Select(i => new CoverImage { Path = _pictures.Make($"t{i}.jpg", 1600, 1000, colours[i].Item1, colours[i].Item2), Width = 1600, Height = 1000, Faces = i == 0 ? new List<NRect> { new(0.3, 0.2, 0.2, 0.4) } : new List<NRect>() }).ToList();
        var design = DesignWith(new[] { new NRect(0.3, 0.2, 0.2, 0.4) }) with { Hero = images[0], Images = images.Skip(1).ToList() };
        var bitmaps = new Dictionary<string, SKBitmap>();
        try
        {
            foreach (var style in new[] { "poster", "editorial", "minimal", "mosaic", "polaroid", "map" })
            {
                var png = CoverExporter.Preview(design with { Style = style }, CoverFormat.YouTube, null, 320, geo).Png;
                bitmaps[style] = SKBitmap.Decode(png);
            }

            var names = bitmaps.Keys.ToList();
            for (var i = 0; i < names.Count; i++)
            {
                for (var j = i + 1; j < names.Count; j++)
                {
                    var a = bitmaps[names[i]];
                    var b = bitmaps[names[j]];
                    double diff = 0;
                    for (var y = 0; y < a.Height; y += 2)
                    {
                        for (var x = 0; x < a.Width; x += 2)
                        {
                            var p = a.GetPixel(x, y);
                            var q = b.GetPixel(x, y);
                            diff += (Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue)) / 3.0;
                        }
                    }

                    var mean = diff / ((a.Width / 2) * (a.Height / 2));
                    Assert.True(mean > 12, $"{names[i]} and {names[j]} differ by {mean:0.0} grey levels only");
                }
            }
        }
        finally
        {
            foreach (var bitmap in bitmaps.Values)
            {
                bitmap.Dispose();
            }
        }
    }

    // ---------------- map ----------------

    [Theory]
    [InlineData(24)]
    [InlineData(41)]
    public void TheMapKeepsItsNamesApartAndOutOfTheHub(int hubMm)
    {
        var pts = DesignWith(Array.Empty<NRect>()).Route;
        var centre = new SKPoint(59, 59);
        var keep = (hubMm / 2f) + 3f;
        using var font = CoverText.Font(CoverFonts.Bold("jakarta"), 2.8f);
        var area = new SKRect(8, 36, 110, 85);
        var plan = CoverMap.Plan(pts, area, 2.8f, 1f, t => font.MeasureText(t), centre, keep, 0.4f, 57f);
        Assert.NotEmpty(plan.Dots);
        foreach (var dot in plan.Dots)
        {
            Assert.True(Dist(dot, centre) >= keep, $"a dot is {Dist(dot, centre):0.0} mm from the middle, the keep-out is {keep}");
        }

        for (var i = 0; i < plan.Labels.Count; i++)
        {
            Assert.True(CoverMap.RectDistance(plan.Labels[i].Box, centre) >= keep, $"label {plan.Labels[i].Text} is inside the keep-out circle");
            for (var j = i + 1; j < plan.Labels.Count; j++)
            {
                Assert.False(plan.Labels[i].Box.IntersectsWith(plan.Labels[j].Box), $"{plan.Labels[i].Text} overlaps {plan.Labels[j].Text}");
            }
        }
    }

    [Fact]
    public void TheMapOfACaseIsFramedOnTheRouteAndLabelsDoNotCollide()
    {
        var pts = DesignWith(Array.Empty<NRect>()).Route;
        using var font = CoverText.Font(CoverFonts.Bold("jakarta"), 3f);
        var area = new SKRect(9, 46, 120, 90);
        var plan = CoverMap.Plan(pts, area, 3f, 1f, t => font.MeasureText(t));
        Assert.True(plan.AllLabelsPlaced);
        Assert.Equal(pts.Count, plan.Labels.Count);
        // The route fills most of the area: it is not a cluster in the middle of a whole coast.
        var spanX = plan.Dots.Max(p => p.X) - plan.Dots.Min(p => p.X);
        var spanY = plan.Dots.Max(p => p.Y) - plan.Dots.Min(p => p.Y);
        Assert.True(spanX > 0.45f * area.Width || spanY > 0.45f * area.Height, $"the route is {spanX} x {spanY} mm in an area of {area.Width} x {area.Height}");
        for (var i = 0; i < plan.Labels.Count; i++)
        {
            Assert.True(area.Contains(plan.Labels[i].Box), $"{plan.Labels[i].Text} leaves the area");
            for (var j = i + 1; j < plan.Labels.Count; j++)
            {
                Assert.False(plan.Labels[i].Box.IntersectsWith(plan.Labels[j].Box));
            }
        }
    }

    private static float Dist(SKPoint a, SKPoint b) => (float)Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    // ---------------- polaroid ----------------

    [Fact]
    public void NoPrintOfACaseCoversAFaceOfAnother()
    {
        var pics = new[] { Pic("/a", new NRect(0.38, 0.25, 0.22, 0.35)), Pic("/b", new NRect(0.4, 0.2, 0.2, 0.4)), Pic("/c", new NRect(0.35, 0.3, 0.25, 0.35)) };
        var spots = CoverPolaroid.PlaceOnCase(pics, 7, 129, new SKRect(0, 50, 129, 144), 55);
        Assert.Equal(3, spots.Count);
        Assert.Equal(0, CoverPolaroid.CoveredFaces(spots, pics), 6);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(41)]
    public void ThePrintsOfADiscFanAroundTheHubAndNeverTouchTheHole(int hubMm)
    {
        var pics = new[] { Pic("/a", new NRect(0.38, 0.25, 0.22, 0.35)), Pic("/b", new NRect(0.4, 0.2, 0.2, 0.4)), Pic("/c") };
        var centre = new SKPoint(59, 59);
        var keep = (hubMm / 2f) + 3f;
        var spots = CoverPolaroid.PlaceOnDisc(pics, 3, centre, keep, 57.5f, 38, 0.28f * 118);
        Assert.NotEmpty(spots);
        foreach (var spot in spots)
        {
            Assert.True(CoverPolaroid.DistanceTo(spot, centre) >= keep, $"a print is {CoverPolaroid.DistanceTo(spot, centre):0.0} mm from the middle, the keep-out is {keep}");
            Assert.All(spot.Corners(), p => Assert.True(Dist(p, centre) <= 57.5f));
        }

        Assert.Equal(0, CoverPolaroid.CoveredFaces(spots, pics), 6);
    }

    // ---------------- backs ----------------

    private static PanelContext BackContext(CoverDesign design, float w, float h, SKCanvas canvas, CoverImageCache images)
    {
        return new PanelContext { Canvas = canvas, Design = design, Images = images, Settings = new RenderSettings(), Role = PanelRole.Back, W = w, H = h, Outer = new SKRect(0, 0, w, h) };
    }

    [Theory]
    [InlineData(129, 148, 1)]
    [InlineData(129, 148, 4)]
    [InlineData(129, 148, 12)]
    [InlineData(129.5, 183, 4)]
    [InlineData(137, 118, 1)]
    [InlineData(137, 118, 4)]
    [InlineData(137, 118, 12)]
    public void TheBackOfACaseHasNoBigEmptyBand(float w, float h, int chapters)
    {
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        using var images = new CoverImageCache();
        foreach (var mode in new[] { "chapters", "grid" })
        {
            var design = DesignWith(Array.Empty<NRect>(), chapters: chapters) with { BackMode = mode };
            var plan = CoverPainter.PlanBack(BackContext(design, w, h, canvas, images), light: false);
            Assert.True(plan.LargestGap <= 0.17f * h, $"{mode} with {chapters} chapters on {w} x {h}: a gap of {plan.LargestGap:0.0} mm ({100 * plan.LargestGap / h:0} %)");
            var span = plan.Blocks.Max(b => b.Bottom) - plan.Blocks.Min(b => b.Top);
            Assert.True(span >= 0.8f * h, $"the content spans {100 * span / h:0} % of the panel");
        }
    }

    // ---------------- text size ----------------

    [Theory]
    [InlineData(CoverFormat.BluRayCase)]
    [InlineData(CoverFormat.DvdCase)]
    [InlineData(CoverFormat.CdFront)]
    [InlineData(CoverFormat.CdBack)]
    [InlineData(CoverFormat.DiscPrint)]
    [InlineData(CoverFormat.DiscLabelSheet)]
    public void NothingIsPrintedUnderSevenPoints(CoverFormat format)
    {
        var geo = CoverGeo.Load(null);
        var colours = new[] { (new SKColor(30, 70, 120), new SKColor(220, 160, 90)), (new SKColor(80, 30, 60), new SKColor(240, 200, 120)), (new SKColor(20, 90, 60), new SKColor(200, 230, 180)), (new SKColor(120, 120, 140), new SKColor(30, 30, 50)) };
        var images = Enumerable.Range(0, 4).Select(i => new CoverImage { Path = _pictures.Make($"m{i}.jpg", 1200, 800, colours[i].Item1, colours[i].Item2), Width = 1200, Height = 800 }).ToList();
        foreach (var style in new[] { "poster", "editorial", "minimal", "mosaic", "polaroid", "map" })
        {
            foreach (var chapters in new[] { 4, 12 })
            {
                var design = DesignWith(Array.Empty<NRect>(), style, chapters) with { Hero = images[0], Images = images.Skip(1).ToList(), Tech = "Blu-ray · Full HD", Subtitle = "Asturias · 12–14 de octubre de 2026" };
                var sizes = new List<float>();
                CoverText.Recorder = sizes;
                try
                {
                    var spec = CoverFormats.Get(format, new CoverOptions { DiscInnerMm = 41 });
                    using var cache = new CoverImageCache();
                    using var bitmap = new SKBitmap(200, 200);
                    using var canvas = new SKCanvas(bitmap);
                    canvas.Scale(200f / (float)spec.SheetW);
                    CoverRenderer.DrawArt(canvas, design, spec, cache, new RenderSettings { Geo = geo, PixelsPerUnit = 2 }, bleed: true);
                }
                finally
                {
                    CoverText.Recorder = null;
                }

                Assert.NotEmpty(sizes);
                Assert.True(sizes.Min() >= PanelContext.MinPrintMm - 0.01f, $"{style} on {format} with {chapters} chapters prints text at {sizes.Min():0.00} mm ({sizes.Min() / 25.4 * 72:0.0} pt)");
            }
        }
    }

    // ---------------- words ----------------

    [Fact]
    public void ASynopsisReadsLikeASentenceNotAFilledInTemplate()
    {
        Assert.Equal("Una película de 1 minuto, rodada en Somiedo, Teverga y Gijón. Se cuenta en 4 capítulos y suena con 1 canción.", CoverContent.Synopsis("es", 1, new[] { "Somiedo", "Teverga", "Gijón" }, 4, 1));
        Assert.Equal("Una película de 12 minutos.", CoverContent.Synopsis("es", 12, Array.Empty<string>(), 1, 0));
        Assert.Equal("Una película de 3 minutos, rodada en Gijón. Suena con 2 canciones.", CoverContent.Synopsis("es", 3, new[] { "Gijón" }, 1, 2));
        Assert.Equal("A 1-minute film shot in Gijón. Told in 4 chapters and set to 1 song.", CoverContent.Synopsis("en", 1, new[] { "Gijón" }, 4, 1));
    }

    [Fact]
    public void TheEnglishByOfACreditIsTranslatedInSpanishOnly()
    {
        Assert.Equal("«Sunrise Walk» de Kevin MacLeod (incompetech.com) · CC BY 4.0", CoverContent.LocaliseCredit("«Sunrise Walk» by Kevin MacLeod (incompetech.com) · CC BY 4.0", "es"));
        Assert.Equal("«Sunrise Walk» by Kevin MacLeod · CC BY 4.0", CoverContent.LocaliseCredit("«Sunrise Walk» by Kevin MacLeod · CC BY 4.0", "en"));
    }

    // ---------------- an unreadable picture ----------------

    [Fact]
    public void AMissingPictureAddsAWarning()
    {
        var design = DesignWith(Array.Empty<NRect>()) with { Hero = Pic("/does/not/exist.jpg") };
        var spec = CoverFormats.Get(CoverFormat.CdFront);
        using var cache = new CoverImageCache();
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        var settings = new RenderSettings { PixelsPerUnit = 1 };
        CoverRenderer.DrawArt(canvas, design, spec, cache, settings, bleed: false);
        Assert.Contains(settings.Warnings, w => w.Contains("exist.jpg", StringComparison.Ordinal));
        var english = new RenderSettings { PixelsPerUnit = 1 };
        CoverRenderer.DrawArt(canvas, design with { Lang = "en" }, spec, cache, english, bleed: false);
        Assert.Contains(english.Warnings, w => w.Contains("could not be read", StringComparison.Ordinal));
    }
}
