using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>«Seguir la estructura de la canción»: section detection on synthetic audio and the director's timing when the setting is on or off.</summary>
public class SongStructureTests
{
    private const int Rate = 22050;
    private const double Bpm = 120;
    private const double Bar = 240.0 / Bpm;

    private sealed record Block(int Bars, double Level, int Chord, bool Bright);

    /// <summary>
    /// Synthetic song at 120 BPM: every block is a number of bars of a chord (a few sine partials) with a click on every beat. A loud, bright block is a chorus
    /// when the same block comes back; the generator is deterministic.
    /// </summary>
    private static float[] Synthesize(IReadOnlyList<Block> blocks)
    {
        var chords = new[]
        {
            new[] { 220.0, 261.63, 329.63 },
            new[] { 196.0, 246.94, 293.66 },
            new[] { 174.61, 220.0, 261.63 },
            new[] { 261.63, 329.63, 392.0 },
        };
        var total = (int)(blocks.Sum(b => b.Bars) * Bar * Rate);
        var samples = new float[total];
        var at = 0;
        var seed = 12345u;
        foreach (var block in blocks)
        {
            var length = (int)(block.Bars * Bar * Rate);
            var freqs = chords[block.Chord];
            for (var i = 0; i < length && at + i < total; i++)
            {
                var t = i / (double)Rate;
                double v = 0;
                for (var k = 0; k < freqs.Length; k++)
                {
                    v += Math.Sin(2 * Math.PI * freqs[k] * t);
                    if (block.Bright)
                    {
                        v += 0.6 * Math.Sin(2 * Math.PI * freqs[k] * 3 * t) + 0.4 * Math.Sin(2 * Math.PI * freqs[k] * 5 * t);
                    }
                }

                var beatPhase = (t % (Bar / 4)) / (Bar / 4);
                seed = (seed * 1664525u) + 1013904223u;
                var noise = ((seed >> 8) / (double)(1 << 24) * 2) - 1;
                v = (v / 3 * 0.6) + (block.Bright ? noise * Math.Exp(-beatPhase * 10) * 0.8 : noise * Math.Exp(-beatPhase * 10) * 0.1);
                samples[at + i] = (float)(v * block.Level);
            }

            at += length;
        }

        return samples;
    }

    private static BeatAnalysis Beats(double seconds)
    {
        return BeatAnalysis.Grid("synthetic.wav", seconds, Bpm, 0);
    }

    // intro (quiet), verse, chorus (loud), verse (the same), chorus (the same), outro (quiet): eight bars each, 16 s
    private static readonly Block[] Song =
    {
        new(8, 0.04, 0, false),
        new(8, 0.15, 1, false),
        new(8, 0.6, 2, true),
        new(8, 0.15, 1, false),
        new(8, 0.6, 2, true),
        new(8, 0.04, 0, false),
    };

