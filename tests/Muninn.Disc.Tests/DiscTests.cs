using System.Text.Json;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class BluRayEncodingTests
{
    [Theory]
    [InlineData(24000, 1001, "24000/1001", false, "1080p23.976")]
    [InlineData(24, 1, "24/1", false, "1080p24")]
    [InlineData(25, 1, "25/1", true, "1080i50 (25 progressive frames)")]
    [InlineData(30000, 1001, "30000/1001", true, "1080i59.94 (29.97 progressive frames)")]
    [InlineData(30, 1, "30000/1001", true, "1080i59.94 (29.97 progressive frames)")]
    [InlineData(50, 1, "25/1", true, "1080i50 (25 progressive frames)")]
    [InlineData(60, 1, "30000/1001", true, "1080i59.94 (29.97 progressive frames)")]
    [InlineData(60000, 1001, "30000/1001", true, "1080i59.94 (29.97 progressive frames)")]
    [InlineData(48, 1, "24/1", false, "1080p24")]
    [InlineData(48000, 1001, "24000/1001", false, "1080p23.976")]
    [InlineData(100, 1, "25/1", true, "1080i50 (25 progressive frames)")]
    [InlineData(120, 1, "30000/1001", true, "1080i59.94 (29.97 progressive frames)")]
    public void ProjectFrameRateMapsToABlurayFormat(int num, int den, string rate, bool fake, string label)
    {
        var format = BluRayEncoding.ChooseFormat(new Fps(num, den));
        Assert.Equal(rate, format.FrameRate);
        Assert.Equal(fake, format.FakeInterlaced);
        Assert.Equal(label, format.Label);
    }

    [Fact]
    public void X264ParametersAreTheBlurayCompatOnes()
    {
        var p = BluRayEncoding.X264Params(BluRayEncoding.ChooseFormat(new Fps(24000, 1001)));
        foreach (var needed in new[] { "bluray-compat=1", "level=4.1", "vbv-maxrate=25000", "vbv-bufsize=30000", "keyint=24", "open-gop=0", "aud=1", "nal-hrd=vbr", "colormatrix=bt709" })
        {
            Assert.Contains(needed, p);
        }

        Assert.DoesNotContain("fake-interlaced", p);
        var interlaced = BluRayEncoding.X264Params(BluRayEncoding.ChooseFormat(new Fps(25, 1)));
        Assert.Contains("keyint=25", interlaced);
        Assert.Contains("fake-interlaced=1", interlaced);
        Assert.Contains("tff=1", interlaced);
    }

    [Fact]
    public void FfmpegArgumentsScaleToFullHdAndSetTheFrameRate()
    {
        var args = BluRayEncoding.VideoArgs("in.mp4", "out.264", BluRayEncoding.ChooseFormat(new Fps(25, 1)));
        var filter = args[args.IndexOf("-vf") + 1];
        Assert.Contains("scale=1920:1080", filter);
        Assert.Contains("pad=1920:1080", filter);
        Assert.Contains("fps=25/1", filter);
        Assert.Contains("format=yuv420p", filter);
        Assert.Equal("h264", args[args.IndexOf("-f") + 1]);

        var audio = BluRayEncoding.AudioArgs("in.wav", "a.ac3");
        Assert.Equal("ac3", audio[audio.IndexOf("-c:a") + 1]);
        Assert.Equal("384k", audio[audio.IndexOf("-b:a") + 1]);
        Assert.Equal("48000", audio[audio.IndexOf("-ar") + 1]);
    }
}

public class MenuAndProjectTests
{
    private static DiscFilm Film(string id, string title, int chapters, int audio = 2, double duration = 100)
    {
        return new DiscFilm
        {
            Id = id,
            Title = title,
            Duration = duration,
            Format = BluRayEncoding.ChooseFormat(new Fps(24000, 1001)),
            VideoStream = $"/w/{id}.264",
            Audio = Enumerable.Range(1, audio).Select(i => new DiscAudioTrack($"{id}_a{i}", $"/w/{id}_a{i}.ac3", "spa", i == 1 ? "Con música" : "Solo sonido original")).ToList(),
            Chapters = Enumerable.Range(0, chapters).Select(i => new DiscChapter($"Cap {i + 1}", i * 20.0)).ToList(),
            BackgroundFrame = $"/w/{id}.jpg",
            ChapterThumbnails = Enumerable.Range(0, chapters).Select(i => $"/w/{id}_{i}.jpg").ToList(),
        };
    }

