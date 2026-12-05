using Muninn.Core.Directing;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 6f: canvas shapes, Shot Match, RAW, panorama stitching, 8K and HDR10 checks.</summary>
public sealed class Lot6fTests
{
    private static string Samples => Environment.GetEnvironmentVariable("MUNINN_LOT6F") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory", "out", "lot6f");

    // ---- canvas ----

    [Theory]
    [InlineData("16:9", 1080, 1920, 1080)]
    [InlineData("9:16", 1080, 1080, 1920)]
    [InlineData("1:1", 1080, 1080, 1080)]
    [InlineData("4:5", 1080, 1080, 1350)]
    [InlineData("4:3", 1080, 1440, 1080)]
    [InlineData("21:9", 1080, 2520, 1080)]
    [InlineData("4:5", 2160, 2160, 2700)]
    [InlineData("16:9", 4320, 7680, 4320)]
    public void EveryCanvasHasEvenSizesForAShortSide(string aspect, int shortSide, int width, int height)
    {
        Assert.Equal((width, height), CanvasAspects.SizeFor(aspect, shortSide));
        Assert.Equal(aspect, CanvasAspects.Name(width, height));
    }

    [Fact]
    public void NamedSizesCountTheShortSideAndKeepTheShapeOfTheProject()
    {
        var wide = new OutputSettings();
        Assert.Equal((1920, 1080), (wide.WithResolution("1080p").Width, wide.WithResolution("1080p").Height));
        Assert.Equal((7680, 4320), (wide.WithResolution("8k").Width, wide.WithResolution("8k").Height));
        Assert.Equal((2560, 1440), (wide.WithResolution("1440p").Width, wide.WithResolution("1440p").Height));

        var vertical = new OutputSettings { Width = 1080, Height = 1920 };
        Assert.Equal((720, 1280), (vertical.WithResolution("720p").Width, vertical.WithResolution("720p").Height));
        Assert.Equal((2160, 3840), (vertical.WithResolution("4k").Width, vertical.WithResolution("4k").Height));

        var square = new OutputSettings { Width = 1080, Height = 1080 };
        Assert.Equal((2160, 2160), (square.WithResolution("2160p").Width, square.WithResolution("2160p").Height));

        // an explicit size is taken as it is, whatever the project shape
        var forced = wide.WithResolution("1080x1920");
        Assert.Equal((1080, 1920), (forced.Width, forced.Height));
        Assert.Equal("9:16", forced.Aspect);
        Assert.Throws<ArgumentException>(() => wide.WithResolution("nonsense"));
    }

    [Fact]
    public void ChangingTheCanvasKeepsTheShortSide()
    {
        var o = new OutputSettings { Width = 2560, Height = 1440 }.WithCanvas("1:1");
        Assert.Equal((1440, 1440), (o.Width, o.Height));
        Assert.Equal("custom", new OutputSettings { Width = 1000, Height = 1000 + 400 }.Aspect);
        Assert.Throws<ArgumentException>(() => new OutputSettings().WithCanvas("5:3"));
    }

    [Fact]
    public void ReframingAProjectForAnotherCanvasGivesEveryPhotoAWindowOfTheNewFrame()
    {
        var project = TestData.Project(5);
        var square = project.Output.WithCanvas("1:1");
        var reframed = OutputReframer.Reframe(project, square);
        Assert.Equal("1:1", reframed.Output.Aspect);
        Assert.Equal(project.Films[0].Tracks.Visual.Count, reframed.Films[0].Tracks.Visual.Count);
        foreach (var clip in reframed.Films[0].Tracks.Visual.Where(c => c.Kind == ClipKind.Photo && c.KenBurns is not null))
        {
            // the windows are measured in the output frame, so they stay square (W == H) in any canvas
            Assert.Equal(clip.KenBurns!.From.W, clip.KenBurns.From.H, 3);
            Assert.Equal(clip.KenBurns.To.W, clip.KenBurns.To.H, 3);
        }
    }

    // ---- Shot Match ----

    private static (byte[] Rgb, int W, int H) Flat(byte r, byte g, byte b, int w = 16, int h = 16)
    {
        var rgb = new byte[w * h * 3];
        for (var i = 0; i < w * h; i++)
        {
            rgb[i * 3] = r;
            rgb[(i * 3) + 1] = g;
            rgb[(i * 3) + 2] = b;
        }

        return (rgb, w, h);
    }

    private static ToneStats Stats(byte r, byte g, byte b)
    {
        var f = Flat(r, g, b);
        return ShotMatch.Measure(f.Rgb, f.W, f.H);
    }

    [Fact]
    public void ADarkPhotoIsBrightenedTowardsABrightOneAndTheOtherWayRound()
    {
        var dark = Stats(40, 40, 40);
        var bright = Stats(200, 200, 200);
        Assert.True(dark.MeanL < bright.MeanL);
        var up = ShotMatch.Adjustment(dark, bright);
        var down = ShotMatch.Adjustment(bright, dark);
        Assert.True(up.Exposure > 0.3);
        Assert.True(down.Exposure < -0.3);
        // nothing to do between equal photos
        var same = ShotMatch.Adjustment(dark, dark);
        Assert.Equal(new Look(), same);
        // strength scales the move
        var mid = Stats(110, 110, 110);
        var lighter = Stats(150, 150, 150);
        Assert.True(ShotMatch.Adjustment(mid, lighter, 0.5).Exposure < ShotMatch.Adjustment(mid, lighter).Exposure);
    }

