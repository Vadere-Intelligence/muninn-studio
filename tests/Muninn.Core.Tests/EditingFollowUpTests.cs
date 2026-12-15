using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>Fixes after the review of editing step 2: added media, chapter titles after music edits, pace after edits.</summary>
public class EditingFollowUpTests
{
    private static readonly DateTimeOffset When = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static MediaItem Photo(string path, int w = 3000, int h = 2000)
    {
        return new MediaItem(path, ClipKind.Photo, w, h, 0, false, When, When, false);
    }

    private static Dictionary<string, SongInput> SongMap()
    {
        return TestData.Songs().ToDictionary(s => s.File);
    }

    [Fact]
    public void AddedPhotoAimsAtTheFacesWhenTheyAreKnown()
    {
        var media = Photo("/new/face.jpg");
        var faces = new FocusBox(0.70, 0.30, 0.18, 0.25, FocusBox.SourceFaces);
        var insight = new PhotoInsight(media.Path, 1, true, Array.Empty<string>(), Array.Empty<string>(), 1, faces, false, null, new[] { faces });
        var output = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) };
        var smart = ProjectEditor.CreateClip(media, "c900", "soft", output, 5, insight);
        Assert.NotNull(smart.KenBurns);
        Assert.Contains(smart.Why, w => w.Contains("faces", StringComparison.Ordinal));

        // Both ends of the move keep the face inside the window.
        foreach (var w in new[] { smart.KenBurns!.From, smart.KenBurns.To })
        {
            Assert.True(w.X <= 0.70 + 1e-6 && w.X + w.W >= 0.88 - 1e-6, $"x window {w.X}..{w.X + w.W}");
            Assert.True(w.Y <= 0.30 + 1e-6 && w.Y + w.H >= 0.55 - 1e-6, $"y window {w.Y}..{w.Y + w.H}");
        }
    }

    [Fact]
    public void AddedVideoKeepsItsSoundAndGetsTheOriginalTrack()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        var withoutOriginal = film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Where(t => t.Kind != AudioTrackKind.Original).ToList() } };
        var video = new MediaItem("/new/v.mp4", ClipKind.Video, 1920, 1080, 9, true, When, When, false);
        var clip = ProjectEditor.CreateClip(video, "c901", "soft", project.Output, 1);
        Assert.Equal(1.0, clip.Volume);
        Assert.True(clip.HasAudio);

        var visual = withoutOriginal.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).ToList();
        visual.Insert(1, clip);
        var edited = project with { Films = new List<Film> { withoutOriginal with { Tracks = withoutOriginal.Tracks with { Visual = visual } } } };
        var normalized = ProjectEditor.Normalize(edited, null, null, null).Films[0];
        Assert.Contains(normalized.Tracks.Audio, t => t.Kind == AudioTrackKind.Original);

        var silent = ProjectEditor.CreateClip(video with { HasAudio = false }, "c902", "soft", project.Output, 1);
        Assert.Equal(0.0, silent.Volume);
    }

    private static Project TwoSongProject()
    {
        var project = Director.Generate(TestData.Media(24, 0), TestData.Songs(), TestData.Options(4, "soft") with { ChapterCards = true });
        var film = project.Films[0];
        Assert.Equal(2, film.Chapters.Count);
        // Give the chapters recognisable titles that belong to the pictures of each song.
        var chapters = new List<Chapter> { film.Chapters[0] with { Title = "Playa" }, film.Chapters[1] with { Title = "Ciudad" } };
        var titles = film.Titles.Select((t, i) => t with { Text = chapters[Math.Min(i, 1)].Title }).ToList();
        return project with { Films = new List<Film> { film with { Chapters = chapters, Titles = titles } } };
    }

    [Fact]
    public void ReorderingSongsKeepsEachTitleOnItsOwnPictures()
    {
        var project = TwoSongProject();
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var swapped = music with { Songs = music.Songs.AsEnumerable().Reverse().ToList() };
        var edited = film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? swapped : t).ToList() } };
        var result = Retimer.Retime(project with { Films = new List<Film> { edited } }, f => SongMap()[f]).Films[0];

        // The pictures did not move, so the first part of the film is still the beach: it now plays over the other song.
        Assert.Equal(2, result.Chapters.Count);
        Assert.Equal(0, result.Chapters[0].Time);
        Assert.Equal("Playa", result.Chapters[0].Title);
        Assert.Equal("/music/b.mp3", result.Chapters[0].Song);
        Assert.Equal("Ciudad", result.Chapters[1].Title);
        Assert.Equal("/music/a.mp3", result.Chapters[1].Song);
        Assert.Equal(result.Chapters.Select(c => c.Title), result.Titles.Select(t => t.Text));
    }

    [Fact]
    public void RemovingASongDropsItsChapterAndTheCardsFollow()
    {
        var project = TwoSongProject();
        var film = project.Films[0];
        var music = film.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var only = music with { Songs = music.Songs.Take(1).ToList() };
        var edited = film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? only : t).ToList() } };
        var result = Retimer.Retime(project with { Films = new List<Film> { edited } }, f => SongMap()[f]).Films[0];
        Assert.Single(result.Chapters);
        Assert.Equal(0, result.Chapters[0].Time);
        Assert.Equal("/music/a.mp3", result.Chapters[0].Song);
        Assert.Single(result.Titles);
    }

    [Fact]
    public void NothingMovedMeansChaptersStayTheSame()
    {
        var project = TwoSongProject();
        var result = Retimer.Retime(project, f => SongMap()[f]).Films[0];
        Assert.Equal(project.Films[0].Chapters.Select(c => c.Title), result.Chapters.Select(c => c.Title));
    }

    [Fact]
    public void AutoPaceDropsTrailingMusicAfterPhotosAreRemoved()
    {
        var project = Director.Generate(TestData.Media(30, 0), TestData.Songs(), TestData.Options(6, "soft"));
        var film = project.Films[0];
        var fullBefore = Retimer.Retime(project, f => SongMap()[f]).Films[0];
        var before = fullBefore.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Sum(s => s.Duration);

        // Take most of the photos out: ~8 photos at 5.5 s need far less music than the two songs together.
        var kept = film.Tracks.Visual.Take(8).ToList();
        var edited = ProjectEditor.Normalize(project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = kept } } } }, null, null, null);
        var after = Retimer.Retime(edited, f => SongMap()[f]).Films[0];
        var music = after.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        var total = music.Songs.Sum(s => s.Duration) - (Math.Max(0, music.Songs.Count - 1) * music.Crossfade);
        Assert.True(total < before - 10, $"music {total:F1} s should be much shorter than {before:F1} s");
        Assert.True(after.Tracks.Visual.Average(c => c.Duration) < 9, "photos must not be stretched to fill the old music");
        Assert.True(after.FadeOut >= 2.9, "a trimmed ending gets the longer fade-out");
    }

    [Fact]
    public void AutoPaceKeepsTheMusicWhenThereAreEnoughPhotos()
    {
        var project = Director.Generate(TestData.Media(8, 0), TestData.Songs(), TestData.Options(6, "soft"));
        var music0 = project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music).Songs.Count;
        var many = Director.Generate(TestData.Media(40, 0), TestData.Songs(), TestData.Options(6, "soft")).Films[0].Tracks.Visual;
        var edited = ProjectEditor.Normalize(project with { Films = new List<Film> { project.Films[0] with { Tracks = project.Films[0].Tracks with { Visual = many } } } }, null, null, null);
        var after = Retimer.Retime(edited, f => SongMap()[f]).Films[0];
        var music = after.Tracks.Audio.First(t => t.Kind == AudioTrackKind.Music);
        
        Assert.Equal(music0, music.Songs.Count);
    }
}

