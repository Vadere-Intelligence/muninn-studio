using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Faces;

/// <summary>One detected face. Coordinates are normalised (0..1) over the oriented image.</summary>
public sealed class DetectedFace
{
    public float X { get; init; }

    public float Y { get; init; }

    public float W { get; init; }

    public float H { get; init; }

    public float Score { get; init; }

    /// <summary>Right eye, left eye, nose, right mouth corner, left mouth corner (image-space, normalised).</summary>
    public float[] Landmarks { get; init; } = Array.Empty<float>();

    public float[] Embedding { get; set; } = Array.Empty<float>();

    public double EyeOpenness { get; set; } = 1;

    public bool EyesClosed { get; set; }

    public bool CutOff { get; set; }
}

/// <summary>YuNet face detection + SFace embeddings (both from OpenCV Zoo, Apache-2.0 / MIT).</summary>
public sealed class FaceService : IDisposable
{
    private const int DetSize = 640;
    public const float ScoreThreshold = 0.85f;
    private const float NmsThreshold = 0.3f;

    // SFace canonical 5 points on a 112x112 crop.
    private static readonly float[] RefPoints =
    {
        38.2946f, 51.6963f, 73.5318f, 51.5014f, 56.0252f, 71.7366f, 41.5493f, 92.3655f, 70.7299f, 92.2041f,
    };

    /// <summary>True when YuNet and SFace are installed (they are optional: without them nothing sees faces).</summary>
    public static bool ModelsInstalled => ModelLocator.HasModel("yunet.onnx") && ModelLocator.HasModel("sface.onnx");

    private readonly InferenceSession _detector;
    private readonly InferenceSession _recognizer;

    public FaceService(OnnxRuntimeFactory factory)
    {
        // Both models are small: CPU, one intra-op thread each, parallelism comes from many photos at once.
        _detector = factory.Create(ModelLocator.Model("yunet.onnx"), allowGpu: false, cpuThreads: 1);
        _recognizer = factory.Create(ModelLocator.Model("sface.onnx"), allowGpu: false, cpuThreads: 1);
    }

    /// <summary>Detect faces, compute embeddings, eye openness and cut-off flags.</summary>
    public List<DetectedFace> Analyze(RgbImage image, float minScore = ScoreThreshold)
    {
        var detections = Detect(image, minScore);
        var result = new List<DetectedFace>();
        foreach (var d in detections)
        {
            var aligned = Align(image, d.Landmarks);
            d.Embedding = Embed(aligned);
            // Eye state needs enough pixels on the face; tiny or low-confidence faces are reported as "open" (unknown).
            var facePixels = d.W * image.Width;
            d.EyeOpenness = facePixels >= 48 && d.Score >= 0.85f ? EyeOpenness(aligned) : 1;
            d.EyesClosed = d.EyeOpenness < EyeClosedThreshold;
            d.CutOff = IsCutOff(d);
            result.Add(d);
        }

        return result;
    }

    public const double EyeClosedThreshold = 0.40;

