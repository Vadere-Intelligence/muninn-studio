using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Grouping;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Video;

namespace Muninn.Analysis.Pipeline;

public sealed class AnalysisOptions
{
    public ComputeMode Mode { get; set; } = ComputeMode.Auto;

    public string? CacheDirectory { get; set; }

    public bool UseCache { get; set; } = true;

    public int Parallelism { get; set; } = Math.Max(2, Environment.ProcessorCount - 4);

    public int ClipBatch { get; set; } = 16;

    public bool SkipVideos { get; set; }

    public double FaceClusterSimilarity { get; set; } = 0.45;

    public DuplicateGrouper.Thresholds Duplicates { get; set; } = new();

    /// <summary>
    /// The clocks of the devices of the film (several phones): capture times are put right before the chapters and the duplicate check look at them, and a same-moment
    /// group of two devices is named for it. Null (or empty) for a film from one device.
    /// </summary>
    public Muninn.Core.Media.DeviceClockSet? DeviceClocks { get; set; }
}

/// <summary>Progress of <see cref="LibraryAnalyzer.Analyze"/>: stage id (hashing, photos, people, duplicates, videos, places), items done, items in the stage, and the file being worked on.</summary>
public sealed record AnalysisProgress(string Stage, int Done, int Total, string? Current);

/// <summary>Analyses a media folder end to end and produces the <see cref="AnalysisDocument"/>.</summary>
public sealed class LibraryAnalyzer : IDisposable
{
    private readonly AnalysisOptions _options;
    private readonly OnnxRuntimeFactory _factory;
    private readonly AnalysisCache _cache;
    private PhotoAnalyzer? _photoAnalyzer;
    private VideoAnalyzer? _videoAnalyzer;
    private readonly object _runGate = new();
    private bool _disposed;

    public LibraryAnalyzer(AnalysisOptions? options = null)
    {
        _options = options ?? new AnalysisOptions();
        _factory = new OnnxRuntimeFactory(_options.Mode);
        _cache = new AnalysisCache(_options.CacheDirectory);
    }

    public OnnxRuntimeFactory Factory => _factory;

    public Action<string>? Log { get; set; }

    /// <summary>Structured progress for a UI (optional).</summary>
    public Action<AnalysisProgress>? Progress { get; set; }

    /// <summary>Checked between work items; cancels the analysis with an <see cref="OperationCanceledException"/>.</summary>
    public CancellationToken CancellationToken { get; set; }

    private PhotoAnalyzer Photos => _photoAnalyzer ??= new PhotoAnalyzer(_factory);

    public static readonly string[] VideoExtensions = { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".webm", ".mts", ".m2ts", ".3gp" };

    public AnalysisDocument Analyze(string mediaDir)
    {
        // Dispose waits on this lock, so the models are never released while a run still has threads inside them.
        lock (_runGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return AnalyzeCore(mediaDir);
        }
    }

