using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>
/// «Mejores momentos» trims a video with the same fields as a hand trim (<c>in</c>, <c>duration</c>, <c>durationLocked</c>) and a long video can become
/// several scenes of one source. The film must follow: «Ajustar a la música» recomputes around the shorter videos and the music still ducks under them.
/// </summary>
public class HighlightsTimelineTests
{
    private static Clip Photo(string id)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = $"/media/{id}.jpg", SourceWidth = 1920, SourceHeight = 1080, Duration = 4, Transition = new Transition { Name = "fade", Duration = 0.8 } };
    }

    private static Clip Video(string id, double seconds, double inPoint = 0, bool locked = false, string source = "/media/long.mp4")
    {
        return new Clip { Id = id, Kind = ClipKind.Video, Source = source, SourceWidth = 1920, SourceHeight = 1080, In = inPoint, Duration = seconds, DurationLocked = locked, HasAudio = true, Transition = new Transition { Name = "fade", Duration = 0.8 } };
    }

    private static Project ProjectOf(double musicSeconds, bool fit, params Clip[] clips)
    {
        var film = new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks
            {
                Visual = clips.ToList(),
                Audio = new List<AudioTrack> { new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = musicSeconds } } } },
            },
            Timing = new Timing { FitToMusic = fit },
            MusicUnderVideo = 0.3,
            FadeIn = 0,
            FadeOut = 0.5,
        };
        return new Project { Name = "Prueba", Films = new List<Film> { film }, Output = new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25, 1) } };
    }

    private static Func<string, SongInput> Songs()
    {
        return f => new SongInput(f, 200, BeatAnalysis.Grid("a", 200, 120, 0.1));
    }

    private static double Length(Project project)
    {
        return TimelineResolver.TotalDuration(project.Films[0]);
    }

    [Fact]
    public void TrimmingALongVideoMakesTheFilmShorterAndTheFitFillsTheMusic()
    {
        var before = ProjectOf(60, false, Photo("a"), Video("b", 20, locked: true), Photo("c"), Photo("d"));
        var trimmed = before with { Films = new List<Film> { before.Films[0] with { Tracks = before.Films[0].Tracks with { Visual = before.Films[0].Tracks.Visual.Select(c => c.Id == "b" ? c with { In = 51.5, Duration = 6, DurationLocked = true } : c).ToList() } } } };
        Assert.True(Length(trimmed) < Length(before) - 13);

        // with the fit on, the photos take up what the video gave back: the film is exactly as long as the music, the video keeps its trimmed six seconds (5.2 on its own once the two transitions take their halves)
        var fitted = Retimer.Retime(trimmed with { Films = new List<Film> { trimmed.Films[0] with { Timing = new Timing { FitToMusic = true } } } }, Songs()).Films[0];
        Assert.Equal(60, TimelineResolver.TotalDuration(fitted), 1);
        var visible = ClipTimes.Visible(fitted);
        Assert.Equal(ClipTimes.Visible(trimmed.Films[0])[1], visible[1], 1);
        Assert.InRange(visible[1], 5, 7.5);
        Assert.Equal(51.5, fitted.Tracks.Visual[1].In);
        Assert.True(visible[0] > 4 && visible[2] > 4, "the photos grew");
    }

    [Fact]
    public void SeveralPiecesOfOneSourceAreSeparateScenesThatTheFitAlsoRespects()
    {
        var clips = new[] { Photo("a"), Video("b", 3.5, 12, true), Video("b2", 3.5, 77.25, true), Video("b3", 3, 130, true), Photo("c") };
        var project = ProjectOf(45, true, clips);
        var fitted = Retimer.Retime(project, Songs()).Films[0];
        Assert.Equal(45, TimelineResolver.TotalDuration(fitted), 1);
        var visible = ClipTimes.Visible(fitted);
        Assert.Equal(new[] { 12.0, 77.25, 130.0 }, fitted.Tracks.Visual.Where(c => c.Kind == ClipKind.Video).Select(c => c.In).ToArray());
        Assert.All(new[] { 1, 2, 3 }, i => Assert.True(visible[i] >= 2.1 && visible[i] <= 2.8, $"video piece {i}: {visible[i]}"));
        Assert.True(MusicFit.Report(fitted).Miss is > -0.1 and < 0.1);
    }

    [Fact]
    public void TheMusicStillDucksUnderTheTrimmedPieces()
    {
        var project = ProjectOf(40, false, Photo("a"), Video("b", 5, 31, true), Video("b2", 5, 90, true), Photo("c"));
        var film = project.Films[0];
        var plan = TimelineResolver.Resolve(film, project.Output, c => new ResolvedAsset(c.Source, 1920, 1080));
        var curve = MusicUnderVideo.Curve(film, plan);
        Assert.NotNull(curve);
        var first = plan.Clips[1];
        var middle = (first.StartFrame + (first.Frames / 2.0)) / 25.0;
        Assert.Equal(0.3, AudioFx.GainAt(curve!, middle), 2);
        var photoTime = plan.Clips[0].StartFrame / 25.0 + 1;
        Assert.Equal(1, AudioFx.GainAt(curve!, photoTime), 2);
    }

    [Fact]
    public void TheHighlightSettingsAreKeptAndClamped()
    {
        var project = ProjectOf(30, false, Photo("a"));
        Assert.True(project.Films[0].Highlights.Auto);
        Assert.Equal(HighlightSettings.DefaultSeconds, project.Films[0].Highlights.Seconds);
        var wild = project with { Films = new List<Film> { project.Films[0] with { Highlights = new HighlightSettings { Auto = false, Seconds = 900, Pieces = 9 } } } };
        var clean = ProjectSanitizer.Sanitize(wild).Films[0].Highlights;
        Assert.False(clean.Auto);
        Assert.Equal(HighlightSettings.MaxSeconds, clean.Seconds);
        Assert.Equal(3, clean.Pieces);
        var nan = ProjectSanitizer.Sanitize(project with { Films = new List<Film> { project.Films[0] with { Highlights = new HighlightSettings { Seconds = double.NaN, Pieces = 0 } } } }).Films[0].Highlights;
        Assert.Equal(HighlightSettings.DefaultSeconds, nan.Seconds);
        Assert.Equal(1, nan.Pieces);
    }

    [Fact]
    public void AnOlderProjectWithoutTheSettingGetsTheDefaults()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(ProjectOf(30, false, Photo("a")), ProjectJson.Options);
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node["films"]!.AsArray()[0]!.AsObject().Remove("highlights");
        var back = System.Text.Json.JsonSerializer.Deserialize<Project>(node.ToJsonString(), ProjectJson.Options)!;
        Assert.True(back.Films[0].Highlights.Auto);
        Assert.Equal(1, back.Films[0].Highlights.Pieces);
    }
}