    private static MenuSet Menus(DiscSpec disc)
    {
        return MenuLayout.Build(disc, disc.Films.ToDictionary(f => f.Id, f => f.Id), ObdaProject.PlayAllTarget(disc));
    }

    [Fact]
    public void MainMenuHasPlayAllOneButtonPerFilmChaptersAndAudioInSpanish()
    {
        var disc = new DiscSpec("Viajes", new[] { Film("film1", "Viaje", 3), Film("film2", "Boda", 2) });
        var menus = Menus(disc);
        var labels = menus.Main.Buttons.Select(b => b.Label).ToList();
        Assert.Equal(new[] { "Reproducir todo", "Viaje", "Boda", "Capítulos", "Audio" }, labels);
        Assert.Equal(ObdaProject.PlayAllId, menus.Main.Buttons[0].Target);
        Assert.Equal("film1", menus.Main.Buttons[1].Target);
        Assert.Equal("film2", menus.Main.Buttons[2].Target);
        Assert.Equal(MenuLayout.ChapterPageId(0), menus.Main.Buttons[3].Target);
        Assert.Equal(MenuLayout.AudioId, menus.Main.Buttons[4].Target);
    }

    [Fact]
    public void ASingleFilmHasNoPlayAllAndNoAudioPageWithoutASecondTrack()
    {
        var disc = new DiscSpec("Solo", new[] { Film("film1", "Viaje", 2, audio: 1) });
        var menus = Menus(disc);
        Assert.DoesNotContain(menus.Main.Buttons, b => b.Label == "Reproducir todo");
        Assert.DoesNotContain(menus.Main.Buttons, b => b.Label == "Audio");
        Assert.Null(menus.Audio);
        Assert.Null(ObdaProject.PlayAllTarget(disc));
    }

    [Fact]
    public void ChaptersPagesHoldTwoRowsOfFiveAndAreChained()
    {
        var disc = new DiscSpec("D", new[] { Film("film1", "A", 12), Film("film2", "B", 3) });
        var menus = Menus(disc);
        // film1: rows of 5,5,2 ; film2: row of 3 -> 4 rows -> 2 pages
        Assert.Equal(2, menus.ChapterPages.Count);
        var first = menus.ChapterPages[0];
        Assert.Equal(10, first.Buttons.Count(b => b.Role == MenuButtonRole.Chapter));
        Assert.Contains(first.Buttons, b => b.Label == "Siguiente" && b.Target == MenuLayout.ChapterPageId(1));
        Assert.DoesNotContain(first.Buttons, b => b.Label == "Anterior");
        var second = menus.ChapterPages[1];
        Assert.Equal(5, second.Buttons.Count(b => b.Role == MenuButtonRole.Chapter));
        Assert.Contains(second.Buttons, b => b.Label == "Anterior" && b.Target == MenuLayout.ChapterPageId(0));
        var every = menus.ChapterPages.SelectMany(p => p.Buttons).Where(b => b.Role == MenuButtonRole.Chapter).Select(b => b.ContentRef).ToList();
        Assert.Equal(15, every.Distinct().Count());
    }

    [Fact]
    public void AllButtonsStayInsideTheTitleSafeArea()
    {
        var disc = new DiscSpec("Un título bastante largo para comprobar el recorte del texto", new[] { Film("film1", "Viaje muy largo a un sitio con un nombre larguísimo", 12), Film("film2", "B", 7), Film("film3", "C", 1) });
        foreach (var page in Menus(disc).All())
        {
            foreach (var b in page.Buttons)
            {
                Assert.InRange(b.Rect.X, 96, 1824);
                Assert.InRange(b.Rect.X + b.Rect.W, 96, 1824);
                Assert.InRange(b.Rect.Y, 54, 1026);
                Assert.InRange(b.Rect.Y + b.Rect.H, 54, 1026);
            }
        }
    }