    [Fact]
    public void ACoolPhotoGetsWarmerNextToAWarmOne()
    {
        var cool = Stats(110, 130, 190);
        var warm = Stats(200, 150, 90);
        var adjust = ShotMatch.Adjustment(cool, warm);
        Assert.True(adjust.Warmth > 0.1);
        Assert.True(ShotMatch.Adjustment(warm, cool).Warmth < -0.1);
    }

    [Fact]
    public void AdjustmentsAreDampedAndClamped()
    {
        var black = Stats(1, 1, 1);
        var white = Stats(254, 254, 254);
        var extreme = ShotMatch.Adjustment(black, white);
        Assert.InRange(extreme.Exposure ?? 0, -0.9, 0.9);
        Assert.InRange(extreme.Contrast ?? 0, -0.3, 0.3);
    }

    [Fact]
    public void TargetsAreTheGroupAverageOrTheNeighbours()
    {
        var stats = new[] { Stats(30, 30, 30), Stats(200, 200, 200), Stats(210, 210, 210), Stats(220, 220, 220), Stats(230, 230, 230), Stats(240, 240, 240), Stats(250, 250, 250) };
        var group = ShotMatch.Targets(stats, ShotMatch.Group);
        Assert.All(group, g => Assert.Equal(group[0].MeanL, g.MeanL, 6));
        var near = ShotMatch.Targets(stats, ShotMatch.Neighbours);
        Assert.Equal(stats.Length, near.Count);
        // the first photo only sees the first three: darker than the average of all of them is not the point, it differs from the far end
        Assert.True(near[0].MeanL < near[^1].MeanL);
        Assert.True(near[1].MeanL > stats[1].MeanL - 40);
    }

    [Fact]
    public void ApplyingAMatchKeepsTheRestOfTheLook()
    {
        var existing = new Look { Preset = "cine", Vignette = 0.3, Exposure = 0.9, Frame = new LookFrame { Style = "thin" } };
        var applied = ShotMatch.Apply(existing, new Look { Exposure = -0.2, Warmth = 0.1 });
        Assert.Equal("cine", applied.Preset);
        Assert.Equal(0.3, applied.Vignette);
        Assert.Equal("thin", applied.Frame!.Style);
        Assert.Equal(-0.2, applied.Exposure);
        Assert.Equal(0.1, applied.Warmth);
        Assert.Null(applied.Contrast);
    }

    // ---- 8K and HDR10 ----

    [Fact]
    public void EightKNeedsHevcAndHdrNeedsHevcAndAnMp4OrMkvOrMov()
    {
        Assert.False(RenderLimits.Check(7680, 4320, "h264", null, false, "mp4", 64, 8).Ok);
        Assert.True(RenderLimits.Check(7680, 4320, "hevc", "nvenc", false, "mp4", 64, 8).Ok);
        Assert.False(RenderLimits.Check(1920, 1080, "h264", null, true, "mp4", 64, 8).Ok);
        Assert.False(RenderLimits.Check(1920, 1080, "hevc", null, true, "webm", 64, 8).Ok);
        Assert.True(RenderLimits.Check(1920, 1080, "hevc", null, true, "mkv", 64, 8).Ok);
        Assert.True(RenderLimits.Check(3840, 2160, "h264", null, false, "mp4", 64, 8).Ok);
    }

    [Fact]
    public void EightKChecksMemoryAndTheEncoderBeforeStarting()
    {
        var lowRam = RenderLimits.Check(7680, 4320, "hevc", null, false, "mp4", 2, null);
        Assert.False(lowRam.Ok);
        Assert.Contains("memoria", string.Join(' ', lowRam.Problems), StringComparison.Ordinal);

        var lowGpu = RenderLimits.Check(7680, 4320, "hevc", "nvenc", false, "mp4", 64, 1);
        Assert.False(lowGpu.Ok);
        Assert.Contains("gráfica", string.Join(' ', lowGpu.Problems), StringComparison.Ordinal);

        // a card whose encoder stops at 4K: warned, and the CPU is used
        var noEncoder = RenderLimits.Check(7680, 4320, "hevc", "nvenc", false, "mp4", 64, 8, (_, _, _, _) => false);
        Assert.True(noEncoder.Ok);
        Assert.Null(noEncoder.Hardware);
        Assert.Contains(noEncoder.Warnings, w => w.Contains("procesador", StringComparison.Ordinal));

        // ordinary sizes never ask for the memory check
        Assert.True(RenderLimits.Check(1920, 1080, "h264", null, false, "mp4", 0.1, 0.1).Ok);

        var (ram, gpu) = RenderLimits.Needs(7680, 4320, false);
        Assert.InRange(ram, 4, 12);
        Assert.InRange(gpu, 3, 8);
        Assert.True(RenderLimits.Needs(3840, 2160, false).Ram < ram);
    }