    private AnalysisDocument AnalyzeCore(string mediaDir)
    {
        var sw = Stopwatch.StartNew();
        var root = Path.GetFullPath(mediaDir);
        // Same walk as the library and "new film": unreadable subfolders, hidden entries and folder links are skipped.
        var files = Muninn.Core.Media.MediaProbe.EnumerateFolder(root)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
        var photoFiles = files.Where(ImageLoader.IsPhoto).ToList();
        var videoFiles = _options.SkipVideos ? new List<string>() : files.Where(f => VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        Log?.Invoke($"{photoFiles.Count} photos, {videoFiles.Count} videos in {root}");

        var doc = new AnalysisDocument { MediaRoot = root };
        var lap = Stopwatch.StartNew();
        void Lap(string stage)
        {
            doc.Stats.StageSeconds[stage] = Math.Round(lap.Elapsed.TotalSeconds, 2);
            lap.Restart();
        }

        var errors = new ConcurrentBag<string>();

        // 1. hashes
        var hashes = new ConcurrentDictionary<string, string>();
        var hashTotal = photoFiles.Count + videoFiles.Count;
        var hashed = 0;
        var hashIndex = new FileHashIndex(_cache.Directory_);
        Progress?.Invoke(new AnalysisProgress("hashing", 0, hashTotal, null));
        Parallel.ForEach(photoFiles.Concat(videoFiles), new ParallelOptions { MaxDegreeOfParallelism = _options.Parallelism, CancellationToken = CancellationToken }, f =>
        {
            try
            {
                hashes[f] = hashIndex.GetOrCompute(f, AnalysisCache.HashFile);
            }
            catch (Exception ex)
            {
                errors.Add($"{f}: hashing failed: {ex.Message}");
            }

            var n = Interlocked.Increment(ref hashed);
            if (n % 8 == 0 || n == hashTotal)
            {
                Progress?.Invoke(new AnalysisProgress("hashing", n, hashTotal, f));
            }
        });

        hashIndex.Save();
        Lap("hashing");
        var (hashHits, hashMisses) = hashIndex.Counters;
        Log?.Invoke($"hashing: {hashHits} known by size and date, {hashMisses} read");

        // 2. photos
        var raws = new Dictionary<string, PhotoRaw>();
        var todo = new List<string>();
        var lookups = new ConcurrentDictionary<string, PhotoRaw?>();
        var candidates = photoFiles.Where(hashes.ContainsKey).ToList();
        if (_options.UseCache)
        {
            // parsing thousands of small JSON files (768 floats each) is CPU work: do it on all cores
            Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = _options.Parallelism, CancellationToken = CancellationToken }, f =>
            {
                lookups[f] = _cache.TryGetPhoto(hashes[f]);
            });
        }

        foreach (var f in candidates)
        {
            if (lookups.TryGetValue(f, out var cached) && cached != null)
            {
                raws[f] = cached;
            }
            else
            {
                todo.Add(f);
            }
        }

        Log?.Invoke($"photos: {raws.Count} cached, {todo.Count} to analyse on {_factory.DeviceDescription}");
        var analysed = 0;
        if (todo.Count > 0)
        {
            _ = Photos; // create the models once, before the parallel loop
        }

        Lap("cacheAndModels");
        var swPhotos = Stopwatch.StartNew(); // steady-state throughput: model loading excluded

        Progress?.Invoke(new AnalysisProgress("photos", 0, todo.Count, null));
        if (todo.Count > 0)
        {
            RunPhotoPipeline(
                todo,
                f => Photos.Prepare(f, hashes[f]),
                (f, ex) =>
                {
                    errors.Add($"{f}: {ex.Message}");
                    Interlocked.Increment(ref analysed);
                },
                batch =>
                {
                    Photos.Encode(batch);
                    foreach (var p in batch)
                    {
                        raws[p.Path] = p.Raw;
                        _cache.PutPhoto(p.Raw);
                    }

                    var n = Interlocked.Add(ref analysed, batch.Count);
                    Progress?.Invoke(new AnalysisProgress("photos", n, todo.Count, batch[^1].Path));
                    if (n % 256 < batch.Count)
                    {
                        Log?.Invoke($"  photos {n}/{todo.Count}");
                    }
                });
        }

        swPhotos.Stop();
        Lap("photos");
        if (todo.Count > 0)
        {
            Log?.Invoke("photo stage, summed over threads: " + Photos.TakeTimings());
        }

        doc.Stats.PhotosPerSecond = todo.Count > 0 ? Math.Round(todo.Count / swPhotos.Elapsed.TotalSeconds, 2) : 0;

