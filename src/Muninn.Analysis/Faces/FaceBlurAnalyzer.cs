using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Core.Faces;
using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Analysis.Faces;

/// <summary>
/// Finds and follows the faces of a video scene or a photo for «Difuminar caras»: YuNet on sampled frames (a low threshold, because a face that is missed is
/// worse than a false alarm that the user can remove), an SFace embedding of each reliable face, then <see cref="FaceIdentityTracker"/> links them into tracks
/// and people. Results are cached by file hash, so a scene analysed once never costs again.
/// </summary>
public sealed class FaceBlurAnalyzer : IDisposable
{
    /// <summary>Frames per second that are looked at (a face moves little in 0.2 s; the tracker predicts and the baker interpolates between them).</summary>
    public const double Fps = 5;

    /// <summary>Width of the frames the detector sees: faces in a wide shot are small.</summary>
    public const int FrameWidth = 800;

    /// <summary>Detector threshold: lower than the usual 0.85 so that blurred, turned or far faces are caught too.</summary>
    public const float MinScore = 0.55f;

    private const string CacheVersion = "fb1";
    private const int ThumbSize = 112;

    private readonly FaceService _faces;

    public FaceBlurAnalyzer(OnnxRuntimeFactory? factory = null)
    {
        _faces = new FaceService(factory ?? new OnnxRuntimeFactory(ComputeMode.Auto));
    }

    public void Dispose()
    {
        _faces.Dispose();
    }

    /// <summary>The faces of one frame, as detections for the tracker.</summary>
    public List<FaceDetection> Detect(RgbImage image)
    {
        var result = new List<FaceDetection>();
        foreach (var d in _faces.Detect(image, MinScore))
        {
            float[]? embedding = null;
            var reliable = d.Score >= 0.7f && d.W * image.Width >= 36;
            if (reliable)
            {
                embedding = _faces.Embed(FaceService.Align(image, d.Landmarks));
            }

            result.Add(new FaceDetection(d.X + (d.W / 2), d.Y + (d.H / 2), d.W, d.H, d.Score, embedding, reliable));
        }

        return result;
    }

    /// <summary>The faces of a stretch of a video (source seconds <paramref name="from"/> .. <paramref name="from"/> + <paramref name="seconds"/>), tracked.</summary>
    public async Task<FaceAnalysisData> AnalyzeVideoAsync(string source, int width, int height, double from, double seconds, string? cacheDir, CancellationToken ct = default, Action<double>? progress = null)
    {
        var key = CacheKey(source, from, seconds);
        if (Load(cacheDir, key) is { } cached)
        {
            return cached;
        }

        var frames = new List<FaceFrame>();
        var total = Math.Max(1, (int)Math.Ceiling(seconds * Fps));
        await FrameReader.ForEachAsync(source, from, seconds, Fps, width, height, ct, (index, frame) =>
        {
            ct.ThrowIfCancellationRequested();
            var image = new RgbImage(frame.Width, frame.Height, frame.Rgb);
            frames.Add(new FaceFrame(from + (index / Fps), Detect(image)));
            progress?.Invoke(Math.Min(1, (index + 1.0) / total));
        }, FrameWidth).ConfigureAwait(false);
        var aspect = (double)width / Math.Max(1, height);
        var analysis = FaceIdentityTracker.Run(frames, aspect, from, seconds);
        Save(cacheDir, key, analysis);
        return analysis;
    }

    /// <summary>The faces of a photo (one frame: every face is a person's track of a single key).</summary>
    public FaceAnalysisData AnalyzePhoto(string path, string? cacheDir)
    {
        var key = CacheKey(path, 0, 0);
        if (Load(cacheDir, key) is { } cached)
        {
            return cached;
        }

        var image = ImageLoader.Load(path, 1600);
        var detections = Detect(image);
        var analysis = FaceIdentityTracker.Run(new[] { new FaceFrame(0, detections) }, (double)image.Width / Math.Max(1, image.Height), 0, 0, new FaceTrackerOptions { MinSightings = 1 });
        Save(cacheDir, key, analysis);
        return analysis;
    }

    /// <summary>JPEG thumbnails (a square around the face) of the given people, keyed by person id; a person whose picture cannot be read is left out.</summary>
    public async Task<Dictionary<string, byte[]>> ThumbnailsAsync(string source, bool video, IReadOnlyList<(string Id, FaceKey Face)> faces, int sourceWidth, int sourceHeight, CancellationToken ct = default)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        RgbImage? still = null;
        if (!video)
        {
            still = ImageLoader.Load(source, 1600);
        }

        foreach (var (id, face) in faces)
        {
            try
            {
                var image = still;
                if (video)
                {
                    var read = await FrameReader.ReadAsync(source, Math.Max(0, face.T), 0.25, 8, sourceWidth, sourceHeight, ct, FrameWidth).ConfigureAwait(false);
                    image = new RgbImage(read[0].Width, read[0].Height, read[0].Rgb);
                }

                if (image is not null)
                {
                    result[id] = ImageLoader.EncodeJpeg(CropSquare(image, face, ThumbSize), 82);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
            {
                // No thumbnail for this one: the list shows a plain placeholder.
            }
        }

        return result;
    }

    /// <summary>A square crop around a face (with room around it) scaled to <paramref name="size"/>.</summary>
    public static RgbImage CropSquare(RgbImage image, FaceKey face, int size)
    {
        var side = Math.Max(face.W * image.Width, face.H * image.Height) * 1.7;
        var cx = face.X * image.Width;
        var cy = face.Y * image.Height;
        var s = (int)Math.Clamp(Math.Round(side), 8, Math.Min(image.Width, image.Height));
        var x0 = (int)Math.Clamp(Math.Round(cx - (s / 2.0)), 0, image.Width - s);
        var y0 = (int)Math.Clamp(Math.Round(cy - (s / 2.0)), 0, image.Height - s);
        var data = new byte[s * s * 3];
        for (var y = 0; y < s; y++)
        {
            Buffer.BlockCopy(image.Data, (((y0 + y) * image.Width) + x0) * 3, data, y * s * 3, s * 3);
        }

        var crop = new RgbImage(s, s, data);
        return s == size ? crop : crop.ResizeArea(size, size);
    }

    /// <summary>Cache key of an analysis: the file's content hash and the stretch.</summary>
    public static string CacheKey(string source, double from, double seconds)
    {
        var raw = string.Create(CultureInfo.InvariantCulture, $"{CacheVersion}|{AnalysisCache.HashVideo(source)}|{from:F3}|{seconds:F3}|{Fps}|{FrameWidth}|{MinScore}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..24];
    }

    private static string? PathOf(string? cacheDir, string key)
    {
        return cacheDir is null ? null : Path.Combine(cacheDir, "face-analysis", key + ".json");
    }

    private static FaceAnalysisData? Load(string? cacheDir, string key)
    {
        try
        {
            var path = PathOf(cacheDir, key);
            return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<FaceAnalysisData>(File.ReadAllText(path), ProjectJson.Options) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Save(string? cacheDir, string key, FaceAnalysisData analysis)
    {
        try
        {
            var path = PathOf(cacheDir, key);
            if (path is null)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partial = Muninn.Core.Processing.CacheFile.TempPath(path);
            File.WriteAllText(partial, JsonSerializer.Serialize(analysis, ProjectJson.Options));
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be written only costs time next time.
        }
    }
}
