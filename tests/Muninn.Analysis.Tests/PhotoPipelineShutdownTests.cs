using Muninn.Analysis.Pipeline;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>BE-02: the photo analysis never returns while worker threads are still inside the models.</summary>
public class PhotoPipelineShutdownTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-pp-" + Guid.NewGuid().ToString("N"));

    static PhotoPipelineShutdownTests()
    {
        // The pipeline blocks pool threads by design (workers writing to a full queue, the consumer waiting to read) and other test classes run alongside:
        // on a 2-core Windows runner the pool adds one thread per half second, so the workers could queue for longer than the test waits.
        ThreadPool.GetMinThreads(out var worker, out var io);
        ThreadPool.SetMinThreads(Math.Max(worker, 32), io);
    }

    public PhotoPipelineShutdownTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private LibraryAnalyzer NewAnalyzer(CancellationToken token, int parallelism = 4)
    {
        return new LibraryAnalyzer(new AnalysisOptions { CacheDirectory = _dir, Parallelism = parallelism, ClipBatch = 4 }) { CancellationToken = token };
    }

    private static PhotoAnalyzer.Prepared Item(string path)
    {
        return new PhotoAnalyzer.Prepared { Path = path, Raw = new PhotoRaw { Hash = "h" }, ClipInput = Array.Empty<float>() };
    }

    [Fact]
    public void Cancelling_returns_only_after_every_worker_has_left_the_models()
    {
        using var cts = new CancellationTokenSource();
        using var analyzer = NewAnalyzer(cts.Token);
        var inside = 0;
        var started = 0;
        var files = Enumerable.Range(0, 400).Select(i => "f" + i).ToList();

        Func<string, PhotoAnalyzer.Prepared> prepare = f =>
        {
            Interlocked.Increment(ref inside);
            try
            {
                if (Interlocked.Increment(ref started) == 10)
                {
                    cts.Cancel();
                }

                Thread.Sleep(80); // "inside ONNX Run"
                return Item(f);
            }
            finally
            {
                Interlocked.Decrement(ref inside);
            }
        };

        var insideAtReturn = -1;
        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            try
            {
                analyzer.RunPhotoPipeline(files, prepare, (_, _) => { }, _ => { });
            }
            finally
            {
                insideAtReturn = Volatile.Read(ref inside);
            }
        });

        Assert.Equal(0, insideAtReturn);
        Assert.True(Volatile.Read(ref started) < files.Count);
    }

    [Fact]
    public void A_failing_encoder_does_not_hang_and_leaves_no_worker_running()
    {
        using var analyzer = NewAnalyzer(CancellationToken.None);
        var inside = 0;
        var files = Enumerable.Range(0, 500).Select(i => "f" + i).ToList(); // far more than the queue holds: producers block writing

        Func<string, PhotoAnalyzer.Prepared> prepare = f =>
        {
            Interlocked.Increment(ref inside);
            try
            {
                Thread.Sleep(2);
                return Item(f);
            }
            finally
            {
                Interlocked.Decrement(ref inside);
            }
        };

        var insideAtReturn = -1;
        var task = Task.Run(() =>
        {
            try
            {
                analyzer.RunPhotoPipeline(files, prepare, (_, _) => { }, _ => throw new InvalidOperationException("CUDA out of memory"));
            }
            finally
            {
                insideAtReturn = Volatile.Read(ref inside);
            }
        });

        Assert.True(((IAsyncResult)task).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(20)), "the pipeline hung after the encoder failed");
        var ex = Assert.IsType<AggregateException>(task.Exception);
        Assert.Contains(ex.Flatten().InnerExceptions, e => e is InvalidOperationException);
        Assert.Equal(0, insideAtReturn);
    }

    [Fact]
    public void Every_photo_is_processed_when_nothing_goes_wrong_and_failures_are_reported()
    {
        using var analyzer = NewAnalyzer(CancellationToken.None);
        var files = Enumerable.Range(0, 60).Select(i => "f" + i).ToList();
        var done = new List<string>();
        var failed = new List<string>();

        analyzer.RunPhotoPipeline(
            files,
            f => f == "f7" ? throw new IOException("bad file") : Item(f),
            (f, _) => failed.Add(f),
            batch => done.AddRange(batch.Select(b => b.Path)));

        Assert.Equal(new[] { "f7" }, failed);
        Assert.Equal(59, done.Count);
    }

    [Fact]
    public void Dispose_is_idempotent_and_a_disposed_analyzer_refuses_to_run()
    {
        var analyzer = NewAnalyzer(CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(_dir, "media"));
        analyzer.Dispose();
        analyzer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => analyzer.Analyze(Path.Combine(_dir, "media")));
    }
}
