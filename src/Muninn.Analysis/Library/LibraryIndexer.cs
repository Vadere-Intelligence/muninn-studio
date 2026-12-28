using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Places;
using Muninn.Analysis.Runtime;
using Muninn.Core.Library;
using SkiaSharp;

namespace Muninn.Analysis.Library;

public sealed record IndexProgress(string Stage, int Done, int Total, string? Current);

public sealed record IndexResult(int Metadata, int Analysed, int Failed, bool AiAvailable);

/// <summary>
/// Fills in what the scan left pending, lazily and in the background: first the cheap metadata (capture date, GPS, place, size) of every new
/// file, then the CLIP embedding and the faces of the photos, with the same analysis cache the montage uses (so a photo analysed here is not
/// analysed again when a project is made from it, and the other way round). When the models are not installed the second part is skipped and the
/// library still works with dates, places, tags and stars.
/// </summary>
public sealed class LibraryIndexer : IDisposable
{
    private static readonly string[] AiModels = { "clip_vit_l14_image.onnx", "aesthetic_l14.onnx" };

    private readonly LibraryStore _store;
    private readonly string _aiCache;
    private PhotoAnalyzer? _analyzer;
    private readonly Lazy<ReverseGeocoder?> _geocoder = new(() => ReverseGeocoder.TryLoad());

    public LibraryIndexer(LibraryStore store, string aiCacheDirectory)
    {
        _store = store;
        _aiCache = aiCacheDirectory;
    }

    public static bool AiAvailable => AiModels.All(ModelLocator.HasModel);

    /// <summary>The only folder whose files are read. Without it, everything the library watches.</summary>
    public string? Folder { get; init; }

    public IndexResult Run(Action<IndexProgress>? progress, CancellationToken ct)
    {
        var meta = IndexMetadata(progress, ct);
        var analysed = 0;
        var failed = 0;
        var ai = AiAvailable;
        if (ai)
        {
            (analysed, failed) = IndexAi(progress, ct);
        }

        return new IndexResult(meta, analysed, failed, ai);
    }

    // ---------- metadata ----------

    public int IndexMetadata(Action<IndexProgress>? progress, CancellationToken ct)
    {
        var total = _store.CountPending(Folder).Metadata;
        var done = 0;
        progress?.Invoke(new IndexProgress("metadata", 0, total, null));
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var batch = _store.PendingMetadata(256, Folder);
            if (batch.Count == 0)
            {
                break;
            }

            var results = new LibraryStore.Metadata[batch.Count];
            Parallel.For(0, batch.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i => results[i] = ReadMetadata(batch[i]));
            _store.SetMetadata(results);
            done += batch.Count;
            progress?.Invoke(new IndexProgress("metadata", done, Math.Max(total, done), batch[^1].Path));
        }

