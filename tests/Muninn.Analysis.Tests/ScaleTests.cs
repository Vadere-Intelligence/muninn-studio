using Muninn.Analysis.Faces;
using Muninn.Analysis.Grouping;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Runs alone: the memory checks read the process-wide allocation counter, which tests running in parallel would inflate.</summary>
[CollectionDefinition(nameof(ScaleTests), DisableParallelization = true)]
public sealed class ScaleTestsCollection
{
}

[Collection(nameof(ScaleTests))]
public class ScaleTests
{
    private static float[] RandomUnit(Random rng, int dim = 32)
    {
        var v = new float[dim];
        double sum = 0;
        for (var i = 0; i < dim; i++)
        {
            v[i] = (float)(rng.NextDouble() * 2 - 1);
            sum += v[i] * v[i];
        }

        var k = (float)(1 / Math.Sqrt(sum));
        for (var i = 0; i < dim; i++)
        {
            v[i] *= k;
        }

        return v;
    }

    private static float[] Perturb(Random rng, float[] v, double amount)
    {
        var w = new float[v.Length];
        double sum = 0;
        for (var i = 0; i < v.Length; i++)
        {
            w[i] = v[i] + (float)((rng.NextDouble() * 2 - 1) * amount);
            sum += w[i] * w[i];
        }

        var k = (float)(1 / Math.Sqrt(sum));
        for (var i = 0; i < w.Length; i++)
        {
            w[i] *= k;
        }

        return w;
    }

    private static ulong Flip(Random rng, ulong h, int bits)
    {
        for (var i = 0; i < bits; i++)
        {
            h ^= 1UL << rng.Next(64);
        }

        return h;
    }

