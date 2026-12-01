using Photostory.Analysis.Contract;
using Photostory.Analysis.Faces;
using Photostory.Analysis.Imaging;
using Photostory.Analysis.Quality;
using Photostory.Analysis.Runtime;

namespace Photostory.Analysis.Pipeline;

/// <summary>Computes the per-file part of the analysis (everything that does not depend on other photos).</summary>
public sealed class PhotoAnalyzer : IDisposable
{
    public const int WorkingSide = 1024;
    private readonly ClipService _clip;
    private readonly FaceService _faces;

    public PhotoAnalyzer(OnnxRuntimeFactory factory)
    {
        _clip = new ClipService(factory);
        _faces = new FaceService(factory);
    }

    public ClipService Clip => _clip;

    public FaceService Faces => _faces;

    /// <summary>CPU-side work for one photo; the CLIP tensor is filled in so the GPU can be fed in batches.</summary>
    public sealed class Prepared
    {
        public required string Path { get; init; }

        public required PhotoRaw Raw { get; init; }

        public required float[] ClipInput { get; init; }
    }

    public Prepared Prepare(string path, string hash)
    {
        var image = ImageLoader.Load(path, WorkingSide);
        var meta = MediaMetadata.ReadPhoto(path);
        var q = QualityAnalyzer.Analyze(image);
        var faces = _faces.Analyze(image);
        var focus = FocusRegionEstimator.Estimate(image, faces);
        var clipInput = new float[3 * ClipService.Size * ClipService.Size];
        ClipService.Preprocess(image, clipInput);

        var raw = new PhotoRaw
        {
            Hash = hash,
            Width = image.OriginalWidth > 0 ? image.OriginalWidth : image.Width,
            Height = image.OriginalHeight > 0 ? image.OriginalHeight : image.Height,
            TakenAt = meta.TakenAt,
            TakenAtSource = meta.TakenAtSource,
            Gps = meta.Gps,
            Sharpness = Math.Round(q.Sharpness, 4),
            SharpnessRaw = Math.Round(q.SharpnessRaw, 2),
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

        var (embs, aes) = _clip.Encode(flat, batch.Count);
        for (var i = 0; i < batch.Count; i++)
        {
            var raw = batch[i].Raw;
            raw.Embedding = embs[i];
            raw.Aesthetic = Math.Round(aes[i], 3);
        }
    }

    public void Dispose()
    {
        _clip.Dispose();
        _faces.Dispose();
    }
}
