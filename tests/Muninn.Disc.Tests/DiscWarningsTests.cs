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
}
