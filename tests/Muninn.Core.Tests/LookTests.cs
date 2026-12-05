using System.Text.Json;
using Muninn.Core.Looks;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class LookTests
{
    private static Film FilmWith(Look? film, params Clip[] clips)
    {
        return new Film { Id = "f1", Name = "t", Look = film, Tracks = new FilmTracks { Visual = clips.ToList() } };
    }

    private static Clip Photo(string id, Look? look = null, int w = 4000, int h = 3000)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = id + ".jpg", SourceWidth = w, SourceHeight = h, Duration = 4, Look = look, Fit = FitMode.Cover };
    }

    [Fact]
    public void LooksSurviveTheProjectJson()
    {
        var look = new Look
        {
            Preset = "sepia",
            Intensity = 0.7,
            Exposure = 0.4,
            Vignette = 0.3,
            Frame = new LookFrame { Style = "polaroid", Color = "#ffffff" },
            Crop = new Rect(0.1, 0.1, 0.8, 0.8),
            Rotate = 90,
            Straighten = -2.5,
            RedEye = new List<RedEyeSpot> { new(0.4, 0.3, 0.02) },
            Upscale = "on",
            Restore = "old",
            RestoreAmount = 0.7,
        };
        var project = new Project { Films = new List<Film> { FilmWith(new Look { Contrast = 0.2 }, Photo("a", look)) } };
        var json = ProjectJson.Serialize(project);
        Assert.Contains("\"preset\": \"sepia\"", json);
        Assert.Contains("\"redEye\"", json);
        var back = ProjectJson.Deserialize<Project>(json);
        Assert.Equal(look with { RedEye = null }, back.Films[0].Tracks.Visual[0].Look! with { RedEye = null });
        Assert.Equal(0.2, back.Films[0].Look!.Contrast);
        Assert.Equal(0.1, back.Films[0].Tracks.Visual[0].Look!.Crop!.X);
        Assert.Equal(0.4, back.Films[0].Tracks.Visual[0].Look!.RedEye![0].X);
        Assert.Equal("old", back.Films[0].Tracks.Visual[0].Look!.Restore);
        Assert.Equal(0.7, back.Films[0].Tracks.Visual[0].Look!.RestoreAmount);
    }

    [Fact]
    public void AProjectWithoutLooksStaysFreeOfThem()
    {
        var json = ProjectJson.Serialize(new Project { Films = new List<Film> { FilmWith(null, Photo("a")) } });
        Assert.DoesNotContain("look", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThePlanCarriesClipAndFilmLooks()
    {
        var film = FilmWith(new Look { Preset = "cine" }, Photo("a", new Look { Grain = 0.2 }), Photo("b"));
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        Assert.Equal("cine", plan.Look!.Preset);
        Assert.Equal(0.2, plan.Clips.First(c => c.Id == "a").Look!.Grain);
        Assert.Null(plan.Clips.First(c => c.Id == "b").Look);
        Assert.Contains("\"look\"", ProjectJson.Serialize(plan));
    }

    [Fact]
    public void UpscalePolicySuggestsOnlySmallPhotos()
    {
        var output = new OutputSettings { Width = 1920, Height = 1080 };
        var big = Photo("big", null, 4000, 3000);
        var small = Photo("small", null, 800, 600);
        Assert.False(UpscalePolicy.ShouldUpscale(big, output, 4000, 3000));
        Assert.True(UpscalePolicy.ShouldUpscale(small, output, 800, 600));
        Assert.Equal(2.4, UpscalePolicy.NeededScale(small, output, 800, 600), 3);
        Assert.False(UpscalePolicy.ShouldUpscale(small with { Look = new Look { Upscale = "off" } }, output, 800, 600));
        Assert.True(UpscalePolicy.ShouldUpscale(big with { Look = new Look { Upscale = "on" } }, output, 4000, 3000));
    }

    [Fact]
    public void ACloseKenBurnsOrACropAsksForMoreResolution()
    {
        var output = new OutputSettings { Width = 1920, Height = 1080 };
        var photo = Photo("p", null, 2400, 1800);
        Assert.Equal(1, UpscalePolicy.NeededScale(photo, output, 2400, 1800));
        var zoomed = photo with { KenBurns = new KenBurns { From = new Rect(0, 0, 1, 1), To = new Rect(0.25, 0.25, 0.5, 0.5) } };
        Assert.True(UpscalePolicy.NeededScale(zoomed, output, 2400, 1800) >= 1.5);
        var cropped = photo with { Look = new Look { Crop = new Rect(0, 0, 0.4, 0.4) } };
        Assert.True(UpscalePolicy.NeededScale(cropped, output, 2400, 1800) > 1.5);
        Assert.InRange(UpscalePolicy.TargetLongSide(8, 800, 600), 3200, UpscalePolicy.MaxLongSide);
    }
}

public class CubeLutTests
{
    private static string Identity(int n, string extra = "")
    {
        var lines = new List<string> { "# made by a test", "TITLE \"Identity\"", $"LUT_3D_SIZE {n}", extra };
        for (var b = 0; b < n; b++)
        {
            for (var g = 0; g < n; g++)
            {
                for (var r = 0; r < n; r++)
                {
                    lines.Add(FormattableString.Invariant($"{r / (double)(n - 1):0.000000} {g / (double)(n - 1):0.000000} {b / (double)(n - 1):0.000000}"));
                }
            }
        }

        return string.Join('\n', lines);
    }

    [Fact]
    public void ParsesAnIdentityCubeInRedFastestOrder()
    {
        var lut = CubeLut.Parse(Identity(3));
        Assert.Equal("Identity", lut.Title);
        Assert.Equal(3, lut.Size);
        Assert.Equal(81, lut.Rgb.Length);
        // second row: red = 0.5, green = 0, blue = 0
        Assert.Equal(0.5f, lut.Rgb[3], 3);
        Assert.Equal(0f, lut.Rgb[4]);
        // last row is white
        Assert.Equal(1f, lut.Rgb[^1]);
    }

    [Fact]
    public void AppliesTheDomainAndCrLfLineEnds()
    {
        var text = Identity(2, "DOMAIN_MIN 0 0 0\nDOMAIN_MAX 2 2 2").Replace("0.000000", "0.0").Replace("1.000000", "2.0").Replace("\n", "\r\n");
        var lut = CubeLut.Parse(text);
        Assert.Equal(1f, lut.Rgb[^1]);
    }

    [Fact]
    public void PlanLutIsLittleEndianSixteenBit()
    {
        var plan = CubeLut.ToPlanLut(CubeLut.Parse(Identity(2)));
        var bytes = Convert.FromBase64String(plan.Data);
        Assert.Equal(2, plan.Size);
        Assert.Equal(2 * 2 * 2 * 3 * 2, bytes.Length);
        Assert.Equal(0xFF, bytes[^1]);
        Assert.Equal(0xFF, bytes[^2]);
        Assert.Equal(0, bytes[0]);
    }

    [Theory]
    [InlineData("LUT_1D_SIZE 4\n0 0 0", "1D")]
    [InlineData("0 0 0\n1 1 1", "LUT_3D_SIZE")]
    [InlineData("LUT_3D_SIZE 2\n0 0 0\n1 1 1", "rows")]
    [InlineData("LUT_3D_SIZE 2\nhola mundo", "Unexpected")]
    [InlineData("LUT_3D_SIZE 1\n0 0 0", "between")]
    public void RejectsBrokenFilesWithAClearMessage(string text, string fragment)
    {
        var ex = Assert.Throws<FormatException>(() => CubeLut.Parse(text));
        Assert.Contains(fragment, ex.Message);
    }

    [Fact]
    public void TheLibraryAttachesTheLutsAFilmUsesAndSkipsMissingOnes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-lut-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "a.cube");
            File.WriteAllText(path, Identity(2));
            var film = new Film
            {
                Id = "f",
                Name = "t",
                Look = new Look { Lut = path },
                Tracks = new FilmTracks { Visual = new List<Clip> { new() { Id = "a", Kind = ClipKind.Photo, Source = "a.jpg", Duration = 3, Look = new Look { Lut = Path.Combine(dir, "gone.cube") } } } },
            };
            var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 10, 10));
            var withLuts = LutLibrary.Attach(plan, film);
            Assert.Single(withLuts.Luts!);
            Assert.Equal(2, withLuts.Luts![path].Size);
            Assert.Contains("\"luts\"", ProjectJson.Serialize(withLuts));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}