public class LoudnessTests
{
    private const string Sample = """
        [Parsed_loudnorm_0 @ 0x55] 
        {
            "input_i" : "-21.84",
            "input_tp" : "-3.20",
            "input_lra" : "5.40",
            "input_thresh" : "-32.10",
            "output_i" : "-16.20",
            "output_tp" : "-1.50",
            "output_lra" : "4.10",
            "output_thresh" : "-26.40",
            "normalization_type" : "dynamic",
            "target_offset" : "0.20"
        }
        """;

    [Fact]
    public void ParsesTheMeasurementOfTheFirstPass()
    {
        var m = Muninn.Core.Pipeline.AudioMixer.ParseMeasurement(Sample);
        Assert.NotNull(m);
        Assert.Equal(-21.84, m!.InputI, 2);
        Assert.Equal(-3.2, m.InputTp, 2);
        Assert.Equal(0.2, m.TargetOffset, 2);
    }

    [Fact]
    public void SilenceOrGarbageGivesNoMeasurement()
    {
        Assert.Null(Muninn.Core.Pipeline.AudioMixer.ParseMeasurement("{ \"input_i\" : \"-inf\", \"input_tp\" : \"-inf\", \"input_lra\" : \"0.00\", \"input_thresh\" : \"-70.00\", \"target_offset\" : \"inf\" }"));
        Assert.Null(Muninn.Core.Pipeline.AudioMixer.ParseMeasurement("no json here"));
    }

