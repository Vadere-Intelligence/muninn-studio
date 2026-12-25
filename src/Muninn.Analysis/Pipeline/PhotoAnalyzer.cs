using Muninn.Analysis.Contract;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Quality;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Pipeline;

/// <summary>Computes the per-file part of the analysis (everything that does not depend on other photos).</summary>
public sealed class PhotoAnalyzer : IDisposable
{
    public const int WorkingSide = 1024;
    private readonly ClipService? _clip;
    private readonly FaceService? _faces;

    /// <param name="framingOnly">Only what the framing of a photo needs (faces, subject, sharpness): the CLIP model, over a gigabyte, is not loaded and <see cref="Encode"/> cannot be used.</param>
    public PhotoAnalyzer(OnnxRuntimeFactory factory, bool framingOnly = false, int clipThreads = 0)
    {
        _clip = framingOnly ? null : new ClipService(factory, clipThreads);
        // The face models are optional (the in-app downloader fetches them): without them photos are analysed with no faces.
        _faces = FaceService.ModelsInstalled ? new FaceService(factory) : null;
    }

    public ClipService Clip => _clip ?? throw new InvalidOperationException("This analyzer was made for the framing only.");

    /// <summary>The face models, or null when they are not installed.</summary>
    public FaceService? Faces => _faces;

    /// <summary>CPU-side work for one photo; the CLIP tensor is filled in so the GPU can be fed in batches.</summary>
    public sealed class Prepared
    {
        public required string Path { get; init; }

        public required PhotoRaw Raw { get; init; }

        public required float[] ClipInput { get; init; }
    }

    /// <summary>Thread-seconds spent in each part of <see cref="Prepare"/> and <see cref="Encode"/> since the last <see cref="TakeTimings"/> (profiling aid).</summary>
    private readonly long[] _ticks = new long[7];
    private static readonly string[] TimingNames = { "decode", "metadata", "quality", "faces", "focus", "clip-preprocess", "clip-encode" };

    private static long Now() => System.Diagnostics.Stopwatch.GetTimestamp();

    private void Add(int slot, long since) => Interlocked.Add(ref _ticks[slot], Now() - since);

    /// <summary>Summary like "decode 12.3 s, faces 8.1 s ..." (summed over all threads) and resets the counters.</summary>
    public string TakeTimings()
    {
        var parts = new List<string>();
        for (var i = 0; i < _ticks.Length; i++)
        {
            var seconds = (double)Interlocked.Exchange(ref _ticks[i], 0) / System.Diagnostics.Stopwatch.Frequency;
            parts.Add($"{TimingNames[i]} {seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s");
        }

        return string.Join(", ", parts);
    }

    public Prepared Prepare(string path, string hash)
    {
        var t = Now();
        var image = ImageLoader.Load(path, WorkingSide);
        Add(0, t);
        t = Now();
        var meta = MediaMetadata.ReadPhoto(path);
        Add(1, t);
        t = Now();
        var q = QualityAnalyzer.Analyze(image);
        Add(2, t);
        t = Now();
        var faces = _faces?.Analyze(image) ?? new List<DetectedFace>();
        Add(3, t);
        t = Now();
        var focus = FocusRegionEstimator.Estimate(image, faces);
        Add(4, t);
        t = Now();
        var clipInput = Array.Empty<float>();
        if (_clip is not null)
        {
            clipInput = new float[3 * ClipService.Size * ClipService.Size];
            ClipService.Preprocess(image, clipInput);
        }

        Add(5, t);

        var raw = new PhotoRaw
        {
            Hash = hash,
            Width = image.OriginalWidth > 0 ? image.OriginalWidth : image.Width,
            Height = image.OriginalHeight > 0 ? image.OriginalHeight : image.Height,
            // the file time is not a property of the picture and changes with copies: it is resolved from the file whenever an entry is built (BE-18)
            TakenAt = meta.TakenAtSource == TakenAtSources.Mtime ? null : meta.TakenAt,
            TakenAtSource = meta.TakenAtSource,
            Gps = meta.Gps,
            Favourite = meta.Takeout?.Favourite ?? false,
            Description = meta.Takeout?.Description,
            People = meta.Takeout?.People.ToList() ?? new List<string>(),
            Sharpness = Math.Round(q.Sharpness, 4),
            SharpnessRaw = Math.Round(q.SharpnessRaw, 2),
            Damaged = image.Damaged,
            ExposureScore = Math.Round(q.ExposureScore, 4),
            MeanLuma = Math.Round(q.MeanLuma, 1),
            ClippedDark = Math.Round(q.ClippedDark, 4),
            ClippedBright = Math.Round(q.ClippedBright, 4),
            Noise = Math.Round(q.Noise, 4),
            PHash = PerceptualHash.PHash(image),
            DHash = PerceptualHash.DHash(image),
            Faces = faces.Select(f => new RawFace
            {
                X = f.X, Y = f.Y, W = f.W, H = f.H, Score = f.Score, Landmarks = f.Landmarks, Embedding = f.Embedding,
                EyeOpenness = Math.Round(f.EyeOpenness, 3), EyesClosed = f.EyesClosed, CutOff = f.CutOff,
            }).ToList(),
            Focus = new FocusRegionDto { X = focus.X, Y = focus.Y, W = focus.W, H = focus.H, Source = focus.Source },
        };
        return new Prepared { Path = path, Raw = raw, ClipInput = clipInput };
    }

    /// <summary>GPU stage: embeddings, aesthetic score and zero-shot tags for a batch of prepared photos.</summary>
    public void Encode(IReadOnlyList<Prepared> batch)
    {
        var plane = 3 * ClipService.Size * ClipService.Size;
        var flat = new float[plane * batch.Count];
        for (var i = 0; i < batch.Count; i++)
        {
            Array.Copy(batch[i].ClipInput, 0, flat, i * plane, plane);
        }

        var t = Now();
        var (embs, aes) = Clip.Encode(flat, batch.Count);
        Add(6, t);
        for (var i = 0; i < batch.Count; i++)
        {
            var raw = batch[i].Raw;
            raw.Embedding = embs[i];
            raw.Aesthetic = Math.Round(aes[i], 3);
        }
    }

    public void Dispose()
    {
        _clip?.Dispose();
        _faces?.Dispose();
    }
}
