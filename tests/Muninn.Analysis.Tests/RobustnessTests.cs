using Muninn.Analysis.Imaging;
using Muninn.Analysis.Music;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Round-1 robustness fixes on the analysis side (RB-14, RB-21).</summary>
public class RobustnessTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-rb-" + Guid.NewGuid().ToString("N"));

    public RobustnessTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private string MakeJpeg(string name)
    {
        var path = Path.Combine(_dir, name);
        using var bmp = new SKBitmap(64, 48);
        bmp.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bmp);
        File.WriteAllBytes(path, image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        return path;
    }

    [Fact]
    public void The_server_and_the_analysis_see_the_same_photo_extensions()
    {
        Assert.Contains(".avif", MediaProbe.PhotoExtensions);
        Assert.Contains(".gif", MediaProbe.PhotoExtensions);
        foreach (var ext in MediaProbe.PhotoExtensions)
        {
            Assert.True(ImageLoader.IsPhoto("x" + ext), $"{ext} is a photo for the server but not for the analysis");
        }

        foreach (var ext in ImageLoader.PhotoExtensions)
        {
            Assert.True(MediaProbe.IsPhoto("x" + ext), $"{ext} is a photo for the analysis but not for the server");
        }
    }

    [Fact]
    public void Gif_is_decoded_by_the_analysis_from_its_first_frame()
    {
        if (!(Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, "magick"))))
        {
            return;
        }

        var gif = Path.Combine(_dir, "a.gif");
        ProcessRunner.RunCheckedAsync("magick", new[] { "-size", "80x60", "xc:red", "-size", "80x60", "xc:blue", "-loop", "0", gif }).GetAwaiter().GetResult();
        var image = ImageLoader.Load(gif, 1024);
        Assert.Equal((80, 60), (image.Width, image.Height));
        Assert.True(image.Data[0] > 200 && image.Data[2] < 60, "first frame is red");
    }

    private string MakeNoisyJpeg(string name, int w, int h)
    {
        var path = Path.Combine(_dir, name);
        var rng = new Random(7);
        using var bmp = new SKBitmap(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                bmp.SetPixel(x, y, new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256)));
            }
        }

        using var image = SKImage.FromBitmap(bmp);
        File.WriteAllBytes(path, image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray());
        return path;
    }

    [Fact]
    public void A_truncated_jpeg_is_flagged_damaged_by_the_loader_and_a_whole_one_is_not()
    {
        var whole = MakeNoisyJpeg("whole.jpg", 400, 300);
        var cut = Path.Combine(_dir, "cut.jpg");
        File.WriteAllBytes(cut, File.ReadAllBytes(whole).Take((int)(new FileInfo(whole).Length / 3)).ToArray());
        Assert.False(ImageLoader.Load(whole, 256).Damaged);
        Assert.True(ImageLoader.Load(cut, 256).Damaged);
    }

    [Fact]
    public void A_damaged_photo_is_excluded_as_damaged_and_never_as_blurry_or_dark()
    {
        var photo = new Muninn.Analysis.Contract.PhotoEntry { Id = "p1", Path = "/x/cut.jpg", Damaged = true, Sharpness = 0.01 };
        photo.Exposure.Score = 0.0;
        photo.Exposure.MeanLuma = 10;
        Selection.Decide(new[] { photo }, Array.Empty<Muninn.Analysis.Contract.GroupDto>());
        Assert.False(photo.Include);
        Assert.Single(photo.Reasons);
        Assert.StartsWith("excluded: damaged", photo.Reasons[0]);
        Assert.Equal("damaged", Muninn.Core.Directing.ExcludedReasons.Describe(photo.Reasons[0]).Code);
    }

    [Theory]
    [InlineData("1970:01:01 00:00:00")]
    [InlineData("2099:06:01 10:00:00")]
    public void An_impossible_exif_date_falls_back_to_the_file_time_not_the_title(string exifDate)
    {
        if (!(Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, "exiv2"))))
        {
            return;
        }

        var jpg = MakeJpeg("d.jpg");
        ProcessRunner.RunCheckedAsync("exiv2", new[] { "-M", $"set Exif.Photo.DateTimeOriginal Ascii {exifDate}", jpg }).GetAwaiter().GetResult();
        var meta = MediaMetadata.ReadPhoto(jpg);
        Assert.Equal(TakenAtSources.Mtime, meta.TakenAtSource);
        Assert.InRange(meta.TakenAt!.Value.Year, 2000, DateTimeOffset.UtcNow.Year + 1);
    }

    [Fact]
    public void Beats_past_the_analysed_window_continue_at_the_detected_tempo()
    {
        var beats = Enumerable.Range(0, 40).Select(i => i * 0.5).ToArray();
        var downbeats = Enumerable.Range(0, 10).Select(i => i * 2.0).ToArray();
        var (b, d) = MusicAnalyzer.ExtrapolateBeats(beats, downbeats, 20, 100);
        Assert.Equal(200, b.Length);
        Assert.Equal(99.5, b[^1], 6);
        Assert.Equal(50, d.Length);
        Assert.Equal(98.0, d[^1], 6);
        // inside the window nothing changes
        Assert.Equal(beats, b.Take(40).ToArray());
    }

    [Fact]
    public void A_long_song_is_analysed_in_a_bounded_window_and_still_covers_its_whole_length()
    {
        if (!ModelLocator.HasModel("beat_this.onnx") || !ModelLocator.HasModel("beat_this_melfb_513x128.f32"))
        {
            return;
        }

        var song = Path.Combine(_dir, "long.mp3");
        ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "aevalsrc=0.8*sin(2*PI*(55+200*exp(-40*mod(t\\,0.5)))*t)*exp(-12*mod(t\\,0.5))+0.15*sin(2*PI*2200*t)*exp(-60*mod(t+0.25\\,0.5)):d=100", "-b:a", "96k", song }).GetAwaiter().GetResult();
        using var analyzer = new MusicAnalyzer(new OnnxRuntimeFactory(ComputeMode.Cpu)) { MaxAnalysedSeconds = 30 };
        var result = analyzer.Analyze(song);
        Assert.InRange(result.Duration, 99, 101);
        Assert.True(result.Beats.Count > 3 && result.Beats[^1] > 95, $"beats reach the end of the song ({result.Beats.Count} beats)");
        Assert.True(result.Energy[^1].T > 95, "energy reaches the end of the song");
        Assert.InRange(result.Bpm, 100, 140);
    }
}