    /// <summary>A library with unrelated photos plus planted re-encodes, crops, bursts (same time, new hashes) and photos without a date.</summary>
    private static List<DupItem> Library(int seed, int count)
    {
        var rng = new Random(seed);
        var items = new List<DupItem>();
        var t0 = new DateTimeOffset(2025, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var clock = 0.0;
        while (items.Count < count)
        {
            clock += rng.Next(5, 4000);
            var hash = (ulong)rng.NextInt64() ^ ((ulong)rng.NextInt64() << 1);
            var emb = RandomUnit(rng);
            DateTimeOffset? taken = rng.NextDouble() < 0.1 ? null : t0.AddSeconds(clock);
            items.Add(new DupItem("i" + items.Count, hash, hash ^ 0x00FF00FF00FF00FFUL, emb, taken));
            var kind = rng.Next(10);
            if (kind == 0)
            {
                // re-encode: hashes drift a little, embedding nearly the same
                items.Add(new DupItem("i" + items.Count, Flip(rng, hash, rng.Next(0, 6)), Flip(rng, hash ^ 0x00FF00FF00FF00FFUL, rng.Next(0, 6)), Perturb(rng, emb, 0.01), taken?.AddSeconds(rng.Next(0, 30000))));
            }
            else if (kind == 1)
            {
                // crop: hashes drift a lot, embedding stays close
                items.Add(new DupItem("i" + items.Count, Flip(rng, hash, rng.Next(10, 20)), (ulong)rng.NextInt64(), Perturb(rng, emb, 0.02), taken?.AddSeconds(rng.Next(0, 60000))));
            }
            else if (kind == 2)
            {
                // burst: unrelated hashes, near times, similar embedding
                for (var b = 0; b < rng.Next(1, 5); b++)
                {
                    items.Add(new DupItem("i" + items.Count, (ulong)rng.NextInt64(), (ulong)rng.NextInt64(), Perturb(rng, emb, 0.04), taken?.AddSeconds(rng.Next(0, 150))));
                }
            }
        }

        return items.Take(count).ToList();
    }

    /// <summary>People: faces of a few identities (noisy copies of one vector each) plus strangers.</summary>
    private static List<float[]> Faces(int seed, int identities, int perIdentity, int strangers)
    {
        var rng = new Random(seed);
        var list = new List<float[]>();
        for (var i = 0; i < identities; i++)
        {
            var centre = RandomUnit(rng, 24);
            for (var k = 0; k < rng.Next(1, perIdentity + 1); k++)
            {
                list.Add(Perturb(rng, centre, 0.25));
            }
        }

        for (var i = 0; i < strangers; i++)
        {
            list.Add(RandomUnit(rng, 24));
        }

        return list.OrderBy(_ => rng.Next()).ToList();
    }

    [Theory]
    [InlineData(1, 5, 6, 10)]
    [InlineData(2, 20, 12, 40)]
    [InlineData(3, 60, 15, 100)]
    [InlineData(4, 150, 10, 200)]
    public void Face_clustering_gives_the_same_people_as_the_reference(int seed, int identities, int perIdentity, int strangers)
    {
        var faces = Faces(seed, identities, perIdentity, strangers);
        var reference = FaceClustering.ClusterReference(faces, 0.45);
        var fast = FaceClustering.Cluster(faces, 0.45);
        Assert.Equal(reference, fast);
        Assert.True(reference.Distinct().Count() > 1);
    }

    [Fact]
    public void Face_clustering_of_thousands_of_faces_does_not_build_the_full_matrix()
    {
        // 128-d like the real face embeddings: identities are tight, strangers are far from everybody
        var rng = new Random(7);
        var faces = new List<float[]>();
        for (var i = 0; i < 500; i++)
        {
            var centre = RandomUnit(rng, 128);
            for (var k = 0; k < rng.Next(1, 13); k++)
            {
                faces.Add(Perturb(rng, centre, 0.08));
            }
        }

        for (var i = 0; i < 800; i++)
        {
            faces.Add(RandomUnit(rng, 128));
        }

        Assert.InRange(faces.Count, 2000, 6000);
        var fullMatrixBytes = (long)faces.Count * faces.Count * sizeof(double);

        var before = GC.GetTotalAllocatedBytes(true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var labels = FaceClustering.Cluster(faces, 0.45);
        sw.Stop();
        var allocated = GC.GetTotalAllocatedBytes(true) - before;

        Assert.Equal(faces.Count, labels.Length);
        Assert.True(labels.Distinct().Count() > 100);
        Assert.True(allocated < fullMatrixBytes / 4, $"allocated {allocated} bytes, the full matrix would be {fullMatrixBytes}");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"took {sw.Elapsed}");
    }

    [Fact]
    public void A_component_bigger_than_the_dense_cap_is_clustered_in_slices_and_joined_again()
    {
        // two tight people, 700 and 300 faces, clustered with an exact part capped at 200 faces
        var rng = new Random(11);
        var a = RandomUnit(rng, 128);
        var b = RandomUnit(rng, 128);
        var faces = Enumerable.Range(0, 700).Select(_ => Perturb(rng, a, 0.08)).Concat(Enumerable.Range(0, 300).Select(_ => Perturb(rng, b, 0.08))).ToList();
        var labels = FaceClustering.Cluster(faces, 0.45, denseCap: 200);
        Assert.Single(labels.Take(700).Distinct());
        Assert.Single(labels.Skip(700).Distinct());
        Assert.NotEqual(labels[0], labels[700]);
        Assert.Equal(0, labels[0]); // the biggest cluster comes first
    }

    [Fact]
    public void Face_clustering_handles_no_faces_and_one_face()
    {
        Assert.Empty(FaceClustering.Cluster(Array.Empty<float[]>()));
        Assert.Equal(new[] { 0 }, FaceClustering.Cluster(new[] { new float[] { 1, 0, 0 } }));
    }

    [Fact]
    public void Face_clustering_of_3000_faces_takes_seconds_not_minutes()
    {
        var faces = Faces(11, 120, 40, 400);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var labels = FaceClustering.Cluster(faces, 0.45);
        sw.Stop();
        Assert.Equal(faces.Count, labels.Length);
        Assert.True(sw.Elapsed.TotalSeconds < 30, $"took {sw.Elapsed.TotalSeconds:0.0}s for {faces.Count} faces");
    }

    private static string Describe(IEnumerable<DupGroup> groups)
    {
        return string.Join("|", groups.Select(g => g.Kind + ":" + string.Join(",", g.Members.OrderBy(m => m))));
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 300)]
    [InlineData(3, 900)]
    [InlineData(4, 1500)]
    public void Fast_grouping_equals_the_brute_force_reference(int seed, int count)
    {
        var items = Library(seed, count);
        var reference = DuplicateGrouper.GroupBruteForce(items);
        var fast = DuplicateGrouper.Group(items);
        Assert.NotEmpty(reference);
        Assert.Equal(Describe(reference), Describe(fast));
    }

