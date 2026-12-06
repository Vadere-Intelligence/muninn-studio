using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>The plan tells the renderer the language of the texts it draws itself (country names on the animated map), so the exported film follows the engine's language.</summary>
public class RenderPlanLocaleTests
{
    private static RenderPlan Plan()
    {
        var a = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/m/a.jpg", SourceWidth = 1000, SourceHeight = 800, Duration = 4, Fit = FitMode.Cover };
        var film = new Film { Id = "f", Name = "f", Tracks = new FilmTracks { Visual = new List<Clip> { a } }, Chapters = new List<Chapter> { new("Uno", 0) } };
        return TimelineResolver.Resolve(film, new OutputSettings(), c => new ResolvedAsset(c.Source, 1000, 800));
    }

    [Fact]
    public void ThePlanCarriesTheEngineLanguage()
    {
        var plan = Plan();
        Assert.Equal(Loc.Current, plan.Locale);
        Assert.Contains($"\"locale\": \"{Loc.Current}\"", ProjectJson.Serialize(plan).Replace("\":\"", "\": \""));
    }

    [Fact]
    public void AnEnglishPlanSaysSoInItsJson()
    {
        var json = ProjectJson.Serialize(Plan() with { Locale = Loc.English });
        Assert.Contains("\"locale\": \"en\"", json.Replace("\":\"", "\": \""));
    }
}
