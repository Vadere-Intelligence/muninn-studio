using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Xunit.Abstractions;

namespace Muninn.Core.Tests;

public class PaceSpreadTests
{
    private readonly ITestOutputHelper _output;

    public PaceSpreadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static Project Film(int seed, string style, double bpm)
    {
        var songs = new List<SongInput> { new("/music/a.mp3", 150, BeatAnalysis.Grid("a.mp3", 150, bpm, 0.1)) };
        var options = TestData.Options(seed, style) with { Intro = false };
        return Director.Generate(TestData.Media(24, 0), songs, options);
    }

    private static double[] Durations(Project project)
    {
        return ClipTimes.Visible(project.Films[0]).Select(d => Math.Round(d, 2)).ToArray();
    }

    [Theory]
    [InlineData("soft", 100)]
    [InlineData("travel", 96)]
    [InlineData("travel", 120)]
    public void AutomaticPaceVariesAndDoesNotCollapseToOneValue(string style, double bpm)
    {
        var durations = Durations(Film(3, style, bpm));
        foreach (var g in durations.GroupBy(d => d).OrderBy(g => g.Key))
        {
            _output.WriteLine($"{style} {bpm}: {g.Key:0.00} s x {g.Count()}");
        }

        Assert.True(durations.Distinct().Count() >= 5, "at least five distinct shot lengths");
        Assert.True(durations.GroupBy(d => d).Max(g => g.Count()) <= durations.Length / 2.0, "no single length on more than half of the shots");
    }

    [Fact]
    public void CutsStayOnBeats()
    {
        var project = Film(5, "soft", 100);
        var beats = BeatAnalysis.Grid("a.mp3", 150, 100, 0.1).Beats;
        double t = 0;
        foreach (var visible in ClipTimes.Visible(project.Films[0]))
        {
            t += visible;
            if (t > 148)
            {
                break;
            }

            Assert.Contains(beats, b => Math.Abs(b - t) < 0.02);
        }
    }

    [Fact]
    public void PaceIsDeterministicPerSeed()
    {
        Assert.Equal(Durations(Film(7, "soft", 100)), Durations(Film(7, "soft", 100)));
    }

    [Fact]
    public void PanoramasAreNotTheShortestShots()
    {
        var media = TestData.Media(24, 0);
        var pano = media[7] with { Width = 6000, Height = 1500 };
        media[7] = pano;
        var songs = new List<SongInput> { new("/music/a.mp3", 150, BeatAnalysis.Grid("a.mp3", 150, 100, 0.1)) };
        var project = Director.Generate(media, songs, TestData.Options(3, "soft") with { Intro = false });
        var film = project.Films[0];
        var visible = ClipTimes.Visible(film);
        var index = film.Tracks.Visual.FindIndex(c => c.Source == pano.Path);
        Assert.True(index >= 0);
        Assert.True(visible[index] >= visible.OrderBy(d => d).ElementAt(visible.Length / 2), $"panorama shown for {visible[index]:0.0} s");
    }
}
