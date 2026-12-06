using System.Diagnostics;
using System.Globalization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>A motion photo through the real preview builder and the real exporter: clip, proxies, plan, sound and the picture that comes out.</summary>
public sealed class MotionPipelineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-pipeline-" + Guid.NewGuid().ToString("N"));

    public MotionPipelineTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<(Project Project, string Samsung, string Plain)> FilmAsync(string? mode, bool sound, bool audio = true)
    {
        var jpeg = await MotionSamples.JpegAsync(_dir);
        var mp4 = File.ReadAllBytes(await MotionSamples.VideoAsync(_dir, "moving", 3, audio));
        var samsung = Path.Combine(_dir, "samsung.jpg");
        File.WriteAllBytes(samsung, MotionSamples.Samsung(jpeg, mp4));
        var plain = Path.Combine(_dir, "plain.jpg");
        File.WriteAllBytes(plain, jpeg);
        var cache = Path.Combine(_dir, "cache");
        var spec = (await MotionPhotos.ProbeAsync(samsung, cache))! with { Mode = mode, Sound = sound };
        var film = new Film
        {
            Id = "f1",
            Name = "Prueba",
            Tracks = new FilmTracks
            {
                Visual = new List<Clip>
                {
                    new() { Id = "a", Kind = ClipKind.Photo, Source = samsung, SourceWidth = 320, SourceHeight = 240, Duration = 4.3, Fit = FitMode.ContainBlur, Motion = spec, Transition = new Transition { Name = "fade", Duration = 0.6 } },
                    new() { Id = "b", Kind = ClipKind.Photo, Source = plain, SourceWidth = 320, SourceHeight = 240, Duration = 3.0, Fit = FitMode.ContainBlur },
                },
                Audio = new List<AudioTrack> { new() { Id = "original", Kind = AudioTrackKind.Original } },
            },
            FadeIn = 0,
            FadeOut = 0.2,
        };
        return (new Project { Name = "Prueba", Output = new OutputSettings { Width = 320, Height = 180, Fps = new Fps(25, 1) }, Films = new List<Film> { film } }, samsung, plain);
    }

    [Fact]
    public async Task ThePreviewPlaysTheClipOfAMotionPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (project, samsung, _) = await FilmAsync(MotionModes.MotionStill, sound: false);
        var cache = Path.Combine(_dir, "cache");
        var preview = await PreviewBuilder.BuildAsync(project.Films[0], project.Output, 320, cache, null, CancellationToken.None);
        Assert.Equal(2, preview.Plan.Clips.Count);
        var motion = preview.Plan.Clips[0].Motion;
        Assert.NotNull(motion);
        Assert.Equal(MotionModes.MotionStill, motion!.Mode);
        Assert.True(File.Exists(motion.Asset));
        Assert.StartsWith(Path.Combine(cache, "video-proxies"), motion.Asset);
        Assert.True(motion.Frames >= 25 && motion.Frames <= 75, $"{motion.Frames} frames");
        Assert.True(motion.Blend > 0);

        // the still keeps the scene's own file and the clip was cut out of the photo once
        Assert.EndsWith(".jpg", preview.Plan.Clips[0].Asset);
        Assert.Null(preview.Plan.Clips[1].Motion);
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "motion"), "*.mp4"));
        Assert.True(preview.Thumbnails.ContainsKey("a"));
        Assert.Equal(samsung, project.Films[0].Tracks.Visual[0].Source);
    }

    [Fact]
    public async Task AMotionPhotoThatIsAStillPreviewsExactlyAsAnyPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (project, _, _) = await FilmAsync(MotionModes.Still, sound: false);
        var cache = Path.Combine(_dir, "cache");
        var preview = await PreviewBuilder.BuildAsync(project.Films[0], project.Output, 320, cache, null, CancellationToken.None);
        Assert.All(preview.Plan.Clips, c => Assert.Null(c.Motion));
        Assert.False(Directory.Exists(Path.Combine(cache, "motion")));
        Assert.False(Directory.Exists(Path.Combine(cache, "video-proxies")));
    }

    private static async Task<double> MeanVolumeAsync(string wav, double from, double seconds)
    {
        var result = await ProcessRunner.RunAsync("ffmpeg", new[] { "-hide_banner", "-nostats", "-ss", from.ToString(CultureInfo.InvariantCulture), "-t", seconds.ToString(CultureInfo.InvariantCulture), "-i", wav, "-af", "volumedetect", "-f", "null", "-" });
        var line = result.StdErr.Split('\n').FirstOrDefault(l => l.Contains("mean_volume", StringComparison.Ordinal));
        return line is null ? -91 : double.Parse(line[(line.IndexOf("mean_volume:", StringComparison.Ordinal) + 12)..].Replace("dB", string.Empty).Trim(), CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task TheSoundOfTheClipIsHeardOnlyWhenItIsKeptAndOnlyWhileTheClipPlays()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var cache = Path.Combine(_dir, "cache");
        var (loud, _, _) = await FilmAsync(MotionModes.MotionStill, sound: true);
        var withSound = await PreviewBuilder.BuildAsync(loud.Films[0], loud.Output, 320, cache, null, CancellationToken.None);
        Assert.True(File.Exists(withSound.AudioPath));
        Assert.True(await MeanVolumeAsync(withSound.AudioPath!, 0.3, 1.2) > -40, "the clip's sound is in the mix");
        Assert.True(await MeanVolumeAsync(withSound.AudioPath!, 4.0, 2.0) < -60, "after the clip the scene is silent");

        var (quiet, _, _) = await FilmAsync(MotionModes.MotionStill, sound: false);
        var without = await PreviewBuilder.BuildAsync(quiet.Films[0], quiet.Output, 320, cache, null, CancellationToken.None);
        Assert.True(await MeanVolumeAsync(without.AudioPath!, 0.3, 1.2) < -60, "the sound is off by default");
    }

    [Fact]
    public async Task ACallerWithoutACacheStillHearsTheClip()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        // the CLI's audio commands build the mix from the project and its source plan: the clip is cut out into the app's cache when nobody has done it yet
        var (project, _, _) = await FilmAsync(MotionModes.MotionStill, sound: true);
        var film = project.Films[0];
        film = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Motion is null ? c : c with { Motion = c.Motion with { Video = null, Hash = null } }).ToList() } };
        var cache = Path.Combine(_dir, "app-cache");
        var old = Environment.GetEnvironmentVariable("MUNINN_APP_CACHE");
        try
        {
            Environment.SetEnvironmentVariable("MUNINN_APP_CACHE", cache);
            var plan = PreviewBuilder.SourcePlan(film, project.Output);
            var args = AudioMixer.BuildArgs(film, plan, "x.wav");
            Assert.Contains(args, a => a.StartsWith(Path.Combine(cache, "motion"), StringComparison.Ordinal) && a.EndsWith(".mp4", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUNINN_APP_CACHE", old);
        }
    }

    private static async Task<byte[]> FrameAsync(string video, double at)
    {
        var temp = Path.Combine(Path.GetDirectoryName(video)!, $"frame-{Guid.NewGuid():N}.gray");
        try
        {
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", at.ToString(CultureInfo.InvariantCulture), "-i", video, "-frames:v", "1", "-vf", "format=gray", "-f", "rawvideo", temp });
            return File.ReadAllBytes(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static double Difference(byte[] a, byte[] b)
    {
        long sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += Math.Abs(a[i] - b[i]);
        }

        return (double)sum / a.Length;
    }

    [Fact]
    public async Task TheExportMovesDuringTheClipAndHoldsOnTheStill()
    {
        if (!MotionSamples.HasFfmpeg() || !File.Exists(Path.Combine(RendererLocator.FindRepoRoot(), "renderer", "dist", "main.cjs")))
        {
            return;
        }

        var (project, _, _) = await FilmAsync(MotionModes.MotionStill, sound: true);
        var output = Path.Combine(_dir, "out.mp4");
        var watch = Stopwatch.StartNew();
        var results = await RenderPipeline.RenderAsync(
            project,
            new RenderOptions { OutputPath = output, CacheDir = Path.Combine(_dir, "cache"), WorkDir = Path.Combine(_dir, "work"), Crf = 28 },
            _ => { },
            CancellationToken.None);
        Assert.True(File.Exists(output), $"after {watch.Elapsed.TotalSeconds:0} s");
        var plan = results[0].Plan!;
        Assert.NotNull(plan.Clips[0].Motion);
        Assert.Equal(ClipKind.Photo, plan.Clips[0].Kind);
        Assert.Equal(TimelineResolver.TotalDuration(project.Films[0]), plan.Duration, 1);

        // the block crosses the picture during the clip; after it the scene holds on the photo, with only a gentle push
        var playing = Difference(await FrameAsync(output, 0.2), await FrameAsync(output, 1.2));
        var holding = Difference(await FrameAsync(output, 3.5), await FrameAsync(output, 4.0));
        var plain = Difference(await FrameAsync(output, 5.0), await FrameAsync(output, 6.0));
        Assert.True(playing > 2 * holding + 1, $"playing {playing:0.0}, holding {holding:0.0}");
        Assert.True(plain < 0.5, $"a plain photo does not move: {plain:0.0}");

        // the sound of the clip is in the file
        Assert.True(await MeanVolumeAsync(output, 0.3, 1.2) > -45);
    }
}
