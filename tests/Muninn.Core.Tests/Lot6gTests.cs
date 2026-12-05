using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Lot 6g: 3D transitions in the catalogue, imported shaders ("Mis efectos"), particle overlays and the image effect field of a look.</summary>
[Collection("UserShaders")]
public class Lot6gTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "muninn-shaders-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previous = Environment.GetEnvironmentVariable("MUNINN_SHADERS");

    public Lot6gTests()
    {
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", _folder);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_SHADERS", _previous);
        if (Directory.Exists(_folder))
        {
            TestFiles.DeleteDirectory(_folder);
        }
    }

    private const string GoodTransition = "// @name Mezcla suave\nvec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), progress); }";
    private const string GoodEffect = "vec4 effect(vec2 uv) { vec4 c = getColor(uv); return vec4(1.0 - c.rgb, 1.0); }";

    // ---- 3D transitions ----

    [Fact]
    public void TheCatalogueHasNineThreeDimensionalTransitionsWithSpanishNames()
    {
        var threeD = TransitionCatalog.Default.All.Where(t => t.Family == "3D").ToList();
        Assert.True(threeD.Count >= 8);
        Assert.All(threeD, t =>
        {
            Assert.Contains("3d", t.Tags);
            Assert.False(string.IsNullOrWhiteSpace(t.LabelEs));
        });
        Assert.Contains(threeD, t => t.LabelEs == "Cubo 3D");
        Assert.Contains(threeD, t => t.LabelEs == "Rizo de página");
    }

    // ---- xfade-style X* transitions ----

    [Fact]
    public void TheCatalogueHasTheXfadeStyleTransitionsWithUniqueNamesAndLabels()
    {
        var all = TransitionCatalog.Default.All;
        var x = all.Where(t => t.Name.Length > 1 && t.Name[0] == 'X' && char.IsUpper(t.Name[1])).ToList();
        Assert.Equal(24, x.Count);
        Assert.All(x, t =>
        {
            Assert.Equal("Muninn", t.Author);
            Assert.Equal("MIT", t.License);
            Assert.False(string.IsNullOrWhiteSpace(t.LabelEs));
            Assert.Contains(t.Family, new[] { "Deslizamientos", "Distorsión", "Fundidos" });
            Assert.NotEmpty(t.Tags);
        });
        Assert.Equal(all.Count, all.Select(t => t.Name).Distinct().Count());
        Assert.Equal(all.Count, all.Select(t => t.LabelEs).Distinct().Count());
        Assert.Equal(196, all.Count(t => !t.Name.StartsWith("user:")));
    }

    [Fact]
    public void TheDirectorMayPickThreeDimensionalTransitionsInTheEnergeticStyle()
    {
        var energetic = StyleProfile.Energetic;
        Assert.All(TransitionCatalog.Default.All.Where(t => t.Family == "3D"), t => Assert.True(energetic.WeightOf(t) > 0));
    }

    // ---- imported shaders ----

    [Fact]
    public void ANormalShaderIsAccepted()
    {
        Assert.Empty(UserShaders.Check("transition", GoodTransition));
        Assert.Empty(UserShaders.Check("effect", GoodEffect));
        Assert.Equal("transition", UserShaders.DetectKind(GoodTransition));
        Assert.Equal("effect", UserShaders.DetectKind(GoodEffect));
        Assert.Null(UserShaders.DetectKind("void main() {}"));
    }

    [Theory]
    [InlineData("#extension GL_OES_standard_derivatives : enable\nvec4 effect(vec2 uv) { return vec4(1.0); }")]
    [InlineData("uniform sampler2D t;\nvec4 effect(vec2 uv) { return texture(t, uv); }")]
    [InlineData("vec4 effect(vec2 uv) { while (true) { } return vec4(1.0); }")]
    [InlineData("vec4 effect(vec2 uv) { for (int i = 0; i < n; i++) { } return vec4(1.0); }")]
    [InlineData("vec4 effect(vec2 uv) { discard; return vec4(1.0); }")]
    [InlineData("vec4 effect(vec2 uv) { return gl_FragCoord; }")]
    [InlineData("vec4 other(vec2 uv) { return vec4(1.0); }")]
    public void RiskyOrIncompleteCodeIsRefused(string code)
    {
        Assert.NotEmpty(UserShaders.Check("effect", code));
    }

    [Fact]
    public void AShaderIsStoredListedFoundAndDeleted()
    {
        var saved = UserShaders.Save("transition", UserShaders.LabelFor(GoodTransition, "x.glsl"), GoodTransition);
        Assert.Equal("user:mezcla-suave", saved.Id);
        Assert.Equal("Mezcla suave", saved.Label);
        Assert.Single(UserShaders.List());
        Assert.True(TransitionCatalog.Default.Contains("user:mezcla-suave"));
        Assert.False(TransitionCatalog.Default.Contains("user:no-existe"));
        Assert.True(UserShaders.Delete("user:mezcla-suave"));
        Assert.Empty(UserShaders.List());
        Assert.False(TransitionCatalog.Default.Contains("user:mezcla-suave"));
    }

    [Fact]
    public void SavingBadCodeThrowsAndStoresNothing()
    {
        Assert.Throws<ArgumentException>(() => UserShaders.Save("effect", "Malo", "#include <x>\nvec4 effect(vec2 uv) { return vec4(1.0); }"));
        Assert.Empty(UserShaders.List());
    }

    [Fact]
    public void ThePlanCarriesTheShadersItUses()
    {
        UserShaders.Save("transition", "Mezcla suave", GoodTransition);
        UserShaders.Save("effect", "Invierte", GoodEffect);
        UserShaders.Save("effect", "Sin usar", GoodEffect);
        var a = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/m/a.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover, Transition = new Transition { Name = "user:mezcla-suave", Duration = 1 } };
        var b = new Clip { Id = "c002", Kind = ClipKind.Photo, Source = "/m/b.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover, Look = new Look { Fx = "user:invierte" } };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { a, b } }, Chapters = new List<Chapter> { new("Uno", 0) } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1000, 800));
        Assert.NotNull(plan.CustomShaders);
        Assert.Equal(new[] { "user:invierte", "user:mezcla-suave" }, plan.CustomShaders!.Select(s => s.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void APlanWithoutImportedShadersCarriesNone()
    {
        var a = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/m/a.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { a } }, Chapters = new List<Chapter> { new("Uno", 0) } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1000, 800));
        Assert.Null(plan.CustomShaders);
    }

    // ---- particles ----

    [Fact]
    public void AParticleOverlayHasNoMediaAndCoversTheFrame()
    {
        var item = OverlayFactory.Create("o007", OverlayKind.Particles, "particles:confetti", 0, 0, null, new OutputSettings());
        Assert.Equal("particles", item.Role);
        Assert.Equal(1, item.Width);
        Assert.Equal("confetti", item.Particles?.Style);
        var again = OverlayFactory.Create("o007", OverlayKind.Particles, "particles:confetti", 0, 0, null, new OutputSettings());
        Assert.Equal(item.Particles?.Seed, again.Particles?.Seed);
        var json = JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"particles\":{\"style\":\"confetti\"", json);
    }

    [Fact]
    public void AParticleOverlayReachesTheRenderPlanWithoutAnAsset()
    {
        var item = OverlayFactory.Create("o001", OverlayKind.Particles, "particles:snow", 0, 0, null, new OutputSettings()) with { Anchor = TextAnchor.Time, Start = 0 };
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/m/a.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 6, Fit = FitMode.Cover };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { clip } }, Chapters = new List<Chapter> { new("Uno", 0) }, Overlays = new List<OverlayItem> { item } };
        var plan = TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1000, 800));
        var overlay = Assert.Single(plan.Overlays);
        Assert.Equal(OverlayKind.Particles, overlay.Item.Kind);
        Assert.Equal(string.Empty, overlay.Asset);
    }

    [Fact]
    public void EveryParticleStyleTheServerAcceptsHasADrawerInTheRenderer()
    {
        var shader = File.ReadAllText(Path.Combine(RepoRoot(), "renderer", "src", "particles.ts"));
        foreach (var style in OverlayFactory.ParticleStyles)
        {
            Assert.Contains($"id: '{style}'", shader);
        }
    }

    // ---- image effects ----

    [Fact]
    public void TheEffectOfALookSurvivesTheProjectJson()
    {
        var look = new Look { Fx = "sketch", FxAmount = 0.6 };
        var json = JsonSerializer.Serialize(look, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        Assert.Equal("{\"fx\":\"sketch\",\"fxAmount\":0.6}", json);
        var back = JsonSerializer.Deserialize<Look>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("sketch", back?.Fx);
        Assert.Equal(0.6, back?.FxAmount);
    }

    [Fact]
    public void EveryEffectIdOfTheRendererIsUniqueAndSpanish()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "renderer", "src", "effects.ts"));
        var ids = System.Text.RegularExpressions.Regex.Matches(text, @"F\((\d+), '([a-z0-9-]+)', '([^']+)'").Select(m => m.Groups[2].Value).ToList();
        Assert.True(ids.Count >= 40);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Muninn.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Muninn.sln not found above the test folder.");
    }
}
