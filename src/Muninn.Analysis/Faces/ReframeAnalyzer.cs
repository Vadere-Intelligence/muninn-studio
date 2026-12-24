using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Core.Faces;
using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Analysis.Faces;

/// <summary>
/// Where the subject of a video scene is, moment by moment, for a smart crop: faces first (the biggest ones weigh most), the centre of the motion when there
/// are none. The positions go through <see cref="ReframePath"/> so the crop window glides instead of jumping.
/// </summary>
public sealed class ReframeAnalyzer
{
    /// <summary>Samples per second.</summary>
    public const double Fps = 4;

    /// <summary>Width of the frames the detector sees.</summary>
    public const int FrameWidth = 640;

    private const string CacheVersion = "rf1";
    private const int GridW = 48;
    private const int GridH = 27;

    private readonly FaceService _faces;

    public ReframeAnalyzer(FaceService faces)
    {
        _faces = faces;
    }

    /// <summary>The crop window path of a scene for a film of <paramref name="outputAspect"/> (width over height), from source seconds <paramref name="from"/> for <paramref name="seconds"/>.</summary>
    public async Task<ReframeSpec> AnalyzeVideoAsync(string source, int width, int height, double from, double seconds, double outputAspect, string? cacheDir, CancellationToken ct = default)
    {
        var aspect = (double)width / Math.Max(1, height);
        var horizontal = aspect > outputAspect;
        var crop = horizontal ? outputAspect / aspect : aspect / outputAspect;
        var key = CacheKey(source, from, seconds, horizontal, crop);
        if (Load(cacheDir, key) is { } cached)
        {
            return Path(cached, from, seconds, aspect, outputAspect, horizontal);
        }

        var samples = new List<SubjectSample>();
        byte[]? previous = null;
        var faceHits = 0;
        var motionHits = 0;
        await FrameReader.ForEachAsync(source, from, seconds, Fps, width, height, ct, (index, frame) =>
        {
            ct.ThrowIfCancellationRequested();
            var t = from + (index / Fps);
            var image = new RgbImage(frame.Width, frame.Height, frame.Rgb);
            var faces = _faces.Detect(image, 0.6f);
            var gray = Grid(frame);
            if (faces.Count > 0)
            {
                // The biggest faces are the subject; a far-off small one does not drag the crop.
                var biggest = faces.Max(f => f.W * f.H);
                var main = faces.Where(f => f.W * f.H >= biggest / 3).ToList();
                var weight = main.Sum(f => f.W * f.H);
                var x = main.Sum(f => (f.X + (f.W / 2)) * f.W * f.H) / weight;
                var y = main.Sum(f => (f.Y + (f.H / 2)) * f.W * f.H) / weight;
                // All the main faces when they fit in the window (the centre of the group), else the area-weighted centre so the crop does not jump between two people.
                var start = horizontal ? main.Min(f => f.X) : main.Min(f => f.Y);
                var end = horizontal ? main.Max(f => f.X + f.W) : main.Max(f => f.Y + f.H);
                if (end - start <= crop * 0.9)
                {
                    x = (start + end) / 2;
                    y = x;
                }

                samples.Add(new SubjectSample(t, horizontal ? x : y, 1));
                faceHits++;
            }
            else if (previous is not null && Motion(previous, gray) is { } m)
            {
                samples.Add(new SubjectSample(t, horizontal ? m.X : m.Y, 0.4));
                motionHits++;
            }

            previous = gray;
        }, FrameWidth).ConfigureAwait(false);
        var data = new Samples { Horizontal = horizontal, Source = faceHits >= motionHits ? "faces" : "motion", Items = samples.Select(s => new[] { s.T, s.Position, s.Weight }).ToList() };
        Save(cacheDir, key, data);
        return Path(data, from, seconds, aspect, outputAspect, horizontal);
    }

    private static ReframeSpec Path(Samples data, double from, double seconds, double aspect, double outputAspect, bool horizontal)
    {
        var crop = horizontal ? outputAspect / aspect : aspect / outputAspect;
        var samples = data.Items.Select(i => new SubjectSample(i[0], i[1], i[2])).ToList();
        var path = ReframePath.Build(samples, crop, from, seconds);
        var keys = path.Select(p => horizontal ? new ReframeKey(p.T, p.P, 0.5) : new ReframeKey(p.T, 0.5, p.P)).ToList();
        return new ReframeSpec { Keys = keys, Source = samples.Count == 0 ? "centre" : data.Source };
    }

    /// <summary>The picture as a small grey grid (what the motion is measured on).</summary>
    private static byte[] Grid(TrackFrame frame)
    {
        var grid = new byte[GridW * GridH];
        for (var gy = 0; gy < GridH; gy++)
        {
            var y0 = gy * frame.Height / GridH;
            var y1 = Math.Max(y0 + 1, (gy + 1) * frame.Height / GridH);
            for (var gx = 0; gx < GridW; gx++)
            {
                var x0 = gx * frame.Width / GridW;
                var x1 = Math.Max(x0 + 1, (gx + 1) * frame.Width / GridW);
                var sum = 0;
                var n = 0;
                for (var y = y0; y < y1; y += 2)
                {
                    for (var x = x0; x < x1; x += 2)
                    {
                        var o = ((y * frame.Width) + x) * 3;
                        sum += (frame.Rgb[o] * 3) + (frame.Rgb[o + 1] * 6) + frame.Rgb[o + 2];
                        n += 10;
                    }
                }

                grid[(gy * GridW) + gx] = (byte)(n == 0 ? 0 : sum / n);
            }
        }

        return grid;
    }

    /// <summary>Centre of the motion between two grids (null when little moved: a still picture has no subject to follow).</summary>
    private static (double X, double Y)? Motion(byte[] a, byte[] b)
    {
        double total = 0;
        double sx = 0;
        double sy = 0;
        for (var gy = 0; gy < GridH; gy++)
        {
            for (var gx = 0; gx < GridW; gx++)
            {
                var d = Math.Abs(a[(gy * GridW) + gx] - b[(gy * GridW) + gx]);
                if (d < 12)
                {
                    continue;
                }

                total += d;
                sx += (gx + 0.5) / GridW * d;
                sy += (gy + 0.5) / GridH * d;
            }
        }

        return total < GridW * GridH * 1.5 ? null : (sx / total, sy / total);
    }

    /// <summary>Cache key: the file's content hash, the stretch and the crop size (it decides whether the faces fit in the window).</summary>
    public static string CacheKey(string source, double from, double seconds, bool horizontal, double crop)
    {
        var raw = string.Create(CultureInfo.InvariantCulture, $"{CacheVersion}|{AnalysisCache.HashVideo(source)}|{from:F3}|{seconds:F3}|{Fps}|{FrameWidth}|{horizontal}|{crop:F2}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..24];
    }

    private sealed class Samples
    {
        public bool Horizontal { get; set; }
        public string Source { get; set; } = "faces";
        public List<double[]> Items { get; set; } = new();
    }

    private static string? FilePath(string? cacheDir, string key)
    {
        return cacheDir is null ? null : System.IO.Path.Combine(cacheDir, "reframe-analysis", key + ".json");
    }

    private static Samples? Load(string? cacheDir, string key)
    {
        try
        {
            var path = FilePath(cacheDir, key);
            return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<Samples>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Save(string? cacheDir, string key, Samples data)
    {
        try
        {
            var path = FilePath(cacheDir, key);
            if (path is null)
            {
                return;
            }

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var partial = Muninn.Core.Processing.CacheFile.TempPath(path);
            File.WriteAllText(partial, JsonSerializer.Serialize(data));
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only slower next time.
        }
    }
}