    [Fact]
    public void ObdaProjectHasOnePlayAllTitleWithoutAVideoAndSnakeCaseFields()
    {
        var disc = new DiscSpec("Viajes de prueba", new[] { Film("film1", "Viaje", 2), Film("film2", "Boda", 2), Film("film3", "Fin", 1) });
        var menus = Menus(disc);
        var painted = new MenuSet(
            menus.Main with { BackgroundPng = "/m/main.png" },
            menus.ChapterPages.Select(p => p with { BackgroundPng = "/m/" + p.Id + ".png" }).ToList(),
            menus.Audio! with { BackgroundPng = "/m/audio.png" });
        var doc = ObdaProject.Build(disc, painted, "bd25", "/o", "iso");
        var json = ObdaProject.Serialize(doc);
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        Assert.Equal("bdauthmax-disc-graph", root.GetProperty("format").GetString());
        Assert.Equal(2, root.GetProperty("schema").GetInt32());
        Assert.Equal("menu_main", root.GetProperty("start_target").GetString());

        var films = root.GetProperty("films").EnumerateArray().ToDictionary(f => f.GetProperty("id").GetString()!);
        // each film once; «play_all» is the last one and has no video of its own: bluray/openbdauth/play_all.py looks for exactly this
        Assert.Equal(new[] { "film1", "film2", "film3", "play_all" }, root.GetProperty("films").EnumerateArray().Select(f => f.GetProperty("id").GetString()));
        Assert.False(films["play_all"].TryGetProperty("video_base", out _));
        Assert.All(films.Where(f => f.Key != "play_all"), f => Assert.False(string.IsNullOrEmpty(f.Value.GetProperty("video_base").GetString())));
        Assert.Single(films.Values, f => f.GetProperty("is_main").GetBoolean());
        Assert.Equal(2, films["film1"].GetProperty("audio_tracks").GetArrayLength());
        Assert.Equal("film1_c2", films["film1"].GetProperty("chapters")[1].GetProperty("id").GetString());
        Assert.Equal("00:00:20.000", films["film1"].GetProperty("chapters")[1].GetProperty("time").GetString());
        Assert.Equal(23.976, films["film1"].GetProperty("fps").GetDouble());

        var menu = root.GetProperty("menus").EnumerateArray().First(m => m.GetProperty("id").GetString() == "menu_main");
        Assert.Equal("shape", menu.GetProperty("button_style").GetProperty("kind").GetString());
        Assert.Equal("triangle_right", menu.GetProperty("button_style").GetProperty("shape").GetString());
        var playAll = menu.GetProperty("buttons")[0];
        Assert.Equal("nav", playAll.GetProperty("kind").GetString());
        Assert.Equal("play_all", playAll.GetProperty("target").GetString());
        var chapterMenu = root.GetProperty("menus").EnumerateArray().First(m => m.GetProperty("id").GetString() == "menu_chapters_1");
        var chapterButton = chapterMenu.GetProperty("buttons").EnumerateArray().First(b => b.GetProperty("kind").GetString() == "chapter");
        Assert.Equal("film1", chapterButton.GetProperty("film_id").GetString());
        Assert.Equal("film1_c1", chapterButton.GetProperty("content_ref").GetString());
        var audioMenu = root.GetProperty("menus").EnumerateArray().First(m => m.GetProperty("id").GetString() == "menu_audio");
        Assert.Equal("audio", audioMenu.GetProperty("buttons")[0].GetProperty("kind").GetString());
        Assert.Equal("film1_a1", audioMenu.GetProperty("buttons")[0].GetProperty("content_ref").GetString());
    }

