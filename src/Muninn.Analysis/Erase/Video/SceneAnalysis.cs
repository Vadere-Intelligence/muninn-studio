using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Analysis.Erase.Video;

/// <summary>What the scene analysis found for every frame of the analysis set (the clip's range plus frames of the rest of the source).</summary>
/// <param name="Width">Size of the analysis pictures (the labels and the homographies are in these pixels).</param>
/// <param name="Labels">Per frame, the person labels (0 = nobody, 1..n one id per person), at the analysis size.</param>
/// <param name="Matrices">Per frame, the 3x3 homography (row-major) that maps the reference frame to it, in analysis pixels.</param>
/// <param name="Usable">Per frame, whether its alignment could be trusted.</param>
public sealed record SceneAnalysis(int Width, int Height, byte[][] Labels, double[][] Matrices, bool[] Usable);

/// <summary>Finds the people and the camera motion of the frames of a removal (see <c>scene_prep.py</c> in the video pack); the seam for tests.</summary>
public interface ISceneAnalyzer
{
    Task<SceneAnalysis?> AnalyzeAsync(string framesDir, string? excludeDir, IReadOnlyList<int> sourceIndex, int reference, string workDir, CancellationToken ct);
}

/// <summary>Runs <c>scene_prep.py</c>: RT-DETR (Apache-2.0) finds the people, the SAM 2 image predictor cuts them out, OpenCV's SIFT and RANSAC give a homography per frame.</summary>
public sealed class ScenePrepRunner : ISceneAnalyzer
{
    public static string Script()
    {
        return System.IO.Path.Combine(VideoErasePack.Root(), "scene_prep.py");
    }

    public static string DetectorDirectory()
    {
        return System.IO.Path.Combine(VideoErasePack.Root(), "models", "rtdetr");
    }

    public static bool Available => VideoErasePack.Python() is not null && File.Exists(Script()) && File.Exists(System.IO.Path.Combine(DetectorDirectory(), "model.safetensors")) && File.Exists(VideoErasePack.Sam2Checkpoint()) && Environment.GetEnvironmentVariable("MUNINN_NO_SCENE_PREP") != "1";

