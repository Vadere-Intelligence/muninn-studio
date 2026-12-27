using System.Text.RegularExpressions;
using Muninn.Core.Model;
using Muninn.Disc;
using SkiaSharp;

namespace Muninn.Disc.Tests;

internal static class Lot5Fixtures
{
    public static DiscFilm Film(string id, string title, int chapters, int audio = 2, double duration = 100)
    {
        return new DiscFilm
        {
            Id = id,
            Title = title,
            Duration = duration,
            Format = BluRayEncoding.ChooseFormat(new Fps(25, 1)),
            VideoStream = $"/w/{id}.264",
            Audio = Enumerable.Range(1, audio).Select(i => new DiscAudioTrack($"{id}_a{i}", $"/w/{id}_a{i}.ac3", "spa", i == 1 ? "Con música" : "Solo sonido original")).ToList(),
            Chapters = Enumerable.Range(0, chapters).Select(i => new DiscChapter($"Cap {i + 1}", i * 20.0)).ToList(),
            BackgroundFrame = $"/w/{id}.jpg",
            ChapterThumbnails = Enumerable.Range(0, chapters).Select(i => $"/w/{id}_{i}.jpg").ToList(),
        };
    }

    public static DiscSpec Spec(int films, int chapters = 5)
    {
        return new DiscSpec("Un título bastante largo para comprobar el recorte", Enumerable.Range(1, films).Select(i => Film($"film{i}", $"Película número {i} con nombre largo", chapters + i)).ToList());
    }

    public static MenuSet Menus(DiscSpec disc, MenuTheme theme, MenuCustomization? custom = null)
    {
        return MenuLayout.Build(disc, disc.Films.ToDictionary(f => f.Id, f => f.Id), ObdaProject.PlayAllTarget(disc), theme, custom);
    }

    public static string Jpg(string dir, string name, byte r, byte g, byte b, int w = 640, int h = 360)
    {
        var path = Path.Combine(dir, name);
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
            using var paint = new SKPaint { Color = new SKColor((byte)(255 - r), (byte)(255 - g), (byte)(255 - b)) };
            canvas.DrawCircle(w / 2f, h / 2f, h / 4f, paint);
        }

        using var img = SKImage.FromBitmap(bmp);
        File.WriteAllBytes(path, img.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        return path;
    }
}

public class MenuThemeTests
{
    public static IEnumerable<object[]> Themes => MenuThemes.All.Select(t => new object[] { t.Id });

    [Fact]
    public void ThereAreEightDesignedTemplatesWithSpanishNames()
    {
        Assert.Equal(8, MenuThemes.All.Count);
        Assert.Equal(8, MenuThemes.All.Select(t => t.Id).Distinct().Count());
        foreach (var expected in new[] { "Cine", "Viaje", "Familia", "Boda", "Navidad", "Minimal", "Elegante", "Verano" })
        {
            Assert.Contains(MenuThemes.All, t => t.Name == expected);
        }

        foreach (var t in MenuThemes.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            foreach (var colour in new[] { t.Text, t.Muted, t.Accent, t.Highlight, t.Top, t.Bottom })
            {
                Assert.Matches("^#[0-9A-Fa-f]{6}$", colour);
            }
        }

        // The look is varied: at least three layouts, two backdrops kinds and both fonts.
        Assert.True(MenuThemes.All.Select(t => t.Layout).Distinct().Count() >= 3);
        Assert.True(MenuThemes.All.Select(t => t.Backdrop).Distinct().Count() >= 3);
        Assert.Equal(2, MenuThemes.All.Select(t => t.Font).Distinct().Count());
    }