    [Fact]
    public void FindsTheSectionsOfAQuietLoudAlternatingSong()
    {
        var audio = Synthesize(Song);
        var structure = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate));

        Assert.Equal(6, structure.Sections.Count);
        var starts = structure.Sections.Select(s => s.Start).ToArray();
        for (var i = 0; i < 6; i++)
        {
            Assert.InRange(starts[i], (i * 16.0) - 0.2, (i * 16.0) + 0.2);
        }

        Assert.Equal(structure.Duration, structure.Sections[^1].End, 2);
        for (var i = 1; i < structure.Sections.Count; i++)
        {
            Assert.Equal(structure.Sections[i - 1].End, structure.Sections[i].Start, 3);
        }
    }

    [Fact]
    public void TheRepeatedLoudSectionIsTheChorusAndShareAGroup()
    {
        var audio = Synthesize(Song);
        var s = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate)).Sections;

        Assert.Equal(SectionLabels.Chorus, s[2].Label);
        Assert.Equal(SectionLabels.Chorus, s[4].Label);
        Assert.Equal(s[2].Group, s[4].Group);
        Assert.Equal(s[1].Group, s[3].Group);
        Assert.NotEqual(s[1].Group, s[2].Group);
        Assert.Equal(SectionLabels.Intro, s[0].Label);
        Assert.Equal(SectionLabels.Outro, s[5].Label);
        Assert.NotEqual(SectionLabels.Chorus, s[1].Label);
        Assert.NotEqual(SectionLabels.Chorus, s[3].Label);
    }

    [Fact]
    public void EnergyFollowsLoudness()
    {
        var audio = Synthesize(Song);
        var s = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate)).Sections;

        Assert.True(s[0].Energy < 0.25, $"intro {s[0].Energy}");
        Assert.True(s[5].Energy < 0.25, $"outro {s[5].Energy}");
        Assert.True(s[1].Energy > s[0].Energy && s[1].Energy < s[2].Energy, $"verse {s[1].Energy}");
        Assert.True(s[2].Energy >= 0.8 && s[4].Energy >= 0.8);
    }

    [Fact]
    public void AnEvenSongIsOneSectionWithMiddleEnergy()
    {
        var audio = Synthesize(new[] { new Block(24, 0.2, 0, false) });
        var structure = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate));

        var only = Assert.Single(structure.Sections);
        Assert.Equal(0, only.Start);
        Assert.InRange(only.Energy, 0.4, 0.6);
    }

    [Fact]
    public void AChangeOfSoundAtTheSameLoudnessIsASectionBoundary()
    {
        // found on real, heavily mastered tracks: the loudness is flat, only the harmony and the timbre change
        var audio = Synthesize(new[] { new Block(40, 0.3, 0, false), new Block(40, 0.3, 3, true) });
        var sections = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate)).Sections;

        Assert.Contains(sections, s => Math.Abs(s.Start - 80) < 0.3);
    }

    [Fact]
    public void AnIntroIsNeverMostOfTheSong()
    {
        // a long quiet stretch before a short loud one is not an "intro" (found on real tracks that stay calm for two thirds)
        var audio = Synthesize(new[] { new Block(36, 0.05, 0, false), new Block(10, 0.6, 2, true) });
        var sections = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate)).Sections;

        Assert.All(sections.Where(s => s.End - s.Start > 0.45 * sections[^1].End), s => Assert.NotEqual(SectionLabels.Intro, s.Label));
    }

    [Fact]
    public void AShortClipIsOneSection()
    {
        var audio = Synthesize(new[] { new Block(3, 0.2, 0, false) });
        var structure = SongStructureAnalyzer.Analyze(audio, Rate, Beats(audio.Length / (double)Rate));

        Assert.Single(structure.Sections);
    }

    [Fact]
    public void SectionsAreCutOnDownbeatsAndNoShorterThanFourBars()
    {
        var blocks = new[] { new Block(6, 0.05, 0, false), new Block(10, 0.5, 2, true), new Block(7, 0.1, 1, false), new Block(9, 0.55, 2, true) };
        var audio = Synthesize(blocks);
        var beats = Beats(audio.Length / (double)Rate);
        var sections = SongStructureAnalyzer.Analyze(audio, Rate, beats).Sections;

        Assert.True(sections.Count >= 3);
        foreach (var s in sections.Skip(1))
        {
            Assert.Contains(beats.Downbeats, d => Math.Abs(d - s.Start) < 0.01);
        }

        Assert.All(sections, s => Assert.True(s.End - s.Start >= (4 * Bar) - 0.01));
    }

    [Fact]
    public void AVeryLongSongIsAnalysedInGroupsOfWholeBars()
    {
        // Four hours at 120 BPM is 7200 bars: two 7200 x 7200 matrices and a sorted list of every pair, about 1 GB.
        var hours = BeatAnalysis.Grid("mix.mp3", 4 * 3600, 120, 0);
        var edges = SongStructureAnalyzer.BarEdges(hours, 4 * 3600);
        Assert.True(edges.Count - 1 <= SongStructureAnalyzer.MaxAnalysedBars, $"{edges.Count - 1} bars");
        var downbeats = hours.EffectiveDownbeats().ToHashSet();
        Assert.All(edges.Skip(1).SkipLast(1), e => Assert.Contains(e, downbeats));
        Assert.Equal(4 * 3600, edges[^1]);

        // a normal song keeps every bar
        var song = BeatAnalysis.Grid("song.mp3", 180, 120, 0);
        Assert.Equal(90, SongStructureAnalyzer.BarEdges(song, 180).Count - 1);
    }

    [Fact]
    public void ARepeatedBlockWithoutBeatsStillWorksOnAGrid()
    {
        // the director's fixed grid (no analysis) has downbeats every 2.4 s: the song still gets sections, just not on the real bars
        var audio = Synthesize(Song);
        var grid = BeatAnalysis.Fallback("x.wav", audio.Length / (double)Rate);
        var structure = SongStructureAnalyzer.Analyze(audio, Rate, grid);

        Assert.True(structure.Sections.Count >= 4);
    }

    [Fact]
    public void StructureSerialisesAndAnOldFilmReadsAsOff()
    {
        var film = TestData.Project(1).Films[0];
        Assert.False(film.FollowSongStructure);
        Assert.DoesNotContain("followSongStructure", ProjectJson.Serialize(TestData.Project(1)));

        var on = TestData.Project(1) with { Films = new List<Film> { film with { FollowSongStructure = true } } };
        var json = ProjectJson.Serialize(on);
        Assert.Contains("\"followSongStructure\": true", json);
        Assert.True(ProjectJson.Deserialize<Project>(json).Films[0].FollowSongStructure);
        Assert.False(ProjectJson.Deserialize<Project>(ProjectJson.Serialize(TestData.Project(1))).Films[0].FollowSongStructure);
    }

    // ---- the director ----

    private static SongStructure Sections()
    {
        return new SongStructure
        {
            Duration = 96,
            Sections = new List<SongSection>
            {
                new(0, 16, 0.1, SectionLabels.Intro, 0),
                new(16, 32, 0.4, SectionLabels.Verse, 1),
                new(32, 48, 0.9, SectionLabels.Chorus, 2),
                new(48, 64, 0.4, SectionLabels.Verse, 1),
                new(64, 80, 0.9, SectionLabels.Chorus, 2),
                new(80, 96, 0.1, SectionLabels.Outro, 0),
            },
        };
    }

    private static List<SongInput> OneSong(bool withStructure)
    {
        return new List<SongInput> { new("/music/long.mp3", 96, BeatAnalysis.Grid("long.mp3", 96, 120, 0), null, null, withStructure ? Sections() : null) };
    }

    private static DirectorOptions Options(long seed, bool follow)
    {
        return TestData.Options(seed, "soft") with { Intro = false, FollowSongStructure = follow };
    }

    private static List<MediaItem> Photos(int count)
    {
        var start = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        return Enumerable.Range(0, count).Select(i => new MediaItem($"/media/p{i:D3}.jpg", ClipKind.Photo, 1920, 1080, 0, false, start.AddMinutes(i * 40), start.AddMinutes(i * 40), false)).ToList();
    }

    /// <summary>The moment each scene ends (the cut into the next one is the middle of their transition).</summary>
    private static double[] Cuts(Film film)
    {
        var clips = film.Tracks.Visual;
        var cuts = new double[clips.Count];
        var start = 0.0;
        for (var i = 0; i < clips.Count; i++)
        {
            var transition = clips[i].Transition?.Duration ?? 0;
            cuts[i] = start + clips[i].Duration - (transition / 2);
            start += clips[i].Duration - transition;
        }

        return cuts;
    }

    private static string Hash(Project project)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ProjectJson.Serialize(project))))[..16];
    }

    [Fact]
    public void WithTheSettingOffTheFilmIsExactlyWhatItWasBefore()
    {
        // Hashes of the projects the director made before this setting existed (same seeds, styles and media as TestData).
        // They were taken on Linux: on Windows the serialised project differs (paths), so there the portable tests below carry the check.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Assert.Equal("002775F4CEF658C9", Hash(TestData.Project(42, "travel")));
        Assert.Equal("0216574E6C4E8F70", Hash(TestData.Project(7, "soft")));
        Assert.Equal("25DA69CF85CA2D93", Hash(TestData.Project(3, "energetic")));
        var fixedTiming = TestData.Options(5, "soft") with { Timing = new Timing { PhotoSeconds = TimeSetting.Parse("4") } };
        Assert.Equal("761280461FA7C75A", Hash(Director.Generate(TestData.Media(), TestData.Songs(), fixedTiming)));
    }

    [Fact]
    public void WithTheSettingOffASongStructureChangesNothing()
    {
        var plain = Director.Generate(Photos(40), OneSong(false), Options(4, false));
        var withStructure = Director.Generate(Photos(40), OneSong(true), Options(4, false));

        Assert.Equal(ProjectJson.Serialize(plain), ProjectJson.Serialize(withStructure));
        Assert.False(withStructure.Films[0].FollowSongStructure);
    }

    [Fact]
    public void WithTheSettingOnButNoStructureTheCutsAreTheSame()
    {
        var plain = Director.Generate(Photos(40), OneSong(false), Options(4, false));
        var on = Director.Generate(Photos(40), OneSong(false), Options(4, true));

        Assert.True(on.Films[0].FollowSongStructure);
        Assert.Equal(ProjectJson.Serialize(plain.Films[0].Tracks), ProjectJson.Serialize(on.Films[0].Tracks));
    }

    [Fact]
    public void ShotsAreShorterInTheChorusAndLongerInTheCalmParts()
    {
        var film = Director.Generate(Photos(40), OneSong(true), Options(4, true)).Films[0];
        var cuts = Cuts(film);
        var lengths = cuts.Select((c, i) => c - (i == 0 ? 0 : cuts[i - 1])).ToArray();

        double Mean(double from, double to)
        {
            var inside = Enumerable.Range(0, cuts.Length).Where(i => cuts[i] > from + 0.01 && cuts[i] <= to + 0.01).Select(i => lengths[i]).ToList();
            return inside.Average();
        }

        var chorus = (Mean(32, 48) + Mean(64, 80)) / 2;
        var verse = (Mean(16, 32) + Mean(48, 64)) / 2;
        var calm = (Mean(0, 16) + Mean(80, 96)) / 2;
        Assert.True(chorus < verse, $"chorus {chorus:0.00} verse {verse:0.00}");
        Assert.True(verse < calm, $"verse {verse:0.00} calm {calm:0.00}");
        Assert.True(chorus < 0.7 * calm, $"chorus {chorus:0.00} calm {calm:0.00}");
        Assert.Equal(96, cuts[^1], 1);
    }

    [Fact]
    public void CutsLandOnTheSectionBoundaries()
    {
        var film = Director.Generate(Photos(40), OneSong(true), Options(4, true)).Films[0];
        var cuts = Cuts(film);

        foreach (var boundary in new[] { 16.0, 32.0, 48.0, 64.0, 80.0 })
        {
            Assert.Contains(cuts, c => Math.Abs(c - boundary) < 0.06);
        }
    }

    [Fact]
    public void TheFilmStartsAndEndsOnLongShots()
    {
        var film = Director.Generate(Photos(40), OneSong(true), Options(4, true)).Films[0];
        var cuts = Cuts(film);
        var lengths = cuts.Select((c, i) => c - (i == 0 ? 0 : cuts[i - 1])).ToArray();
        var average = 96.0 / lengths.Length;

        Assert.True(lengths[0] > average, $"first {lengths[0]:0.00} average {average:0.00}");
        Assert.True(lengths[^1] > average, $"last {lengths[^1]:0.00} average {average:0.00}");
    }

    [Fact]
    public void TheStrongestPhotosGoToTheChorus()
    {
        var media = Photos(40);
        var photos = media.Select((m, i) => new PhotoInsight(m.Path, i % 4 == 0 ? 0.95 : 0.45, true, Array.Empty<string>(), Array.Empty<string>(), 0, null, false, null, null)).ToList();
        var insights = new DirectorInsights(photos, Array.Empty<VideoInsight>());
        var quality = photos.ToDictionary(p => p.Path, p => p.Quality);

        double ChorusQuality(Project project)
        {
            var film = project.Films[0];
            var cuts = Cuts(film);
            var inChorus = Enumerable.Range(0, cuts.Length).Where(i => (cuts[i] > 32.5 && cuts[i] < 48.5) || (cuts[i] > 64.5 && cuts[i] < 80.5)).Select(i => quality[film.Tracks.Visual[i].Source]);
            return inChorus.Average();
        }

        var off = Director.Generate(media, OneSong(true), Options(4, false) with { Insights = insights });
        var on = Director.Generate(media, OneSong(true), Options(4, true) with { Insights = insights });

        Assert.True(ChorusQuality(on) > ChorusQuality(off), $"on {ChorusQuality(on):0.000} off {ChorusQuality(off):0.000}");
        // every photo is still there exactly once
        Assert.Equal(off.Films[0].Tracks.Visual.Select(c => c.Source).OrderBy(x => x), on.Films[0].Tracks.Visual.Select(c => c.Source).OrderBy(x => x));
    }

    [Fact]
    public void ARetimeKeepsTheStructureAndIsStable()
    {
        var project = Director.Generate(Photos(40), OneSong(true), Options(4, true));
        var song = OneSong(true)[0];

        var again = Retimer.Retime(project, _ => song);
        var thrice = Retimer.Retime(again, _ => song);

        var cuts = Cuts(again.Films[0]);
        foreach (var boundary in new[] { 32.0, 48.0, 64.0 })
        {
            Assert.Contains(cuts, c => Math.Abs(c - boundary) < 0.06);
        }

        Assert.Equal(Cuts(again.Films[0]).Select(c => Math.Round(c, 2)), Cuts(thrice.Films[0]).Select(c => Math.Round(c, 2)));
    }

    [Fact]
    public void TurningTheSettingOffGivesTheFilmItsPlainPaceBack()
    {
        var on = Director.Generate(Photos(40), OneSong(true), Options(4, true));
        var song = OneSong(true)[0];

        var off = Retimer.Retime(SongStructureSwitch.Set(on, false), _ => song);

        Assert.False(off.Films[0].FollowSongStructure);
        var cuts = Cuts(off.Films[0]);
        var lengths = cuts.Select((c, i) => c - (i == 0 ? 0 : cuts[i - 1])).ToArray();
        Assert.True(lengths.Max() / lengths.Min() < 2.0, $"longest {lengths.Max():0.00}, shortest {lengths.Min():0.00}");
    }

    /// <summary>A three-minute song of 16-second sections, chorus and verse in turn.</summary>
    private static SongInput AlternatingSong()
    {
        var sections = new List<SongSection>();
        for (var start = 0; start < 180; start += 16)
        {
            var chorus = start / 16 % 2 == 0;
            sections.Add(new SongSection(start, Math.Min(180, start + 16), chorus ? 0.9 : 0.3, chorus ? SectionLabels.Chorus : SectionLabels.Verse, chorus ? 0 : 1));
        }

        return new SongInput("/music/alternating.mp3", 180, BeatAnalysis.Grid("alternating.mp3", 180, 120, 0), null, null, new SongStructure { Duration = 180, Sections = sections });
    }

    [Theory]
    [InlineData("soft", 1)]
    [InlineData("soft", 2)]
    [InlineData("travel", 4)]
    [InlineData("energetic", 1)]
    public void ReFittingAShapedFilmDoesNotMoveItsCuts(string style, long seed)
    {
        // The shaping started from the lengths the film had, so every re-fit flipped the cuts between two layouts.
        var song = AlternatingSong();
        var generated = Director.Generate(Photos(40), new List<SongInput> { song }, TestData.Options(seed, style) with { Intro = false, FollowSongStructure = true });

        var once = Retimer.Retime(generated, _ => song);
        var twice = Retimer.Retime(once, _ => song);
        var thrice = Retimer.Retime(twice, _ => song);

        static IEnumerable<double> Rounded(Project p) => Cuts(p.Films[0]).Select(c => Math.Round(c, 1));
        Assert.Equal(Rounded(generated), Rounded(once));
        Assert.Equal(Rounded(once), Rounded(twice));
        Assert.Equal(Rounded(twice), Rounded(thrice));
    }

    [Fact]
    public void TheStrongestPhotosNeverLeaveTheirChapter()
    {
        // 60 photos in ten analysis chapters of six: a promotion used to move the first photo of a chapter (and of the film) and to swap photos across chapters,
        // so a chapter marker was followed by photos of the chapter before.
        var media = Photos(60);
        var chapters = Enumerable.Range(0, 10).Select(c => new ChapterInsight($"Ch{c}", media.Skip(c * 6).Take(6).Select(m => m.Path).ToList())).ToList();
        var chapterOf = chapters.SelectMany((c, i) => c.Paths.Select(p => (p, i))).ToDictionary(x => x.p, x => x.i);
        for (var seed = 1; seed <= 20; seed++)
        {
            var random = new Random(seed);
            var photos = media.Select(m => new PhotoInsight(m.Path, 0.3 + (0.7 * random.NextDouble()), true, Array.Empty<string>(), Array.Empty<string>(), 0, null, false, null, null)).ToList();
            var insights = new DirectorInsights(photos, Array.Empty<VideoInsight>(), chapters);
            var film = Director.Generate(media, OneSong(true), Options(seed, true) with { Insights = insights, MinChapterSeconds = 4 }).Films[0];
            var clips = film.Tracks.Visual;

            // the earliest photo of every chapter that made it into the film (the density cull leaves some out)
            var shown = clips.Select(c => c.Source).ToHashSet();
            var firstOf = chapters.Select(c => c.Paths.FirstOrDefault(shown.Contains)).OfType<string>().ToHashSet();
            Assert.Equal(media.First(m => shown.Contains(m.Path)).Path, clips[0].Source);
            var order = clips.Select(c => chapterOf[c.Source]).ToList();
            Assert.True(order.Zip(order.Skip(1)).All(p => p.First <= p.Second), $"seed {seed}: {string.Join(",", order)}");
            for (var i = 1; i < clips.Count; i++)
            {
                if (order[i] != order[i - 1])
                {
                    Assert.Contains(clips[i].Source, firstOf);
                }
            }

            var starts = TimelineResolver.ClipStarts(film);
            foreach (var chapter in film.Chapters.Where(c => c.Time > 0))
            {
                var index = Enumerable.Range(0, clips.Count).Last(i => starts[i] <= chapter.Time + 0.01);
                Assert.Contains(clips[index].Source, firstOf);
            }
        }
    }

    [Fact]
    public void AFittedOrFixedFilmSaysWhyTheSettingDoesNothingAndKeepsItsLengths()
    {
        var song = OneSong(true)[0];
        var plain = Director.Generate(Photos(40), OneSong(true), Options(4, false));
        Assert.Null(SongStructureSwitch.WhyNot(plain));

        var fitted = Retimer.Retime(plain, _ => song, fitNow: true);
        Assert.Equal(SongStructureSwitch.Fitted, SongStructureSwitch.WhyNot(fitted));
        var keepFitted = fitted with { Films = fitted.Films.Select(f => f with { Timing = f.Timing with { FitStamp = null, FitToMusic = true } }).ToList() };
        Assert.Equal(SongStructureSwitch.Fitted, SongStructureSwitch.WhyNot(keepFitted));
        var fixedTime = plain with { Films = plain.Films.Select(f => f with { Timing = new Timing { PhotoSeconds = TimeSetting.Parse("4") } }).ToList() };
        Assert.Equal(SongStructureSwitch.FixedTime, SongStructureSwitch.WhyNot(fixedTime));

        // switching it on and off again on a fitted film used to flatten every photo to the average length
        var onAndOff = SongStructureSwitch.Set(SongStructureSwitch.Set(fitted, true), false);
        Assert.Equal(fitted.Films[0].Tracks.Visual.Select(c => c.Duration), onAndOff.Films[0].Tracks.Visual.Select(c => c.Duration));
    }

    [Fact]
    public void FixedPhotoTimeIsNotTouched()
    {
        var timing = new Timing { PhotoSeconds = TimeSetting.Parse("4") };
        var off = Director.Generate(Photos(20), OneSong(true), Options(4, false) with { Timing = timing });
        var on = Director.Generate(Photos(20), OneSong(true), Options(4, true) with { Timing = timing });

        Assert.Equal(ProjectJson.Serialize(off.Films[0].Tracks), ProjectJson.Serialize(on.Films[0].Tracks));
    }
}