    [Fact]
    public void MenusRenderToPngs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-disc-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Jpg(string name)
            {
                var path = Path.Combine(dir, name);
                using var bmp = new SkiaSharp.SKBitmap(640, 360);
                using (var canvas = new SkiaSharp.SKCanvas(bmp))
                {
                    canvas.Clear(new SkiaSharp.SKColor(30, 90, 160));
                }

                using var img = SkiaSharp.SKImage.FromBitmap(bmp);
                File.WriteAllBytes(path, img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90).ToArray());
                return path;
            }

            var film = Film("film1", "Viaje", 2) with { BackgroundFrame = Jpg("bg.jpg"), ChapterThumbnails = new[] { Jpg("t1.jpg"), Jpg("t2.jpg") } };
            var disc = new DiscSpec("Prueba", new[] { film });
            var menus = Menus(disc);
            using var painter = new MenuPainter();
            foreach (var page in menus.All())
            {
                var png = painter.Paint(page, Path.Combine(dir, page.Id + ".png"));
                using var decoded = SkiaSharp.SKBitmap.Decode(png);
                Assert.Equal(1920, decoded.Width);
                Assert.Equal(1080, decoded.Height);
            }
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public void ChaptersAlwaysStartAtZero()
    {
        var withoutChapters = new Film { Id = "f", Name = "Peli" };
        Assert.Equal(new[] { 0.0 }, DiscBuilder.DiscChapters(withoutChapters).Select(c => c.Time));
        var late = new Film { Id = "f", Name = "Peli", Chapters = new List<Chapter> { new("B", 30), new("A", 10) } };
        var chapters = DiscBuilder.DiscChapters(late);
        Assert.Equal(new[] { 0.0, 10.0, 30.0 }, chapters.Select(c => c.Time));
        Assert.Equal("A", chapters[1].Title);
        // A chapter at or after the end of a 20 s film is not a mark on the disc.
        Assert.Equal(new[] { 0.0, 10.0 }, DiscBuilder.DiscChapters(late, 20).Select(c => c.Time));
    }

    [Fact]
    public void ChaptersInsideAVideoReachTheDiscWithTheirOwnPicture()
    {
        Film Marked(string title) => new()
        {
            Id = "f", Name = "Boda", Chapters = new List<Chapter> { new("Boda", 0) },
            Tracks = new FilmTracks { Visual = { new Clip { Id = "v", Kind = ClipKind.Video, Source = "/v.mp4", Duration = 600, ChapterMarks = new List<ChapterMark> { new(120, title), new(300, "Tarta") } } } },
        };
        var chapters = DiscBuilder.DiscChapters(Marked("Baile"), 600);
        Assert.Equal(new[] { new DiscChapter("Boda", 0), new DiscChapter("Baile", 120, true), new DiscChapter("Tarta", 300, true) }, chapters);
        Assert.Equal("0,0:02:00.00,0:05:00.00", DvdAuthoring.Chapters(chapters));

        var plan = new RenderPlan
        {
            FilmId = "f", Width = 1920, Height = 1080, Fps = new Fps(25, 1), TotalFrames = 15000, Duration = 600,
            Clips = { new PlanClip { Id = "v", Kind = ClipKind.Video, Asset = "v", AssetWidth = 1, AssetHeight = 1, StartFrame = 0, Frames = 15000, Fit = FitMode.Cover } },
        };
        // without this every chapter of a long video had the same picture, the one in its middle
        Assert.Equal(new[] { 300, 120.2, 300.2 }, chapters.Select(c => Math.Round(DiscBuilder.StillTime(plan, c), 2)));

        // the name is only on the menu: a new one does not encode the film again, a new place does (its picture)
        var output = new OutputSettings();
        Project Of(Film film) => new() { Name = "p", Output = output, Films = { film } };
        Assert.Equal(DiscBuilder.StreamKey(Of(Marked("A")), Marked("A")), DiscBuilder.StreamKey(Of(Marked("B")), Marked("B")));
    }

    [Fact]
    public void StillsAreTakenInTheMiddleOfAClipNeverInATransition()
    {
        var plan = new RenderPlan
        {
            FilmId = "f", Width = 1920, Height = 1080, Fps = new Fps(25, 1), TotalFrames = 500, Duration = 20,
            Clips =
            {
                new PlanClip { Id = "a", Kind = ClipKind.Photo, Asset = "a", AssetWidth = 1, AssetHeight = 1, StartFrame = 0, Frames = 150, Fit = FitMode.Cover },
                new PlanClip { Id = "b", Kind = ClipKind.Photo, Asset = "b", AssetWidth = 1, AssetHeight = 1, StartFrame = 125, Frames = 150, Fit = FitMode.Cover },
                new PlanClip { Id = "c", Kind = ClipKind.Photo, Asset = "c", AssetWidth = 1, AssetHeight = 1, StartFrame = 250, Frames = 250, Fit = FitMode.Cover },
            },
        };
        Assert.Equal(3.0, DiscBuilder.StillTime(plan, 0), 3);
        Assert.Equal((125 + 75) / 25.0, DiscBuilder.StillTime(plan, 5.0), 3);
        Assert.Equal((250 + 125) / 25.0, DiscBuilder.StillTime(plan, 100), 3);
    }

    [Fact]
    public void TheStreamCacheKeyChangesWithTheFilmAndTheMedia()
    {
        var project = new Project { Output = new OutputSettings() };
        var a = new Film { Id = "f", Name = "A" };
        var b = new Film { Id = "f", Name = "B" };
        Assert.Equal(DiscBuilder.StreamKey(project, a), DiscBuilder.StreamKey(project, a));
        Assert.NotEqual(DiscBuilder.StreamKey(project, a), DiscBuilder.StreamKey(project, b));
        Assert.NotEqual(DiscBuilder.StreamKey(project, a), DiscBuilder.StreamKey(project with { Output = new OutputSettings { Fps = new Fps(24000, 1001) } }, a));
    }

    [Fact]
    public void TimecodesAndDurationsAreFormattedForTheDisc()
    {
        Assert.Equal("00:01:05.250", ObdaProject.Timecode(65.25));
        Assert.Equal("1:48", MenuLayout.FormatDuration(108.2));
        Assert.Equal("1:02:03", MenuLayout.FormatDuration(3723));
    }
}