    [Fact]
    public void TheHdrWarningIsHonestAboutSdrSources()
    {
        var check = RenderLimits.Check(3840, 2160, "hevc", null, true, "mp4", 64, 8);
        Assert.Contains(check.Warnings, w => w.Contains("SDR", StringComparison.Ordinal));
    }

    [Fact]
    public void BigExportsKeepFullSizePhotos()
    {
        Assert.Equal(3840, RenderPipeline.ExportPhotoSide(new OutputSettings { Width = 3840, Height = 2160 }, "/x.jpg"));
        Assert.Equal(7680, RenderPipeline.ExportPhotoSide(new OutputSettings { Width = 7680, Height = 4320 }, "/x.jpg"));
        Assert.Equal(3072, RenderPipeline.ExportPhotoSide(new OutputSettings { Width = 1920, Height = 1080 }, "/x.jpg"));
    }

    // ---- left out: stitched ----

    [Fact]
    public void PhotosJoinedIntoAPanoramaComeBackFromTheLeftOutList()
    {
        var d = ExcludedReasons.Describe(ExcludedReasons.Stitched);
        Assert.Equal("stitched", d.Code);
        Assert.Contains("panorámica", d.Text, StringComparison.Ordinal);
    }

    // ---- RAW ----

    [Fact]
    public void RawExtensionsAreRecognisedAndCountAsPhotos()
    {
        foreach (var name in new[] { "a.CR2", "b.nef", "c.ARW", "d.dng", "e.orf", "f.RW2", "g.raf", "h.cr3" })
        {
            Assert.True(RawDeveloper.IsRaw(name), name);
            Assert.True(MediaProbe.IsPhoto(name), name);
        }

        Assert.False(RawDeveloper.IsRaw("a.jpg"));
        Assert.Equal("a.jpg", RawDeveloper.Resolve("a.jpg"));
    }

    [Fact]
    public async Task ARawFileIsDevelopedOnceAndKeepsItsCaptureDate()
    {
        var sample = Path.Combine(Samples, "raw", "Sony_ILCE-7M3.ARW");
        if (RawDeveloper.Tool() is null || !File.Exists(sample))
        {
            return;
        }

        var cache = Path.Combine(Path.GetTempPath(), "muninn-raw-" + Guid.NewGuid().ToString("N"));
        var previous = RawDeveloper.CacheDirectory;
        RawDeveloper.CacheDirectory = Path.Combine(cache, "raw");
        try
        {
            var jpeg = RawDeveloper.Develop(sample);
            Assert.EndsWith(".jpg", jpeg, StringComparison.Ordinal);
            var (w, h) = RawDeveloper.Size(sample);
            Assert.True(w >= 4000 && h >= 2500, $"{w}x{h}");
            var stamp = File.GetLastWriteTimeUtc(jpeg);
            Assert.Equal(jpeg, RawDeveloper.Develop(sample));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(jpeg));

            // the project keeps the RAW path; the probe reads the EXIF of the RAW and the size of the developed copy
            var probed = await MediaProbe.ProbeAsync(sample, cache);
            Assert.Equal(ClipKind.Photo, probed.Kind);
            Assert.Equal((w, h), (probed.Width, probed.Height));
            Assert.NotNull(probed.CapturedAt);

            var proxy = await PhotoNormalizer.NormalizeAsync(sample, 640, cache, jpeg: true);
            Assert.Equal(640, Math.Max(proxy.Width, proxy.Height));
        }
        finally
        {
            RawDeveloper.CacheDirectory = previous;
            TestFiles.DeleteDirectory(cache);
        }
    }

    // ---- panoramas ----

    [Fact]
    public async Task OverlappingShotsAreFoundAndJoinedAndABurstOrAStrangerIsNot()
    {
        var dir = Path.Combine(Samples, "pano");
        string P(string n) => Path.Combine(dir, n);
        var names = new[] { "other_before.jpg", "lake_1.jpg", "lake_2.jpg", "lake_3.jpg", "lake_4.jpg", "burst_1.jpg", "burst_2.jpg", "other_after.jpg" };
        if (!PanoramaStitcher.Available || !names.All(n => File.Exists(P(n))))
        {
            return;
        }

        var groups = await PanoramaStitcher.DetectAsync(names.Select(P).ToList());
        var group = Assert.Single(groups);
        Assert.Equal(new[] { 1, 2, 3, 4 }, group.Indices);

        var output = Path.Combine(Path.GetTempPath(), "muninn-pano-" + Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            var result = await PanoramaStitcher.StitchAsync(group.Indices.Select(i => P(names[i])).ToList(), output);
            Assert.True(result.Ok, result.Error);
            Assert.True(result.Width > 2800, $"{result.Width}x{result.Height}");
            Assert.True((double)result.Width / result.Height > 1.6);
            Assert.True(File.Exists(output));

            var failure = await PanoramaStitcher.StitchAsync(new[] { P("other_before.jpg"), P("other_after.jpg") }, output + ".x.jpg");
            Assert.False(failure.Ok);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
