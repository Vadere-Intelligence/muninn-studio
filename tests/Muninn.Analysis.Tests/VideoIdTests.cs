using Muninn.Analysis.Contract;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>BE-20: identical videos (a copy in another folder) must not share an id.</summary>
public class VideoIdTests
{
    [Fact]
    public void Videos_with_the_same_content_get_the_numbered_suffix_photos_get()
    {
        var videos = new List<VideoEntry>
        {
            new() { Id = "aaaaaaaaaaaa", Path = "/m/a.mp4" },
            new() { Id = "bbbbbbbbbbbb", Path = "/m/b.mp4" },
            new() { Id = "aaaaaaaaaaaa", Path = "/m/copy/a.mp4" },
            new() { Id = "aaaaaaaaaaaa", Path = "/m/copy2/a.mp4" },
        };

        LibraryAnalyzer.UniqueVideoIds(videos);

        Assert.Equal(new[] { "aaaaaaaaaaaa", "bbbbbbbbbbbb", "aaaaaaaaaaaa-2", "aaaaaaaaaaaa-3" }, videos.Select(v => v.Id));
    }

    [Fact]
    public void The_director_sees_both_copies_as_distinct_media()
    {
        var doc = new AnalysisDocument { MediaRoot = "/m" };
        doc.Videos.Add(new VideoEntry { Id = "aaaaaaaaaaaa", Path = "/m/a.mp4", Tags = new List<string>() });
        doc.Videos.Add(new VideoEntry { Id = "aaaaaaaaaaaa", Path = "/m/copy/a.mp4", Tags = new List<string>() });
        LibraryAnalyzer.UniqueVideoIds(doc.Videos);
        doc.SuggestedChapters.Add(new ChapterDto { Title = "x", MediaIds = doc.Videos.Select(v => v.Id).ToList() });

        var insights = DirectorBridge.ToInsights(doc);

        Assert.Equal(2, insights.Chapters[0].Paths.Count);
        Assert.Equal(2, insights.Chapters[0].Paths.Distinct().Count());
    }
}
