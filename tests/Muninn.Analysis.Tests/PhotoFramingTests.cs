using Muninn.Analysis.Contract;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Search;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Photos added by hand: only their framing is worked out, in its own cache file, and the content the search needs comes later.</summary>
public sealed class PhotoFramingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-framing-" + Guid.NewGuid().ToString("N"));

    public PhotoFramingTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void An_analysis_without_clip_is_never_taken_for_a_whole_one()
    {
        var cache = new AnalysisCache(_dir);
        cache.PutFraming(new PhotoRaw { Hash = "abc", Width = 40, Height = 30 });

        Assert.Null(cache.TryGetPhoto("abc"));
        Assert.Equal(40, cache.TryGetFraming("abc")!.Width);
    }

    [Fact]
    public void The_whole_analysis_wins_over_the_framing()
    {
        var cache = new AnalysisCache(_dir);
        cache.PutFraming(new PhotoRaw { Hash = "abc", Width = 40 });
        cache.PutPhoto(new PhotoRaw { Hash = "abc", Width = 40, Embedding = new[] { 1f } });

        Assert.Single(cache.TryGetFraming("abc")!.Embedding);
    }

    [Fact]
    public void Photos_already_analysed_are_read_from_the_cache_and_counted_in_the_progress()
    {
        var cache = new AnalysisCache(_dir);
        var photos = Enumerable.Range(0, 40).Select(i => Write($"p{i}.jpg", $"photo {i}")).ToList();
        foreach (var path in photos.Take(39))
        {
            cache.PutFraming(new PhotoRaw { Hash = AnalysisCache.HashFile(path), Focus = new FocusRegionDto { X = 0.1, Y = 0.2, W = 0.3, H = 0.4, Source = "faces" } });
        }

        var highest = 0;
        var gate = new object();
        var insights = PhotoFocusService.Analyze(photos, _dir, progress: (done, total, _) =>
        {
            Assert.Equal(40, total);
            lock (gate)
            {
                highest = Math.Max(highest, done);
            }
        }, framingOnly: true);

        // the last one is not a photo: it is left out and does not stop the rest
        Assert.Equal(photos.Take(39).Order(StringComparer.Ordinal), insights.Keys.Order(StringComparer.Ordinal));
        Assert.Null(insights[photos[0]].Embedding);
        Assert.Equal(0.3, insights[photos[0]].Focus!.W);
        Assert.InRange(highest, 39, 40);
    }

    [Fact]
    public void Cancelling_stops_the_analysis()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PhotoFocusService.Analyze(new[] { Write("a.jpg", "a") }, _dir, ct: cts.Token, framingOnly: true));
    }

    [Fact]
    public void The_search_knows_which_photos_still_lack_their_content()
    {
        var cache = new AnalysisCache(_dir);
        var framed = Write("framed.jpg", "framed");
        var whole = Write("whole.jpg", "whole");
        cache.PutFraming(new PhotoRaw { Hash = AnalysisCache.HashFile(framed) });
        cache.PutPhoto(new PhotoRaw { Hash = AnalysisCache.HashFile(whole), Embedding = new[] { 1f } });
        using var search = new MediaSearch(_dir);

        Assert.Equal(new[] { framed }, search.WithoutContent(new[] { framed, whole, Path.Combine(_dir, "gone.jpg") }));
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }
}
