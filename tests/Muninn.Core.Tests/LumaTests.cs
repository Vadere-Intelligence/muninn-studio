using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>Alone: they change the folder of the imported effects for the whole process and delete it, while any other test may be listing the transitions.</summary>
[CollectionDefinition("UserShaders", DisableParallelization = true)]
public sealed class UserShadersCollection;

/// <summary>Luma transitions: the "Cortinillas" mask pack, its weight in the automatic pick, masks imported from pictures and the plan carrying the mask paths.</summary>
[Collection("UserShaders")]
public class LumaTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "luma-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previousShaders = Environment.GetEnvironmentVariable("MUNINN_SHADERS");
    private readonly string? _previousLumas = Environment.GetEnvironmentVariable("MUNINN_LUMAS");

    public LumaTests()
    {
        Directory.CreateDirectory(_folder);
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", Path.Combine(_folder, "shaders"));
        Environment.SetEnvironmentVariable("MUNINN_LUMAS", Path.Combine(_folder, "lumas"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", _previousShaders);
        Environment.SetEnvironmentVariable("MUNINN_LUMAS", _previousLumas);
        TestFiles.DeleteDirectory(_folder);
    }

    private static List<TransitionInfo> Family => TransitionCatalog.Default.All.Where(t => t.Family == TransitionCatalog.MaskFamily).ToList();

    private string WritePicture(string name, int width, int height, Func<int, int, byte> gray)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var g = gray(x, y);
                bitmap.SetPixel(x, y, new SKColor(g, g, g));
            }
        }

        var path = Path.Combine(_folder, name);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void TheCataloguePackHasTheCortinillasWithMasksAndGlsl()
    {
        var family = Family;
        Assert.True(family.Count >= 30, $"only {family.Count} cortinillas");
        Assert.Contains(family, t => t.Name == "LumaSpiral" && t.LabelEs == "Espiral");
        Assert.Contains(family, t => t.Name == "LumaClock" && t.LabelEs == "Reloj");
        Assert.Equal(family.Count, family.Select(t => t.LabelEs).Distinct().Count());
        Assert.Equal("lumas/displacement-map.png", TransitionCatalog.Default.Find("displacement")!.Texture);
        Assert.NotNull(TransitionCatalog.Default.Find("luma")!.Texture);
        foreach (var t in family)
        {
            Assert.StartsWith("lumas/", t.Texture);
            if (t.Name != "luma")
            {
                Assert.Contains("softness", t.Params.Keys);
            }
        }
    }

    [Fact]
    public void EveryMaskIsAnEmbeddedGrayPngWithinTheSizeCaps()
    {
        long total = 0;
        foreach (var t in TransitionCatalog.Default.All.Where(x => x.Texture is not null))
        {
            var path = LumaMasks.Extract(t.Texture!);
            Assert.NotNull(path);
            var bytes = File.ReadAllBytes(path!);
            total += bytes.Length;
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, bytes[..4]);
            var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            Assert.InRange(width, 2, 960);
            Assert.InRange(height, 2, 540);
            Assert.Equal(8, bytes[24]);
            Assert.Equal(0, bytes[25]); // gray
        }

        Assert.InRange(total, 1, 8 * 1024 * 1024);
    }

    [Fact]
    public void TheMaskCreditsListEveryFile()
    {
        var credits = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Muninn.Core", "Data", "lumas", "CREDITS.md"));
        foreach (var t in TransitionCatalog.Default.All.Where(x => x.Texture is not null && x.Name is not ("luma" or "displacement")))
        {
            Assert.Contains(Path.GetFileName(t.Texture!), credits);
        }

        Assert.Contains("CC0", credits);
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("travel")]
    [InlineData("energetic")]
    public void CortinillasStayRareInEveryStyleAndTheme(string style)
    {
        var profiles = new List<StyleProfile> { StyleProfile.Get(style) };
        profiles.AddRange(FilmThemes.All.Select(theme => FilmThemes.Tune(StyleProfile.Get(style), theme.Id)));
        foreach (var profile in profiles)
        {
            var all = TransitionCatalog.Default.All.Select(t => (Info: t, Weight: profile.WeightOf(t))).Where(x => x.Weight > 0).ToList();
            var family = all.Where(x => x.Info.Family == TransitionCatalog.MaskFamily).ToList();
            var others = all.Where(x => x.Info.Family != TransitionCatalog.MaskFamily).ToList();
            Assert.NotEmpty(family);
            var familyShare = family.Sum(x => x.Weight);
            var averageOther = others.Average(x => x.Weight);
            // the whole pack weighs about one ordinary transition, never 30+ of them
            Assert.InRange(familyShare / averageOther, 0.1, 2.5);

            var rng = new Prng(20261203);
            var total = all.Sum(x => x.Weight);
            var hits = 0;
            const int Picks = 20000;
            for (var i = 0; i < Picks; i++)
            {
                var roll = rng.NextDouble() * total;
                foreach (var (info, weight) in all)
                {
                    roll -= weight;
                    if (roll <= 0)
                    {
                        hits += info.Family == TransitionCatalog.MaskFamily ? 1 : 0;
                        break;
                    }
                }
            }

            Assert.True(hits < Picks * 0.03, $"{hits} of {Picks} picks were cortinillas");
        }
    }

    [Fact]
    public void ABannedStyleOrNamedWeightStillLeavesThemPickable()
    {
        var soft = StyleProfile.Soft;
        Assert.All(Family, t => Assert.True(soft.WeightOf(t) > 0));
    }

    [Fact]
    public void APictureBecomesAGrayLumaTransitionUnderMisEfectos()
    {
        var picture = WritePicture("espiral-mia.png", 2000, 1000, (x, y) => (byte)(40 + ((x + y) % 150)));
        var shader = UserShaders.SaveMask(picture, "Espiral mía");
        Assert.Equal("user:espiral-mia", shader.Id);
        Assert.Equal("transition", shader.Kind);
        Assert.True(File.Exists(shader.Mask));
        Assert.Contains("uniform sampler2D luma;", shader.Glsl);
        using var stored = SKBitmap.Decode(shader.Mask!);
        Assert.Equal(SKColorType.Gray8, stored.ColorType);
        Assert.InRange(stored.Width, 2, 960);
        Assert.InRange(stored.Height, 2, 540);
        Assert.Equal(960, stored.Width); // 2000x1000 shrunk to fit, aspect kept
        Assert.Equal(480, stored.Height);
        Assert.Contains(UserShaders.List(), s => s.Id == shader.Id && s.Mask == shader.Mask);
        Assert.True(UserShaders.Delete(shader.Id));
        Assert.False(File.Exists(shader.Mask));
    }

    [Fact]
    public void ImportingRejectsUnusablePictures()
    {
        var flat = WritePicture("plana.png", 200, 100, (_, _) => 128);
        Assert.Throws<ArgumentException>(() => UserShaders.SaveMask(flat, "Plana"));
        var notAPicture = Path.Combine(_folder, "texto.png");
        File.WriteAllText(notAPicture, "this is not a picture");
        Assert.Throws<ArgumentException>(() => UserShaders.SaveMask(notAPicture, "Texto"));
        Assert.Empty(UserShaders.List());
        Assert.True(UserShaders.IsImage("/x/foto.JPG"));
        Assert.False(UserShaders.IsImage("/x/shader.glsl"));
    }

    private static Film FilmWith(string transition)
    {
        var a = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/m/a.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover, Transition = new Transition { Name = transition, Duration = 1 } };
        var b = new Clip { Id = "c002", Kind = ClipKind.Photo, Source = "/m/b.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover };
        return new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { a, b } }, Chapters = new List<Chapter> { new("Uno", 0) } };
    }

    private static RenderPlan Plan(Film film)
    {
        return TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1000, 800));
    }

    [Fact]
    public void ThePlanCarriesTheMaskOfACatalogueTransition()
    {
        var plan = Plan(FilmWith("LumaSpiral"));
        Assert.NotNull(plan.TransitionMasks);
        var file = plan.TransitionMasks!["LumaSpiral"];
        Assert.True(Path.IsPathRooted(file));
        Assert.True(File.Exists(file));
        Assert.EndsWith("spiral.png", file);
    }

    [Fact]
    public void ThePlanCarriesTheMaskOfAnImportedPicture()
    {
        var picture = WritePicture("mia.png", 300, 200, (x, _) => (byte)(x % 256));
        var shader = UserShaders.SaveMask(picture, "Mía");
        var plan = Plan(FilmWith(shader.Id));
        Assert.Equal(shader.Mask, plan.TransitionMasks![shader.Id]);
        Assert.Equal(shader.Mask, plan.CustomShaders!.Single().Mask);
    }

    [Fact]
    public void AMissingMaskFileIsLeftOutSoTheRendererFadesInstead()
    {
        var picture = WritePicture("pronto-borrada.png", 300, 200, (x, _) => (byte)(x % 256));
        var shader = UserShaders.SaveMask(picture, "Pronto borrada");
        File.Delete(shader.Mask!);
        Assert.Null(Plan(FilmWith(shader.Id)).TransitionMasks);
    }

    [Fact]
    public void PlansWithoutMaskTransitionsCarryNone()
    {
        Assert.Null(Plan(FilmWith("fade")).TransitionMasks);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Muninn.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Muninn.sln");
    }
}