public class UhdEncodingTests
{
    [Theory]
    [InlineData(24000, 1001, "24000/1001", "2160p23.976", 24)]
    [InlineData(24, 1, "24/1", "2160p24", 24)]
    [InlineData(25, 1, "25/1", "2160p25", 25)]
    [InlineData(30000, 1001, "30000/1001", "2160p29.97", 30)]
    [InlineData(30, 1, "30000/1001", "2160p29.97", 30)]
    [InlineData(50, 1, "50/1", "2160p50", 50)]
    [InlineData(60000, 1001, "60000/1001", "2160p59.94", 60)]
    [InlineData(60, 1, "60000/1001", "2160p59.94", 60)]
    public void ProjectFrameRateSnapsToAUhdRate(int num, int den, string rate, string label, int gop)
    {
        var format = UhdEncoding.ChooseFormat(new Fps(num, den));
        Assert.Equal(rate, format.FrameRate);
        Assert.Equal(label, format.Label);
        Assert.Equal(gop, format.Gop);
        Assert.False(format.FakeInterlaced);
        Assert.Contains(format.FrameRate, UhdEncoding.AllowedRates);
    }

    [Fact]
    public void FiftyAndSixtyAreKeptNotHalvedAsOnA1080Disc()
    {
        Assert.Equal("1080i50 (25 progressive frames)", BluRayEncoding.ChooseFormat(new Fps(50, 1)).Label);
        Assert.Equal("2160p50", UhdEncoding.ChooseFormat(new Fps(50, 1)).Label);
    }

    [Fact]
    public void X265ParametersAreTheUhdBlurayOnes()
    {
        var p = UhdEncoding.X265Params(UhdEncoding.ChooseFormat(new Fps(25, 1)), 60000);
        foreach (var needed in new[] { "uhd-bd=1", "level-idc=5.1", "high-tier=1", "vbv-maxrate=60000", "vbv-bufsize=60000", "keyint=25", "open-gop=0", "aud=1", "repeat-headers=1", "hrd=1", "colorprim=bt709", "range=limited" })
        {
            Assert.Contains(needed, p);
        }
    }

