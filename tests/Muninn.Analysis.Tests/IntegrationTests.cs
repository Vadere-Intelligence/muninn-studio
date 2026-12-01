using System.Text.Json;
using Muninn.Analysis.Music;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>
/// Model-backed tests. They run only when the ONNX models and the generated fixtures exist on this machine
/// (see tools/export-models/setup_models.sh and tools/make-fixtures); otherwise they return early.
/// </summary>
public class IntegrationTests
{
    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    private static bool ModelsReady(params string[] files) => files.All(ModelLocator.HasModel);

    [Fact]
    public void Duplicate_fixtures_are_grouped_without_false_merges()
    {
        var dir = Path.Combine(MediaRoot, "work", "ai-fixtures", "photos");
        if (!Directory.Exists(dir) || !File.Exists(Path.Combine(dir, "expected.json")) ||
            !ModelsReady("clip_vit_l14_image.onnx", "aesthetic_l14.onnx", "clip_tags.json", "yunet.onnx", "sface.onnx"))
        {
            return;
        }

        var cache = Path.Combine(MediaRoot, "work", "ai-fixtures", "test-cache");
        using var analyzer = new LibraryAnalyzer(new AnalysisOptions { Mode = ComputeMode.Auto, CacheDirectory = cache, SkipVideos = true });
        var doc = analyzer.Analyze(dir);

        var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "expected.json"))).RootElement;
        var byName = doc.Photos.ToDictionary(p => Path.GetFileName(p.Path));
        var expectedGroups = expected.GetProperty("groups").EnumerateArray()
            .Select(g => g.EnumerateArray().Select(x => x.GetString()!).ToList()).ToList();

        // every synthetic duplicate lands in the same group as its original
        foreach (var members in expectedGroups)
        {
            var ids = members.Select(m => byName[m].DuplicateGroupId).ToList();
            Assert.All(ids, id => Assert.NotNull(id));
            Assert.Single(ids.Distinct());
        }

        // no false merges: each group contains exactly the expected files
        foreach (var g in doc.Groups)
        {
            var names = g.MediaIds.Select(id => Path.GetFileName(doc.Photos.First(p => p.Id == id).Path)).OrderBy(n => n).ToList();
            Assert.Contains(expectedGroups, e => e.OrderBy(n => n).SequenceEqual(names));
        }

        // the blurred / dark burst frames are never the chosen one
        var burst = doc.Groups.First(g => g.MediaIds.Any(id => Path.GetFileName(doc.Photos.First(p => p.Id == id).Path).StartsWith("burstB_")));
        var best = Path.GetFileName(doc.Photos.First(p => p.Id == burst.BestId).Path);
        Assert.DoesNotContain(best, expected.GetProperty("bestBurstShouldNotBe").EnumerateArray().Select(x => x.GetString()));
        Assert.False(string.IsNullOrWhiteSpace(burst.Explanation));

        // people: faces of the same person in an original and its two copies share one cluster (cluster of 3 faces in 3 photos)
        if (expected.TryGetProperty("faceDuplicates", out var fd) && fd.GetArrayLength() > 0)
        {
            Assert.True(doc.People.Count(p => p.FaceCount == 3 && p.PhotoCount == 3) >= 8,
                "people: " + string.Join(",", doc.People.Select(p => p.FaceCount)));
        }
    }

    [Fact]
    public void Beat_this_onnx_matches_python_reference()
    {
        var reference = Path.Combine(ModelLocator.ModelsDirectory(), "beat_this_reference.json");
        var songs = Path.Combine(MediaRoot, "work", "ai-fixtures", "music");
        if (!File.Exists(reference) || !Directory.Exists(songs) || !ModelsReady("beat_this.onnx", "beat_this_melfb_513x128.f32"))
        {
            return;
        }

        var refs = JsonDocument.Parse(File.ReadAllText(reference)).RootElement;
        using var music = new MusicAnalyzer(new OnnxRuntimeFactory(ComputeMode.Auto));
        foreach (var file in Directory.GetFiles(songs, "*.wav"))
        {
            if (!refs.TryGetProperty(Path.GetFileName(file), out var r))
            {
                continue;
            }

            var refBeats = r.GetProperty("beats").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var mine = music.Analyze(file);
            var matched = refBeats.Count(b => mine.Beats.Any(m => Math.Abs(m - b) <= 0.03));
            Assert.True(matched / (double)refBeats.Length >= 0.9, $"{Path.GetFileName(file)}: {matched}/{refBeats.Length}");
            Assert.True(mine.Bpm > 60 && mine.Bpm < 200);
            Assert.Equal(1, mine.Version);
            Assert.NotEmpty(mine.Energy);
        }
    }
}