    public async Task<SceneAnalysis?> AnalyzeAsync(string framesDir, string? excludeDir, IReadOnlyList<int> sourceIndex, int reference, string workDir, CancellationToken ct)
    {
        Directory.CreateDirectory(workDir);
        var indexFile = System.IO.Path.Combine(workDir, "index.json");
        await File.WriteAllTextAsync(indexFile, JsonSerializer.Serialize(sourceIndex), ct).ConfigureAwait(false);
        var env = new Dictionary<string, string> { ["PYTHONUNBUFFERED"] = "1", ["PYTHONNOUSERSITE"] = "1", ["PYTORCH_CUDA_ALLOC_CONF"] = "expandable_segments:True", ["HF_HUB_OFFLINE"] = "1" };
        ProcessResult? result = null;
        foreach (var device in new[] { "auto", "cpu" })
        {
            var args = new List<string> { "-I", Script(), "--frames", framesDir, "--out", workDir, "--ref", reference.ToString(CultureInfo.InvariantCulture), "--detector", DetectorDirectory(), "--sam2", VideoErasePack.Sam2Checkpoint(), "--index", indexFile, "--device", device };
            if (excludeDir is not null)
            {
                args.AddRange(new[] { "--exclude", excludeDir });
            }

            result = await ProcessRunner.RunAsync(VideoErasePack.Python()!, args, environment: env, cancellationToken: ct).ConfigureAwait(false);
            // The graphics card may be busy with something else: out of memory on the card, the analysis is run on the processor (slower, same result).
            if (result.ExitCode == 0 || !(result.ExitCode == 3 || result.StdErr.Contains("out of memory", StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }
        }

        if (result is null || result.ExitCode != 0)
        {
            return null;
        }

        return Load(workDir, sourceIndex.Count);
    }

    /// <summary>Reads what <c>scene_prep.py</c> wrote into <paramref name="workDir"/>.</summary>
    public static SceneAnalysis? Load(string workDir, int frames)
    {
        var file = System.IO.Path.Combine(workDir, "homography.json");
        if (!File.Exists(file))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = doc.RootElement;
        var w = root.GetProperty("w").GetInt32();
        var h = root.GetProperty("h").GetInt32();
        var entries = root.GetProperty("frames").EnumerateArray().ToList();
        if (entries.Count != frames)
        {
            return null;
        }

        var matrices = entries.Select(e => e.GetProperty("H").EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        var usable = entries.Select(e => e.GetProperty("ok").GetBoolean()).ToArray();
        var labels = new byte[frames][];
        for (var i = 0; i < frames; i++)
        {
            labels[i] = ReadLabels(System.IO.Path.Combine(workDir, "persons", i.ToString("D5", CultureInfo.InvariantCulture) + ".png"), w, h);
        }

        return new SceneAnalysis(w, h, labels, matrices, usable);
    }

    private static byte[] ReadLabels(string path, int w, int h)
    {
        using var bitmap = SKBitmap.Decode(path);
        if (bitmap is null)
        {
            return new byte[w * h];
        }

        using var gray = bitmap.Copy(SKColorType.Gray8);
        var bytes = new byte[gray.Width * gray.Height];
        Marshal.Copy(gray.GetPixels(), bytes, 0, bytes.Length);
        return gray.Width == w && gray.Height == h ? bytes : new byte[w * h];
    }
}

/// <summary>Turns a <see cref="SceneAnalysis"/> into the pieces the clean plate wants, at the full size of the source frames.</summary>
public sealed class SceneModel
{
    private readonly SceneAnalysis _scene;
    private readonly int _fullW;
    private readonly int _fullH;
    private readonly int[] _toAnalysis;
    private readonly int _margin;

    /// <param name="toAnalysis">For every store frame, its index in the analysis set.</param>
    /// <param name="margin">How far a person's cut-out is grown before it is left out of the samples, in analysis pixels (fringes, soft edges, hair).</param>
    public SceneModel(SceneAnalysis scene, int fullW, int fullH, IReadOnlyList<int> toAnalysis, int margin = 6)
    {
        _scene = scene;
        _fullW = fullW;
        _fullH = fullH;
        _toAnalysis = toAnalysis.ToArray();
        _margin = margin;
    }

    /// <summary>The camera model per store frame, at the full size of the source.</summary>
    public HomographyWarp Warp()
    {
        var scale = _fullW / (double)_scene.Width;
        var matrices = _toAnalysis.Select(a => _scene.Matrices[a]).ToList();
        var usable = _toAnalysis.Select(a => _scene.Usable[a]).ToList();
        return new HomographyWarp(matrices, usable).Scaled(scale);
    }

    /// <summary>Every person of store frame <paramref name="frame"/>, grown, at the full size (1 = leave out of the background samples).</summary>
    public byte[] Persons(int frame)
    {
        var label = _scene.Labels[_toAnalysis[frame]];
        var binary = new byte[label.Length];
        for (var i = 0; i < label.Length; i++)
        {
            binary[i] = label[i] != 0 ? (byte)1 : (byte)0;
        }

        var grown = MaskOps.Dilate(binary, _scene.Width, _scene.Height, _margin);
        return MaskOps.Resize(grown, _scene.Width, _scene.Height, _fullW, _fullH);
    }

    /// <summary>Every person of store frame <paramref name="frame"/> as its own working-size mask (people under 150 analysis pixels are left out).</summary>
    public List<byte[]> PeopleWork(int frame, int w, int h)
    {
        var label = _scene.Labels[_toAnalysis[frame]];
        var area = new int[256];
        foreach (var id in label)
        {
            area[id]++;
        }

        var result = new List<byte[]>();
        for (var id = 1; id < 256; id++)
        {
            if (area[id] < 150)
            {
                continue;
            }

            var mask = new byte[label.Length];
            for (var p = 0; p < label.Length; p++)
            {
                mask[p] = label[p] == id ? (byte)1 : (byte)0;
            }

            result.Add(MaskOps.Resize(mask, _scene.Width, _scene.Height, w, h));
        }

        return result;
    }

    /// <summary>
    /// The people of store frame <paramref name="frame"/> other than the removed one, at the full size: every person who is not mostly inside the hole
    /// (<paramref name="core"/>, the removed object's grown mask, full size). Somebody who walks with the removed person is in the hole and goes with them; somebody who only overlaps its edge stays.
    /// </summary>
    public byte[] Others(int frame, byte[] core)
    {
        var label = _scene.Labels[_toAnalysis[frame]];
        var small = MaskOps.Resize(core, _fullW, _fullH, _scene.Width, _scene.Height);
        var area = new int[256];
        var inside = new int[256];
        for (var i = 0; i < label.Length; i++)
        {
            if (label[i] != 0)
            {
                area[label[i]]++;
                if (small[i] != 0)
                {
                    inside[label[i]]++;
                }
            }
        }

        var others = new byte[label.Length];
        var any = false;
        for (var i = 0; i < label.Length; i++)
        {
            var id = label[i];
            if (id != 0 && inside[id] < 0.5 * area[id])
            {
                others[i] = 1;
                any = true;
            }
        }

        return any ? MaskOps.Resize(others, _scene.Width, _scene.Height, _fullW, _fullH) : new byte[_fullW * _fullH];
    }
}

/// <summary>Which frames of the rest of the source are added to the range as extra sources of background.</summary>
public static class SceneExtras
{
    /// <summary>The most extra frames added (the cost of the analysis and of the plate grows with them).</summary>
    public const int MaxExtra = 96;

    /// <summary>
    /// Source frame numbers outside [<paramref name="firstFrame"/>, <paramref name="firstFrame"/> + <paramref name="count"/>), spread evenly over the part of the clip
    /// before and after the range (never more than <paramref name="max"/> in all, at least two frames apart).
    /// </summary>
    public static List<int> Plan(int firstFrame, int count, int totalFrames, int max = MaxExtra)
    {
        var before = Math.Max(0, firstFrame);
        var afterStart = firstFrame + count;
        var after = Math.Max(0, totalFrames - afterStart);
        var outside = before + after;
        var result = new List<int>();
        if (outside <= 0 || max <= 0)
        {
            return result;
        }

        var picks = Math.Min(max, Math.Max(1, outside / 2));
        for (var i = 0; i < picks; i++)
        {
            var k = (int)((i + 0.5) * outside / picks);
            result.Add(k < before ? k : afterStart + (k - before));
        }

        return result.Distinct().OrderBy(f => f).ToList();
    }
}
