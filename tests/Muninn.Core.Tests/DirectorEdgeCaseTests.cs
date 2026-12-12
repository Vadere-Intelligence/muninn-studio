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

    private static HashSet<string> Shown(Film film)
    {
        return film.Tracks.Visual.SelectMany(c => c.Pair is { } pair ? new[] { c.Source, pair.Source } : new[] { c.Source }).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void WithoutAnalysisTheDensityFloorStillHolds()
    {
        // 1200 photos on ten minutes of music used to be 1200 scenes of half a second each.
        var film = Director.Generate(Photos(1200), new[] { Song(600) }, Options()).Films[0];

        var visible = ClipTimes.Visible(film);
        Assert.True(visible.Average() >= 1.9, $"average {visible.Average():0.00} s");
        Assert.True(film.Tracks.Visual.Count <= 600 / 2.0, $"{film.Tracks.Visual.Count} scenes");
    }

    [Fact]
    public void WithoutAnalysisThePhotosLeftOutAreSpreadEvenlyAndListed()
    {
        var media = Photos(1200);
        var film = Director.Generate(media, new[] { Song(600) }, Options()).Films[0];

        var shown = Shown(film);
        Assert.Equal(media.Count, shown.Count + film.Excluded.Count);
        Assert.All(film.Excluded, e => Assert.Equal("low-score", ExcludedReasons.Describe(e.Reasons[0]).Code));
        Assert.All(film.Excluded, e => Assert.Equal(Localization.Loc.T("core.reason.noRoom"), ExcludedReasons.Describe(e.Reasons[0]).Text));

        // evenly: every tenth of the trip keeps about the same number of photos
        var perTenth = media.Select((m, i) => (Tenth: i * 10 / media.Count, Shown: shown.Contains(m.Path))).Where(x => x.Shown).GroupBy(x => x.Tenth).Select(g => g.Count()).ToList();
        Assert.Equal(10, perTenth.Count);
        Assert.True(perTenth.Max() - perTenth.Min() <= 2, string.Join(",", perTenth));
    }

    [Fact]
    public void APhotoThatGetsNoBeatIsListedAsLeftOut()
    {
        // Half a second per photo is allowed on a slow song (one beat a second): the density cull keeps twice as many photos as there are beats and the beat grid drops the rest. Those must be listed too.
        var media = Photos(2000);
        var film = Director.Generate(media, new[] { Song(240, bpm: 60) }, Options() with { MinPhotoSeconds = 0.5 }).Films[0];

        Assert.Contains(film.Excluded, e => e.Reasons[0].Contains("beats of the song", StringComparison.Ordinal));
        Assert.Equal(media.Count, Shown(film).Count + film.Excluded.Count);
        Assert.Equal(film.Excluded.Count, film.Excluded.Select(e => e.Source).Distinct().Count());
    }

    [Fact]
    public void ADamagedBeatAnalysisFallsBackToAPlainGrid()
    {
        // Bpm 0 and no beats gave one photo for the whole song and dropped the other 19 without a word.
        var broken = new BeatAnalysis { File = "broken.mp3", Duration = 90, Bpm = 0 };
        var song = new SongInput("/music/broken.mp3", 90, broken);

        var film = Director.Generate(Photos(20), new[] { song }, Options()).Films[0];

        Assert.Equal(20, film.Tracks.Visual.Count);
        Assert.Empty(film.Excluded);
        var retimed = Retimer.Retime(new Project { Name = "t", Output = TestData.Options(1).Output, Films = new List<Film> { film } }, _ => song);
        Assert.Equal(20, retimed.Films[0].Tracks.Visual.Count);
        Assert.True(ClipTimes.Visible(retimed.Films[0]).Min() > 1, $"shortest {ClipTimes.Visible(retimed.Films[0]).Min():0.00} s");
    }

    [Theory]
    [InlineData(-5.0)]
    [InlineData(0.0)]
    [InlineData(double.NaN)]
    public void AWantedLengthThatIsNotALengthIsIgnored(double target)
    {
        // A target of -5 s gave a film whose only clip lasted -5 s; 0 gave a clip of 0 s.
        var plain = Director.Generate(Photos(20), new[] { Song(90) }, Options()).Films[0];
        var film = Director.Generate(Photos(20), new[] { Song(90) }, Options() with { TargetDuration = target }).Films[0];

        Assert.Equal(ClipTimes.Visible(plain).Sum(), ClipTimes.Visible(film).Sum(), 2);
        Assert.All(film.Tracks.Visual, c => Assert.True(c.Duration > 0.5, $"{c.Id} {c.Duration}"));
    }

    [Theory]
    [InlineData(-5.0)]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void ARetimeToATinyOrNegativeLengthNeverMakesFlashFrames(double target)
    {
        // A target of 0, -5 or 1 s gave an 8 s film of 18 scenes, the shortest 0.05 s.
        var song = Song(90);
        var project = Director.Generate(Photos(18), new[] { song }, Options());

        var retimed = Retimer.Retime(project, _ => song, null, target);

        var visible = ClipTimes.Visible(retimed.Films[0]);
        Assert.Equal(18, visible.Length);
        Assert.True(visible.Min() >= TimingCutter.MinSlot, $"shortest {visible.Min():0.000} s");
    }

    [Fact]
    public void AHandSetLengthIsAFiniteLengthAProjectMayHold()
    {
        var project = Director.Generate(Photos(6), new[] { Song(60) }, Options());
        var ids = project.Films[0].Tracks.Visual.Select(c => c.Id).ToList();

        var edited = ProjectEditor.Normalize(project, new Dictionary<string, double?> { [ids[1]] = 1e12, [ids[2]] = double.NaN }, null, null);

        var clips = edited.Films[0].Tracks.Visual;
        Assert.True(clips[1].Duration <= ProjectSanitizer.MaxStillSeconds + 2, $"{clips[1].Duration}");
        Assert.True(double.IsFinite(clips[2].Duration));
        Assert.Equal(project.Films[0].Tracks.Visual[2].Duration, clips[2].Duration);
        Assert.False(clips[2].DurationLocked);
    }

    [Fact]
    public void AStructureThatStartsPastTheMusicIsIgnored()
    {
        // A damaged structure cache (its first section starts after the part that is heard) threw from the structure timing.
        var structure = new SongStructure { Duration = 200, Sections = new List<SongSection> { new(120, 200, 0.9, SectionLabels.Chorus, 0) } };
        var song = Song(90) with { Structure = structure };

        var film = Director.Generate(Photos(20), new[] { song }, Options() with { FollowSongStructure = true }).Films[0];

        Assert.Equal(20, film.Tracks.Visual.Count);
        Assert.Equal(90, Slots(film)[^1].End, 1);
    }
}