        return done;
    }

    private LibraryStore.Metadata ReadMetadata(PendingItem item)
    {
        long? taken = null;
        string? source = null;
        double? lat = null, lon = null;
        int width = 0, height = 0;
        double duration = 0;
        Muninn.Core.Library.TakeoutSidecar? sidecar = null;
        var fromTakeout = 0;
        var motion = false;
        Muninn.Core.Media.DeviceId? device = null;
        try
        {
            if (item.Kind == "video")
            {
                var v = MediaMetadata.ReadVideo(item.Path);
                taken = v.CreatedAt?.ToUnixTimeSeconds();
                source = v.CreatedAtSource;
                width = v.Width;
                height = v.Height;
                duration = v.Duration;
                lat = v.Gps?.Lat;
                lon = v.Gps?.Lon;
                sidecar = v.Takeout;
                device = v.Device;
                fromTakeout = (source == TakenAtSources.Takeout ? 1 : 0) | (sidecar is { HasPlace: true } && lat == sidecar.Lat && lon == sidecar.Lon ? 2 : 0);
            }
            else
            {
                var m = MediaMetadata.ReadPhoto(item.Path);
                taken = m.TakenAt?.ToUnixTimeSeconds();
                source = m.TakenAtSource;
                lat = m.Gps?.Lat;
                lon = m.Gps?.Lon;
                sidecar = m.Takeout;
                device = m.Device;
                fromTakeout = (source == TakenAtSources.Takeout ? 1 : 0) | (sidecar is { HasPlace: true } && lat == sidecar.Lat && lon == sidecar.Lon ? 2 : 0);
                (width, height) = ImageSize(item.Path);
                motion = Muninn.Core.Media.MotionPhotos.LooksLikeMotionPhoto(item.Path);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A file the tools cannot read (or an odd sidecar) stays in the library with the date of the file: one item never stops the whole index.
            Console.Error.WriteLine($"library: {Path.GetFileName(item.Path)}: metadata not read: {ex.GetType().Name}: {ex.Message}");
        }

        taken ??= Muninn.Core.Media.CaptureClock.FromUtc(DateTimeOffset.FromUnixTimeSeconds(item.Mtime)).ToUnixTimeSeconds();
        source ??= TakenAtSources.Mtime;
        string? place = null, country = null;
        if (lat is { } la && lon is { } lo && _geocoder.Value?.Find(la, lo) is { } near)
        {
            place = string.Join(", ", new[] { near.Name, near.Region, near.Country }.Where(x => !string.IsNullOrWhiteSpace(x)));
            country = near.Country;
        }

        return new LibraryStore.Metadata(
            item.Id, taken, source, width, height, duration, lat, lon, place, country,
            sidecar is null ? null : new LibraryStore.Takeout(fromTakeout, sidecar.Description, sidecar.Favourite, sidecar.People),
            motion, (device ?? Muninn.Core.Media.DeviceIdentity.FromFolder(item.Path)).Key, (device ?? Muninn.Core.Media.DeviceIdentity.FromFolder(item.Path)).Name);
    }

    private static (int W, int H) ImageSize(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            return codec is null ? (0, 0) : (codec.Info.Width, codec.Info.Height);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            return (0, 0);
        }
    }

    // ---------- CLIP and faces ----------

    private PhotoAnalyzer Analyzer => _analyzer ??= new PhotoAnalyzer(new OnnxRuntimeFactory(ComputeMode.Auto));

    private (int Analysed, int Failed) IndexAi(Action<IndexProgress>? progress, CancellationToken ct)
    {
        var cache = new AnalysisCache(_aiCache);
        var hashes = new FileHashIndex(cache.Directory_);
        var total = _store.CountPending(Folder).Ai;
        var done = 0;
        var failed = 0;
        progress?.Invoke(new IndexProgress("analysis", 0, total, null));
        if (total > 0)
        {
            // Built once, here, before the parallel loop: a model that cannot load stops the run instead of marking every photo as failed.
            _ = Analyzer;
        }

        var retryLater = new HashSet<long>();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var batch = _store.PendingAi(32, retryLater, Folder);
            if (batch.Count == 0)
            {
                break;
            }

            var raws = new PhotoRaw?[batch.Count];
            var hashOf = new string?[batch.Count];
            var passing = new bool[batch.Count];
            Exception? modelFailure = null;
            var prepared = new List<PhotoAnalyzer.Prepared>();
            var gate = new object();
            Parallel.For(0, batch.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 4), CancellationToken = ct }, i =>
            {
                try
                {
                    var hash = hashes.GetOrCompute(batch[i].Path, AnalysisCache.HashFile);
                    hashOf[i] = hash;
                    var cached = cache.TryGetPhoto(hash);
                    if (cached is not null && cached.Embedding.Length > 0)
                    {
                        raws[i] = cached;
                        return;
                    }

                    var p = Analyzer.Prepare(batch[i].Path, hash);
                    lock (gate)
                    {
                        prepared.Add(p);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"library: {Path.GetFileName(batch[i].Path)}: {ex.Message}");
                    if (IsModelFailure(ex))
                    {
                        modelFailure ??= ex;
                    }
                    else
                    {
                        passing[i] = IsPassing(batch[i].Path, ex);
                    }
                }
            });

            if (modelFailure is not null)
            {
                // the models, not the photos: stop, and leave the photos pending for the next run (a missing model keeps its own type, so the app says which)
                if (modelFailure is ModelMissingException)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(modelFailure).Throw();
                }

                throw new InvalidOperationException($"The analysis models failed: {modelFailure.Message}", modelFailure);
            }

            if (prepared.Count > 0)
            {
                Analyzer.Encode(prepared);
                foreach (var p in prepared)
                {
                    cache.PutPhoto(p.Raw);
                    var at = batch.ToList().FindIndex(b => b.Path == p.Path);
                    if (at >= 0)
                    {
                        raws[at] = p.Raw;
                    }
                }
            }

            for (var i = 0; i < batch.Count; i++)
            {
                var raw = raws[i];
                if (raw is null && passing[i])
                {
                    // the disk went away, the file is gone or locked: not the photo's fault, it stays pending
                    retryLater.Add(batch[i].Id);
                    continue;
                }

                if (raw is null)
                {
                    // a file that is still there and cannot be decoded: marked so it is not tried again until it changes
                    failed++;
                    _store.SetAnalysis(batch[i].Id, hashOf[i], null, Array.Empty<FaceInput>(), 2);
                    continue;
                }

                var faces = raw.Faces
                    .Where(f => f.Score >= 0.88f && !f.CutOff && f.W * raw.Width >= 40 && f.Embedding.Length > 0)
                    .Select(f => new FaceInput(f.X, f.Y, f.W, f.H, f.Embedding))
                    .ToList();
                _store.SetAnalysis(batch[i].Id, raw.Hash, raw.Embedding.Length > 0 ? raw.Embedding : null, faces);
            }

            hashes.Save();
            PeopleMatcher.MatchKnown(_store);
            done += batch.Count;
            progress?.Invoke(new IndexProgress("analysis", done, Math.Max(total, done), batch[^1].Path));
            if (retryLater.Count > MaxRetryLater)
            {
                // so many passing failures mean the folder or the disk is gone: stop here, the rest is done next time
                break;
            }
        }

        if (done > 0)
        {
            progress?.Invoke(new IndexProgress("people", done, done, null));
            PeopleMatcher.MatchKnown(_store);
            PeopleMatcher.ClusterNew(_store);
        }

        return (done - failed, failed);
    }

    /// <summary>How many photos may fail for a passing reason in one run before the run stops (a disk unplugged mid-way).</summary>
    internal const int MaxRetryLater = 256;

    /// <summary>A failure of the models (memory, ONNX Runtime, a native library), not of one photo.</summary>
    internal static bool IsModelFailure(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is Microsoft.ML.OnnxRuntime.OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException)
            {
                return true;
            }
        }

        return Muninn.Core.Processing.Failures.IsOutOfMemory(ex);
    }

    /// <summary>A failure that says nothing about the photo: the file is gone (the disk went away) or cannot be opened right now.</summary>
    internal static bool IsPassing(string path, Exception ex)
    {
        if (!File.Exists(path))
        {
            return true;
        }

        return ex is UnauthorizedAccessException || (ex is IOException and not EndOfStreamException);
    }

    public void Dispose()
    {
        _analyzer?.Dispose();
    }
}
