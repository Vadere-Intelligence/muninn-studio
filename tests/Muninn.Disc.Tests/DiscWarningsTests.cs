using Muninn.Core.Localization;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Disc.Tests;

/// <summary>What a disc cannot carry is said, not dropped in silence.</summary>
public sealed class DiscWarningsTests
{
    private static DiscBuilder.FilmSource Source(SubtitleTrack? subtitles)
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/m/a.jpg", Duration = 4 };
        var film = new Film { Id = "f1", Name = "Verano", Tracks = new FilmTracks { Visual = new List<Clip> { clip } }, Subtitles = subtitles };
        return new DiscBuilder.FilmSource(new Project { Output = new OutputSettings() }, film);
    }

    private static SubtitleTrack Subs(bool burn)
    {
        return new SubtitleTrack { Burn = burn, Cues = new List<SubtitleCue> { new() { Start = 0, End = 2, Text = "Hola" } } };
    }

    [Fact]
    public void SelectableSubtitlesAreNamedAsMissingFromTheDisc()
    {
        var warnings = DiscBuilder.FilmWarnings(new[] { Source(Subs(burn: false)) });
        Assert.Equal(new[] { Loc.T("disc.subtitles.notOnDisc", ("film", "Verano")) }, warnings);
    }

    [Fact]
    public void BurntInOrSwitchedOffSubtitlesNeedNoWarning()
    {
        Assert.Empty(DiscBuilder.FilmWarnings(new[] { Source(Subs(burn: true)) }));
        Assert.Empty(DiscBuilder.FilmWarnings(new[] { Source(Subs(burn: false) with { Enabled = false }) }));
        Assert.Empty(DiscBuilder.FilmWarnings(new[] { Source(null) }));
    }

    [Fact]
    public void TheWarningSaysTheSubtitlesCanBeBurntIn()
    {
        foreach (var lang in new[] { Loc.Spanish, Loc.English })
        {
            var text = Loc.For(lang, "disc.subtitles.notOnDisc", ("film", "Verano"));
            Assert.Contains(lang == Loc.Spanish ? "Poner los subtítulos en la imagen" : "Put the subtitles in the picture", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BurningPaintsSelectableSubtitlesOnThePictureAndNeedsAnotherEncode()
    {
        var soft = Source(Subs(burn: false));
        var plainFilm = soft.Film with { Id = "f2", Name = "Otoño", Subtitles = null };
        var project = soft.Project with { Films = new List<Film> { soft.Film, plainFilm } };
        soft = new DiscBuilder.FilmSource(project, project.Films[0]);
        var none = new DiscBuilder.FilmSource(project, project.Films[1]);
        Assert.True(DiscBuilder.HasSoftSubtitles(soft.Film));

        var burnt = DiscBuilder.WithBurntSubtitles(new[] { soft, none });
        Assert.True(burnt[0].Film.Subtitles!.Burn);
        Assert.Equal(soft.Film.Subtitles!.Cues, burnt[0].Film.Subtitles!.Cues);
        Assert.Equal(none.Film, burnt[1].Film);
        // the render takes the film from its project by id: the project carries the burnt film, once for both films
        Assert.Same(burnt[0].Project, burnt[1].Project);
        Assert.Contains(burnt[0].Film, burnt[0].Project.Films);
        Assert.True(burnt[0].Project.Films.Single(f => f.Id == "f1").Subtitles!.Burn);
        // the subtitles reach the picture through the text layer of the render plan
        var plan = Muninn.Core.Timeline.TimelineResolver.Resolve(burnt[0].Film, burnt[0].Project.Output, c => new Muninn.Core.Timeline.ResolvedAsset("/cache/" + c.Id, 1920, 1080));
        Assert.Contains(plan.Texts, t => t.Item.Text == "Hola");
        Assert.Empty(DiscBuilder.FilmWarnings(burnt));
        // an encode made without the subtitles on the picture is never reused for one with them
        Assert.NotEqual(DiscBuilder.StreamKey(soft.Project, soft.Film), DiscBuilder.StreamKey(burnt[0].Project, burnt[0].Film));
    }
}