        // 3. build entries (tags are recomputed from the cached embedding so label edits never need re-analysis)
        // clip_tags.json is optional: without it photos are analysed and chosen as usual, just with no tags.
        var tagger = ModelLocator.HasModel("clip_tags.json") ? new TagClassifier() : null;
        var usedIds = new HashSet<string>();
        var rawById = new Dictionary<string, PhotoRaw>();
        foreach (var f in photoFiles.Where(raws.ContainsKey))
        {
            var r = raws[f];
            var id = "p" + r.Hash[..10];
            var n = 2;
            while (!usedIds.Add(id))
            {
                id = "p" + r.Hash[..10] + "-" + n++;
            }

            var entry = new PhotoEntry
            {
                Id = id,
                Path = f,
                Hash = r.Hash,
                Width = r.Width,
                Height = r.Height,
                TakenAt = ResolveTakenAt(r, f),
                TakenAtSource = r.TakenAtSource,
                Gps = r.Gps,
                Favourite = r.Favourite,
                Description = r.Description,
                People = r.People,
                Sharpness = r.Sharpness,
                SharpnessRaw = r.SharpnessRaw,
                Damaged = r.Damaged,
                Exposure = new ExposureDto { Score = r.ExposureScore, MeanLuma = r.MeanLuma, ClippedDark = r.ClippedDark, ClippedBright = r.ClippedBright },
                Noise = r.Noise,
                Aesthetic = r.Aesthetic,
                Quality = Selection.Composite(r.Sharpness, r.Aesthetic, r.ExposureScore, r.Noise),
                Tags = tagger?.Classify(r.Embedding) ?? new List<TagScore>(),
                Embedding = r.Embedding,
                FocusRegion = r.Focus,
                Faces = r.Faces.Select(fc => new FaceDto
                {
                    Box = new Rect { X = Math.Round(fc.X, 4), Y = Math.Round(fc.Y, 4), W = Math.Round(fc.W, 4), H = Math.Round(fc.H, 4) },
                    Score = Math.Round(fc.Score, 3),
                    EyesClosed = fc.EyesClosed,
                    EyeOpenness = fc.EyeOpenness,
                    CutOff = fc.CutOff,
                }).ToList(),
            };
            doc.Photos.Add(entry);
            rawById[id] = r;
        }

        // 4. people
        CancellationToken.ThrowIfCancellationRequested();
        Progress?.Invoke(new AnalysisProgress("people", 0, 1, null));
        ClusterPeople(doc, rawById);

        Lap("people");

        // 4b. several devices: their times put right (the files keep theirs), so the same moment on two phones is the same moment here
        var deviceOf = ApplyDeviceClocks(doc.Photos);

        // 5. duplicates
        Progress?.Invoke(new AnalysisProgress("duplicates", 0, 1, null));
        var dupItems = doc.Photos.Select(p => new DupItem(p.Id, rawById[p.Id].PHash, rawById[p.Id].DHash, rawById[p.Id].Embedding, DupTime(p.TakenAt, p.TakenAtSource))).ToList();
        var groups = DuplicateGrouper.Group(dupItems, _options.Duplicates);
        var photoIndex = doc.Photos.ToDictionary(p => p.Id);
        var gi = 1;
        foreach (var g in groups)
        {
            var members = g.Members.Select(i => doc.Photos[i]).ToList();
            var best = members.OrderByDescending(Selection.GroupScore).ThenByDescending(m => m.Quality).First();
            var gid = $"g{gi++}";
            var kind = g.Kind == "burst" && members.Select(m => deviceOf.GetValueOrDefault(m.Id)).Where(d => d is not null).Distinct().Count() > 1 ? Muninn.Core.Directing.ExcludedReasons.BurstOtherDevice : g.Kind;
            foreach (var m in members)
            {
                m.DuplicateGroupId = gid;
                m.IsBestInGroup = m.Id == best.Id;
            }

            var others = members.Where(m => m.Id != best.Id).ToList();
            doc.Groups.Add(new GroupDto
            {
                Id = gid,
                Kind = kind,
                MediaIds = members.Select(m => m.Id).ToList(),
                BestId = best.Id,
                Explanation = Selection.Describe(best, others),
            });
        }

        Selection.Decide(doc.Photos, doc.Groups);
        Lap("duplicates");

