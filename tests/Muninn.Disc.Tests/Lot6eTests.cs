using Muninn.Core.Directing;
using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class Lot6eDiscTests
{
    [Fact]
    public void EveryFilmThemeStartsWithAMenuTemplateThatExists()
    {
        foreach (var theme in FilmThemes.All)
        {
            Assert.Contains(MenuThemes.All, t => t.Id == theme.MenuTemplate);
        }
    }
}
