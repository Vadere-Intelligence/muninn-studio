using Muninn.Analysis.Contract;
using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Xunit;

namespace Muninn.Analysis.Tests;

public class DirectorBridgeTests
{
    [Fact]
    public void MapsPhotosVideosAndChapters()
    {
        var doc = new AnalysisDocument
        {
            Photos =
            {
                new PhotoEntry
                {
                    Id = "p1", Path = "/m/a.jpg", Quality = 0.8, Include = true,
                    Reasons = { "best of 2 similar photos (g1)" },
                    Faces = { new FaceDto { Box = new Rect { X = 0.4, Y = 0.2, W = 0.1, H = 0.15 }, PersonId = "person2" }, new FaceDto { Box = new Rect { X = 0.1, Y = 0.1, W = 0.05, H = 0.05 } } },
                    FocusRegion = new FocusRegionDto { X = 0.3, Y = 0.1, W = 0.3, H = 0.4, Source = "faces" },
                },
                new PhotoEntry { Id = "p2", Path = "/m/b.jpg", Quality = 0.1, Include = false, Reasons = { "excluded: looks like screenshot (0.90)" } },
            },
            Videos =
            {
                new VideoEntry
                {
                    Id = "v1", Path = "/m/c.mp4",
                    Segments = { new VideoSegment { Start = 1, End = 4, Score = 0.7, Reasons = { "sharp" } } },
                    HasSpeech = { new TimeRange { Start = 2, End = 3 } },
                },
            },
            SuggestedChapters = { new ChapterDto { Title = "Playa", MediaIds = { "p1", "v1", "missing" } } },
        };

        var insights = DirectorBridge.ToInsights(doc);
        var photo = insights.Photo(Path.GetFullPath("/m/a.jpg"))!;
        Assert.Equal(new[] { "person2" }, photo.People);
        Assert.Equal(2, photo.FaceCount);
        Assert.Equal(2, photo.FaceBoxes!.Count);
        Assert.Equal(FocusBox.SourceFaces, photo.Focus!.Source);
        Assert.False(photo.HardReject);

        var shot = insights.Photo(Path.GetFullPath("/m/b.jpg"))!;
        Assert.False(shot.Include);
        Assert.True(shot.HardReject);

        var video = insights.Video(Path.GetFullPath("/m/c.mp4"))!;
        Assert.Equal(1.0, video.Segments[0].Start);
        Assert.Equal(2.0, video.Speech[0].Start);

        Assert.Equal(new[] { Path.GetFullPath("/m/a.jpg"), Path.GetFullPath("/m/c.mp4") }, insights.Chapters[0].Paths);
    }

    [Fact]
    public void BeatAnalysisConvertsToTheCoreContract()
    {
        var b = new BeatAnalysis { File = "x.mp3", Duration = 10, Bpm = 120, Beats = { 0.5, 1.0, 1.5 }, Downbeats = { 0.5 }, Energy = { new EnergyPoint { T = 0, V = 0.4 } } };
        var core = DirectorBridge.ToCore(b);
        core.Validate();
        Assert.Equal(new[] { 0.5, 1.0, 1.5 }, core.Beats);
        Assert.Equal(0.4, core.Energy[0].V);
    }
}
