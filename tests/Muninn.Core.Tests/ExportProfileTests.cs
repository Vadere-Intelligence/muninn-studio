using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Tests;

public class ExportProfileTests
{
    [Fact]
    public void ReframingForPortraitGivesEveryPhotoAFitAndAFaceAwareMove()
    {
        var project = TestData.Project(8);
        var portrait = new OutputSettings { Width = 1080, Height = 1920, Fps = project.Output.Fps };
        Assert.True(OutputReframer.NeedsReframe(project.Output, portrait));
        Assert.False(OutputReframer.NeedsReframe(project.Output, project.Output with { Width = 1280, Height = 720 }));

        var photo = project.Films[0].Tracks.Visual.First(c => c.Kind == ClipKind.Photo && c.SourceWidth > c.SourceHeight);
        var face = new FocusBox(0.60, 0.25, 0.14, 0.2, FocusBox.SourceFaces);
        var insights = new Dictionary<string, PhotoInsight> { [photo.Source] = new PhotoInsight(photo.Source, 1, true, Array.Empty<string>(), Array.Empty<string>(), 1, face, false, null, new[] { face }) };
        var result = OutputReframer.Reframe(project, portrait, insights);
        Assert.Equal(1080, result.Output.Width);
        Assert.Equal(1920, result.Output.Height);

        var clips = result.Films[0].Tracks.Visual;
        Assert.Equal(project.Films[0].Tracks.Visual.Count, clips.Count);
        var reframed = clips.First(c => c.Id == photo.Id);
        // A landscape photo in a 9:16 frame sits in a blurred band.
        Assert.Equal(FitMode.ContainBlur, reframed.Fit);
        // The rule is the director's: Cover only when the photo is within 8 % of the frame's shape.
        Assert.All(clips.Where(c => c.Kind == ClipKind.Photo), c => Assert.Equal(Math.Abs(((double)c.SourceWidth / c.SourceHeight / (1080.0 / 1920)) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur, c.Fit));
        // Same project and framing again give the same result (deterministic).
        Assert.Equal(reframed.KenBurns, OutputReframer.Reframe(project, portrait, insights).Films[0].Tracks.Visual.First(c => c.Id == photo.Id).KenBurns);
        // The film itself (order, durations, transitions) is untouched.
        Assert.Equal(project.Films[0].Tracks.Visual.Select(c => (c.Id, c.Duration)), clips.Select(c => (c.Id, c.Duration)));
    }

    [Fact]
    public void AStillPhotoStaysStill()
    {
        var project = TestData.Project(8);
        var film = project.Films[0];
        var first = film.Tracks.Visual.First(c => c.Kind == ClipKind.Photo);
        var edited = project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == first.Id ? c with { KenBurns = null, Locked = true } : c).ToList() } } } };
        var result = OutputReframer.Reframe(edited, new OutputSettings { Width = 1080, Height = 1920 });
        Assert.Null(result.Films[0].Tracks.Visual.First(c => c.Id == first.Id).KenBurns);
    }

    [Fact]
    public void HardwareIsOnlyPickedWhenItReallyEncodes()
    {
        if (Muninn.Core.Platforms.Platform.IsMac)
        {
            Assert.Equal("videotoolbox", HardwareEncoders.Resolve("auto", "hevc", (hw, _) => hw == "videotoolbox"));
        }
        else
        {
            Assert.Equal("nvenc", HardwareEncoders.Resolve("auto", "hevc", (hw, _) => hw == "nvenc"));
        }

        if (Muninn.Core.Platforms.Platform.IsLinux)
        {
            Assert.Equal("vaapi", HardwareEncoders.Resolve("auto", "h264", (hw, _) => hw == "vaapi"));
        }

        Assert.Null(HardwareEncoders.Resolve("auto", "h264", (_, _) => false));
        Assert.Null(HardwareEncoders.Resolve("nvenc", "hevc", (_, _) => false));
        Assert.Null(HardwareEncoders.Resolve(null, "h264", (_, _) => true));
        Assert.Null(HardwareEncoders.Resolve("none", "h264", (_, _) => true));
        Assert.Equal("hevc_nvenc", HardwareEncoders.EncoderName("hevc", "nvenc"));
        Assert.Equal("libx264", HardwareEncoders.EncoderName("h264", null));
        Assert.Equal("libx265", HardwareEncoders.EncoderName("HEVC", null));
        Assert.True(HardwareEncoders.IsListed(" V....D h264_nvenc           NVIDIA NVENC H.264 encoder\n V....D libx264 x\n", "h264_nvenc"));
        Assert.False(HardwareEncoders.IsListed(" V....D libx264 x\n", "h264_nvenc"));
    }
}
