using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Photobook;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>«Fotolibro» and «Libreto del viaje»: formats, face-safe crops, templates, the layout engine, the PDF and the saddle-stitch imposition. No models: faces are given by hand.</summary>
[Collection("Language")]
public sealed class PhotobookTests : IDisposable
{
    private readonly string _oldLang = Loc.Current;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-photobook-tests-" + Guid.NewGuid().ToString("N"));

    public PhotobookTests()
    {
        Loc.Current = Loc.Spanish;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Loc.Current = _oldLang;
        TestFiles.DeleteDirectory(_dir);
    }

    // ---------- helpers ----------

    private string MakeJpeg(string name, int w, int h, int hue)
    {
        var path = Path.Combine(_dir, name + ".jpg");
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var c = surface.Canvas;
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, h), new[] { SKColor.FromHsv(hue, 60, 85), SKColor.FromHsv((hue + 70) % 360, 70, 55) }, null, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        c.DrawRect(0, 0, w, h, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private BookInput Input(int count, int chapters = 2, bool faces = false, int w = 1600, int h = 1067, string placePrefix = "Lugar")
    {
        var photos = new Dictionary<string, BookPhoto>(StringComparer.Ordinal);
        var ids = new List<string>();
        var day = new DateTimeOffset(2025, 8, 12, 10, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            var portrait = i % 3 == 1;
            var pw = portrait ? h : w;
            var ph = portrait ? w : h;
            var id = $"c{i:D3}";
            photos[id] = new BookPhoto
            {
                Id = id,
                Path = MakeJpeg(id, pw / 4, ph / 4, (i * 37) % 360),
                Width = pw,
                Height = ph,
                Importance = ((i * 7) % 10) / 10.0,
                TakenAt = day.AddHours(i * 6),
                Place = $"{placePrefix} {(i * chapters / Math.Max(1, count)) + 1}",
                Lat = 43 + (i * chapters / Math.Max(1, count)),
                Lon = -5 - (i * chapters / Math.Max(1, count)),
                Faces = faces ? new List<BoxN> { new(0.12, 0.2, 0.14, 0.2) } : new List<BoxN>(),
            };
            ids.Add(id);
        }

        var list = new List<BookChapter>();
        var per = (int)Math.Ceiling(count / (double)chapters);
        for (var c = 0; c < chapters; c++)
        {
            var part = ids.Skip(c * per).Take(per).ToList();
            if (part.Count > 0)
            {
                list.Add(new BookChapter { Title = $"Capítulo {c + 1}", Subtitle = $"{placePrefix} {c + 1}", PhotoIds = part });
            }
        }

        return new BookInput
        {
            Title = "Asturias",
            Subtitle = "12–17 de agosto de 2025",
            Photos = photos,
            Chapters = list,
            Stops = new List<BookStop> { new("Gijón", 43.53, -5.66), new("Oviedo", 43.36, -5.84), new("Cangas de Onís", 43.35, -5.12) },
            Music = new List<string> { "Aire de verano · Los Vientos" },
            MusicCredits = new List<string> { "«Camino» de Marta Sol, CC BY 4.0" },
        };
    }

    private static (int Pages, double Width, double Height) ReadPdf(byte[] bytes)
    {
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-", text);
        var pages = System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count;
        var box = System.Text.RegularExpressions.Regex.Match(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
        Assert.True(box.Success, "a MediaBox");
        return (pages, double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private const double Pt = 72.0 / 25.4;

    // ---------- formats ----------

    [Fact]
    public void FormatTableHasThePhotobookSizesAndTheCaseBooklets()
    {
        Assert.Equal((297, 210), (BookFormats.Find("a4-landscape").WidthMm, BookFormats.Find("a4-landscape").HeightMm));
        Assert.Equal((210, 297), (BookFormats.Find("a4-portrait").WidthMm, BookFormats.Find("a4-portrait").HeightMm));
        Assert.Equal((300, 300), (BookFormats.Find("square-30").WidthMm, BookFormats.Find("square-30").HeightMm));
        Assert.Equal((210, 210), (BookFormats.Find("square-21").WidthMm, BookFormats.Find("square-21").HeightMm));
        var cd = BookFormats.Find("booklet-cd");
        Assert.Equal((120, 120, BookFamily.Booklet), (cd.WidthMm, cd.HeightMm, cd.Family));
        Assert.Equal((120.0, 180.0), (BookFormats.Find("booklet-dvd").WidthMm, BookFormats.Find("booklet-dvd").HeightMm));
        Assert.Equal((117.5, 145.3), (BookFormats.Find("booklet-bluray").WidthMm, BookFormats.Find("booklet-bluray").HeightMm));
        Assert.Throws<ArgumentException>(() => BookFormats.Find("a0"));
        // type is bigger relative to the page in a booklet
        Assert.True(BookFormats.TypeScale(cd) >= 1);
    }

    // ---------- crop ----------

    [Fact]
    public void ACropNeverCutsAFaceWhenItFits()
    {
        // a 3:2 photo with a face at the far left, cropped to a square
        var face = new BoxN(0.04, 0.25, 0.12, 0.28);
        var r = SafeCrop.Compute(1.5, 1.0, new[] { face }, null, null);
        Assert.False(r.CutsFace);
        Assert.True(r.Crop.X <= SafeCrop.Padded(face).X + 1e-9);
        Assert.Equal(1.0 / 1.5, r.Crop.W, 6);
        Assert.Equal(1.0, r.Crop.H, 6);
        Assert.True(SafeCrop.Overlap(r.Crop, face) > 0.999);
    }

    [Fact]
    public void ATallCropKeepsHeadroomAboveTheFace()
    {
        var face = new BoxN(0.4, 0.1, 0.2, 0.15);
        var r = SafeCrop.Compute(1.0, 16.0 / 9.0, new[] { face }, null, null);
        Assert.False(r.CutsFace);
        Assert.True(r.Crop.Y <= face.Y - (0.3 * face.H));
    }

    [Fact]
    public void ACloseUpFaceThatFitsWithoutItsPaddingIsKeptWhole()
    {
        // a 2:3 portrait with a close-up face low in the frame, cropped to a 3:2 landscape slot: the window is 0.444 high, the padded face 0.61,
        // the bare face 0.40. Before, the window fell back to the default position and kept under a third of the face.
        var face = new BoxN(0.3, 0.55, 0.4, 0.4);
        var r = SafeCrop.Compute(2.0 / 3.0, 1.5, new[] { face }, null, null);
        Assert.False(r.CutsFace);
        Assert.True(SafeCrop.Overlap(r.Crop, face) > 0.999);
    }

    [Fact]
    public void AFaceBiggerThanTheWindowGetsTheWindowCentredOnIt()
    {
        var face = new BoxN(0.3, 0.3, 0.4, 0.6);
        var r = SafeCrop.Compute(2.0 / 3.0, 1.5, new[] { face }, null, null);
        Assert.True(r.CutsFace);
        var centre = r.Crop.Y + (r.Crop.H / 2);
        Assert.Equal(face.Y + (face.H / 2), centre, 3);
    }

    [Fact]
    public void WhenTwoFacesCannotShareTheWindowItSaysSoAndKeepsTheBiggest()
    {
        var big = new BoxN(0.05, 0.3, 0.2, 0.3);
        var far = new BoxN(0.85, 0.3, 0.1, 0.15);
        var r = SafeCrop.Compute(2.0, 0.8, new[] { big, far }, null, null);
        Assert.True(r.CutsFace || SafeCrop.Overlap(r.Crop, far) < 0.01);
        Assert.True(SafeCrop.Overlap(r.Crop, big) > 0.999);
    }

    [Fact]
    public void TheSubjectAndTheSalientRegionAreKeptWhenThereAreNoFaces()
    {
        var subject = new BoxN(0.6, 0.2, 0.3, 0.5);
        var r = SafeCrop.Compute(1.5, 1.0, Array.Empty<BoxN>(), subject, null);
        Assert.True(SafeCrop.Overlap(r.Crop, subject) > 0.999);
        Assert.False(r.CutsSubject);
    }

    [Fact]
    public void ABoxOfAMaskIgnoresStrayPixels()
    {
        var plane = new byte[100 * 80];
        for (var y = 20; y < 60; y++)
        {
            for (var x = 30; x < 70; x++)
            {
                plane[(y * 100) + x] = 255;
            }
        }

        plane[(2 * 100) + 2] = 255;
        var box = SafeCrop.BoxOfMask(plane, 100, 80)!;
        Assert.Equal(0.3, box.X, 2);
        Assert.Equal(0.25, box.Y, 2);
        Assert.Equal(0.4, box.W, 2);
        Assert.Equal(0.5, box.H, 2);
        Assert.Null(SafeCrop.BoxOfMask(new byte[100 * 80], 100, 80));
    }

    // ---------- templates ----------

    [Theory]
    [InlineData("a4-landscape")]
    [InlineData("a4-portrait")]
    [InlineData("square-21")]
    [InlineData("booklet-dvd")]
    public void EveryTemplateKeepsItsPicturesInsideThePageAndApart(string format)
    {
        var f = BookFormats.Find(format);
        foreach (var page in new[] { 2, 3 })
        {
            var g = PageGeo.For(f, page);
            foreach (var t in BookTemplates.All)
            {
                foreach (var caption in new[] { false, true })
                {
                    var aspects = Enumerable.Range(0, t.Photos).Select(i => i % 2 == 0 ? 1.5 : 0.75).ToList();
                    var geo = t.Build(g, aspects, caption);
                    Assert.Equal(t.Photos, geo.Slots.Count);
                    foreach (var s in geo.Slots)
                    {
                        Assert.True(s.W > 5 && s.H > 5, $"{t.Id} slot too small");
                        Assert.True(s.X >= -0.01 && s.Y >= -0.01 && s.Right <= f.WidthMm + 0.01 && s.Bottom <= f.HeightMm + 0.01, $"{t.Id} inside the trim");
                        if (!t.Hero && t.Kind == "photos" && t.Id is not ("one-tall" or "one-tall-inner"))
                        {
                            Assert.True(s.X >= g.L - 0.01 && s.Right <= g.R + 0.01 && s.Y >= g.T - 0.01 && s.Bottom <= g.B + 0.01, $"{t.Id} keeps the margins");
                        }
                    }

                    for (var i = 0; i < geo.Slots.Count; i++)
                    {
                        for (var j = i + 1; j < geo.Slots.Count; j++)
                        {
                            var a = geo.Slots[i];
                            var b = geo.Slots[j];
                            var overlap = Math.Min(a.Right, b.Right) > Math.Max(a.X, b.X) + 0.01 && Math.Min(a.Bottom, b.Bottom) > Math.Max(a.Y, b.Y) + 0.01;
                            Assert.False(overlap, $"{t.Id} slots {i} and {j} overlap");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void ThereAreTemplatesForOneToFourPicturesAndForOpeners()
    {
        foreach (var n in new[] { 1, 2, 3, 4 })
        {
            Assert.Contains(BookTemplates.All, t => t.Kind == "photos" && t.Photos == n && !t.Hero);
        }

        Assert.Contains(BookTemplates.All, t => t.Id == "hero" && t.Hero);
        Assert.Contains(BookTemplates.All, t => t.Kind == "opener");
        Assert.Contains(BookTemplates.All, t => t.Kind == "journal");
    }

    // ---------- the layout ----------

    [Theory]
    [InlineData("a4-landscape", 14, 6)]
    [InlineData("a4-portrait", 31, 8)]
    [InlineData("square-30", 9, 4)]
    [InlineData("square-21", 50, 12)]
    public void APhotobookAlwaysHasAnEvenNumberOfPagesWithACoverAndABack(string format, int photos, int min)
    {
        var layout = BookLayoutEngine.Create(Input(photos), new BookOptions { Format = format, MinPages = min, MaxPages = 60 });
        Assert.Equal(0, layout.Pages.Count % 2);
        Assert.Equal(PageKinds.Cover, layout.Pages[0].Kind);
        Assert.Equal(PageKinds.Back, layout.Pages[^1].Kind);
        Assert.All(layout.Pages.Select((p, i) => (p, i)), x => Assert.Equal(x.i + 1, x.p.Index));
        Assert.True(layout.Pages.Count >= min || layout.Warnings.Any(w => w.Kind == "few-pages"));
        Assert.True(layout.Pages.Count <= 60);
    }

    [Fact]
    public void TheRangeOfPagesIsRespected()
    {
        var input = Input(60, 4);
        var small = BookLayoutEngine.Create(input, new BookOptions { MinPages = 10, MaxPages = 14, Density = 0.1 });
        Assert.InRange(small.Pages.Count, 10, 14);
        var big = BookLayoutEngine.Create(input, new BookOptions { MinPages = 30, MaxPages = 40, Density = 0.9 });
        Assert.InRange(big.Pages.Count, 30, 40);
    }

    [Fact]
    public void WhenThePageLimitCannotHoldThePhotosTheLeastImportantStayOut()
    {
        var input = Input(80, 4);
        var layout = BookLayoutEngine.Create(input, new BookOptions { MinPages = 6, MaxPages = 12, Density = 1 });
        Assert.True(layout.Pages.Count <= 12);
        Assert.NotEmpty(layout.Dropped);
        Assert.Contains(layout.Warnings, w => w.Kind == "dropped" && w.Count == layout.Dropped.Count);
        var kept = layout.Pages.SelectMany(p => p.Slots).Select(s => s.PhotoId).ToHashSet();
        var meanKept = kept.Average(id => input.Photos[id].Importance);
        var meanDropped = layout.Dropped.Average(id => input.Photos[id].Importance);
        Assert.True(meanKept > meanDropped);
    }

    [Fact]
    public void AirierBooksHaveFewerPicturesPerPageThanFullOnes()
    {
        var input = Input(48, 3);
        var airy = BookLayoutEngine.Create(input, new BookOptions { MinPages = 8, MaxPages = 100, Density = 0 });
        var full = BookLayoutEngine.Create(input, new BookOptions { MinPages = 8, MaxPages = 100, Density = 1 });
        Assert.True(airy.Pages.Count > full.Pages.Count);
    }

    [Fact]
    public void NoFaceIsCutInAnySlotOfTheBook()
    {
        var layout = BookLayoutEngine.Create(Input(30, 3, faces: true), new BookOptions { MinPages = 12, MaxPages = 40 });
        foreach (var slot in layout.Pages.SelectMany(p => p.Slots))
        {
            var photo = layout.Photos[slot.PhotoId];
            foreach (var face in photo.Faces)
            {
                Assert.True(SafeCrop.Overlap(slot.Crop, face) > 0.97, $"face of {photo.Id} inside its crop");
            }
        }
    }

    [Fact]
    public void AFullPagePictureIsOnlyUsedWhenItsShapeAndItsFaceAllowIt()
    {
        // a very tall photo never goes full page on a landscape book; a photo with a face at the edge of the crop neither
        var input = Input(20, 1);
        var tall = input.Photos["c001"] with { Width = 800, Height = 2400, Importance = 1 };
        input.Photos["c001"] = tall;
        var layout = BookLayoutEngine.Create(input, new BookOptions { Format = "a4-landscape", MinPages = 8, MaxPages = 40 });
        var page = layout.Pages.FirstOrDefault(p => p.Slots.Any(s => s.PhotoId == "c001"));
        if (page is not null && page.Kind == PageKinds.Photos)
        {
            Assert.NotEqual("hero", page.TemplateId);
        }
    }

    [Fact]
    public void TheDpiOfEverySlotIsComputedAndAWarningIsGivenPerPhotoThatIsTooSmall()
    {
        var input = Input(8, 1, w: 640, h: 427);
        var layout = BookLayoutEngine.Create(input, new BookOptions { MinPages = 6, MaxPages = 20 });
        Assert.All(layout.Pages.SelectMany(p => p.Slots), s => Assert.True(s.Dpi > 0));
        var warned = layout.Warnings.Where(w => w.Kind == "dpi").ToList();
        Assert.NotEmpty(warned);
        foreach (var w in warned)
        {
            var slot = layout.Pages[w.Page - 1].Slots.First(s => s.PhotoId == w.PhotoId);
            Assert.True(slot.Dpi < 300);
            Assert.Equal(Math.Round(slot.Dpi), w.Value);
        }

        // a big photo does not warn
        var sharp = BookLayoutEngine.Create(Input(6, 1, w: 6000, h: 4000), new BookOptions { Format = "square-21", MinPages = 6, MaxPages = 12, Density = 0.7 });
        Assert.DoesNotContain(sharp.Warnings, w => w.Kind == "dpi");
    }

    [Fact]
    public void TheSameInputAlwaysGivesTheSameBook()
    {
        var input = Input(26, 3, faces: true);
        var options = new BookOptions { MinPages = 12, MaxPages = 30, Seed = 3 };
        var a = JsonSerializer.Serialize(BookLayoutEngine.Create(input, options), ProjectJson.Options);
        var b = JsonSerializer.Serialize(BookLayoutEngine.Create(input, options), ProjectJson.Options);
        Assert.Equal(a, b);
        var other = JsonSerializer.Serialize(BookLayoutEngine.Create(input, options with { Seed = 9 }), ProjectJson.Options);
        Assert.NotEqual(a, other);
    }

    [Fact]
    public void ChaptersStartWithAnOpenerAndAMapPageIsAddedWhenThereAreStops()
    {
        var layout = BookLayoutEngine.Create(Input(30, 3), new BookOptions { MinPages = 12, MaxPages = 40 });
        Assert.Contains(layout.Pages, p => p.Kind == PageKinds.Map && p.Map is { Stops.Count: 3 });
        Assert.Equal(3, layout.Pages.Count(p => p.Kind == PageKinds.Opener));
        var noMap = Input(30, 3);
        noMap.Stops.Clear();
        Assert.DoesNotContain(BookLayoutEngine.Create(noMap, new BookOptions { MinPages = 12, MaxPages = 40 }).Pages, p => p.Kind == PageKinds.Map);
    }

    [Fact]
    public void ThePicturesFollowTheOrderOfTheFilm()
    {
        var input = Input(24, 1);
        var layout = BookLayoutEngine.Create(input, new BookOptions { MinPages = 8, MaxPages = 60, Density = 0.4 });
        var order = layout.Pages.SelectMany(p => p.Slots.Select(s => s.PhotoId)).ToList();
        var coverId = layout.Pages[0].Slots.Single().PhotoId;
        // between pages the order never goes back (inside a page the biggest slot may take the best picture)
        var perPage = layout.Pages.Skip(1).Select(p => p.Slots.Select(s => s.PhotoId).OrderBy(x => x, StringComparer.Ordinal).ToList()).Where(l => l.Count > 0).ToList();
        for (var i = 1; i < perPage.Count; i++)
        {
            Assert.True(string.CompareOrdinal(perPage[i - 1][^1], perPage[i][0]) < 0 || perPage[i - 1].Contains(coverId), $"page group {i} follows the previous one");
        }

        Assert.Equal(order.Count, order.Distinct().Count());
    }

    [Fact]
    public void TheCaptionOfAScenePrintsUnderItsPicture()
    {
        var input = Input(6, 1);
        input.Photos["c002"] = input.Photos["c002"] with { Caption = "El primer día de playa", Importance = 0.1 };
        var layout = BookLayoutEngine.Create(input, new BookOptions { MinPages = 6, MaxPages = 20, Density = 0 });
        Assert.Contains(layout.Pages.SelectMany(p => p.Texts), t => t.Role == "caption" && t.Text == "El primer día de playa");
    }

    [Fact]
    public void TheCoverCarriesTheTitleTheDatesAndTheBestPhoto()
    {
        var input = Input(12, 2);
        var layout = BookLayoutEngine.Create(input, new BookOptions { Title = "Mi viaje", MinPages = 8, MaxPages = 30 });
        var cover = layout.Pages[0];
        Assert.Equal("Mi viaje", cover.Texts.Single(t => t.Role == "title").Text);
        Assert.Equal("12–17 de agosto de 2025", cover.Texts.Single(t => t.Role == "subtitle").Text);
        Assert.Single(cover.Slots);
        Assert.True(cover.Slots[0].Bleeds);
        Assert.True(cover.Slots[0].X < 0 && cover.Slots[0].W > layout.WidthMm);
        Assert.Equal(layout.Pages[^1].Kind, PageKinds.Back);
        Assert.Contains(layout.Pages[^1].Texts, t => t.Role == "credits" && t.Text.Contains("CC BY", StringComparison.Ordinal));
    }

    // ---------- hand edits ----------

    [Fact]
    public void AnotherTemplateOnAPageKeepsItsPictures()
    {
        var layout = BookLayoutEngine.Create(Input(30, 2), new BookOptions { MinPages = 10, MaxPages = 40, Density = 0.7 });
        var page = layout.Pages.First(p => p.Kind == PageKinds.Photos && p.Alternatives.Count > 1 && p.Slots.Count >= 2);
        var ids = page.Slots.Select(s => s.PhotoId).OrderBy(x => x).ToList();
        var changed = BookLayoutEngine.ChangeTemplate(layout, page.Index, null);
        var after = changed.Pages[page.Index - 1];
        Assert.NotEqual(page.TemplateId, after.TemplateId);
        Assert.Equal(ids, after.Slots.Select(s => s.PhotoId).OrderBy(x => x).ToList());
        Assert.Equal(layout.Pages.Count, changed.Pages.Count);
        Assert.Throws<ArgumentException>(() => BookLayoutEngine.ChangeTemplate(layout, page.Index, "no-such-template"));
    }

    [Fact]
    public void TwoPicturesCanBeSwapped()
    {
        var layout = BookLayoutEngine.Create(Input(30, 2), new BookOptions { MinPages = 10, MaxPages = 40, Density = 0.7 });
        var pages = layout.Pages.Where(p => p.Kind == PageKinds.Photos && p.Slots.Count >= 2).Take(2).ToList();
        var a = pages[0].Slots[0].PhotoId;
        var b = pages[1].Slots[1].PhotoId;
        var swapped = BookLayoutEngine.Swap(layout, pages[0].Index, 0, pages[1].Index, 1);
        Assert.Equal(b, swapped.Pages[pages[0].Index - 1].Slots[0].PhotoId);
        Assert.Equal(a, swapped.Pages[pages[1].Index - 1].Slots[1].PhotoId);
        Assert.Equal(layout.Pages.Count, swapped.Pages.Count);
        // and inside one page
        var same = BookLayoutEngine.Swap(layout, pages[0].Index, 0, pages[0].Index, 1);
        Assert.Equal(pages[0].Slots[1].PhotoId, same.Pages[pages[0].Index - 1].Slots[0].PhotoId);
    }

    [Fact]
    public void RemovingAPhotoKeepsThePageCountEvenAndTheBookWithoutIt()
    {
        var layout = BookLayoutEngine.Create(Input(26, 2), new BookOptions { MinPages = 8, MaxPages = 60, Density = 0 });
        var victim = layout.Pages.First(p => p.Kind == PageKinds.Photos && p.Slots.Count == 1).Slots[0].PhotoId;
        var after = BookLayoutEngine.Remove(layout, victim);
        Assert.DoesNotContain(after.Pages.SelectMany(p => p.Slots), s => s.PhotoId == victim);
        Assert.Equal(0, after.Pages.Count % 2);
        Assert.Contains(victim, after.Excluded);
        Assert.Equal(PageKinds.Back, after.Pages[^1].Kind);
        // a photo of a page with several: the page is laid out again with one picture less
        var multi = layout.Pages.First(p => p.Kind == PageKinds.Photos && p.Slots.Count >= 2);
        var id = multi.Slots[0].PhotoId;
        var smaller = BookLayoutEngine.Remove(layout, id);
        Assert.DoesNotContain(smaller.Pages.SelectMany(p => p.Slots), s => s.PhotoId == id);
        // laying the book out again with the exclusion keeps the photo out
        var again = BookLayoutEngine.Create(Input(26, 2), new BookOptions { MinPages = 8, MaxPages = 60, Density = 0 }, after.Excluded);
        Assert.DoesNotContain(again.Pages.SelectMany(p => p.Slots), s => s.PhotoId == victim);
    }

    // ---------- booklets ----------

    [Theory]
    [InlineData("booklet-cd", 6)]
    [InlineData("booklet-dvd", 14)]
    [InlineData("booklet-bluray", 3)]
    public void ABookletHasAMultipleOfFourPagesWithBlankNotePagesToPadIt(string format, int photos)
    {
        var layout = BookLayoutEngine.Create(Input(photos, 2), new BookOptions { Format = format, MinPages = 4, MaxPages = 16 });
        Assert.Equal(0, layout.Pages.Count % 4);
        Assert.Equal(PageKinds.Cover, layout.Pages[0].Kind);
        Assert.Equal(PageKinds.Back, layout.Pages[^1].Kind);
        // one song and its credit read on the back cover: no page of its own, which would be almost empty
        Assert.DoesNotContain(layout.Pages, p => p.Kind == PageKinds.Tracks);
        Assert.Contains(layout.Pages[^1].Texts, t => t.Text.Contains("CC BY", StringComparison.Ordinal));
        Assert.Contains(layout.Pages, p => p.Kind == PageKinds.Journal);
        Assert.All(layout.Pages.Where(p => p.Kind == PageKinds.Journal), p => Assert.InRange(p.Slots.Count, 1, 2));
        Assert.True(layout.Pages.Count <= 16);
    }

    [Fact]
    public void AMinimumOfPagesPadsABookletWithNotes()
    {
        var layout = BookLayoutEngine.Create(Input(2, 1), new BookOptions { Format = "booklet-cd", MinPages = 12, MaxPages = 16 });
        Assert.Equal(12, layout.Pages.Count);
        Assert.True(layout.Pages.Count(p => p.Kind == PageKinds.Notes) >= 4);
    }

    [Fact]
    public void ManyChaptersAreJoinedToFitTheBooklet()
    {
        var layout = BookLayoutEngine.Create(Input(40, 10), new BookOptions { Format = "booklet-cd", MinPages = 4, MaxPages = 12 });
        Assert.True(layout.Pages.Count <= 12);
        Assert.Equal(0, layout.Pages.Count % 4);
    }

    [Fact]
    public void ABookletPageGetsBiggerTypeThanAPhotobookPage()
    {
        var booklet = BookLayoutEngine.Create(Input(8, 2), new BookOptions { Format = "booklet-cd", MinPages = 4, MaxPages = 12 });
        var book = BookLayoutEngine.Create(Input(8, 2), new BookOptions { Format = "a4-landscape", MinPages = 4, MaxPages = 12 });
        var a = booklet.Pages.SelectMany(p => p.Texts).Where(t => t.Role == "caption" || t.Role == "tracks").Select(t => t.SizePt / 1).DefaultIfEmpty(8).Min();
        Assert.True(a >= 7, "readable type in a booklet");
        var ratioBooklet = booklet.Pages[0].Texts.Single(t => t.Role == "title").SizePt / booklet.HeightMm;
        var ratioBook = book.Pages[0].Texts.Single(t => t.Role == "title").SizePt / book.HeightMm;
        Assert.True(ratioBooklet > ratioBook);
    }

    [Theory]
    [InlineData(8, "8-1,2-7,6-3,4-5")]
    [InlineData(4, "4-1,2-3")]
    [InlineData(12, "12-1,2-11,10-3,4-9,8-5,6-7")]
    public void TheImpositionPairsThePagesOfASaddleStitch(int pages, string expected)
    {
        var sheets = BookLayoutEngine.Imposition(pages);
        Assert.Equal(expected, string.Join(',', sheets.Select(s => $"{s.Left}-{s.Right}")));
        // every page appears once
        Assert.Equal(Enumerable.Range(1, pages), sheets.SelectMany(s => new[] { s.Left, s.Right }).OrderBy(x => x));
        Assert.Throws<ArgumentException>(() => BookLayoutEngine.Imposition(6));
    }

    // ---------- the PDF ----------

    [Fact]
    public void ThePdfHasOnePagePerLayoutPageAtTheTrimPlusBleedSize()
    {
        var layout = BookLayoutEngine.Create(Input(10, 2), new BookOptions { Format = "a4-landscape", MinPages = 8, MaxPages = 16 });
        var bytes = BookPdf.ToBytes(layout, new FileBookImages());
        var pdf = ReadPdf(bytes);
        Assert.Equal(layout.Pages.Count, pdf.Pages);
        Assert.Equal(((297 + 6) * Pt), pdf.Width, 0);
        Assert.Equal(((210 + 6) * Pt), pdf.Height, 0);
        Assert.Equal(pdf.Pages, BookPdf.PdfPageCount(layout));
    }

    [Fact]
    public void CropMarksMakeThePageBiggerAndTheBleedCanBeChanged()
    {
        var input = Input(8, 1);
        var marks = BookLayoutEngine.Create(input, new BookOptions { Format = "square-21", MinPages = 6, MaxPages = 12, CropMarks = true, BleedMm = 5 });
        var pdf = ReadPdf(BookPdf.ToBytes(marks, new FileBookImages()));
        Assert.Equal((210 + (2 * (5 + BookPdf.MarkLengthMm))) * Pt, pdf.Width, 0);
        Assert.Equal(pdf.Width, pdf.Height, 0);
        var size = BookPdf.PageSizeMm(marks);
        Assert.Equal(230, size.Width, 3);
    }

    [Fact]
    public void ThePdfIsTheSameEveryTimeAndEmbedsItsFonts()
    {
        var layout = BookLayoutEngine.Create(Input(8, 2, faces: true), new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 12 });
        var a = BookPdf.ToBytes(layout, new FileBookImages());
        var b = BookPdf.ToBytes(layout, new FileBookImages());
        Assert.Equal(a.Length, b.Length);
        Assert.True(a.AsSpan().SequenceEqual(b), "byte for byte");
        var text = System.Text.Encoding.Latin1.GetString(a);
        Assert.Contains("/FontFile2", text, StringComparison.Ordinal);
        Assert.Contains("DCTDecode", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnImposedBookletHasHalfThePdfPagesAtTwiceTheWidth()
    {
        var layout = BookLayoutEngine.Create(Input(8, 2), new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 8, Imposed = true });
        Assert.Equal(8, layout.Pages.Count);
        Assert.Equal(4, BookPdf.PdfPageCount(layout));
        var pdf = ReadPdf(BookPdf.ToBytes(layout, new FileBookImages()));
        Assert.Equal(4, pdf.Pages);
        Assert.Equal((240 + 6) * Pt, pdf.Width, 0);
        Assert.Equal((120 + 6) * Pt, pdf.Height, 0);
        var reading = layout with { Imposed = false };
        Assert.Equal(8, ReadPdf(BookPdf.ToBytes(reading, new FileBookImages())).Pages);
    }

    [Fact]
    public void ThePicturesAreCutAtTheDensityWantedAndNeverEnlarged()
    {
        var layout = BookLayoutEngine.Create(Input(6, 1, w: 1600, h: 1067), new BookOptions { Format = "square-21", MinPages = 6, MaxPages = 12 });
        var photo = layout.Photos.Values.First();
        var slot = layout.Pages.SelectMany(p => p.Slots).First(s => s.PhotoId == photo.Id);
        var renderer = new BookRenderer(layout, new FileBookImages());
        // the test pictures are a quarter of their declared size, so a request for 300 dpi is limited by the file
        using var image = renderer.PrepareImage(photo, slot, 300, true)!;
        var wanted = slot.W / 25.4 * 300;
        Assert.True(image.Width <= wanted + 1);
        Assert.True(image.Width <= photo.Width / 4.0 * slot.Crop.W + 1);
    }

    [Fact]
    public void ThePreviewOfASpreadIsAPngOfTheRightShape()
    {
        var layout = BookLayoutEngine.Create(Input(12, 2), new BookOptions { Format = "a4-landscape", MinPages = 8, MaxPages = 16 });
        var spreads = BookPdf.Spreads(layout);
        Assert.Equal(new[] { 1 }, spreads[0]);
        Assert.Equal(new[] { 2, 3 }, spreads[1]);
        Assert.Equal(new[] { layout.Pages.Count }, spreads[^1]);
        Assert.Equal(layout.Pages.Count, spreads.Sum(s => s.Length));
        var png = BookPdf.PreviewPng(layout, new FileBookImages(), spreads[1], 2);
        using var image = SKBitmap.Decode(png);
        Assert.Equal((int)Math.Ceiling(297 * 2 * 2.0), image.Width);
        Assert.Equal((int)Math.Ceiling(210 * 2.0), image.Height);
    }

    [Fact]
    public void ThePhotoLookIsAppliedToThePrintedPicture()
    {
        var neutral = BookLookFilter.Create(new BookLook());
        Assert.Null(neutral);
        using var filter = BookLookFilter.Create(new BookLook { Exposure = 1 })!;
        using var surface = SKSurface.Create(new SKImageInfo(2, 2));
        surface.Canvas.Clear(new SKColor(60, 60, 60));
        using var paint = new SKPaint { ColorFilter = filter };
        using var other = SKSurface.Create(new SKImageInfo(2, 2));
        using var snapshot = surface.Snapshot();
        other.Canvas.DrawImage(snapshot, 0, 0, new SKSamplingOptions(), paint);
        using var bitmap = new SKBitmap(2, 2);
        other.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
        Assert.InRange(bitmap.GetPixel(0, 0).Red, 112, 128);
    }

    [Fact]
    public void TheLookOfAClipAddsToTheFilmsAndKeepsItsCrop()
    {
        var film = new Look { Exposure = 0.3, Saturation = 0.1 };
        var clip = new Look { Exposure = 0.2, Crop = new Muninn.Core.Model.Rect(0.1, 0.1, 0.8, 0.8), Rotate = 90 };
        var look = BookLook.From(film, clip)!;
        Assert.Equal(0.5, look.Exposure, 6);
        Assert.Equal(0.1, look.Saturation, 6);
        Assert.Equal(90, look.Rotate);
        Assert.Equal(0.8, look.Crop!.W, 6);
        Assert.Null(BookLook.From(null, null));
        // the cropped and turned picture decides the shape the layout crops for
        var photo = new BookPhoto { Id = "x", Path = "x", Width = 3000, Height = 2000, Look = look };
        var e = EffectivePhoto.Of(photo);
        Assert.Equal(2000 * 0.8 / (3000 * 0.8), e.Aspect, 3);
    }

    [Fact]
    public void StillsOfAVideoPreferASharpFrameOverABlackOne()
    {
        var sharp = Path.Combine(_dir, "sharp.jpg");
        var soft = Path.Combine(_dir, "soft.jpg");
        var black = Path.Combine(_dir, "black.jpg");
        using (var surface = SKSurface.Create(new SKImageInfo(320, 200)))
        {
            surface.Canvas.Clear(SKColors.Gray);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = false };
            for (var i = 0; i < 20; i++)
            {
                surface.Canvas.DrawRect(i * 16, 0, 8, 200, paint);
            }

            using var img = surface.Snapshot();
            File.WriteAllBytes(sharp, img.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        }

        using (var surface = SKSurface.Create(new SKImageInfo(320, 200)))
        {
            surface.Canvas.Clear(SKColors.Gray);
            using var img = surface.Snapshot();
            File.WriteAllBytes(soft, img.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        }

        using (var surface = SKSurface.Create(new SKImageInfo(320, 200)))
        {
            surface.Canvas.Clear(SKColors.Black);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = false };
            for (var i = 0; i < 40; i++)
            {
                surface.Canvas.DrawRect(i * 8, 90, 3, 20, paint);
            }

            using var img = surface.Snapshot();
            File.WriteAllBytes(black, img.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        }

        Assert.Equal(0, StillPicker.Pick(new[] { sharp, soft }));
        Assert.Equal(1, StillPicker.Pick(new[] { soft, sharp }));
        Assert.Equal(0, StillPicker.Pick(new[] { sharp, black }));
        Assert.Equal(1, StillPicker.Pick(new[] { black, sharp }));
        Assert.Equal(-1, StillPicker.Pick(new[] { Path.Combine(_dir, "missing.jpg") }));
    }

    // ---------- reading the film ----------

    [Fact]
    public void TheFilmBecomesChaptersWithCaptionsPlacesAndDates()
    {
        var a = Path.Combine(_dir, "a.jpg");
        MakeJpeg("a", 400, 300, 10);
        var photos = Enumerable.Range(0, 4).Select(i =>
        {
            var file = MakeJpeg($"f{i}", 400, 300, i * 50);
            return new Clip
            {
                Id = $"c{i}",
                Kind = ClipKind.Photo,
                Source = file,
                SourceWidth = 4000,
                SourceHeight = 3000,
                Duration = 4,
                TakenAt = new DateTimeOffset(2025, 8, 12 + i, 10, 0, 0, TimeSpan.Zero),
                Place = new ClipPlace(i < 2 ? "Gijón" : "Oviedo", "Asturias", "ES", 43.5 - i * 0.1, -5.6 - i * 0.2),
            };
        }).ToList();
        var video = new Clip { Id = "v1", Kind = ClipKind.Video, Source = Path.Combine(_dir, "v.mp4"), Duration = 5 };
        var film = new Film
        {
            Id = "f1",
            Name = "Asturias",
            Tracks = new FilmTracks { Visual = photos.Concat(new[] { video }).ToList() },
            Chapters = new List<Chapter> { new("Playa · 12/08/2025", 0), new("Ciudad · 14/08/2025", 8) },
            TextItems = new List<TextItem> { new() { Id = "t1", Text = "Primer baño", Anchor = TextAnchor.Clip, ClipId = "c1" }, new() { Id = "t2", Text = "Auto", Anchor = TextAnchor.Clip, ClipId = "c0", Auto = "chapter-caption" } },
        };
        var project = new Project { Name = "Asturias", Films = new List<Film> { film } };
        var facts = new Dictionary<string, PhotoFacts>
        {
            [photos[0].Source] = new() { Aesthetic = 6.5, Sharpness = 0.8, Faces = new List<BoxN> { new(0.4, 0.2, 0.1, 0.15) } },
        };
        var input = BookInputBuilder.Build(project, film, facts);
        Assert.Equal(4, input.Photos.Count);
        Assert.DoesNotContain("v1", input.Photos.Keys);
        Assert.Equal(2, input.Chapters.Count);
        Assert.Equal("Playa", input.Chapters[0].Title);
        Assert.Equal(new[] { "c0", "c1" }, input.Chapters[0].PhotoIds);
        Assert.Equal("Primer baño", input.Photos["c1"].Caption);
        Assert.Null(input.Photos["c0"].Caption);
        Assert.Equal("Gijón", input.Photos["c0"].Place);
        Assert.True(input.Photos["c0"].Importance > input.Photos["c2"].Importance);
        Assert.Single(input.Photos["c0"].Faces);
        Assert.Equal(2, input.Stops.Count);
        // a video with its still is printed
        var withStill = BookInputBuilder.Build(project, film, new Dictionary<string, PhotoFacts> { [BookInputBuilder.FactsKey(video)] = new() { StillPath = MakeJpeg("still", 640, 360, 200), Width = 1920, Height = 1080 } });
        Assert.True(withStill.Photos["v1"].IsVideo);
    }

    [Fact]
    public void TwoPiecesOfOneVideoPrintTheirOwnStills()
    {
        // a video cut into two best moments: each piece has its own still (before, the last piece's still was printed twice)
        var source = Path.Combine(_dir, "long.mp4");
        var first = new Clip { Id = "v1", Kind = ClipKind.Video, Source = source, In = 10, Duration = 5 };
        var second = new Clip { Id = "v2", Kind = ClipKind.Video, Source = source, In = 200, Duration = 5 };
        var film = new Film { Id = "f1", Name = "Moments", Tracks = new FilmTracks { Visual = new List<Clip> { first, second } } };
        var project = new Project { Name = "Moments", Films = new List<Film> { film } };
        var facts = new Dictionary<string, PhotoFacts>
        {
            [BookInputBuilder.FactsKey(first)] = new() { StillPath = MakeJpeg("still-a", 640, 360, 50), Width = 1920, Height = 1080 },
            [BookInputBuilder.FactsKey(second)] = new() { StillPath = MakeJpeg("still-b", 640, 360, 200), Width = 1920, Height = 1080 },
        };
        var input = BookInputBuilder.Build(project, film, facts);
        Assert.NotEqual(input.Photos["v1"].Path, input.Photos["v2"].Path);
    }

    [Fact]
    public void ScriptsThatNeedShapingAreTold()
    {
        Assert.True(Muninn.Core.Text.FallbackText.NeedsShaping("שלום"));
        Assert.True(Muninn.Core.Text.FallbackText.NeedsShaping("Viaje a مراكش"));
        Assert.True(Muninn.Core.Text.FallbackText.NeedsShaping("नमस्ते"));
        Assert.True(Muninn.Core.Text.FallbackText.NeedsShaping("กรุงเทพ"));
        Assert.False(Muninn.Core.Text.FallbackText.NeedsShaping("Łódź · İstanbul · Ελλάδα · Москва · 東京 · 😀"));
        Assert.False(Muninn.Core.Text.FallbackText.NeedsShaping(null));
    }

    [Fact]
    public void ABookWithLettersNoFontHasOrThatNeedShapingSaysSo()
    {
        // U+0378 is not assigned to any character: no font of any machine draws it
        var plain = new BookPage { Index = 1, Kind = "photos", Texts = { new BookText { Role = "caption", Text = "Gijón", X = 0, Y = 0, W = 50, Font = "Sans-Regular", SizePt = 10 } } };
        Assert.Empty(BookLayoutEngine.TextWarnings(new[] { plain }));
        var boxes = new BookPage { Index = 3, Kind = "photos", Texts = { new BookText { Role = "caption", Text = "Isla \u0378", X = 0, Y = 0, W = 50, Font = "Serif-Bold", SizePt = 10 } } };
        var hebrew = new BookPage { Index = 5, Kind = "map", Map = new BookMapSpec(0, 0, 50, 50, new List<BookStop> { new("ירושלים", 31.77, 35.21) }, null, false) };
        var warnings = BookLayoutEngine.TextWarnings(new[] { plain, boxes, hebrew });
        Assert.Contains(warnings, w => w.Kind == "glyphs" && w.Page == 3);
        Assert.Contains(warnings, w => w.Kind == "shaping" && w.Page == 5);
    }

    [Fact]
    public void TextBeyondLatin1IsDrawnWithAFaceThatHasIt()
    {
        var primary = BookFonts.Get("Sans-Regular");
        // the embedded face holds Latin-1 only: Ł, İ, Greek and Han come from a wider bundled or installed face when this machine has one
        foreach (var ch in new[] { 0x141, 0x130, 0x3B5, 0x6771 })
        {
            if (SKFontManager.Default.MatchCharacter(ch) is not { } any || !any.ContainsGlyph(ch))
            {
                continue;
            }

            Assert.False(primary.ContainsGlyph(ch));
            Assert.True(Muninn.Core.Text.FallbackText.FaceFor(primary, ch).ContainsGlyph(ch), $"U+{ch:X4} has a face");
        }

        Assert.Same(primary, Muninn.Core.Text.FallbackText.FaceFor(primary, 'ó'));
        using var font = new SKFont(primary, 10);
        var shaped = Muninn.Core.Text.FallbackText.Shape("Łódź 👍\u2764\uFE0F", font);
        // the variation selector after the heart is not a character of its own
        Assert.Equal(7, shaped.Count);
        Assert.All(shaped, g => Assert.True(g.Advance >= 0));

        // a whole page with such names (chapter titles, map labels, a caption) goes through the PDF writer
        var input = Input(12, 3, placePrefix: "Łódź · İstanbul · Ελλάδα · 東京");
        input.Stops[0] = input.Stops[0] with { Label = "Łódź" };
        input.Stops[1] = input.Stops[1] with { Label = "Ελλάδα" };
        input.Stops[2] = input.Stops[2] with { Label = "東京" };
        var layout = BookLayoutEngine.Create(input, new BookOptions { Format = "a4-landscape", MinPages = 8, MaxPages = 20 });
        var cover = layout.Pages[0];
        cover.Texts.Add(new BookText { Role = "caption", Text = "Łódź · İstanbul · Ελλάδα · Москва · 東京 · 😀", X = 20, Y = 20, W = 250, H = 30, Font = "Serif-Bold", SizePt = 30, Color = "#ffffff" });
        var pdf = BookPdf.ToBytes(layout, new FileBookImages());
        Assert.True(pdf.Length > 1000);
        if (Environment.GetEnvironmentVariable("MUNINN_FALLBACK_OUT") is { Length: > 0 } outDir)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, "fallback-text.pdf"), pdf);
        }
    }

    [Fact]
    public void AWordWiderThanItsBoxIsBrokenInsteadOfRunningIntoTheBleed()
    {
        var layout = BookLayoutEngine.Create(Input(6, 1), new BookOptions { Format = "booklet-cd", MinPages = 4, MaxPages = 8 });
        var index = layout.Pages.Count - 2;
        layout.Pages[index] = layout.Pages[index] with
        {
            Kind = PageKinds.Journal,
            Background = "paper",
            Scrim = 0,
            Ruled = false,
            Map = null,
            Slots = new List<BookSlot>(),
            Texts = new List<BookText> { new() { Role = "caption", Text = "https://www.example.org/a/very/long/address/that/never/fits", X = 10, Y = 10, W = 40, H = 60, Font = "Sans-Regular", SizePt = 12 } },
        };
        var png = BookPdf.PreviewPng(layout, new FileBookImages(), new[] { index + 1 }, 4);
        using var bitmap = SKBitmap.Decode(png);
        // nothing is drawn right of the box (it ends at 50 mm) along its height, where the long word ran before
        var darkRight = 0;
        for (var y = 8 * 4; y < 75 * 4 && y < bitmap.Height; y++)
        {
            for (var x = 60 * 4; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Red + c.Green + c.Blue < 300)
                {
                    darkRight++;
                }
            }
        }

        Assert.Equal(0, darkRight);
    }

    [Fact]
    public void TheEngineCataloguesAgreeInBothLanguages()
    {
        foreach (var key in new[] { "photobook.defaultTitle", "photobook.booklet.defaultTitle", "photobook.map", "photobook.soundtrack", "photobook.notes", "photobook.madeWith", "photobook.format.booklet-cd", "photobook.format.square-30" })
        {
            Loc.Current = Loc.English;
            var en = Loc.T(key);
            Loc.Current = Loc.Spanish;
            var es = Loc.T(key);
            Assert.NotEqual(key, en);
            Assert.NotEqual(key, es);
            Assert.NotEqual(en, es);
        }
    }

    [Fact]
    public void ThePrintedTextFollowsTheLanguage()
    {
        Loc.Current = Loc.English;
        var layout = BookLayoutEngine.Create(Input(10, 2) with { Title = string.Empty, Subtitle = null }, new BookOptions { MinPages = 8, MaxPages = 20 });
        Assert.Equal("Our photobook", layout.Pages[0].Texts.Single(t => t.Role == "title").Text);
        Assert.Contains(layout.Pages, p => p.Texts.Any(t => t.Text == "The route"));
        Assert.Equal("en", layout.Language);
    }

    // ---------- review 1.1: empty bands, legibility, saved cover design ----------

    private static readonly string[] AllFormats = { "a4-landscape", "a4-portrait", "square-21", "square-30", "booklet-cd", "booklet-dvd", "booklet-bluray" };

    [Theory]
    [InlineData("booklet-cd")]
    [InlineData("booklet-dvd")]
    [InlineData("booklet-bluray")]
    public void BookletPicturesTakeAboutSixtyPercentOfThePageHeight(string format)
    {
        var layout = BookLayoutEngine.Create(Input(12, 4), new BookOptions { Format = format, MinPages = 8, MaxPages = 16 });
        var journal = layout.Pages.Where(p => p.Kind == PageKinds.Journal && p.Slots.Count > 0).ToList();
        Assert.NotEmpty(journal);
        foreach (var page in journal)
        {
            var top = Math.Max(0, page.Slots.Min(s => s.Y));
            var bottom = Math.Min(layout.HeightMm, page.Slots.Max(s => s.Y + s.H));
            Assert.True((bottom - top) / layout.HeightMm >= 0.58, $"{format} page {page.Index}: pictures take {(bottom - top) / layout.HeightMm:P0}");
        }
    }

    [Theory]
    [InlineData("booklet-cd")]
    [InlineData("booklet-dvd")]
    [InlineData("booklet-bluray")]
    public void BookletPagesInsideTheMarginsLeaveNoBandAtTheFoot(string format)
    {
        // before, two-photo pages ended at about 80 % of the height: 23 mm empty on a CD page, 38 mm on a DVD one
        var layout = BookLayoutEngine.Create(Input(12, 4), new BookOptions { Format = format, MinPages = 8, MaxPages = 16 });
        var journal = layout.Pages.Where(p => p.Kind == PageKinds.Journal && p.TemplateId is "bk-1" or "bk-2").ToList();
        Assert.NotEmpty(journal);
        var margin = BookFormats.MarginMm(BookFormats.Find(format));
        foreach (var page in journal)
        {
            var head = page.Slots.Min(s => s.Y);
            var end = page.Slots.Select(s => s.Y + s.H).Concat(page.Texts.Select(t => t.Y + t.H)).Max();
            var foot = layout.HeightMm - end;
            Assert.True(head >= margin - 0.01, $"{format} page {page.Index}: the pictures start at {head:0.0} mm, inside the {margin:0.0} mm margin");
            Assert.True(foot >= margin - 0.01, $"{format} page {page.Index}: the content ends {foot:0.0} mm from the foot, inside the margin");
            Assert.True(foot <= (1.6 * head) + 1, $"{format} page {page.Index}: {foot:0.0} mm empty at the foot for {head:0.0} mm at the head");
        }
    }

    [Theory]
    [InlineData("a4-landscape")]
    [InlineData("a4-portrait")]
    [InlineData("square-21")]
    [InlineData("square-30")]
    public void ALonePictureFillsItsPageAndNeverStaysSmall(string format)
    {
        foreach (var count in new[] { 9, 11, 14, 17 })
        {
            var layout = BookLayoutEngine.Create(Input(count, 3), new BookOptions { Format = format, MinPages = 8, MaxPages = 30, Density = 0.1 });
            foreach (var page in layout.Pages.Where(p => p.Kind == PageKinds.Photos && p.Slots.Count == 1))
            {
                var slot = page.Slots[0];
                Assert.True(slot.W >= layout.WidthMm * 0.45, $"{format} page {page.Index} ({page.TemplateId}): the lone picture is {slot.W:0} mm wide");
                if (layout.WidthMm >= layout.HeightMm)
                {
                    Assert.True(slot.H >= layout.HeightMm * 0.6, $"{format} page {page.Index} ({page.TemplateId}): the lone picture is {slot.H:0} mm tall");
                }

                if (layout.Photos[slot.PhotoId].Aspect < 0.9 && layout.WidthMm >= layout.HeightMm)
                {
                    Assert.True(slot.H >= layout.HeightMm * 0.9, $"{format} page {page.Index} ({page.TemplateId}): the lone upright picture is {slot.H:0} mm tall");
                }
            }
        }
    }

    [Theory]
    [InlineData("a4-landscape")]
    [InlineData("square-21")]
    public void TwoLoneUprightPicturesInARowBothTakeTheFullHeight(string format)
    {
        // mostly upright pictures: after a full-height page the next lone upright one must not fall back to a small framed picture
        foreach (var count in new[] { 3, 4, 5, 6, 7, 9, 11 })
        {
            foreach (var (density, bare) in new[] { (0.1, false), (0.5, false), (0.9, false), (0.5, true) })
            {
                var input = Input(count, 2, w: 1067, h: 1600);
                if (bare)
                {
                    // no place and no date: a lone picture has no caption
                    foreach (var key in input.Photos.Keys.ToList())
                    {
                        input.Photos[key] = input.Photos[key] with { Place = null, TakenAt = null };
                    }
                }

                var layout = BookLayoutEngine.Create(input, new BookOptions { Format = format, MinPages = 4, MaxPages = 24, Density = density });
                foreach (var page in layout.Pages.Where(p => p.Kind == PageKinds.Photos && p.Slots.Count == 1))
                {
                    var slot = page.Slots[0];
                    if (layout.Photos[slot.PhotoId].Aspect < 0.9)
                    {
                        // full height, or most of the page: never a small framed island
                        var share = slot.W * slot.H / (layout.WidthMm * layout.HeightMm);
                        Assert.True(slot.H >= layout.HeightMm * 0.9 || share >= 0.45, $"{format} {count} photos, density {density}, bare {bare}, page {page.Index} ({page.TemplateId}): the lone upright picture is {slot.W:0} x {slot.H:0} mm");
                    }
                }
            }
        }
    }

    [Fact]
    public void TwoFullHeightPicturesOnFacingPagesMeetAtTheSpine()
    {
        // all upright: a lone picture on page 2 and another on page 3 would each sit on the outer half and leave the middle of the spread white
        var input = Input(4, 1, w: 1067, h: 1600);
        var layout = BookLayoutEngine.Create(input, new BookOptions { Format = "a4-landscape", MinPages = 4, MaxPages = 8 });
        var uprights = input.Photos.Values.Where(p => p.Aspect < 0.9).Select(p => p.Id).Take(2).ToList();
        var full = layout with { Photos = input.Photos };
        var groups = new List<BookGroup>
        {
            new() { Kind = PageKinds.Cover, PhotoIds = new List<string> { uprights[0] } },
            new() { Kind = PageKinds.Photos, PhotoIds = new List<string> { uprights[0] } },
            new() { Kind = PageKinds.Photos, PhotoIds = new List<string> { uprights[1] } },
            new() { Kind = PageKinds.Back },
        };
        var pages = new BookComposer(BookFormats.Find("a4-landscape"), full).Compose(groups, out _);
        Assert.Equal("one-tall-inner", pages[1].TemplateId);
        Assert.Equal("one-tall-inner", pages[2].TemplateId);
        // left page: the picture ends at the spine; right page: it starts there
        Assert.True(pages[1].Slots[0].X + pages[1].Slots[0].W >= layout.WidthMm - 0.5, "the left picture reaches the spine");
        Assert.True(pages[1].Slots[0].X > layout.WidthMm * 0.3, "the left picture leaves the outer half to the caption");
        Assert.True(pages[2].Slots[0].X <= 0.5, "the right picture starts at the spine");
        Assert.True(pages[2].Slots[0].X + pages[2].Slots[0].W < layout.WidthMm * 0.7, "the right picture leaves the outer half to the caption");
    }

    [Fact]
    public void ABookletWithManySongsGivesThemAPage()
    {
        var input = Input(6, 2);
        input = input with { Music = Enumerable.Range(1, 6).Select(i => $"Canción {i} · Grupo").ToList() };
        var layout = BookLayoutEngine.Create(input, new BookOptions { Format = "booklet-cd", MinPages = 4, MaxPages = 16 });
        Assert.Contains(layout.Pages, p => p.Kind == PageKinds.Tracks && p.Texts.Any(t => t.Text.Contains("CC BY", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("booklet-cd")]
    [InlineData("booklet-dvd")]
    public void ABookletFillsItsPagesWithPicturesBeforeAddingNotes(string format)
    {
        // one chapter of eight pictures in an eight-page booklet: the pages that would be lined notes show the other pictures instead
        var layout = BookLayoutEngine.Create(Input(8, 1), new BookOptions { Format = format, MinPages = 8, MaxPages = 12 });
        Assert.Equal(0, layout.Pages.Count % 4);
        var withPictures = layout.Pages.Where(p => p.Kind is not (PageKinds.Cover or PageKinds.Back) && p.Slots.Count > 0).ToList();
        var notes = layout.Pages.Count(p => p.Kind == PageKinds.Notes);
        Assert.True(withPictures.Count >= 3, $"{format}: {withPictures.Count} inside pages with pictures, {notes} notes pages");
        Assert.True(notes <= 1, $"{format}: {notes} notes pages while pictures were left out");
        // every picture appears at most once
        var ids = layout.Pages.Where(p => p.Kind != PageKinds.Cover).SelectMany(p => p.Slots.Select(sl => sl.PhotoId)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void ALoneUprightPictureOnALandscapePageTakesTheFullHeight()
    {
        var upright = Input(2, 1);
        var photo = upright.Photos["c001"];
        Assert.True(photo.Height > photo.Width);
        var layout = BookLayoutEngine.Create(upright, new BookOptions { Format = "a4-landscape", MinPages = 4, MaxPages = 8 });
        var page = layout.Pages.FirstOrDefault(p => p.Kind == PageKinds.Photos && p.Slots.Count == 1 && p.Slots[0].PhotoId == "c001");
        if (page is not null)
        {
            Assert.True(page.Slots[0].H >= layout.HeightMm * 0.9);
        }
    }

    [Fact]
    public void FoliosAndCaptionsAreAtLeastSevenPointsAndReadableOnTheirPage()
    {
        foreach (var format in AllFormats)
        {
            var layout = BookLayoutEngine.Create(Input(12, 3), new BookOptions { Format = format, MinPages = 8, MaxPages = 24 });
            foreach (var page in layout.Pages)
            {
                foreach (var text in page.Texts)
                {
                    Assert.True(text.SizePt >= 7 - 1e-9, $"{format} page {page.Index} {text.Role} is {text.SizePt} pt");
                    var overPicture = page.Slots.Any(s => s.X < text.X + text.W && s.X + s.W > text.X && s.Y < text.Y + Math.Max(text.H, 1) && s.Y + s.H > text.Y);
                    if (overPicture)
                    {
                        Assert.True(text.Shadow || page.Scrim > 0, $"{format} page {page.Index} {text.Role} sits on a picture with no scrim or shadow");
                        continue;
                    }

                    var background = page.Background == "ink" ? "#1d1b18" : "#ffffff";
                    Assert.True(BookColors.Contrast(text.Color, background) * (text.Opacity >= 1 ? 1 : 0.9) >= 4.5, $"{format} page {page.Index} {text.Role}: {text.Color} on {background} is {BookColors.Contrast(text.Color, background):0.0}");
                }
            }
        }
    }

    [Fact]
    public void ABookletDoesNotRepeatThePlacesOfItsSubtitleUnderIt()
    {
        var layout = BookLayoutEngine.Create(Input(12, 3), new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 16 });
        foreach (var page in layout.Pages.Where(p => p.Kind == PageKinds.Journal))
        {
            var subtitle = page.Texts.FirstOrDefault(t => t.Role == "subtitle")?.Text;
            var body = page.Texts.FirstOrDefault(t => t.Role == "caption")?.Text;
            if (subtitle is not null && body is not null)
            {
                Assert.DoesNotContain("Lugar", body);
            }
        }
    }

    private string WriteCover(string name, Muninn.Core.Covers.CoverDesign design)
    {
        var path = Path.Combine(_dir, name + ".cover.json");
        File.WriteAllText(path, ProjectJson.Serialize(design));
        return path;
    }

    private Muninn.Core.Covers.CoverDesign SampleCover()
    {
        var hero = MakeJpeg("cover-hero-source", 800, 600, 200);
        return new Muninn.Core.Covers.CoverDesign
        {
            Style = "poster",
            Font = "playfair",
            Title = "Otoño en Asturias",
            Subtitle = "Asturias · octubre de 2026",
            Hero = new Muninn.Core.Covers.CoverImage { Path = hero, Width = 800, Height = 600 },
            Palette = new Muninn.Core.Covers.CoverPalette { Bg = "#102030", Ink = "#f0f0f0", Accent = "#ffcc00", PaperInk = "#202020" },
        };
    }

    [Theory]
    [InlineData("booklet-cd")]
    [InlineData("a4-landscape")]
    public void ASavedCoverDesignGivesTheBookItsPaletteFontHeroAndTitle(string format)
    {
        var path = WriteCover("ok", SampleCover());
        var layout = BookLayoutEngine.Create(Input(10, 2), new BookOptions { Format = format, MinPages = 8, MaxPages = 20, CoverPath = path });
        Assert.NotNull(layout.Theme);
        Assert.Equal("#102030", layout.Theme!.Bg);
        Assert.Equal("playfair", layout.Theme.TitleFont);
        Assert.Equal("Otoño en Asturias", layout.Title);
        var cover = layout.Pages[0];
        Assert.Equal(BookCover.HeroId, cover.Slots.Single().PhotoId);
        Assert.Contains(layout.Photos.Keys, k => k == BookCover.HeroId);
        var title = cover.Texts.Single(t => t.Role == "title");
        Assert.Equal("Otoño en Asturias", title.Text);
        Assert.Equal("Cover:playfair:Bold", title.Font);
        Assert.Equal("Asturias · octubre de 2026", cover.Texts.Single(t => t.Role == "subtitle").Text);
        // every text of the book stays legible with the cover's colours
        foreach (var page in layout.Pages.Where(p => p.Slots.Count == 0))
        {
            foreach (var text in page.Texts)
            {
                var background = page.Background == "ink" ? layout.Theme.Bg : "#ffffff";
                Assert.True(BookColors.Contrast(text.Color, background) >= 4.5, $"page {page.Index} {text.Role}: {text.Color} on {background}");
            }
        }

        // the layout draws (the cover face is embedded in the PDF)
        var pdf = BookPdf.ToBytes(layout, new FileBookImages());
        Assert.True(pdf.Length > 1000);
    }

    [Fact]
    public void AnExplicitTitleOrSubtitleWinsOverTheCoverDesign()
    {
        var path = WriteCover("explicit", SampleCover());
        var layout = BookLayoutEngine.Create(Input(8, 2), new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 16, CoverPath = path, Title = "Mi título", Subtitle = "Mi línea" });
        var cover = layout.Pages[0];
        Assert.Equal("Mi título", cover.Texts.Single(t => t.Role == "title").Text);
        Assert.Equal("Mi línea", cover.Texts.Single(t => t.Role == "subtitle").Text);
        Assert.Equal("playfair", layout.Theme!.TitleFont);
    }

    [Fact]
    public void WithoutACoverDesignTheBookIsUnchangedAndABrokenFileIsIgnored()
    {
        var options = new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 16 };
        var plain = BookLayoutEngine.Create(Input(10, 2), options);
        Assert.Null(plain.Theme);
        Assert.Equal("Serif-Bold", plain.Pages[0].Texts.Single(t => t.Role == "title").Font);
        var broken = Path.Combine(_dir, "broken.cover.json");
        File.WriteAllText(broken, "{ this is not json");
        var wrongShape = Path.Combine(_dir, "wrong.cover.json");
        File.WriteAllText(wrongShape, "[1, 2, 3]");
        // any JSON object would read as a design with defaults: one with neither a style nor a hero is not a cover design
        var noDesign = Path.Combine(_dir, "settings.cover.json");
        File.WriteAllText(noDesign, "{\"theme\":\"dark\",\"volume\":3}");
        // a real design under another name, and one padded past the size limit
        var otherName = Path.Combine(_dir, "design.json");
        File.WriteAllText(otherName, ProjectJson.Serialize(SampleCover()));
        var huge = Path.Combine(_dir, "huge.cover.json");
        File.WriteAllText(huge, ProjectJson.Serialize(SampleCover() with { Synopsis = new string('x', (int)BookCover.MaxBytes) }));
        foreach (var bad in new[] { broken, wrongShape, noDesign, otherName, huge, Path.Combine(_dir, "missing.cover.json"), "   " })
        {
            var layout = BookLayoutEngine.Create(Input(10, 2), options with { CoverPath = bad });
            Assert.Null(layout.Theme);
            Assert.Equal(JsonSerializer.Serialize(plain.Pages), JsonSerializer.Serialize(layout.Pages));
        }
    }

    [Fact]
    public void ACoverDesignWhosePictureIsGoneStillGivesPaletteAndFont()
    {
        var design = SampleCover();
        design = design with { Hero = design.Hero! with { Path = Path.Combine(_dir, "gone.jpg") } };
        var layout = BookLayoutEngine.Create(Input(8, 2), new BookOptions { Format = "booklet-cd", MinPages = 8, MaxPages = 16, CoverPath = WriteCover("nohero", design) });
        Assert.Equal("playfair", layout.Theme!.TitleFont);
        Assert.Null(layout.Theme.HeroPhotoId);
        Assert.DoesNotContain(BookCover.HeroId, layout.Photos.Keys);
    }

    [Fact]
    public void AnEditedLayoutKeepsTheCoverLook()
    {
        var path = WriteCover("edit", SampleCover());
        var layout = BookLayoutEngine.Create(Input(12, 2), new BookOptions { Format = "a4-landscape", MinPages = 8, MaxPages = 24, CoverPath = path });
        var photoId = layout.Pages.First(p => p.Kind == PageKinds.Photos && p.Slots.Count > 0).Slots[0].PhotoId;
        var edited = BookLayoutEngine.Remove(layout, photoId);
        Assert.Equal("Cover:playfair:Bold", edited.Pages[0].Texts.Single(t => t.Role == "title").Font);
        Assert.Equal(BookCover.HeroId, edited.Pages[0].Slots.Single().PhotoId);
    }
}