    public List<DetectedFace> Detect(RgbImage image, float minScore = ScoreThreshold)
    {
        var scale = (float)DetSize / Math.Max(image.Width, image.Height);
        var nw = Math.Max(1, (int)Math.Round(image.Width * scale));
        var nh = Math.Max(1, (int)Math.Round(image.Height * scale));
        var resized = image.ResizeArea(nw, nh);
        var plane = DetSize * DetSize;
        var input = new float[3 * plane];
        for (var y = 0; y < nh; y++)
        {
            for (var x = 0; x < nw; x++)
            {
                var i = (y * nw + x) * 3;
                // BGR, 0..255
                input[y * DetSize + x] = resized.Data[i + 2];
                input[plane + y * DetSize + x] = resized.Data[i + 1];
                input[2 * plane + y * DetSize + x] = resized.Data[i];
            }
        }

        using var tensor = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, 3, DetSize, DetSize });
        var names = new[]
        {
            "cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32", "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32",
        };
        using var run = new RunOptions();
        using var outs = _detector.Run(run, new[] { "input" }, new[] { tensor }, names);

        var candidates = new List<DetectedFace>();
        var strides = new[] { 8, 16, 32 };
        for (var s = 0; s < 3; s++)
        {
            var stride = strides[s];
            var cls = outs[s].GetTensorDataAsSpan<float>();
            var obj = outs[3 + s].GetTensorDataAsSpan<float>();
            var bbox = outs[6 + s].GetTensorDataAsSpan<float>();
            var kps = outs[9 + s].GetTensorDataAsSpan<float>();
            var cols = DetSize / stride;
            var rows = DetSize / stride;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var idx = r * cols + c;
                    var score = MathF.Sqrt(Math.Clamp(cls[idx], 0f, 1f) * Math.Clamp(obj[idx], 0f, 1f));
                    if (score < minScore)
                    {
                        continue;
                    }

                    var cx = (c + bbox[idx * 4]) * stride;
                    var cy = (r + bbox[idx * 4 + 1]) * stride;
                    var w = MathF.Exp(bbox[idx * 4 + 2]) * stride;
                    var h = MathF.Exp(bbox[idx * 4 + 3]) * stride;
                    var lm = new float[10];
                    for (var n = 0; n < 5; n++)
                    {
                        lm[2 * n] = (kps[idx * 10 + 2 * n] + c) * stride / scale / image.Width;
                        lm[2 * n + 1] = (kps[idx * 10 + 2 * n + 1] + r) * stride / scale / image.Height;
                    }

                    candidates.Add(new DetectedFace
                    {
                        X = (cx - w / 2) / scale / image.Width,
                        Y = (cy - h / 2) / scale / image.Height,
                        W = w / scale / image.Width,
                        H = h / scale / image.Height,
                        Score = score,
                        Landmarks = lm,
                    });
                }
            }
        }

        return Nms(candidates, image.Width, image.Height);
    }

    private static List<DetectedFace> Nms(List<DetectedFace> faces, int imgW, int imgH)
    {
        var sorted = faces.OrderByDescending(f => f.Score).ToList();
        var kept = new List<DetectedFace>();
        foreach (var f in sorted)
        {
            if (kept.All(k => Iou(k, f, imgW, imgH) < NmsThreshold))
            {
                kept.Add(f);
            }
        }

        return kept;
    }

    private static float Iou(DetectedFace a, DetectedFace b, int w, int h)
    {
        var ax2 = a.X + a.W;
        var ay2 = a.Y + a.H;
        var bx2 = b.X + b.W;
        var by2 = b.Y + b.H;
        var iw = Math.Max(0, Math.Min(ax2, bx2) - Math.Max(a.X, b.X));
        var ih = Math.Max(0, Math.Min(ay2, by2) - Math.Max(a.Y, b.Y));
        var inter = iw * ih;
        var union = a.W * a.H + b.W * b.H - inter;
        return union <= 0 ? 0 : inter / union;
    }

    /// <summary>Face touches/crosses the image border by more than a sliver of its own size.</summary>
    public static bool IsCutOff(DetectedFace f)
    {
        var overL = -f.X / Math.Max(f.W, 1e-6f);
        var overT = -f.Y / Math.Max(f.H, 1e-6f);
        var overR = (f.X + f.W - 1f) / Math.Max(f.W, 1e-6f);
        var overB = (f.Y + f.H - 1f) / Math.Max(f.H, 1e-6f);
        return Math.Max(Math.Max(overL, overR), Math.Max(overT, overB)) > 0.12f;
    }

    /// <summary>112x112 RGB aligned crop (similarity transform from the 5 landmarks).</summary>
    public static RgbImage Align(RgbImage image, float[] landmarks)
    {
        var src = new float[10];
        for (var i = 0; i < 5; i++)
        {
            src[2 * i] = landmarks[2 * i] * image.Width;
            src[2 * i + 1] = landmarks[2 * i + 1] * image.Height;
        }

        // Umeyama similarity: dst = s*R*src + t, dst = reference points.
        var (a, b, tx, ty) = SimilarityFit(src, RefPoints);
        // inverse map: for dst pixel (u,v) find src coordinate. [a -b; b a] * src + t = dst
        var det = a * a + b * b;
        var data = new byte[112 * 112 * 3];
        for (var v = 0; v < 112; v++)
        {
            for (var u = 0; u < 112; u++)
            {
                var dx = u - tx;
                var dy = v - ty;
                var sx = (a * dx + b * dy) / det;
                var sy = (-b * dx + a * dy) / det;
                var (r, g, bl) = Bilinear(image, sx, sy);
                var o = (v * 112 + u) * 3;
                data[o] = r;
                data[o + 1] = g;
                data[o + 2] = bl;
            }
        }

        return new RgbImage(112, 112, data);
    }

    private static (float a, float b, float tx, float ty) SimilarityFit(float[] src, float[] dst)
    {
        double mxs = 0, mys = 0, mxd = 0, myd = 0;
        for (var i = 0; i < 5; i++)
        {
            mxs += src[2 * i];
            mys += src[2 * i + 1];
            mxd += dst[2 * i];
            myd += dst[2 * i + 1];
        }

        mxs /= 5;
        mys /= 5;
        mxd /= 5;
        myd /= 5;
        double num1 = 0, num2 = 0, den = 0;
        for (var i = 0; i < 5; i++)
        {
            var xs = src[2 * i] - mxs;
            var ys = src[2 * i + 1] - mys;
            var xd = dst[2 * i] - mxd;
            var yd = dst[2 * i + 1] - myd;
            num1 += xs * xd + ys * yd;
            num2 += xs * yd - ys * xd;
            den += xs * xs + ys * ys;
        }

        var a = num1 / Math.Max(den, 1e-9);
        var b = num2 / Math.Max(den, 1e-9);
        var tx = mxd - (a * mxs - b * mys);
        var ty = myd - (b * mxs + a * mys);
        return ((float)a, (float)b, (float)tx, (float)ty);
    }

    private static (byte, byte, byte) Bilinear(RgbImage img, float x, float y)
    {
        if (x < 0 || y < 0 || x > img.Width - 1 || y > img.Height - 1)
        {
            x = Math.Clamp(x, 0, img.Width - 1);
            y = Math.Clamp(y, 0, img.Height - 1);
        }

        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, img.Width - 1);
        var y1 = Math.Min(y0 + 1, img.Height - 1);
        var wx = x - x0;
        var wy = y - y0;
        Span<float> rgb = stackalloc float[3];
        for (var c = 0; c < 3; c++)
        {
            var p00 = img.Data[(y0 * img.Width + x0) * 3 + c];
            var p10 = img.Data[(y0 * img.Width + x1) * 3 + c];
            var p01 = img.Data[(y1 * img.Width + x0) * 3 + c];
            var p11 = img.Data[(y1 * img.Width + x1) * 3 + c];
            rgb[c] = (p00 * (1 - wx) + p10 * wx) * (1 - wy) + (p01 * (1 - wx) + p11 * wx) * wy;
        }

        return ((byte)(rgb[0] + 0.5f), (byte)(rgb[1] + 0.5f), (byte)(rgb[2] + 0.5f));
    }

    public float[] Embed(RgbImage aligned)
    {
        var input = new float[3 * 112 * 112];
        var plane = 112 * 112;
        for (var i = 0; i < plane; i++)
        {
            // RGB, 0..255 (OpenCV FaceRecognizerSF uses swapRB=true, scale 1)
            input[i] = aligned.Data[i * 3];
            input[plane + i] = aligned.Data[i * 3 + 1];
            input[2 * plane + i] = aligned.Data[i * 3 + 2];
        }

        using var tensor = OrtValue.CreateTensorValueFromMemory(input, new long[] { 1, 3, 112, 112 });
        using var run = new RunOptions();
        using var outs = _recognizer.Run(run, new[] { "data" }, new[] { tensor }, new[] { "fc1" });
        var e = outs[0].GetTensorDataAsSpan<float>().ToArray();
        ClipService.Normalize(e);
        return e;
    }

    public sealed record EyeFeatures(double Median, double P8, double P92, double Cheek, int DarkRun)
    {
        /// <summary>Relative contrast of the eye patch (open eye: dark iris against sclera/skin).</summary>
        public double Contrast => (P92 - P8) / Math.Max(Median, 20);

        /// <summary>Patch brightness relative to the cheek below it; sunglasses and deep shadows are far below 1.</summary>
        public double Darkness => Median / Math.Max(Cheek, 20);
    }

    /// <summary>Per-eye measurements on the 112x112 aligned crop: [right eye (image left), left eye].</summary>
    public static EyeFeatures[] MeasureEyes(RgbImage aligned)
    {
        var gray = aligned.ToGray();
        return new[] { Measure(gray, 38.3f, 51.7f), Measure(gray, 73.5f, 51.5f) };
    }

    /// <summary>
    /// Landmark-based eyes-open heuristic on the aligned crop. Returns 0 (closed) .. 1 (open) for the weaker eye.
    /// Sunglasses / very dark patches are treated as "unknown" (open) so they are not flagged as closed eyes.
    /// </summary>
    public static double EyeOpenness(RgbImage aligned)
    {
        var eyes = MeasureEyes(aligned);
        return eyes.Min(OpennessOf);
    }

    public static double OpennessOf(EyeFeatures e)
    {
        if (e.Darkness < OpenSunglassesDarkness)
        {
            return 1; // sunglasses / heavy shadow: cannot tell, do not penalise
        }

        return Math.Clamp(e.Contrast / OpenContrastFull, 0, 1);
    }

    public const double OpenSunglassesDarkness = 0.55;
    public const double OpenContrastFull = 0.9;

    private static EyeFeatures Measure(float[] gray, float cx, float cy)
    {
        var eye = Patch(gray, (int)cx, (int)cy, 10, 5);
        var cheek = Patch(gray, (int)cx, (int)cy + 17, 8, 4);
        eye.Sort();
        cheek.Sort();
        var median = eye[eye.Count / 2];
        var p8 = eye[(int)(eye.Count * 0.08)];
        // Tallest run of "dark" pixels in the central columns: an open eye (iris/pupil + lashes) is tall, a closed lid is a thin line.
        var thr = (p8 + median) / 2;
        var run = 0;
        for (var x = (int)cx - 3; x <= (int)cx + 3; x++)
        {
            var cur = 0;
            for (var y = (int)cy - 7; y <= (int)cy + 7; y++)
            {
                if (x >= 0 && x < 112 && y >= 0 && y < 112 && gray[y * 112 + x] < thr)
                {
                    cur++;
                    run = Math.Max(run, cur);
                }
                else
                {
                    cur = 0;
                }
            }
        }

        return new EyeFeatures(median, p8, eye[(int)(eye.Count * 0.92)], cheek[cheek.Count / 2], run);
    }

    private static List<float> Patch(float[] gray, int cx, int cy, int hw, int hh)
    {
        var values = new List<float>();
        for (var y = cy - hh; y <= cy + hh; y++)
        {
            for (var x = cx - hw; x <= cx + hw; x++)
            {
                if (x >= 0 && x < 112 && y >= 0 && y < 112)
                {
                    values.Add(gray[y * 112 + x]);
                }
            }
        }

        return values;
    }

    public void Dispose()
    {
        _detector.Dispose();
        _recognizer.Dispose();
    }
}