    [Fact]
    public void Fast_grouping_handles_empty_and_single_item()
    {
        Assert.Empty(DuplicateGrouper.Group(Array.Empty<DupItem>()));
        Assert.Empty(DuplicateGrouper.Group(Library(9, 1)));
    }

    [Fact]
    public void Fast_grouping_scales_to_20000_photos_quickly()
    {
        var items = Library(7, 20000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var groups = DuplicateGrouper.Group(items);
        sw.Stop();
        Assert.NotEmpty(groups);
        Assert.True(sw.Elapsed.TotalSeconds < 20, $"took {sw.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public void Hash_index_reads_a_file_once_and_again_when_it_changes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-hashindex-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.jpg");
            File.WriteAllText(file, "first");
            var reads = 0;
            string Compute(string p)
            {
                reads++;
                return AnalysisCache.HashFile(p);
            }

            var index = new FileHashIndex(dir);
            var h1 = index.GetOrCompute(file, Compute);
            Assert.Equal(h1, index.GetOrCompute(file, Compute));
            Assert.Equal(1, reads);
            index.Save();

            // a new process (new object) loads the saved index and does not read the file
            var again = new FileHashIndex(dir);
            Assert.Equal(h1, again.GetOrCompute(file, Compute));
            Assert.Equal(1, reads);
            Assert.Equal((1, 0), again.Counters);

            // changed content (size) -> hashed again, and the new hash differs
            File.WriteAllText(file, "second version");
            var h2 = again.GetOrCompute(file, Compute);
            Assert.Equal(2, reads);
            Assert.NotEqual(h1, h2);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    private static string MediaRoot => (Environment.GetEnvironmentVariable("MUNINN_MEDIA") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_MEDIA"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-media");

    /// <summary>Analysing a folder again, or the same folder plus a few new files, only works on what is new and gives the same answer as a fresh run.</summary>
    [Fact]
    public void Incremental_analysis_only_works_on_new_files_and_equals_a_fresh_run()
    {
        var photos = Path.Combine(MediaRoot, "photos");
        if (!Directory.Exists(photos) || !new[] { "clip_vit_l14_image.onnx", "aesthetic_l14.onnx", "clip_tags.json", "yunet.onnx", "sface.onnx" }.All(ModelLocator.HasModel))
        {
            return;
        }

        var sources = Directory.GetFiles(photos, "*.jpg").OrderBy(f => f, StringComparer.Ordinal).Take(6).ToList();
        if (sources.Count < 6)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "muninn-incremental-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "media");
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var f in sources.Take(4))
            {
                File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
            }

            (Contract.AnalysisDocument Doc, List<string> Log) Run(string cache)
            {
                var log = new List<string>();
                using var analyzer = new LibraryAnalyzer(new AnalysisOptions { Mode = ComputeMode.Auto, CacheDirectory = cache, SkipVideos = true }) { Log = log.Add };
                return (analyzer.Analyze(folder), log);
            }

            var cache = Path.Combine(root, "cache");
            var first = Run(cache);
            Assert.Contains(first.Log, l => l.Contains("0 cached, 4 to analyse"));

            foreach (var f in sources.Skip(4))
            {
                File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
            }

            var second = Run(cache);
            Assert.Contains(second.Log, l => l.Contains("4 cached, 2 to analyse"));
            Assert.Contains(second.Log, l => l.Contains("hashing: 4 known by size and date, 2 read"));

            var third = Run(cache);
            Assert.Contains(third.Log, l => l.Contains("6 cached, 0 to analyse"));

            var fresh = Run(Path.Combine(root, "fresh-cache"));
            // the GPU batches differ (4 + 2 photos against 6 at once), which moves a score by a few thousandths: ids, decisions and groups must be the same
            string Decisions(Contract.AnalysisDocument d) => string.Join("|", d.Photos.Select(p => $"{p.Id}:{p.Include}:{p.DuplicateGroupId}"));
            void SameScores(Contract.AnalysisDocument x, Contract.AnalysisDocument y)
            {
                Assert.Equal(Decisions(x), Decisions(y));
                foreach (var (a, b) in x.Photos.Zip(y.Photos))
                {
                    Assert.InRange(Math.Abs(a.Quality - b.Quality), 0, 0.01);
                }
            }

            SameScores(fresh.Doc, second.Doc);
            SameScores(second.Doc, third.Doc);
        }
        finally
        {
            TestFiles.DeleteDirectory(root);
        }
    }
}