        // 6. videos
        if (videoFiles.Count > 0)
        {
            _videoAnalyzer ??= new VideoAnalyzer(Photos, _factory) { Log = Log };
            var videoDone = 0;
            var videoList = videoFiles.Where(hashes.ContainsKey).ToList();
            var results = new VideoEntry?[videoList.Count];
            Progress?.Invoke(new AnalysisProgress("videos", 0, videoList.Count, null));
            // a few videos at once: each one already spreads its frame work over the cores, but the decoders and the GPU have idle gaps between passes
            Parallel.For(0, videoList.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(2, _options.Parallelism), CancellationToken = CancellationToken }, idx =>
            {
                var f = videoList[idx];
                try
                {
                    var cached = _options.UseCache ? _cache.TryGetVideo(hashes[f]) : null;
                    if (cached == null)
                    {
                        cached = _videoAnalyzer.Analyze(f, hashes[f], CancellationToken);
                        _cache.PutVideo(cached);
                    }

                    cached.Path = f;
                    results[idx] = cached;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors.Add($"{f}: {ex.Message}");
                }

                Progress?.Invoke(new AnalysisProgress("videos", Interlocked.Increment(ref videoDone), videoList.Count, f));
            });
            doc.Videos.AddRange(results.OfType<VideoEntry>());
            UniqueVideoIds(doc.Videos);
            ApplyDeviceClocks(doc.Videos);
        }

        Lap("videos");
        Progress?.Invoke(new AnalysisProgress("places", 0, 1, null));

        // 7. town names (offline GeoNames; resolved here, not cached, so installing the data later takes effect without re-analysing)
        ResolveTowns(doc);

        // 7b. places + chapters
        var located = doc.Photos.Where(p => p.Gps != null).Select(p => (p.Id, p.Gps!))
            .Concat(doc.Videos.Where(v => v.Gps != null).Select(v => (v.Id, v.Gps!))).ToList();
        var places = ChapterPlanner.AssignPlaces(located);
        foreach (var p in doc.Photos)
        {
            if (places.TryGetValue(p.Id, out var pl))
            {
                p.PlaceId = pl;
            }
        }

        var chapterItems = doc.Photos.Where(p => p.Include)
            .Select(p => new ChapterPlanner.Item(p.Id, p.TakenAt, p.Gps, p.Tags, p.PlaceId, p.TakenAtSource != TakenAtSources.Mtime, p.Place?.Name))
            .Concat(doc.Videos.Select(v => new ChapterPlanner.Item(v.Id, v.TakenAt, v.Gps, v.Tags.Select(t => new TagScore { Label = t, Score = 1 }).ToList(), places.GetValueOrDefault(v.Id), v.TakenAtSource != TakenAtSources.Mtime, v.Place?.Name)))
            .ToList();
        doc.SuggestedChapters = ChapterPlanner.Plan(chapterItems);

        Lap("places");
        sw.Stop();
        doc.Stats.Photos = doc.Photos.Count;
        doc.Stats.Videos = doc.Videos.Count;
        doc.Stats.PhotosIncluded = doc.Photos.Count(p => p.Include);
        doc.Stats.Failed = errors.Count;
        doc.Stats.Errors = errors.OrderBy(e => e).ToList();
        doc.Stats.ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2);
        doc.Stats.Device = _factory.DeviceDescription + (_factory.CudaUnavailableReason != null ? $" (CUDA unavailable: {_factory.CudaUnavailableReason})" : string.Empty);
        return doc;
    }

    /// <summary>
    /// Puts the capture time of every photo (or video) on the film's clock using the clock of the device that took it. Returns the device of each entry by id;
    /// empty when the film has no device clocks (the files are then not even opened).
    /// </summary>
    private Dictionary<string, string> ApplyDeviceClocks(IEnumerable<PhotoEntry> photos)
    {
        return ApplyDeviceClocks(photos.Select(p => (p.Id, p.Path, p.TakenAtSource, (Func<DateTimeOffset?>)(() => p.TakenAt), (Action<DateTimeOffset?>)(t => p.TakenAt = t))));
    }

    private Dictionary<string, string> ApplyDeviceClocks(IEnumerable<VideoEntry> videos)
    {
        return ApplyDeviceClocks(videos.Select(v => (v.Id, v.Path, v.TakenAtSource, (Func<DateTimeOffset?>)(() => v.TakenAt), (Action<DateTimeOffset?>)(t => v.TakenAt = t))));
    }

    private Dictionary<string, string> ApplyDeviceClocks(IEnumerable<(string Id, string Path, string Source, Func<DateTimeOffset?> Get, Action<DateTimeOffset?> Set)> entries)
    {
        var devices = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_options.DeviceClocks is not { All.Count: > 0 } clocks)
        {
            return devices;
        }

        var list = entries.ToList();
        var keys = new string[list.Count];
        System.Threading.Tasks.Parallel.For(0, list.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, _options.Parallelism), CancellationToken = CancellationToken }, i =>
        {
            keys[i] = clocks.KeyOf(list[i].Path, f => MediaMetadata.ReadDevice(f).Key);
        });
        for (var i = 0; i < list.Count; i++)
        {
            devices[list[i].Id] = keys[i];
            // a date taken from the file's modification time is not a capture time: it stays as it is
            if (list[i].Source != TakenAtSources.Mtime)
            {
                list[i].Set(clocks.Correct(keys[i], list[i].Get()));
            }
        }

        return devices;
    }

    /// <summary>
    /// Two files with the same content hash (a copy of a video) get the same base id: the later ones get the "-2", "-3" suffix the photos get, so
    /// ids stay unique for the chapters and everything that looks a video up by id (BE-20).
    /// </summary>
    internal static void UniqueVideoIds(IReadOnlyList<VideoEntry> videos)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in videos)
        {
            var baseId = v.Id;
            var id = baseId;
            var n = 2;
            while (!used.Add(id))
            {
                id = baseId + "-" + n++;
            }

            v.Id = id;
        }
    }

    /// <summary>
    /// The capture date of a cached photo. A date taken from the file's modification time is not stored in the cache (it changes when the file is
    /// touched or copied): it is read from the file now (BE-18). Dates from EXIF come from the cache as they are.
    /// </summary>
    internal static DateTimeOffset? ResolveTakenAt(PhotoRaw raw, string path)
    {
        if (raw.TakenAtSource != TakenAtSources.Mtime || !File.Exists(path))
        {
            return raw.TakenAt;
        }

        try
        {
            // the file time is UTC: on the capture clock (wall clock) like every other date
            return Muninn.Core.Media.CaptureClock.FromUtc(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return raw.TakenAt;
        }
    }

    /// <summary>
    /// The time the duplicate grouper may use for bursts. A photo without a real capture date (file time only) has none: otherwise every copy made
    /// in the same minute would look like a burst (BE-09).
    /// </summary>
    internal static DateTimeOffset? DupTime(DateTimeOffset? takenAt, string source)
    {
        return source == TakenAtSources.Mtime ? null : takenAt;
    }

    private void ResolveTowns(AnalysisDocument doc)
    {
        var located = doc.Photos.Count(p => p.Gps != null) + doc.Videos.Count(v => v.Gps != null);
        if (located == 0)
        {
            return;
        }

        var geocoder = Places.ReverseGeocoder.TryLoad();
        if (geocoder is null)
        {
            Log?.Invoke($"warning: GeoNames data not found in {Places.ReverseGeocoder.DataDirectory()}; town names are skipped (run tools/export-models/setup_models.sh)");
            return;
        }

        PlaceDto? Resolve(Gps? gps)
        {
            var hit = gps is null ? null : geocoder.Find(gps.Lat, gps.Lon);
            return hit is null ? null : new PlaceDto { Name = hit.Name, Region = hit.Region, Country = hit.CountryCode, CountryName = hit.Country };
        }

        foreach (var p in doc.Photos)
        {
            p.Place = Resolve(p.Gps);
        }

        foreach (var v in doc.Videos)
        {
            v.Place = Resolve(v.Gps);
        }
    }

    private void ClusterPeople(AnalysisDocument doc, Dictionary<string, PhotoRaw> rawById)
    {
        var faceRefs = new List<(PhotoEntry photo, int index, RawFace raw)>();
        foreach (var p in doc.Photos)
        {
            var raw = rawById[p.Id];
            for (var i = 0; i < raw.Faces.Count; i++)
            {
                var f = raw.Faces[i];
                // Only decent faces define identity: confident, not cut off, not tiny.
                if (f.Score >= 0.88f && !f.CutOff && f.W * raw.Width >= 40 && f.Embedding.Length > 0)
                {
                    faceRefs.Add((p, i, f));
                }
            }
        }

        var labels = FaceClustering.Cluster(faceRefs.Select(f => f.raw.Embedding).ToList(), _options.FaceClusterSimilarity);
        var perCluster = new Dictionary<int, List<int>>();
        for (var i = 0; i < labels.Length; i++)
        {
            if (!perCluster.TryGetValue(labels[i], out var l))
            {
                l = new List<int>();
                perCluster[labels[i]] = l;
            }

            l.Add(i);
        }

        foreach (var (cluster, members) in perCluster.OrderByDescending(kv => kv.Value.Count))
        {
            var id = "person" + (cluster + 1);
            foreach (var m in members)
            {
                faceRefs[m].photo.Faces[faceRefs[m].index].PersonId = id;
            }

            // avatar: biggest, most confident face
            var sample = members.OrderByDescending(m => faceRefs[m].raw.Score * faceRefs[m].raw.W).First();
            doc.People.Add(new PersonDto
            {
                Id = id,
                FaceCount = members.Count,
                PhotoCount = members.Select(m => faceRefs[m].photo.Id).Distinct().Count(),
                SampleFaceRef = new FaceRef { MediaId = faceRefs[sample].photo.Id, FaceIndex = faceRefs[sample].index },
            });
        }
    }

    public void Dispose()
    {
        lock (_runGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _videoAnalyzer?.Dispose();
            _photoAnalyzer?.Dispose();
        }
    }

    /// <summary>
    /// Decoding and the small models (CPU threads) feed the CLIP/aesthetic model (GPU) through a bounded channel: the GPU never waits for a
    /// chunk to finish and memory is capped at Parallelism photos being decoded plus the queue (each queued photo holds one 224x224 tensor).
    /// Never returns (or throws) while a worker thread is still inside <paramref name="prepare"/>: on cancellation or when
    /// <paramref name="processBatch"/> throws, the workers are stopped and awaited first, so the caller can dispose the models safely (BE-02).
    /// </summary>
    internal void RunPhotoPipeline(
        IReadOnlyList<string> todo,
        Func<string, PhotoAnalyzer.Prepared> prepare,
        Action<string, Exception> onPrepareFailed,
        Action<List<PhotoAnalyzer.Prepared>> processBatch)
    {
        var queue = Channel.CreateBounded<PhotoAnalyzer.Prepared>(new BoundedChannelOptions(Math.Max(_options.ClipBatch * 2, 32))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var token = stop.Token;
        var producer = Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = _options.Parallelism, CancellationToken = token }, f =>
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
            var batch = new List<PhotoAnalyzer.Prepared>(_options.ClipBatch);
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
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken))
                {
                    wait.CancelAfter(batch.Count > 0 ? 250 : Timeout.Infinite);
                    try
                    {
                        more = reader.WaitToReadAsync(wait.Token).AsTask().GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException) when (!CancellationToken.IsCancellationRequested)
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
                    if (batch.Count >= _options.ClipBatch)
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