    [Fact]
    public void FfmpegArgumentsMakeTenBitMain10At2160p()
    {
        var args = UhdEncoding.VideoArgs("in.mp4", "out.hevc", UhdEncoding.ChooseFormat(new Fps(24000, 1001)), "slow", 19, 80000);
        var filter = args[args.IndexOf("-vf") + 1];
        Assert.Contains("scale=3840:2160", filter);
        Assert.Contains("pad=3840:2160", filter);
        Assert.Contains("fps=24000/1001", filter);
        Assert.Contains("format=yuv420p10le", filter);
        Assert.Equal("libx265", args[args.IndexOf("-c:v") + 1]);
        Assert.Equal("main10", args[args.IndexOf("-profile:v") + 1]);
        Assert.Equal("slow", args[args.IndexOf("-preset") + 1]);
        Assert.Equal("19", args[args.IndexOf("-crf") + 1]);
        Assert.Contains("vbv-maxrate=80000", args[args.IndexOf("-x265-params") + 1]);
        Assert.Equal("hevc", args[args.IndexOf("-f") + 1]);
    }

    [Fact]
    public void StreamKeyIgnoresTheTargetAndAUhdKeyDiffersByEveryEncoderSetting()
    {
        var project = new Project { Output = new OutputSettings { Fps = new Fps(25, 1) } };
        var film = new Film { Id = "film-1", Name = "A" };
        var bd = DiscBuilder.StreamKey(project, film, new DiscOptions { OutputIso = "x.iso" });
        Assert.Equal(bd, DiscBuilder.StreamKey(project, film, new DiscOptions { OutputIso = "/elsewhere/y.iso", Title = "Other" }));
        var uhd = new DiscOptions { OutputIso = "x.iso", Format = DiscFormat.Uhd };
        var key = DiscBuilder.StreamKey(project, film, uhd);
        Assert.NotEqual(bd, key);
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, uhd with { UhdCrf = 20 }));
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, uhd with { X265Preset = "slow" }));
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, uhd with { UhdMaxRateKbps = 80000 }));
    }
}

public class DiscSizingTests
{
    [Fact]
    public void ABluRayPicksTheSmallestMediumAndAUhdAlsoKnowsTheBigOnes()
    {
        Assert.Equal("bd25", DiscSizing.Choose(DiscFormat.Bd, 10_000_000_000)!.Key);
        Assert.Equal("bd50", DiscSizing.Choose(DiscFormat.Bd, 30_000_000_000)!.Key);
        Assert.Null(DiscSizing.Choose(DiscFormat.Bd, 50_000_000_000));
        Assert.Equal("bd25", DiscSizing.Choose(DiscFormat.Uhd, 1_000_000)!.Key);
        Assert.Equal("bd50", DiscSizing.Choose(DiscFormat.Uhd, 40_000_000_000)!.Key);
        Assert.Equal("bd66", DiscSizing.Choose(DiscFormat.Uhd, 50_000_000_000)!.Key);
        Assert.Equal("bd100", DiscSizing.Choose(DiscFormat.Uhd, 80_000_000_000)!.Key);
        Assert.Null(DiscSizing.Choose(DiscFormat.Uhd, 100_000_000_000));
    }

    [Fact]
    public void EveryFilmIsOnTheDiscOnce()
    {
        Assert.Equal(100, DiscSizing.EstimateDiscBytes(new long[] { 100 }, DiscFormat.Bd));
        Assert.Equal(100 + 200, DiscSizing.EstimateDiscBytes(new long[] { 100, 200 }, DiscFormat.Bd));
        Assert.Equal((long)((100 + 200) * 1.06), DiscSizing.EstimateDiscBytes(new long[] { 100, 200 }, DiscFormat.Uhd));
        Assert.Equal(0, DiscSizing.EstimateDiscBytes(Array.Empty<long>(), DiscFormat.Uhd));
    }

