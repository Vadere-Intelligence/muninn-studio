using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>Big libraries, long songs and odd inputs: the director never crashes and the film always tiles its music.</summary>
public class DirectorEdgeCaseTests
{
    private static readonly DateTimeOffset Start = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);

    internal static List<MediaItem> Photos(int count, double minutesApart = 1, bool portrait = false)
    {
        return Enumerable.Range(0, count)
            .Select(i =>
            {
                var taken = Start.AddMinutes(i * minutesApart);
                return new MediaItem($"/media/p{i:D5}.jpg", ClipKind.Photo, portrait ? 1080 : 1920, portrait ? 1620 : 1080, 0, false, taken, taken, false);
            })
            .ToList();
    }

    internal static SongInput Song(double seconds, double bpm = 120, string name = "long")
    {
        return new SongInput($"/music/{name}.mp3", seconds, BeatAnalysis.Grid($"{name}.mp3", seconds, bpm, 0));
    }

    private static DirectorOptions Options(long seed = 1)
    {
        return TestData.Options(seed) with { Intro = false };
    }

    /// <summary>Where every scene's own picture starts and ends on the film timeline (the cut is the middle of each transition).</summary>
    internal static List<(double Start, double End)> Slots(Film film)
    {
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        var result = new List<(double, double)>();
        var at = ClipTimes.Lead(film);
        for (var i = 0; i < clips.Count; i++)
        {
            result.Add((at, at + visible[i]));
            at += visible[i];
        }

        return result;
    }

    [Fact]
    public void AHugeLibraryOverOneLongSongTilesTheSong()
    {
        // 5000 photos on a one-hour song asked for over 20 000 cells more than the grid has; the fit gave up after 10 000 and the slots ran past the grid.
        var options = Options() with { MinPhotoSeconds = 0.5 };
        var film = Director.Generate(Photos(5000), new[] { Song(3600) }, options).Films[0];

        var slots = Slots(film);
        Assert.NotEmpty(slots);
        Assert.All(slots, s => Assert.True(s.End - s.Start > 0.1, $"slot {s.Start:0.00}-{s.End:0.00}"));
        Assert.Equal(3600, slots[^1].End, 1);
    }
}