public class AutoEnhanceTests
{
    private static byte[] Flat(int r, int g, int b, int count = 400)
    {
        var data = new byte[count * 3];
        for (var i = 0; i < count; i++)
        {
            data[i * 3] = (byte)r;
            data[(i * 3) + 1] = (byte)g;
            data[(i * 3) + 2] = (byte)b;
        }

        return data;
    }

    private static byte[] Ramp(int lo, int hi, int count = 1000)
    {
        var data = new byte[count * 3];
        for (var i = 0; i < count; i++)
        {
            var v = (byte)(lo + ((hi - lo) * i / (count - 1)));
            data[i * 3] = v;
            data[(i * 3) + 1] = v;
            data[(i * 3) + 2] = v;
        }

        return data;
    }

    [Fact]
    public void ADarkPhotoGetsBrighter()
    {
        var look = AutoEnhance.Suggest(Ramp(0, 90), 1000, 1);
        Assert.True(look.Exposure > 0.2);
        Assert.True(look.Shadows > 0);
        Assert.True(look.Contrast > 0);
    }

    [Fact]
    public void ABrightPhotoGetsDarkerAndRecoversHighlights()
    {
        var look = AutoEnhance.Suggest(Ramp(120, 255), 1000, 1);
        Assert.True(look.Exposure < 0);
        Assert.True(look.Highlights < 0);
    }

    [Fact]
    public void AWellExposedPhotoIsBarelyTouched()
    {
        var look = AutoEnhance.Suggest(Ramp(8, 248), 1000, 1);
        Assert.Equal(0, look.Contrast);
        Assert.InRange(look.Exposure ?? 0, -0.15, 0.15);
        Assert.Equal(0, look.Warmth);
    }

    [Fact]
    public void ABluishCastIsWarmedUp()
    {
        var look = AutoEnhance.Suggest(Flat(90, 110, 170), 400, 1);
        Assert.True(look.Warmth > 0.1);
        var warm = AutoEnhance.Suggest(Flat(190, 140, 90), 400, 1);
        Assert.True(warm.Warmth < -0.1);
    }

    [Fact]
    public void ApplyKeepsWhatAutoDoesNotOwn()
    {
        var existing = new Look { Preset = "sepia", Frame = new LookFrame { Style = "white" }, Exposure = 1 };
        var applied = AutoEnhance.Apply(existing, AutoEnhance.Suggest(Ramp(8, 248), 1000, 1));
        Assert.Equal("sepia", applied.Preset);
        Assert.Equal("white", applied.Frame!.Style);
        Assert.NotEqual(1.0, applied.Exposure);
    }

    [Fact]
    public void RejectsAMismatchedBuffer()
    {
        Assert.Throws<ArgumentException>(() => AutoEnhance.Suggest(new byte[10], 4, 4));
    }
}
