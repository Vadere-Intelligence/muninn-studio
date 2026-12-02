using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class MenuPreviewStillTests
{
    private static Film FilmOf(params Clip[] clips)
    {
        return new Film { Id = "f", Name = "Viaje", Tracks = new FilmTracks { Visual = clips.ToList() } };
    }

    [Fact]
    public void AFilmThatStartsWithAMapDrawsTheMenuFromTheNearestPhoto()
    {
        var map = new Clip { Id = "m", Kind = ClipKind.Map, Source = string.Empty, Duration = 5, Map = new MapSpec() };
        var photo = new Clip { Id = "p", Kind = ClipKind.Photo, Source = "/media/a.jpg", SourceWidth = 1600, SourceHeight = 900, Duration = 4 };
        var film = FilmOf(map, photo);
        var plan = PreviewBuilder.SourcePlan(film, new OutputSettings());
        var byId = film.Tracks.Visual.ToDictionary(c => c.Id);

        foreach (var t in new[] { 0.5, 3.0, 8.0 })
        {
            Assert.Equal("/media/a.jpg", MenuPreview.PickStillSource(plan, byId, t).Path);
        }
    }

    [Fact]
    public void AFilmWithOnlyAMapHasNothingToDrawFrom()
    {
        var film = FilmOf(new Clip { Id = "m", Kind = ClipKind.Map, Source = string.Empty, Duration = 5, Map = new MapSpec() });
        var plan = PreviewBuilder.SourcePlan(film, new OutputSettings());
        Assert.Throws<FileNotFoundException>(() => MenuPreview.PickStillSource(plan, film.Tracks.Visual.ToDictionary(c => c.Id), 1));
    }
}
