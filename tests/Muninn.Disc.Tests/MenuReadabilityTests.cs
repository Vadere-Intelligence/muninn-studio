using Muninn.Disc;

namespace Muninn.Disc.Tests;

/// <summary>UX-54: every text of every template stays readable from the sofa, and a long title shrinks instead of being cut.</summary>
public class MenuReadabilityTests
{
    public static IEnumerable<object[]> Themes => MenuThemes.All.Select(t => new object[] { t.Id });

    [Theory]
    [MemberData(nameof(Themes))]
    public void NoTextIsSmallerThanTheMinimum(string id)
    {
        var theme = MenuThemes.Find(id);
        foreach (var films in new[] { 1, 2, 3 })
        {
            var menus = Lot5Fixtures.Menus(Lot5Fixtures.Spec(films), theme);
            foreach (var page in menus.All())
            {
                foreach (var text in page.Draws.OfType<MenuText>().Where(t => t.Text.Length > 0))
                {
                    Assert.True(text.Size >= MenuLayout.MinTextSize, $"{id}/{page.Id}: «{text.Text}» is {text.Size} px");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void TheMainMenuKeepsAnAudioButtonWithTwoTracks(string id)
    {
        var menus = Lot5Fixtures.Menus(Lot5Fixtures.Spec(1), MenuThemes.Find(id));
        Assert.Contains(menus.Main.Buttons, b => b.Id == "btn_audio");
    }

    [Fact]
    public void ALongTitleShrinksAndOnlyThenIsCut()
    {
        var theme = MenuThemes.Find("cine");
        var disc = new DiscSpec("De Maracaibo a Barcelona · 2011–2026", new[] { Lot5Fixtures.Film("film1", "Una", 3) });
        var title = Lot5Fixtures.Menus(disc, theme).Main.Draws.OfType<MenuText>().First();
        Assert.DoesNotContain("…", title.Text);
        Assert.True(title.Size < 78, "a title that does not fit at full size is drawn smaller");
        Assert.True(title.Size >= 48);
    }
}
