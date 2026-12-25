using System.Threading.Channels;

namespace Muninn.Analysis.Pipeline;

/// <summary>The photo stage every analysis shares: the whole folder of an automatic film and the photos a person adds by hand.</summary>
internal static class PhotoStage
{
    /// <summary>Photos decoded at once: all cores but four, so the window and the video decoder still get theirs.</summary>
    public static int DefaultParallelism => Math.Max(2, Environment.ProcessorCount - 4);

    /// <summary>Photos per call of the CLIP model.</summary>
    public const int DefaultBatch = 16;

    /// <summary>
    /// Decoding and the small models (CPU threads) feed the CLIP/aesthetic model (GPU) through a bounded channel: the GPU never waits for a
    /// chunk to finish and memory is capped at <paramref name="parallelism"/> photos being decoded plus the queue (each queued photo holds one 224x224 tensor).
    /// Never returns (or throws) while a worker thread is still inside <paramref name="prepare"/>: on cancellation or when
    /// <paramref name="processBatch"/> throws, the workers are stopped and awaited first, so the caller can dispose the models safely (BE-02).
    /// </summary>
    internal static void Run(
        IReadOnlyList<string> todo,
        Func<string, PhotoAnalyzer.Prepared> prepare,
        Action<string, Exception> onPrepareFailed,
        Action<List<PhotoAnalyzer.Prepared>> processBatch,
        int parallelism,
        int clipBatch,
        CancellationToken ct)
    {
        var queue = Channel.CreateBounded<PhotoAnalyzer.Prepared>(new BoundedChannelOptions(Math.Max(clipBatch * 2, 32))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        var producer = Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = token }, f =>
                {
                    PhotoAnalyzer.Prepared prepared;
                    try
                    {
                        prepared = prepare(f);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        onPrepareFailed(f, ex);
                        return;
                    }

                    queue.Writer.WriteAsync(prepared, token).AsTask().GetAwaiter().GetResult();
                });
                queue.Writer.TryComplete();
            }
            catch (Exception ex)
            {
                queue.Writer.TryComplete(ex);
            }
        });

        try
        {
            var batch = new List<PhotoAnalyzer.Prepared>(clipBatch);
            void Flush()
            {
                if (batch.Count == 0)
                {
                    return;
                }

                processBatch(batch);
                batch.Clear();
            }

            var reader = queue.Reader;
            while (true)
            {
                // a partial batch is encoded when nothing new arrives for a moment (so progress never stalls), otherwise batches fill up
                bool more;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    wait.CancelAfter(batch.Count > 0 ? 250 : Timeout.Infinite);
                    try
                    {
                        more = reader.WaitToReadAsync(wait.Token).AsTask().GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        Flush();
                        continue;
                    }
                }

                if (!more)
                {
                    break;
                }

                while (reader.TryRead(out var item))
                {
                    batch.Add(item);
                    if (batch.Count >= clipBatch)
                    {
                        Flush();
                    }
                }
            }

            Flush();
        }
        finally
        {
            // normal end, cancellation or a failing encoder: stop the workers (also those blocked writing to a queue nobody reads) and wait for them
            stop.Cancel();
            queue.Writer.TryComplete();
            try
            {
                producer.GetAwaiter().GetResult();
            }
            catch
            {
                // the producer never throws (it completes the channel with its error); whatever the consumer is propagating wins
            }
        }
    }
}
