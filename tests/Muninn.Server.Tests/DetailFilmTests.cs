using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>The photo alone of the big photo editor (<c>preview.detail</c>).</summary>
public class DetailFilmTests
{
    [Fact]
    public void ThePhotoAloneDoesNotFadeWithTheFilm()
    {
        var clip = new Clip { Id = "c001", Kind = ClipKind.Photo, Source = "/p/a.jpg", SourceWidth = 1600, SourceHeight = 1067, Duration = 0.9 };
        var film = new Film { Id = "f1", Name = "Viaje", Tracks = new FilmTracks { Visual = [clip, clip with { Id = "c002" }] }, FadeIn = 0.6, FadeOut = 2 };
        var alone = AppMethods.DetailFilm(film, clip);
        Assert.Equal("c001", Assert.Single(alone.Tracks.Visual).Id);
        Assert.Equal((0, 0), (alone.FadeIn, alone.FadeOut));
    }
}