    private const string Summary = """
        [Parsed_ebur128_3 @ 0x6000038dc240] Summary:

          Integrated loudness:
            I:         -26.2 LUFS
            Threshold: -36.2 LUFS

          Loudness range:
            LRA:         3.4 LU
            Threshold: -46.2 LUFS
            LRA low:   -29.0 LUFS
            LRA high:  -25.6 LUFS

          True peak:
            Peak:      -18.3 dBFS

        """;

    [Fact]
    public void ParsesTheQuickMeasurementOfThePreview()
    {
        Assert.Equal(new Muninn.Core.Pipeline.LoudnessMeasurement(-26.2, -18.3, 3.4, -36.2, 0), Muninn.Core.Pipeline.AudioMixer.ParseSummary(Summary));
        Assert.Null(Muninn.Core.Pipeline.AudioMixer.ParseSummary(Summary.Replace("-26.2 LUFS", "-70.0 LUFS", StringComparison.Ordinal)));
        Assert.Null(Muninn.Core.Pipeline.AudioMixer.ParseSummary(Summary.Replace("-18.3", "-inf", StringComparison.Ordinal)));
        Assert.Equal(0.1, Muninn.Core.Pipeline.AudioMixer.ParseSummary(Summary.Replace("3.4 LU", "0.0 LU", StringComparison.Ordinal))!.InputLra);
        Assert.Null(Muninn.Core.Pipeline.AudioMixer.ParseSummary("nothing"));
    }

    [Fact]
    public void SecondPassCarriesTheMeasuredValuesAndTheOutputTarget()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        var plan = Muninn.Core.Pipeline.PreviewBuilder.SourcePlan(film, project.Output);
        var measure = Muninn.Core.Pipeline.AudioMixer.BuildArgs(film, plan, "-", Muninn.Core.Pipeline.AudioMix.Full, Muninn.Core.Pipeline.LoudnessSpec.Disc, measureOnly: true);
        var graph = measure[measure.IndexOf("-filter_complex") + 1];
        Assert.Contains("loudnorm=I=-23:TP=-1.5:LRA=11:print_format=json", graph);
        Assert.Contains("null", measure);

        var spec = Muninn.Core.Pipeline.LoudnessSpec.File with { Measured = new Muninn.Core.Pipeline.LoudnessMeasurement(-21.84, -3.2, 5.4, -32.1, 0.2) };
        var final = Muninn.Core.Pipeline.AudioMixer.BuildArgs(film, plan, "out.wav", Muninn.Core.Pipeline.AudioMix.Full, spec);
        var finalGraph = final[final.IndexOf("-filter_complex") + 1];
        Assert.Contains("loudnorm=I=-16:TP=-1.5:LRA=11:measured_I=-21.84:measured_TP=-3.2:measured_LRA=5.4:measured_thresh=-32.1:offset=0.2:linear=true", finalGraph);

        // Without measured values (the fallback of the preview, a silent film) it is a single pass at -16 LUFS.
        var preview = Muninn.Core.Pipeline.AudioMixer.BuildArgs(film, plan, "p.wav");
        Assert.Contains("loudnorm=I=-16:TP=-1.5:LRA=11,", preview[preview.IndexOf("-filter_complex") + 1]);
    }

    [Fact]
    public void EachOutputHasItsOwnTarget()
    {
        Assert.Equal(-16, Muninn.Core.Pipeline.LoudnessSpec.File.IntegratedLufs);
        Assert.Equal(-14, Muninn.Core.Pipeline.LoudnessSpec.Online.IntegratedLufs);
        Assert.Equal(-23, Muninn.Core.Pipeline.LoudnessSpec.Disc.IntegratedLufs);
    }
}