    [Fact]
    public void TheChainsOfTheMenuAreChecked()
    {
        string[] one = ["btn1: pl1[00000] > menu"];
        // the button of «play all» may be first or last, as the template puts it
        string[] three = ["btn1: pl4[00000 00003 00004] > menu", "btn2: pl1[00000] > menu", "btn3: pl2[00003] > menu", "btn4: pl3[00004] > menu"];
        Assert.Empty(DiscBuilder.ChainProblems(one, 1));
        Assert.Empty(DiscBuilder.ChainProblems(three, 3));
        Assert.Empty(DiscBuilder.ChainProblems([.. three[1..], three[0]], 3));
        // films of different formats: one playlist after the other
        Assert.Empty(DiscBuilder.ChainProblems(["btn1: pl3[00000] > pl2[00003] > menu", "btn2: pl1[00000] > menu", "btn3: pl2[00003] > menu"], 2));

        Assert.Single(DiscBuilder.ChainProblems(["btn1: pl4[00000 00004 00003] > menu", .. three[1..]], 3)); // another order
        Assert.Single(DiscBuilder.ChainProblems(["btn1: pl4[00000 00003] > menu", .. three[1..]], 3)); // one is missing
        Assert.Single(DiscBuilder.ChainProblems(["btn1: pl1[00000] > state3"], 1)); // it does not come back
        Assert.NotEmpty(DiscBuilder.ChainProblems(three[1..], 3)); // no «play all»
    }

    [Fact]
    public void StreamEstimateIsBitrateTimesDuration()
    {
        // 100 s at 20 000 kbit/s video + two 384 kbit/s tracks = 20 768 kbit/s = 2 596 000 bytes/s
        Assert.Equal(259_600_000, DiscSizing.EstimateStreamBytes(100, 20000, 2));
        Assert.Equal(250_000_000, DiscSizing.EstimateStreamBytes(100, 20000, 0));
    }

    [Fact]
    public void MediumNamesParseAndOnlyTheOnesOfTheFormatAreAccepted()
    {
        Assert.Equal("bd66", DiscSizing.Parse(DiscFormat.Uhd, "BD-66").Key);
        Assert.Equal("bd25", DiscSizing.Parse(DiscFormat.Bd, "bd25").Key);
        Assert.Throws<ArgumentException>(() => DiscSizing.Parse(DiscFormat.Bd, "bd66"));
    }

    [Fact]
    public void WarnsWhenTheStreamsDoNotFitTheTargetAndAboutBigRecordableMedia()
    {
        var bd25 = DiscSizing.Parse(DiscFormat.Uhd, "bd25");
        var tooBig = DiscSizing.Warnings(DiscFormat.Uhd, 30_000_000_000, bd25, true);
        Assert.Contains(tooBig, w => w.Contains("will not fit") && w.Contains("--disc-size"));
        Assert.Empty(DiscSizing.Warnings(DiscFormat.Uhd, 10_000_000_000, bd25, true));
        Assert.Contains(DiscSizing.Warnings(DiscFormat.Uhd, 50_000_000_000, DiscSizing.Parse(DiscFormat.Uhd, "bd66"), false), w => w.Contains("BD-R XL"));
        Assert.Empty(DiscSizing.Warnings(DiscFormat.Uhd, 40_000_000_000, DiscSizing.Parse(DiscFormat.Uhd, "bd50"), false));
    }

    [Fact]
    public void TheTransportRateCeilingFollowsTheMedium()
    {
        Assert.Equal(81700, DiscBuilder.UhdTsRateKbps(DiscSizing.Parse(DiscFormat.Uhd, "bd50")));
        Assert.Equal(81700, DiscBuilder.UhdTsRateKbps(DiscSizing.Parse(DiscFormat.Uhd, "bd25")));
        Assert.Equal(109000, DiscBuilder.UhdTsRateKbps(DiscSizing.Parse(DiscFormat.Uhd, "bd100")));
    }
}
