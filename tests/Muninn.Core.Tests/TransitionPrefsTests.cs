using Muninn.Core.Directing;

namespace Muninn.Core.Tests;

public class TransitionPrefsTests
{
    private static readonly TransitionCatalog Catalog = TransitionCatalog.Default;

    private static Dictionary<string, int> Count(TransitionPrefs prefs, int picks = 3000)
    {
        var rng = new Prng(42);
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < picks; i++)
        {
            var name = Director.PickTransition(Catalog, StyleProfile.Travel, rng, null, prefs);
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }

        return counts;
    }

    private static string FamilyOf(string name)
    {
        return Catalog.All.First(t => t.Name == name).Family ?? "Efectos";
    }

    private static string AnyName(string family)
    {
        return Catalog.All.First(t => t.Family == family && StyleProfile.Travel.WeightOf(t) > 0).Name;
    }

    [Fact]
    public void BannedNameIsNeverPicked()
    {
        var banned = Count(TransitionPrefs.None).OrderByDescending(x => x.Value).First().Key;
        Assert.DoesNotContain(banned, Count(new TransitionPrefs([], [banned])).Keys);
    }

    [Fact]
    public void FavouriteIsPickedMoreOften()
    {
        var name = AnyName("Zoom");
        var before = Count(TransitionPrefs.None).GetValueOrDefault(name);
        var after = Count(new TransitionPrefs([name], [])).GetValueOrDefault(name);
        Assert.True(after > before * 2, $"{after} vs {before}");
    }

    [Fact]
    public void BannedFamilyIsNeverPickedAndFavouriteFamilyGrows()
    {
        Assert.All(Count(new TransitionPrefs([], ["Cortinillas"])).Keys, n => Assert.NotEqual("Cortinillas", FamilyOf(n)));
        var zoomBefore = Count(TransitionPrefs.None).Where(x => FamilyOf(x.Key) == "Zoom").Sum(x => x.Value);
        var zoomAfter = Count(new TransitionPrefs(["Zoom"], [])).Where(x => FamilyOf(x.Key) == "Zoom").Sum(x => x.Value);
        Assert.True(zoomAfter > zoomBefore * 2, $"{zoomAfter} vs {zoomBefore}");
    }

    [Fact]
    public void BanWinsOverFavourite()
    {
        var name = AnyName("Zoom");
        Assert.DoesNotContain(name, Count(new TransitionPrefs([name], [name])).Keys);
    }

    [Fact]
    public void EverythingBannedFallsBackToAFade()
    {
        var families = Catalog.All.Select(t => t.Family ?? "Efectos").Distinct().ToArray();
        var rng = new Prng(1);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(TransitionPrefs.Fallback, Director.PickTransition(Catalog, StyleProfile.Travel, rng, null, new TransitionPrefs([], families)));
        }
    }
}