    [Fact]
    public void FindingATemplateIsCaseInsensitiveAndAnUnknownOneSaysWhatExists()
    {
        Assert.Equal("boda", MenuThemes.Find("BODA").Id);
        Assert.Equal("cine", MenuThemes.FindOrDefault(null).Id);
        var ex = Assert.Throws<ArgumentException>(() => MenuThemes.Find("neon"));
        Assert.Contains("cine", ex.Message);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void EveryButtonOfEveryTemplateStaysInsideTheTitleSafeArea(string id)
    {
        var theme = MenuThemes.Find(id);
        foreach (var films in new[] { 1, 2, 3, 6, 9 })
        {
            foreach (var page in Lot5Fixtures.Menus(Lot5Fixtures.Spec(films, 12), theme).All())
            {
                foreach (var b in page.Buttons)
                {
                    Assert.InRange(b.Rect.X, MenuLayout.SafeLeft, MenuLayout.SafeRight);
                    Assert.InRange(b.Rect.X + b.Rect.W, MenuLayout.SafeLeft, MenuLayout.SafeRight);
                    Assert.InRange(b.Rect.Y, MenuLayout.SafeTop, MenuLayout.SafeBottom);
                    Assert.InRange(b.Rect.Y + b.Rect.H, MenuLayout.SafeTop, MenuLayout.SafeBottom);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void TheNavigationGraphOfEveryTemplateIsComplete(string id)
    {
        var theme = MenuThemes.Find(id);
        foreach (var films in new[] { 1, 2, 4, 7 })
        {
            var disc = Lot5Fixtures.Spec(films, 11);
            var menus = Lot5Fixtures.Menus(disc, theme);
            var problems = MenuNav.Verify(menus, disc.Films.Select(f => f.Id).Append(ObdaProject.PlayAllId));
            Assert.Empty(problems);
            // Every page has one button per target and unique ids.
            foreach (var page in menus.All())
            {
                Assert.Equal(page.Buttons.Count, page.Buttons.Select(b => b.Id).Distinct().Count());
            }
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void EveryTemplateKeepsAllTheButtonsOfTheMainMenu(string id)
    {
        var disc = Lot5Fixtures.Spec(2);
        var labels = Lot5Fixtures.Menus(disc, MenuThemes.Find(id)).Main.Buttons.Select(b => b.Id).ToList();
        Assert.Equal(new[] { "btn_audio", "btn_chapters", "btn_film_1", "btn_film_2", "btn_play_all" }, labels.OrderBy(l => l, StringComparer.Ordinal));
    }

    [Fact]
    public void TheCardsLayoutFallsBackToAColumnWithMoreThanFourFilms()
    {
        var viaje = MenuThemes.Find("viaje");
        var four = Lot5Fixtures.Menus(Lot5Fixtures.Spec(4), viaje).Main;
        Assert.Contains(four.Draws, d => d is MenuImage);
        var five = Lot5Fixtures.Menus(Lot5Fixtures.Spec(5), viaje).Main;
        Assert.DoesNotContain(five.Draws, d => d is MenuImage);
    }

    [Fact]
    public void CustomisedTextsReplaceTheDefaultsAndLongOnesAreCut()
    {
        var disc = Lot5Fixtures.Spec(2, 3);
        var custom = new MenuCustomization
        {
            Template = "familia",
            Title = "Nuestro viaje",
            Subtitle = "Verano 2026",
            Labels = new Dictionary<string, string> { ["play_all"] = "Ver todo", ["chapters"] = "Escenas", ["film1"] = "Primer día", ["film1_c2"] = "La playa" },
        };
        var menus = Lot5Fixtures.Menus(disc, MenuThemes.Find("familia"), custom);
        Assert.Equal(new[] { "Ver todo", "Primer día" }, menus.Main.Buttons.Select(b => b.Label).Take(2));
        Assert.Contains(menus.Main.Buttons, b => b.Label == "Escenas");
        var texts = menus.Main.Draws.OfType<MenuText>().Select(t => t.Text).ToList();
        Assert.Contains("Nuestro viaje", texts);
        Assert.Contains("Verano 2026", texts);
        Assert.Contains(menus.ChapterPages.SelectMany(p => p.Draws).OfType<MenuText>(), t => t.Text.Contains("La playa"));
    }

    [Fact]
    public void ABackgroundPhotoAndChapterPicturesReplaceTheFilmStills()
    {
        var disc = Lot5Fixtures.Spec(1, 3);
        var custom = new MenuCustomization { Template = "cine", BackgroundImage = "/mine/bg.jpg", ChapterImages = new Dictionary<string, string> { ["film1_c2"] = "/mine/c2.jpg" } };
        var menus = Lot5Fixtures.Menus(disc, MenuThemes.Find("cine"), custom);
        Assert.All(menus.All(), p => Assert.Equal("/mine/bg.jpg", p.BackgroundFrame));
        var images = menus.ChapterPages.SelectMany(p => p.Draws).OfType<MenuImage>().Select(i => i.Path).ToList();
        Assert.Contains("/mine/c2.jpg", images);
        Assert.Contains("/w/film1_0.jpg", images);
    }

    [Fact]
    public void ManyFilmsShrinkTheColumnInsteadOfRunningOffTheScreen()
    {
        var menus = Lot5Fixtures.Menus(Lot5Fixtures.Spec(9), MenuThemes.Find("minimal"));
        Assert.True(menus.Main.Buttons.Max(b => b.Rect.Y + b.Rect.H) <= MenuLayout.SafeBottom);
        var ys = menus.Main.Buttons.Select(b => b.Rect.Y).ToList();
        Assert.Equal(ys.Distinct().Count(), ys.Count);
    }

    [Fact]
    public void EveryTemplateRendersAllItsPagesToPngsAndTheOverlayIsTransparent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lot5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bg = Lot5Fixtures.Jpg(dir, "bg.jpg", 40, 90, 160);
            var film = Lot5Fixtures.Film("film1", "Viaje", 3) with { BackgroundFrame = bg, ChapterThumbnails = new[] { bg, bg, bg } };
            var disc = new DiscSpec("Prueba", new[] { film, film with { Id = "film2" } });
            using var painter = new MenuPainter();
            foreach (var theme in MenuThemes.All)
            {
                foreach (var page in Lot5Fixtures.Menus(disc, theme).All())
                {
                    var png = painter.Paint(page, Path.Combine(dir, $"{theme.Id}-{page.Id}.png"));
                    using var decoded = SKBitmap.Decode(png);
                    Assert.Equal((1920, 1080), (decoded.Width, decoded.Height));
                    Assert.Equal(255, decoded.GetPixel(960, 540).Alpha);
                }

                var overlay = painter.PaintOverlay(Lot5Fixtures.Menus(disc, theme).Main, Path.Combine(dir, $"{theme.Id}-overlay.png"));
                using var over = SKBitmap.Decode(overlay);
                // The picture behind the page is missing: a corner far from every text must be see-through or only veiled, never opaque photo.
                Assert.True(over.GetPixel(1900, 1070).Alpha < 255 || theme.Decor == MenuDecor.Cinema, $"{theme.Id} overlay corner is opaque");
            }
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}

public class MotionMenuTests
{
    private static readonly BdVideoFormat Pal = BluRayEncoding.ChooseFormat(new Fps(25, 1));

    [Fact]
    public void TheLoopHasAWholeNumberOfFrames()
    {
        Assert.Equal(400, MenuMotionBuilder.LoopFrames(16, 25));
        Assert.Equal(384, MenuMotionBuilder.LoopFrames(16, 23.976));
        Assert.Equal(1, MenuMotionBuilder.LoopFrames(0, 25));
        Assert.Equal(16, new MenuCustomization().Loop);
        Assert.Equal(30, new MenuCustomization { LoopSeconds = 90 }.Loop);
        Assert.Equal(5, new MenuCustomization { LoopSeconds = 1 }.Loop);
    }

    [Fact]
    public void AClipLoopIsCrossFadedWithItsOwnContinuationAndLaidUnderTheMenuOverlay()
    {
        var graph = MenuMotionBuilder.FilterGraph(MenuMotionBuilder.MotionSource.Clip, Pal, 400, 25, 12);
        Assert.Contains("trim=start=12", graph);
        Assert.Contains("trim=0:16", graph);
        Assert.Contains("trim=16:17.5", graph);
        Assert.Contains("fade=t=out", graph);
        Assert.Contains("[1:v]overlay", graph);
        Assert.Contains("fps=25/1", graph);
        Assert.EndsWith("[out]", graph);
    }

    [Fact]
    public void APhotoLoopZoomsOnASinePeriodicInTheLoopLengthSoTheJoinIsInvisible()
    {
        var graph = MenuMotionBuilder.FilterGraph(MenuMotionBuilder.MotionSource.Photo, Pal, 400, 25);
        Assert.Contains("zoompan", graph);
        Assert.Contains("sin(2*PI*on/400)", graph);
        Assert.Contains("d=400", graph);
    }

    [Fact]
    public void TheLoopIsEncodedWithTheSameBlurayCompliantSettingsAsTheFilms()
    {
        var args = MenuMotionBuilder.VideoArgs(MenuMotionBuilder.MotionSource.Clip, "film.264", true, 12, "overlay.png", "loop.264", Pal, 400);
        Assert.Equal("h264", args[args.IndexOf("-f", args.IndexOf("-x264-params")) + 1]);
        Assert.Contains("bluray-compat=1", args[args.IndexOf("-x264-params") + 1]);
        Assert.Equal("400", args[args.IndexOf("-frames:v") + 1]);
        // A raw elementary stream cannot be seeked or looped by the demuxer.
        Assert.DoesNotContain("-stream_loop", args);
        Assert.DoesNotContain("-ss", args);
        var file = MenuMotionBuilder.VideoArgs(MenuMotionBuilder.MotionSource.Clip, "clip.mp4", false, 3, "overlay.png", "loop.264", Pal, 400);
        Assert.Contains("-stream_loop", file);
        Assert.Equal("3", file[file.IndexOf("-ss") + 1]);
    }

    [Fact]
    public void TheMenuMusicIsAnAc3LoopOfTheSameLengthThatFadesIntoItself()
    {
        var args = MenuMotionBuilder.AudioArgs("song.mp3", 20, 16, "loop.ac3");
        var filter = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("atrim=0:16", filter);
        Assert.Contains("atrim=16:17.5", filter);
        Assert.Contains("amix", filter);
        Assert.Equal("ac3", args[args.IndexOf("-c:a") + 1]);
        Assert.Equal("16", args[args.LastIndexOf("-t") + 1]);
    }

    [Fact]
    public void AMotionBackgroundIsWrittenIntoTheObdaProject()
    {
        var disc = Lot5Fixtures.Spec(1, 2);
        var menus = Lot5Fixtures.Menus(disc, MenuThemes.Find("cine"));
        var painted = new MenuSet(
            menus.Main with { BackgroundPng = "/m/main.png", Motion = new MenuMotion("/m/loop.264", "/m/loop.ac3", 16) },
            menus.ChapterPages.Select(p => p with { BackgroundPng = "/m/c.png" }).ToList(),
            menus.Audio! with { BackgroundPng = "/m/a.png" });
        var json = ObdaProject.Serialize(ObdaProject.Build(disc, painted, "bd25", "/o", "iso"));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var main = doc.RootElement.GetProperty("menus").EnumerateArray().First(m => m.GetProperty("id").GetString() == "menu_main").GetProperty("background");
        Assert.Equal("/m/loop.264", main.GetProperty("video").GetString());
        Assert.Equal("/m/loop.ac3", main.GetProperty("audio").GetString());
        Assert.Equal(16, main.GetProperty("duration").GetDouble());
        var chapters = doc.RootElement.GetProperty("menus").EnumerateArray().First(m => m.GetProperty("id").GetString() == "menu_chapters_1").GetProperty("background");
        Assert.False(chapters.TryGetProperty("video", out _));
    }
}

public class DvdAuthoringTests
{
    [Fact]
    public void AFilmWithA25FpsProjectIsPalAndEverythingElseNtsc()
    {
        Assert.Equal("pal", DvdSystem.For(new Fps(25, 1)).Name);
        Assert.Equal("pal", DvdSystem.For(new Fps(50, 1)).Name);
        Assert.Equal("ntsc", DvdSystem.For(new Fps(30000, 1001)).Name);
        Assert.Equal("ntsc", DvdSystem.For(new Fps(24, 1)).Name);
        Assert.Equal("ntsc", DvdSystem.Parse("ntsc", new Fps(25, 1)).Name);
        Assert.Throws<ArgumentException>(() => DvdSystem.Parse("secam", new Fps(25, 1)));
        Assert.Equal((720, 576), (DvdSystem.Pal.Width, DvdSystem.Pal.Height));
        Assert.Equal((720, 480), (DvdSystem.Ntsc.Width, DvdSystem.Ntsc.Height));
    }

    [Fact]
    public void ChaptersCloserThanThreeSecondsAreMergedAndTimesAreInDvdAuthorSyntax()
    {
        var chapters = new[] { new DiscChapter("a", 0), new DiscChapter("b", 1.5), new DiscChapter("c", 65.5), new DiscChapter("d", 3725) };
        Assert.Equal("0,0:01:05.50,1:02:05.00", DvdAuthoring.Chapters(chapters));
        var film = Lot5Fixtures.Film("film1", "A", 1) with { Chapters = chapters };
        Assert.Equal(1, DvdAuthoring.EffectiveChapter(film, 1));
        Assert.Equal(1, DvdAuthoring.EffectiveChapter(film, 2));
        Assert.Equal(2, DvdAuthoring.EffectiveChapter(film, 3));
        Assert.Equal(3, DvdAuthoring.EffectiveChapter(film, 4));
    }

    private static (string Xml, DiscSpec Disc, MenuSet Menus) Authored(int films)
    {
        var disc = Lot5Fixtures.Spec(films, 6);
        var menus = Lot5Fixtures.Menus(disc, MenuThemes.Find("familia"));
        var menuMpgs = menus.All().ToDictionary(p => p.Id, p => $"/w/{p.Id}.mpg");
        var filmMpgs = disc.Films.ToDictionary(f => f.Id, f => $"/w/{f.Id}.mpg");
        return (DvdAuthoring.Build(disc, menus, DvdSystem.Pal, menuMpgs, filmMpgs, "/w/dvd"), disc, menus);
    }

    [Fact]
    public void TheAuthoringXmlHasAFirstPlayIntoTheRootMenuOneTitlePerFilmAndNoDuplicates()
    {
        var (xml, disc, menus) = Authored(2);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        Assert.Equal("dvdauthor", doc.Root!.Name.LocalName);
        Assert.Contains("jump titleset 1 menu;", xml);
        Assert.Single(doc.Descendants("pgc"), p => (string?)p.Attribute("entry") == "root");
        Assert.Equal(menus.All().Count(), doc.Descendants("menus").Single().Elements("pgc").Count());
        var titles = doc.Descendants("titles").Single().Elements("pgc").ToList();
        Assert.Equal(disc.Films.Count, titles.Count);
        // every film file once: play-all is a register, not a copy
        Assert.Equal(disc.Films.Count, Regex.Matches(xml, @"/w/film\d\.mpg").Count);
        Assert.Contains("if (g0 == 1) jump title 2; g0 = 0; call menu;", xml);
        Assert.Contains("<post> g0 = 0; call menu; </post>", xml);
        Assert.Contains("PAL".ToLowerInvariant(), xml);
        Assert.Equal(2, doc.Descendants("titles").Single().Elements("audio").Count());
    }

    [Fact]
    public void ButtonsRunTheCommandsTheMenuPromises()
    {
        var (xml, _, _) = Authored(2);
        Assert.Contains("name=\"btn_play_all\"> g0 = 1; jump title 1;", xml);
        Assert.Contains("name=\"btn_film_2\"> g0 = 0; jump title 2;", xml);
        Assert.Contains("name=\"btn_chapters\"> jump menu 2;", xml);
        Assert.Contains("name=\"btn_back_main\"> jump menu 1;", xml);
        Assert.Contains("jump title 1 chapter 3;", xml);
        Assert.Contains("audio = 1; jump menu 1;", xml);
    }

    [Fact]
    public void AllButtonsOfAPageAreInTheSpumuxFileInsideThePictureWithEvenTopRows()
    {
        var menus = Lot5Fixtures.Menus(Lot5Fixtures.Spec(3), MenuThemes.Find("viaje"));
        foreach (var page in menus.All())
        {
            var xml = System.Xml.Linq.XDocument.Parse(DvdAuthoring.SpumuxXml(page, DvdSystem.Pal, "h.png", "s.png", "n.png"));
            var buttons = xml.Descendants("button").ToList();
            Assert.Equal(page.Buttons.Count, buttons.Count);
            foreach (var b in buttons)
            {
                var (x0, y0, x1, y1) = (int.Parse((string)b.Attribute("x0")!), int.Parse((string)b.Attribute("y0")!), int.Parse((string)b.Attribute("x1")!), int.Parse((string)b.Attribute("y1")!));
                Assert.True(x0 >= 0 && x1 < 720 && x1 > x0 + 4, $"x {x0}-{x1}");
                Assert.True(y0 >= 0 && y1 < 576 && y1 > y0 + 2, $"y {y0}-{y1}");
                Assert.Equal(0, y0 % 2);
                foreach (var dir in new[] { "up", "down", "left", "right" })
                {
                    Assert.Contains(buttons, o => (string)o.Attribute("name")! == (string)b.Attribute(dir)!);
                }
            }
        }
    }

    [Fact]
    public void TheDvdVerificationPlanReachesEveryButtonOfEveryPageWithAnExpectedOutcome()
    {
        var disc = Lot5Fixtures.Spec(2, 6);
        var menus = Lot5Fixtures.Menus(disc, MenuThemes.Find("familia"));
        var plan = DvdVerifier.Plan(disc, menus);
        Assert.Equal(menus.All().Sum(p => p.Buttons.Count), plan.Count);
        Assert.All(plan, step => Assert.Equal("ok", step.Keys[^1]));
        Assert.Contains(plan, s => s.Expected == "title 2 chapter 1");
        Assert.Contains(plan, s => s.Expected == "title 1 chapter 3");
        Assert.Contains(plan, s => s.Expected == "menu button 1");
    }

    [Fact]
    public void DvdAndAvchdStoreEveryFilmOnceAndKnowTheirMedia()
    {
        Assert.Equal(300, DiscSizing.EstimateDiscBytes(new long[] { 100, 200 }, DiscFormat.Dvd));
        Assert.Equal(300, DiscSizing.EstimateDiscBytes(new long[] { 100, 200 }, DiscFormat.Avchd));
        Assert.Equal("dvd5", DiscSizing.Choose(DiscFormat.Dvd, 3_000_000_000)!.Key);
        Assert.Equal("dvd9", DiscSizing.Choose(DiscFormat.Dvd, 6_000_000_000)!.Key);
        Assert.Null(DiscSizing.Choose(DiscFormat.Dvd, 9_000_000_000));
        Assert.Equal("bd25", DiscSizing.Choose(DiscFormat.Avchd, 9_000_000_000)!.Key);
    }

    [Fact]
    public void TheFilmArgumentsMakeAnamorphicMpeg2WithAc3ForEveryTrack()
    {
        var args = DvdEncoding.FilmArgs("film.mp4", new[] { "a.wav", "b.wav" }, "out.mpg", DvdSystem.Pal);
        var filter = args[args.IndexOf("-vf") + 1];
        Assert.Contains("scale=720:576", filter);
        Assert.Contains("fps=25", filter);
        Assert.Contains("setsar=64/45", filter);
        Assert.Equal("mpeg2video", args[args.IndexOf("-c:v") + 1]);
        Assert.Equal("16:9", args[args.IndexOf("-aspect") + 1]);
        Assert.Equal("ac3", args[args.IndexOf("-c:a") + 1]);
        Assert.Equal("dvd", args[args.IndexOf("-f") + 1]);
        Assert.Equal(2, args.Count(a => a == "-map" ) - 1);
        var ntsc = DvdEncoding.FilmArgs("film.mp4", new[] { "a.wav" }, "out.mpg", DvdSystem.Ntsc);
        Assert.Contains("scale=720:480", ntsc[ntsc.IndexOf("-vf") + 1]);
        Assert.Contains("fps=30000/1001", ntsc[ntsc.IndexOf("-vf") + 1]);
    }

    [Fact]
    public void TheSubpicturesUseAtMostThreeFlatColoursAndNoAntialiasing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lot5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var page = Lot5Fixtures.Menus(Lot5Fixtures.Spec(2), MenuThemes.Find("cine")).Main;
            DvdEncoding.PaintSubpictures(page, DvdSystem.Pal, Path.Combine(dir, "n.png"), Path.Combine(dir, "h.png"), Path.Combine(dir, "s.png"));
            foreach (var name in new[] { "n.png", "h.png", "s.png" })
            {
                using var bmp = SKBitmap.Decode(Path.Combine(dir, name));
                Assert.Equal((720, 576), (bmp.Width, bmp.Height));
                var colours = new HashSet<uint>();
                for (var y = 0; y < bmp.Height; y++)
                {
                    for (var x = 0; x < bmp.Width; x++)
                    {
                        colours.Add((uint)bmp.GetPixel(x, y));
                    }
                }

                Assert.True(colours.Count <= 2, $"{name} has {colours.Count} colours");
            }
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}

public class AvchdTests
{
    [Fact]
    public void TheMetaJoinsTheFilmsAndMarksAChapterAtEveryFilmStart()
    {
        var films = new[] { Lot5Fixtures.Film("film1", "A", 2, duration: 60), Lot5Fixtures.Film("film2", "B", 2, duration: 40) };
        var times = AvchdBuilder.ChapterTimes(films);
        Assert.Equal(new[] { 0.0, 20.0, 60.0, 80.0 }, times);
        var meta = AvchdBuilder.Meta(films, 25, times);
        Assert.StartsWith("MUXOPT --no-pcr-on-video-pid --new-audio-pes --avchd --vbr --maxbitrate=24000 --custom-chapters=00:00:00.000;00:00:20.000;00:01:00.000;00:01:20.000", meta);
        Assert.Contains("V_MPEG4/ISO/AVC, \"/w/film1.264\"+\"/w/film2.264\", fps=25, insertSEI, contSPS", meta);
        Assert.Contains("A_AC3, \"/w/film1_a1.ac3\"+\"/w/film2_a1.ac3\", lang=spa", meta);
    }

    [Fact]
    public void TheEncodeIsCappedForAvchdMedia()
    {
        var p = BluRayEncoding.X264Params(BluRayEncoding.ChooseFormat(new Fps(25, 1)), AvchdBuilder.MaxRateKbps, AvchdBuilder.MaxRateKbps);
        Assert.Contains("vbv-maxrate=17000", p);
        Assert.Contains("vbv-bufsize=17000", p);
        Assert.Contains("vbv-maxrate=25000", BluRayEncoding.X264Params(BluRayEncoding.ChooseFormat(new Fps(25, 1))));
    }
}

public class ArtworkTests
{
    [Fact]
    public void TheLabelAndTheCoverHaveTheStandardSizes()
    {
        Assert.Equal(118, ArtworkGeometry.LabelOuter);
        Assert.Equal(41, ArtworkGeometry.LabelHole);
        Assert.True(ArtworkGeometry.LabelHole < ArtworkGeometry.LabelOuter);
        var bd = ArtworkGeometry.Cover(CaseKind.BluRay);
        Assert.Equal((273, 148), (bd.Width, bd.Height));
        Assert.Equal(129, bd.Front.W);
        Assert.Equal(15, bd.Spine.W);
        Assert.Equal(bd.Width, bd.Back.W + bd.Spine.W + bd.Front.W);
        Assert.Equal(bd.Back.Right, bd.Spine.X);
        Assert.Equal(bd.Spine.Right, bd.Front.X);
        Assert.Equal(bd.Width, bd.Front.Right);
        var dvd = ArtworkGeometry.Cover(CaseKind.Dvd);
        Assert.Equal((273, 183), (dvd.Width, dvd.Height));
        Assert.Equal((279.0, 154.0), ArtworkGeometry.CoverSheet(CaseKind.BluRay, true));
        Assert.Equal((273.0, 148.0), ArtworkGeometry.CoverSheet(CaseKind.BluRay, false));
        Assert.True(ArtworkGeometry.LabelOuter < ArtworkGeometry.A4Width);
    }

    [Fact]
    public void TheLabelPngHasATransparentHoleAndTransparentCorners()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lot5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var photos = new[] { Lot5Fixtures.Jpg(dir, "a.jpg", 200, 50, 50), Lot5Fixtures.Jpg(dir, "b.jpg", 50, 200, 50), Lot5Fixtures.Jpg(dir, "c.jpg", 50, 50, 200) };
            var content = new DiscArtworkContent("Nuestra boda en la playa de Maracaibo", "42 min", photos, new[] { ("Inicio", "0:00"), ("Fiesta", "12:10") }, MenuThemes.Find("boda"));
            var png = Path.Combine(dir, "label.png");
            DiscArtwork.SaveLabelPng(content, png, 150);
            using var bmp = SKBitmap.Decode(png);
            var px = (int)Math.Round(118 / 25.4 * 150);
            Assert.Equal((px, px), (bmp.Width, bmp.Height));
            Assert.Equal(0, bmp.GetPixel(px / 2, px / 2).Alpha);
            Assert.Equal(0, bmp.GetPixel(2, 2).Alpha);
            Assert.Equal(255, bmp.GetPixel(px / 2, (int)(px * 0.2)).Alpha);
            // the hole radius is 41 / 118 of the disc: a point just outside it is painted, just inside it is clear
            var r = (int)(px * 41 / 118 / 2);
            Assert.Equal(0, bmp.GetPixel((px / 2) + r - 4, px / 2).Alpha);
            Assert.Equal(255, bmp.GetPixel((px / 2) + r + 6, px / 2).Alpha);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public void TheCoverAndThePdfsAreWritten()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lot5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var photos = Enumerable.Range(0, 5).Select(i => Lot5Fixtures.Jpg(dir, $"p{i}.jpg", (byte)(40 * i), 90, 160)).ToList();
            var content = new DiscArtworkContent("Mi película", "2 min", photos, Enumerable.Range(1, 30).Select(i => ($"Capítulo {i}", $"{i}:00")).ToList(), MenuThemes.Find("cine"));
            DiscArtwork.SaveCoverPng(content, CaseKind.Dvd, Path.Combine(dir, "cover.png"), 100, true);
            using var cover = SKBitmap.Decode(Path.Combine(dir, "cover.png"));
            Assert.Equal((int)Math.Round(279 / 25.4 * 100), cover.Width);
            Assert.Equal((int)Math.Round(189 / 25.4 * 100), cover.Height);
            DiscArtwork.SaveCoverPdf(content, CaseKind.BluRay, Path.Combine(dir, "cover.pdf"));
            DiscArtwork.SaveLabelPdf(content, Path.Combine(dir, "label.pdf"));
            foreach (var pdf in new[] { "cover.pdf", "label.pdf" })
            {
                var head = File.ReadAllBytes(Path.Combine(dir, pdf)).Take(5).ToArray();
                Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(head));
            }
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}

public class OutputExtrasTests
{
    [Fact]
    public void AGifUsesItsOwnPaletteAndAShortStretch()
    {
        var args = OutputExtras.GifArgs("film.mp4", "out.gif", 5, 8, 480, 12);
        Assert.Equal("5", args[args.IndexOf("-ss") + 1]);
        Assert.Equal("8", args[args.IndexOf("-t") + 1]);
        var filter = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("palettegen", filter);
        Assert.Contains("paletteuse", filter);
        Assert.Contains("scale=480:-2", filter);
        Assert.Equal("0", args[args.IndexOf("-loop") + 1]);
    }

    [Fact]
    public void FramesAreNumberedAndTheSoundHasOneArgumentSetPerFormat()
    {
        var frames = OutputExtras.FramesArgs("film.mp4", "/out", 0.5, "jpg");
        Assert.Equal("fps=0.5", frames[frames.IndexOf("-vf") + 1]);
        Assert.EndsWith("frame_%05d.jpg", frames[^1]);
        Assert.Contains("-q:v", frames);
        Assert.DoesNotContain("-q:v", OutputExtras.FramesArgs("film.mp4", "/out", 1, "png"));
        Assert.Equal("libmp3lame", OutputExtras.AudioArgs("f.mp4", "a.mp3", "mp3")[OutputExtras.AudioArgs("f.mp4", "a.mp3", "mp3").IndexOf("-c:a") + 1]);
        Assert.Contains("flac", OutputExtras.AudioArgs("f.mp4", "a.flac", "flac"));
        Assert.Contains("pcm_s16le", OutputExtras.AudioArgs("f.mp4", "a.wav", "wav"));
        Assert.Contains("-vn", OutputExtras.AudioArgs("f.mp4", "a.m4a", "m4a"));
        Assert.Throws<ArgumentException>(() => OutputExtras.AudioArgs("f.mp4", "a.ogg", "ogg"));
        var still = OutputExtras.FrameArgs("film.mp4", "x.jpg", 12.5);
        Assert.Equal("1", still[still.IndexOf("-frames:v") + 1]);
        Assert.Equal("12.5", still[still.IndexOf("-ss") + 1]);
    }

    [Fact]
    public void SharingOnYouTubeOpensItsUploadPageNeedingNoKeys()
    {
        Assert.Equal("https://www.youtube.com/upload", OutputExtras.YouTubeUploadUrl);
    }
}
